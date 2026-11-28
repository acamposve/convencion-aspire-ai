using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Npgsql;
using Shouldly;
using Xunit;

namespace Convenciones.IntegrationTests;

/// <summary>
/// Guards the reference data the comparison filters depend on (#138b): the seed defines the three
/// catalogs, and the operational script classifies a database that never re-runs the seed.
/// </summary>
/// <remarks>
/// The script is executed, not eyeballed. A `raise exception` that never fires, or a syntax error in a
/// file nobody runs, would only be discovered when an operator pastes it into the SQL Editor against
/// staging — the worst possible moment.
/// </remarks>
[Collection(AgreementsCollection.Name)]
public sealed class CompanyCatalogsDataTests(AgreementFixture fixture)
{
    [Fact]
    public async Task Seed_defines_the_three_catalogs()
    {
        var sectors = await NamesAsync("select name from app.company_sector");
        sectors.ShouldContain("Privado");
        sectors.ShouldContain("Público");
        sectors.ShouldContain("Mixto");

        var types = await NamesAsync("select name from app.company_type");
        types.ShouldContain("Pequeña");
        types.ShouldContain("Mediana");
        types.ShouldContain("Grande");

        var states = await NamesAsync(
            """
            select s.name
            from app.state s
            join app.country c on c.id = s.country_id
            where c.code = 'VE'
            """);
        states.ShouldContain("Distrito Capital");
        states.ShouldContain("Miranda");
        states.ShouldContain("Carabobo");
    }

    [Fact]
    public async Task Script_classifies_the_expected_companies_and_can_run_twice()
    {
        await EnsureCompanyAsync("Empresa Demo");
        await EnsureCompanyAsync("Staging Tenant A");
        await EnsureCompanyAsync("Staging Tenant B");

        await ExecuteScriptAsync();

        var classification = await ClassificationAsync();
        classification["Empresa Demo"].ShouldBe(("Privado", "Mediana", "Distrito Capital"));
        classification["Staging Tenant A"].ShouldBe(("Privado", "Grande", "Miranda"));
        classification["Staging Tenant B"].ShouldBe(("Público", "Pequeña", "Carabobo"));

        // Idempotent: a second run must neither fail nor duplicate catalog rows.
        await ExecuteScriptAsync();

        var privados = await CountAsync(
            "select count(*) from app.company_sector where lower(trim(name)) = 'privado'");
        privados.ShouldBe(1);
    }

    [Fact]
    public async Task Script_fails_loudly_instead_of_updating_zero_rows()
    {
        await EnsureCompanyAsync("Empresa Demo");
        await EnsureCompanyAsync("Staging Tenant A");
        await EnsureCompanyAsync("Staging Tenant B");

        // The whole check runs inside a transaction that is rolled back, so the shared database is
        // left exactly as it was.
        await using var connection = new NpgsqlConnection(fixture.ConnectionString);
        await connection.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();

        await using (var rename = new NpgsqlCommand(
            """
            update app.company
               set name = 'Renamed ' || name
             where lower(trim(name)) = 'staging tenant b'
            """, connection, transaction))
        {
            await rename.ExecuteNonQueryAsync();
        }

        var script = await File.ReadAllTextAsync(ScriptPath());

        await using var command = new NpgsqlCommand(script, connection, transaction);
        var failure = await Should.ThrowAsync<PostgresException>(() => command.ExecuteNonQueryAsync());

        failure.MessageText.ShouldContain("Staging Tenant B");

        await transaction.RollbackAsync();
    }

    private async Task ExecuteScriptAsync()
    {
        var script = await File.ReadAllTextAsync(ScriptPath());

        await using var connection = new NpgsqlConnection(fixture.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(script, connection);
        await command.ExecuteNonQueryAsync();
    }

    private async Task EnsureCompanyAsync(string name)
    {
        await using var connection = new NpgsqlConnection(fixture.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(
            """
            insert into app.company (name)
            select @name
            where not exists (
                select 1 from app.company where lower(trim(name)) = lower(trim(@name))
            )
            """, connection);
        command.Parameters.AddWithValue("name", name);
        await command.ExecuteNonQueryAsync();
    }

    private async Task<IReadOnlyList<string>> NamesAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(fixture.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync();

        var names = new List<string>();
        while (await reader.ReadAsync())
        {
            names.Add(reader.GetString(0));
        }

        return names;
    }

    private async Task<int> CountAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(fixture.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);

        return Convert.ToInt32(await command.ExecuteScalarAsync());
    }

    private async Task<Dictionary<string, (string Sector, string Type, string State)>> ClassificationAsync()
    {
        await using var connection = new NpgsqlConnection(fixture.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(
            """
            select c.name, s.name, t.name, st.name
            from app.company c
            join app.company_sector s  on s.id  = c.sector_id
            join app.company_type   t  on t.id  = c.type_id
            join app.state          st on st.id = c.state_id
            """, connection);
        await using var reader = await command.ExecuteReaderAsync();

        var map = new Dictionary<string, (string, string, string)>(StringComparer.Ordinal);
        while (await reader.ReadAsync())
        {
            map[reader.GetString(0)] = (reader.GetString(1), reader.GetString(2), reader.GetString(3));
        }

        return map;
    }

    private static string ScriptPath() =>
        Path.Combine(
            RepositoryRoot(),
            "docs",
            "operations",
            "staging-company-classification.sql");

    /// <summary>Walks up from the test binary until the solution file is found.</summary>
    private static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);

        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Convenciones.slnx"))
                || File.Exists(Path.Combine(directory.FullName, "Convenciones.sln")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new InvalidOperationException("Convenciones.slnx/.sln not found above the test directory.");
    }
}
