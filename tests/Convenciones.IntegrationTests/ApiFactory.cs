using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.AspNetCore.Hosting;
using Convenciones.Documents;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Convenciones.IntegrationTests;

/// <summary>
/// Hosts the real API pipeline against the disposable database.
/// </summary>
/// <remarks>
/// The only things overridden are the connection string, the token validation settings and the
/// document storage root. Everything else Ã¢â‚¬â€ exception handling, problem details, health checks, the
/// authentication pipeline, the capability middleware, the upload limits and the endpoint security
/// validator Ã¢â‚¬â€ is the production configuration, so a test cannot pass against a pipeline that differs
/// from the one that ships.
/// </remarks>
public sealed class ApiFactory(
    string connectionString,
    string? storageRoot = null,
    ILoggerProvider? loggerProvider = null,
    IDocumentStorage? storage = null,
    IReadOnlyDictionary<string, string>? settings = null,
    Convenciones.Administration.IAuthAdminClient? auth = null)
    : WebApplicationFactory<Program>
{
    /// <summary>
    /// Every host needs a storage root: the API refuses to start without one rather than writing
    /// documents somewhere unintended.
    /// </summary>
    public string StorageRoot { get; } = storageRoot
        ?? Path.Combine(Path.GetTempPath(), $"convenciones-default-{Guid.NewGuid():N}");

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        Directory.CreateDirectory(StorageRoot);

        builder.UseSetting("ConnectionStrings:convenciones", connectionString);
        builder.UseSetting("Jwt:Issuer", TestAuth.Issuer);
        builder.UseSetting("Jwt:Audience", TestAuth.Audience);
        builder.UseSetting("Jwt:SigningKey", TestAuth.SigningKey);
        builder.UseSetting("Documents:StorageRoot", StorageRoot);

        // Background sweeps are exercised deterministically by calling the store; a hosted interval would
        // race the tests.
        builder.UseSetting("Documents:DeletionIntervalSeconds", "0");
        if (settings is not null)
        {
            foreach (var setting in settings)
            {
                builder.UseSetting(setting.Key, setting.Value);
            }
        }

        builder.UseEnvironment("Testing");

        if (storage is not null)
        {
            builder.ConfigureServices(services => services.AddSingleton<IDocumentStorage>(storage));
        }

        // The identity provider is stubbed the same way storage is: the orchestration is what these
        // tests prove, and no test may reach a real Supabase project (#146a).
        if (auth is not null)
        {
            builder.ConfigureServices(services =>
                services.AddSingleton<Convenciones.Administration.IAuthAdminClient>(auth));
        }

        if (loggerProvider is not null)
        {
            builder.ConfigureLogging(logging => logging
                .SetMinimumLevel(LogLevel.Information)
                .AddProvider(loggerProvider));
        }
    }
}

public sealed class CommandCountingLoggerProvider : ILoggerProvider
{
    private int _count;

    public int Count => Volatile.Read(ref _count);

    public ILogger CreateLogger(string categoryName) => new Counter(this, categoryName);

    public void Dispose()
    {
    }

    private sealed class Counter(CommandCountingLoggerProvider owner, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (category.StartsWith("Microsoft.EntityFrameworkCore.Database.Command", StringComparison.Ordinal)
                && formatter(state, exception).Contains("Executed DbCommand", StringComparison.Ordinal))
            {
                Interlocked.Increment(ref owner._count);
            }
        }
    }
}