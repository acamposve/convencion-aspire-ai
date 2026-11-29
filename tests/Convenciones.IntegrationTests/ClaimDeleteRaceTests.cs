using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Threading;
using System.Threading.Tasks;
using Convenciones.Api.Endpoints;
using Convenciones.Worker;
using Npgsql;
using Shouldly;
using Xunit;

namespace Convenciones.IntegrationTests;

/// <summary>
/// P1-010: the claim/delete race. Deletion soft-deletes the document and cancels its active runs in one
/// transaction; claiming locks the run row before it becomes Running. These tests force both orders and
/// the concurrent interleaving, then assert the persisted invariant: a deleted document never has a
/// Queued or Running run, and no attempt outlives its run.
/// </summary>
[Collection(DocumentsCollection.Name)]
public sealed class ClaimDeleteRaceTests(DocumentsFixture fixture) : IAsyncLifetime
{
    private static readonly Guid EditorA = new("b1000000-0000-0000-0000-000000000001");
    private static readonly Guid EditorB = new("b1000000-0000-0000-0000-000000000002");
    private static readonly Guid CompanyA = new("b2000000-0000-0000-0000-000000000001");
    private static readonly Guid CompanyB = new("b2000000-0000-0000-0000-000000000002");

    private readonly List<Guid> _documents = [];

    public async Task DisposeAsync()
    {
        foreach (var document in _documents)
        {
            await ExecuteAsync($"delete from platform.processing_attempt where run_id in (select id from platform.processing_run where document_id = '{document}');");
            await ExecuteAsync($"delete from platform.processing_run where document_id = '{document}';");
            await ExecuteAsync($"delete from platform.document where id = '{document}';");
        }
    }

    public Task InitializeAsync() => Task.CompletedTask;

    [Fact]
    public async Task Claim_after_a_committed_delete_returns_nothing()
    {
        var document = await CreateDocumentAndRunAsync(CompanyA);
        using var host = new ApiFactory(fixture.ConnectionString);
        using var client = ClientFor(host, EditorA);

        var version = await RowVersionAsync(client, document);
        (await DeleteAsync(client, document, version)).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        var queue = NewQueue();
        (await queue.ClaimAsync(CancellationToken.None)).ShouldBeNull(
            "a run whose document was deleted must never be claimed");

        (await ActiveRunCountAsync(document)).ShouldBe(0);
    }

    [Fact]
    public async Task Claim_before_delete_leaves_no_active_run_or_running_attempt()
    {
        var document = await CreateDocumentAndRunAsync(CompanyA);
        using var host = new ApiFactory(fixture.ConnectionString);
        using var client = ClientFor(host, EditorA);
        var queue = NewQueue();

        var job = await queue.ClaimAsync(CancellationToken.None);
        job.ShouldNotBeNull();
        job!.Attempt.ShouldBe(1);

        var version = await RowVersionAsync(client, document);
        (await DeleteAsync(client, document, version)).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        (await ActiveRunCountAsync(document)).ShouldBe(0);
        (await RunningAttemptCountAsync(job.RunId)).ShouldBe(0);
        (await ScalarAsync($"select status::text from platform.processing_run where id = '{job.RunId}'"))
            .ShouldBe("Cancelled");
        (await ScalarAsync($"select status::text from platform.processing_attempt where run_id = '{job.RunId}'"))
            .ShouldBe("Cancelled");
        (await ScalarAsync($"select deleted_at is not null from platform.document where id = '{document}'"))
            .ShouldBe("True");
    }

    [Fact]
    public async Task Concurrent_claim_and_delete_never_leave_an_active_run()
    {
        // Barrier-synchronised, repeated: the invariant must hold whichever side wins the row lock.
        for (var iteration = 0; iteration < 10; iteration++)
        {
            var document = await CreateDocumentAndRunAsync(CompanyA);
            using var host = new ApiFactory(fixture.ConnectionString);
            using var client = ClientFor(host, EditorA);
            var queue = NewQueue();
            var version = await RowVersionAsync(client, document);

            using var barrier = new Barrier(2);
            var claim = Task.Run(async () =>
            {
                barrier.SignalAndWait(TimeSpan.FromSeconds(10));
                return await queue.ClaimAsync(CancellationToken.None);
            });
            var delete = Task.Run(async () =>
            {
                barrier.SignalAndWait(TimeSpan.FromSeconds(10));
                return await DeleteAsync(client, document, version);
            });

            var job = await claim;
            var response = await delete;

            response.StatusCode.ShouldBe(
                HttpStatusCode.NoContent,
                $"iteration {iteration}: {await response.Content.ReadAsStringAsync()}");

            // Whichever order won, the committed state must be coherent.
            (await ScalarAsync($"select deleted_at is not null from platform.document where id = '{document}'"))
                .ShouldBe("True");
            (await ActiveRunCountAsync(document)).ShouldBe(0);
            if (job is not null)
            {
                (await ScalarAsync($"select status::text from platform.processing_run where id = '{job.RunId}'"))
                    .ShouldBe("Cancelled");
                (await RunningAttemptCountAsync(job.RunId)).ShouldBe(0);
            }
        }
    }

