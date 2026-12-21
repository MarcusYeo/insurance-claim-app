using System.Text.Json;
using Chubb.Claims.Api.Data;
using Chubb.Contracts;
using Chubb.Exposure.Data;
using Chubb.Exposure.Worker;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Npgsql;

namespace Chubb.Claims.Tests;

public sealed class ApiFixture : IAsyncLifetime
{
    private readonly string _adminConnection =
        Environment.GetEnvironmentVariable("CHUBB_TEST_ADMIN_CONN")
        ?? "Host=localhost;Port=5433;Database=postgres;Username=chubb;Password=chubb_dev";

    private string _claimsDbName = string.Empty;
    private string _exposureDbName = string.Empty;

    public string ClaimsConnection { get; private set; } = string.Empty;
    public string ExposureConnection { get; private set; } = string.Empty;
    public string StorageRoot { get; private set; } = string.Empty;
    public WebApplicationFactory<Program> Factory { get; private set; } = null!;

    public async ValueTask InitializeAsync()
    {
        var suffix = Guid.NewGuid().ToString("N")[..10];
        _claimsDbName = $"chubb_claims_test_{suffix}";
        _exposureDbName = $"chubb_exposure_test_{suffix}";

        var builder = new NpgsqlConnectionStringBuilder(_adminConnection);
        ClaimsConnection = new NpgsqlConnectionStringBuilder(_adminConnection) { Database = _claimsDbName }.ConnectionString;
        ExposureConnection = new NpgsqlConnectionStringBuilder(_adminConnection) { Database = _exposureDbName }.ConnectionString;
        StorageRoot = Path.Combine(Path.GetTempPath(), "chubb-claims-tests", suffix);
        Directory.CreateDirectory(StorageRoot);

        await using (var admin = new NpgsqlConnection(builder.ConnectionString))
        {
            await admin.OpenAsync();
            foreach (var name in new[] { _claimsDbName, _exposureDbName })
            {
                await using var create = new NpgsqlCommand($"CREATE DATABASE \"{name}\"", admin);
                await create.ExecuteNonQueryAsync();
            }
        }

        Environment.SetEnvironmentVariable("ConnectionStrings__ClaimsDb", ClaimsConnection);
        Environment.SetEnvironmentVariable("ConnectionStrings__ExposureDb", ExposureConnection);
        Environment.SetEnvironmentVariable("Outbox__Enabled", "false");
        Environment.SetEnvironmentVariable("Database__SeedDemoData", "true");
        Environment.SetEnvironmentVariable("Storage__RootPath", StorageRoot);

        Factory = new WebApplicationFactory<Program>();
        using var bootClient = Factory.CreateClient();

        var exposureOptions = new DbContextOptionsBuilder<ExposureDbContext>().UseNpgsql(ExposureConnection).Options;
        await using (var exposureDb = new ExposureDbContext(exposureOptions))
        {
            await exposureDb.Database.MigrateAsync();
        }

        // Project the seeded outbox events through the real worker processor so manager exposure tests see data.
        using var scope = Factory.Services.CreateScope();
        var claimsDb = scope.ServiceProvider.GetRequiredService<ClaimsDbContext>();
        var exchangeRates = scope.ServiceProvider.GetRequiredService<IOptions<ExchangeRateOptions>>().Value;
        var seededEvents = await claimsDb.OutboxEvents.OrderBy(e => e.Sequence).ToListAsync();

        await using (var exposureDb = new ExposureDbContext(exposureOptions))
        {
            var processor = new ExposureProcessor(exposureDb, Options.Create(exchangeRates), TimeProvider.System,
                NullLogger<ExposureProcessor>.Instance);
            foreach (var outboxEvent in seededEvents)
            {
                var payload = JsonSerializer.Deserialize<ClaimEventPayload>(outboxEvent.Payload, ClaimEventJson.Options)
                              ?? throw new InvalidOperationException("Invalid seeded outbox payload.");
                await processor.ProcessAsync(payload, CancellationToken.None);
            }
        }

        // Seeded events are treated as already published; tests create their own pending outbox rows.
        foreach (var outboxEvent in seededEvents)
        {
            outboxEvent.PublishedAt = DateTimeOffset.UtcNow;
            outboxEvent.Attempts = 1;
        }

        await claimsDb.SaveChangesAsync();
    }

    public async ValueTask DisposeAsync()
    {
        if (Factory is not null)
        {
            await Factory.DisposeAsync();
        }

        try
        {
            await using var admin = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(_adminConnection) { Database = "postgres" }.ConnectionString);
            await admin.OpenAsync();
            foreach (var name in new[] { _claimsDbName, _exposureDbName })
            {
                if (string.IsNullOrEmpty(name)) continue;
                await using var drop = new NpgsqlCommand($"DROP DATABASE IF EXISTS \"{name}\" WITH (FORCE)", admin);
                await drop.ExecuteNonQueryAsync();
            }
        }
        catch
        {
            // Best-effort cleanup of test databases.
        }

        try
        {
            if (Directory.Exists(StorageRoot))
            {
                Directory.Delete(StorageRoot, recursive: true);
            }
        }
        catch
        {
            // Best-effort cleanup of temporary uploads.
        }
    }
}

[CollectionDefinition("api")]
public sealed class ApiCollection : ICollectionFixture<ApiFixture>;