    [Fact]
    public async Task Claim_still_in_flight_when_the_delete_starts_leaves_no_running_attempt()
    {
        // #149, deterministic. A barrier makes the interleaving a lottery: this test forces the one that
        // matters. The claim has already moved the run to Running and inserted its Running attempt, but it
        // has not committed. The delete then starts and blocks on the run row. Whatever the claim commits
        // must end up cancelled, because no attempt may outlive the run it belongs to.
        var document = await CreateDocumentAndRunAsync(CompanyA);
        using var host = new ApiFactory(fixture.ConnectionString);
        using var client = ClientFor(host, EditorA);
        var version = await RowVersionAsync(client, document);

        var runId = Guid.Parse(
            await ScalarAsync($"select id::text from platform.processing_run where document_id = '{document}'"));
        var attemptId = Guid.NewGuid();

        await using var claimConnection = new NpgsqlConnection(fixture.ConnectionString);
        await claimConnection.OpenAsync();
        await using var claimTransaction = await claimConnection.BeginTransactionAsync();

        // The same two statements ProcessingQueue.ClaimAsync runs, left uncommitted.
        await using (var claim = new NpgsqlCommand(
            """
            update platform.processing_run
            set status = 'Running'::platform.processing_status,
                stage = 'Preparing',
                started_at = now(),
                lease_expires_at = now() + interval '60 seconds',
                attempts = attempts + 1,
                updated_at = now()
            where id = @run;

            insert into platform.processing_attempt (id, run_id, company_id, attempt_no, status, started_at)
            values (@attempt, @run, @company, 1, 'Running'::platform.processing_status, now());
            """, claimConnection, claimTransaction))
        {
            claim.Parameters.AddWithValue("run", runId);
            claim.Parameters.AddWithValue("attempt", attemptId);
            claim.Parameters.AddWithValue("company", CompanyA);
            await claim.ExecuteNonQueryAsync();
        }

        var delete = DeleteAsync(client, document, version);

        // Wait for the delete to be blocked on the run row instead of assuming it arrived in time.
        var blocked = false;
        for (var attempt = 0; attempt < 100 && !blocked; attempt++)
        {
            blocked = await ScalarAsync(
                "select count(*) from pg_stat_activity " +
                "where wait_event_type = 'Lock' and datname = current_database()") != "0";
            if (!blocked)
            {
                await Task.Delay(50);
            }
        }

        blocked.ShouldBeTrue("the delete never blocked on the run row that the in-flight claim holds");

        await claimTransaction.CommitAsync();

        var response = await delete;
        response.StatusCode.ShouldBe(HttpStatusCode.NoContent, await response.Content.ReadAsStringAsync());

        (await ScalarAsync($"select status::text from platform.processing_run where id = '{runId}'"))
            .ShouldBe("Cancelled");
        (await RunningAttemptCountAsync(runId)).ShouldBe(
            0,
            "the attempt the claim committed while the delete was blocked must be cancelled too");
    }

    [Fact]
    public async Task Delete_still_cancels_a_run_that_was_recovered_after_its_lease_expired()
    {
        var document = await CreateDocumentAndRunAsync(CompanyA);
        using var host = new ApiFactory(fixture.ConnectionString);
        using var client = ClientFor(host, EditorA);
        var queue = NewQueue();

        var job = await queue.ClaimAsync(CancellationToken.None);
        job.ShouldNotBeNull();
        await ExecuteAsync(
            $"update platform.processing_run set lease_expires_at = now() - interval '1 minute' where id = '{job!.RunId}';");
        (await queue.RecoverAsync(CancellationToken.None)).ShouldBe(1);
        (await ScalarAsync($"select status::text from platform.processing_run where id = '{job.RunId}'"))
            .ShouldBe("Queued");

        var version = await RowVersionAsync(client, document);
        (await DeleteAsync(client, document, version)).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        (await ActiveRunCountAsync(document)).ShouldBe(0);
        (await ScalarAsync($"select status::text from platform.processing_run where id = '{job.RunId}'"))
            .ShouldBe("Cancelled");
    }

    [Fact]
    public async Task Deleting_company_A_document_does_not_touch_company_B_run()
    {
        var documentA = await CreateDocumentAndRunAsync(CompanyA);
        var documentB = await CreateDocumentAndRunAsync(CompanyB);
        using var host = new ApiFactory(fixture.ConnectionString);
        using var client = ClientFor(host, EditorA);

        var version = await RowVersionAsync(client, documentA);
        (await DeleteAsync(client, documentA, version)).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        (await ActiveRunCountAsync(documentA)).ShouldBe(0);
        (await ActiveRunCountAsync(documentB)).ShouldBe(1,
            "another tenant's run must be untouched by the deletion");

        // Tenant B's document is still deletable by B and still owns its run.
        using var clientB = ClientFor(host, EditorB);
        var versionB = await RowVersionAsync(clientB, documentB);
        (await DeleteAsync(clientB, documentB, versionB)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await ActiveRunCountAsync(documentB)).ShouldBe(0);
    }

    [Fact]
    public async Task No_attempt_is_orphaned_by_the_delete()
    {
        var document = await CreateDocumentAndRunAsync(CompanyA);
        using var host = new ApiFactory(fixture.ConnectionString);
        using var client = ClientFor(host, EditorA);
        var queue = NewQueue();

        var job = await queue.ClaimAsync(CancellationToken.None);
        job.ShouldNotBeNull();

        var version = await RowVersionAsync(client, document);
        (await DeleteAsync(client, document, version)).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        // Every attempt still points at a run that exists; the foreign key and the cancel CTE agree.
        (await ScalarAsync(
            "select count(*) from platform.processing_attempt a " +
            "left join platform.processing_run r on r.id = a.run_id " +
            "where r.id is null"))
            .ShouldBe("0");
        (await ScalarAsync(
            $"select count(*) from platform.processing_attempt where run_id = '{job!.RunId}' and status <> 'Cancelled'::platform.processing_status"))
            .ShouldBe("0");
    }

    private ProcessingQueue NewQueue() => new(
        fixture.ConnectionString,
        new WorkerOptions { LeaseSeconds = 60, MaxAttempts = 3, BackoffSeconds = [0] });

    private static HttpClient ClientFor(ApiFactory host, Guid subject)
    {
        var client = host.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", TestAuth.Token(subject));
        return client;
    }

    private static async Task<HttpResponseMessage> DeleteAsync(HttpClient client, Guid documentId, uint rowVersion)
    {
        using var request = new HttpRequestMessage(
            HttpMethod.Delete, new Uri($"/documents/{documentId}", UriKind.Relative));
        request.Headers.IfMatch.Add(new EntityTagHeaderValue($"\"{rowVersion}\""));
        return await client.SendAsync(request);
    }

    private static async Task<uint> RowVersionAsync(HttpClient client, Guid documentId)
    {
        var response = await client.GetAsync(new Uri($"/documents/{documentId}", UriKind.Relative));
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        var detail = await response.Content.ReadFromJsonAsync<DocumentDetail>();
        detail.ShouldNotBeNull();
        return detail!.RowVersion;
    }

    private async Task<Guid> CreateDocumentAndRunAsync(Guid company)
    {
        var document = Guid.NewGuid();
        var run = Guid.NewGuid();
        var user = company == CompanyA ? EditorA : EditorB;

        await ExecuteAsync(
            $"insert into platform.document (id, storage_path, file_name, content_type, size_bytes, uploaded_by, company_id) " +
            $"values ('{document}', 'race/{document:N}.pdf', 'race.pdf', 'application/pdf', 1024, '{user}', '{company}');" +
            $"insert into platform.processing_run (id, document_id, company_id) values ('{run}', '{document}', '{company}');");

        _documents.Add(document);
        return document;
    }

    private async Task<int> ActiveRunCountAsync(Guid document) => Convert.ToInt32(
        await ScalarAsync(
            $"select count(*) from platform.processing_run where document_id = '{document}' " +
            "and status in ('Queued'::platform.processing_status, 'Running'::platform.processing_status)"));

    private async Task<int> RunningAttemptCountAsync(Guid runId) => Convert.ToInt32(
        await ScalarAsync(
            $"select count(*) from platform.processing_attempt where run_id = '{runId}' " +
            "and status = 'Running'::platform.processing_status"));

    private async Task ExecuteAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(fixture.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }

    private async Task<string> ScalarAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(fixture.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        return Convert.ToString(await command.ExecuteScalarAsync()) ?? string.Empty;
    }
}
