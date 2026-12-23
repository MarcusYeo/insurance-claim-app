using System.Net.Http.Json;
using System.Text.Json;
using Chubb.Claims.Api.Auth;
using Chubb.Claims.Api.Data;
using Chubb.Claims.Api.Domain;
using Chubb.Claims.Api.Dtos;
using Chubb.Claims.Api.Outbox;
using Chubb.Contracts;
using Chubb.Exposure.Data;
using Chubb.Exposure.Worker;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Chubb.Claims.Tests;

[Collection("api")]
public sealed class Sprint4ReliabilityTests(ApiFixture fixture)
{
    [Fact]
    public async Task Given_PendingOutboxBatch_When_PublishFailsMidBatch_Then_OrderIsKeptAndRemainingEventsAreBackedOff()
    {
        await TestSupport.SyncAllPendingProjectionAsync(fixture);
        var claimId = Guid.NewGuid();
        var payloadV2 = Payload(claimId, ClaimEventTypes.ReserveChanged, 2, "UNDER_ASSESSMENT", "MYR",
            claimed: 5_000m, reserve: 1_000m, approved: 0m, paid: 0m);
        var payloadV3 = Payload(claimId, ClaimEventTypes.ReserveChanged, 3, "UNDER_ASSESSMENT", "MYR",
            claimed: 5_000m, reserve: 1_500m, approved: 0m, paid: 0m);
        var eventV2 = await AddPendingOutboxAsync(payloadV2);
        var eventV3 = await AddPendingOutboxAsync(payloadV3);

        try
        {
            var fake = new FakeEventPublisher { Fail = true };
            await using var provider = BuildPublisherProvider(fake);
            var publisher = provider.GetRequiredService<OutboxPublisher>();
            var before = DateTimeOffset.UtcNow;

            var failedCount = await publisher.PublishPendingAsync(CancellationToken.None);
            Assert.Equal(0, failedCount);
            Assert.Empty(fake.Published);

            await using (var db = CreateClaimsDb())
            {
                var rows = await db.OutboxEvents.AsNoTracking()
                    .Where(e => e.Id == eventV2 || e.Id == eventV3)
                    .OrderBy(e => e.Sequence).ToListAsync();
                Assert.Equal(2, rows.Count);
                Assert.All(rows, row =>
                {
                    Assert.Null(row.PublishedAt);
                    Assert.Equal(1, row.Attempts);
                    Assert.True(row.NextAttemptAt > before);
                    Assert.Contains("Simulated Kafka outage", row.LastError);
                });
            }

            fake.Fail = false;
            await SetNextAttemptPastAsync(eventV2, eventV3);
            var publishedCount = await publisher.PublishPendingAsync(CancellationToken.None);
            Assert.Equal(2, publishedCount);
            Assert.Equal(new[] { eventV2, eventV3 }, fake.Published.Select(p => p.EventId).ToArray());
            Assert.Equal(new[] { 2, 3 }, fake.Published.Select(p => p.Version).ToArray());

            await using (var db = CreateClaimsDb())
            {
                var rows = await db.OutboxEvents.AsNoTracking()
                    .Where(e => e.Id == eventV2 || e.Id == eventV3).ToListAsync();
                Assert.All(rows, row =>
                {
                    Assert.NotNull(row.PublishedAt);
                    Assert.Equal(2, row.Attempts);
                    Assert.Null(row.LastError);
                });
            }
        }
        finally
        {
            await DeleteOutboxRowsAsync(eventV2, eventV3);
        }
    }

    [Fact]
    public async Task Given_ProjectedEvent_When_OutboxRedeliversIt_Then_ExposureProcessorIsIdempotent()
    {
        await TestSupport.SyncAllPendingProjectionAsync(fixture);
        var claimId = Guid.NewGuid();
        var payload = Payload(claimId, ClaimEventTypes.ReserveChanged, 2, "UNDER_ASSESSMENT", "MYR",
            claimed: 5_000m, reserve: 1_000m, approved: 0m, paid: 0m);
        var outboxId = await AddPendingOutboxAsync(payload);

        try
        {
            var fake = new FakeEventPublisher { FailAfterPublish = true };
            await using var provider = BuildPublisherProvider(fake);
            var publisher = provider.GetRequiredService<OutboxPublisher>();

            Assert.Equal(0, await publisher.PublishPendingAsync(CancellationToken.None));
            Assert.Single(fake.Published);
            await using (var db = CreateClaimsDb())
            {
                var row = await db.OutboxEvents.AsNoTracking().SingleAsync(e => e.Id == outboxId);
                Assert.Null(row.PublishedAt);
                Assert.Equal(1, row.Attempts);
                Assert.Contains("Simulated lost acknowledgement", row.LastError);
            }

            fake.FailAfterPublish = false;
            await SetNextAttemptPastAsync(outboxId);
            Assert.Equal(1, await publisher.PublishPendingAsync(CancellationToken.None));
            Assert.Equal(2, fake.Published.Count);
            Assert.All(fake.Published, p => Assert.Equal(payload.EventId, p.EventId));
            Assert.Single(fake.Published.Select(p => p.EventId).Distinct());

            await using (var db = CreateClaimsDb())
            {
                var row = await db.OutboxEvents.AsNoTracking().SingleAsync(e => e.Id == outboxId);
                Assert.NotNull(row.PublishedAt);
                Assert.Equal(2, row.Attempts);
                Assert.Null(row.LastError);
            }

            var rates = GetRates();
            await using var exposureDb = TestSupport.CreateExposureDb(fixture);
            var processor = CreateProcessor(exposureDb, rates);
            Assert.True(await processor.ProcessAsync(fake.Published[0], CancellationToken.None));
            Assert.False(await processor.ProcessAsync(fake.Published[1], CancellationToken.None));

            var exposure = await exposureDb.Exposures.AsNoTracking().SingleAsync(e => e.ClaimId == claimId);
            Assert.Equal(1_000m, exposure.EstimatedReserve);
            Assert.Equal(2, exposure.Version);
            Assert.Equal(1, await exposureDb.ExposureHistory.AsNoTracking().CountAsync(h => h.ClaimId == claimId));
            Assert.Equal(1, await exposureDb.ProcessedEvents.AsNoTracking().CountAsync(p => p.ClaimId == claimId));
        }
        finally
        {
            await DeleteOutboxRowsAsync(outboxId);
            await DeleteProjectionRowsAsync(claimId);
        }
    }

    [Fact]
    public async Task Given_FinalPayment_When_OutboxEventsAreWritten_Then_PaymentMadePrecedesClaimSettled()
    {
        using var customer = await TestHelpers.CustomerClientAsync(fixture);
        using var officer = await TestHelpers.OfficerClientAsync(fixture);
        var policy = await TestHelpers.ActivePolicyAsync(customer, "MOTOR");

        for (var i = 0; i < 3; i++)
        {
            var approved = await TestSupport.CreateApprovedClaimAsync(fixture, customer, officer, policy, 1_000m, 1_000m,
                $"Final payment sequencing iteration {i + 1}.");
            var settled = await TestSupport.PayAsync(officer, approved.Id, 1_000m, $"PAY-{Guid.NewGuid():N}"[..20]);
            Assert.Equal("SETTLED", settled.Status);

            using var scope = fixture.Factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ClaimsDbContext>();
            var events = await db.OutboxEvents.AsNoTracking()
                .Where(e => e.AggregateId == approved.Id).OrderBy(e => e.Sequence).ToListAsync();
            Assert.Equal(new[]
            {
                ClaimEventTypes.ClaimSubmitted, ClaimEventTypes.ClaimApproved,
                ClaimEventTypes.PaymentMade, ClaimEventTypes.ClaimSettled
            }, events.Select(e => e.EventType).ToArray());
            var payloads = events.Select(e => JsonSerializer.Deserialize<ClaimEventPayload>(e.Payload, ClaimEventJson.Options)!).ToList();
            Assert.Equal(new[] { 1, 2, 3, 4 }, payloads.Select(p => p.Version).ToArray());
            Assert.Equal("PAID", payloads[2].Status);
            Assert.Equal(0m, payloads[2].OutstandingExposure);
            Assert.Equal("SETTLED", payloads[3].Status);
        }
    }

    [Fact]
    public async Task Given_OutOfOrderAndDuplicateDeliveries_When_ProcessorRuns_Then_ItIgnoresThemAndAdvancesToLatestVersion()
    {
        var claimId = Guid.NewGuid();
        var v2 = Payload(claimId, ClaimEventTypes.ReserveChanged, 2, "UNDER_ASSESSMENT", "MYR",
            claimed: 5_000m, reserve: 1_000m, approved: 0m, paid: 0m);
        var v3 = Payload(claimId, ClaimEventTypes.ReserveChanged, 3, "UNDER_ASSESSMENT", "MYR",
            claimed: 5_000m, reserve: 2_000m, approved: 0m, paid: 0m);
        var v4 = Payload(claimId, ClaimEventTypes.ClaimApproved, 4, "APPROVED", "MYR",
            claimed: 5_000m, reserve: 2_000m, approved: 2_000m, paid: 0m);
        var v5 = Payload(claimId, ClaimEventTypes.ClaimSettled, 5, "SETTLED", "MYR",
            claimed: 5_000m, reserve: 2_000m, approved: 2_000m, paid: 2_000m);

        try
        {
            var rates = GetRates();
            await using var db = TestSupport.CreateExposureDb(fixture);
            var processor = CreateProcessor(db, rates);

            Assert.True(await processor.ProcessAsync(v5, CancellationToken.None));
            Assert.False(await processor.ProcessAsync(v2, CancellationToken.None));
            Assert.False(await processor.ProcessAsync(v3, CancellationToken.None));
            Assert.False(await processor.ProcessAsync(v4, CancellationToken.None));
            Assert.False(await processor.ProcessAsync(v5, CancellationToken.None));

            var exposure = await db.Exposures.AsNoTracking().SingleAsync(e => e.ClaimId == claimId);
            Assert.Equal(5, exposure.Version);
            Assert.Equal("SETTLED", exposure.Status);
            Assert.Equal(2_000m, exposure.EstimatedReserve);
            Assert.Equal(2_000m, exposure.TotalPaid);
            Assert.Equal(0m, exposure.OutstandingExposure);
            Assert.Equal(1, await db.ExposureHistory.AsNoTracking().CountAsync(h => h.ClaimId == claimId));
            Assert.Equal(4, await db.ProcessedEvents.AsNoTracking().CountAsync(p => p.ClaimId == claimId));
        }
        finally
        {
            await DeleteProjectionRowsAsync(claimId);
        }
    }

    [Fact]
    public async Task Given_InvalidPayload_When_ProcessorRuns_Then_EventIsRejectedAndNotMarkedProcessed()
    {
        var claimId = Guid.NewGuid();
        try
        {
            var rates = GetRates();
            await using var db = TestSupport.CreateExposureDb(fixture);
            var processor = CreateProcessor(db, rates);

            var badCurrency = Payload(claimId, ClaimEventTypes.ReserveChanged, 2, "UNDER_ASSESSMENT", "USD",
                claimed: 5_000m, reserve: 1_000m, approved: 0m, paid: 0m);
            await Assert.ThrowsAsync<InvalidClaimEventException>(() => processor.ProcessAsync(badCurrency, CancellationToken.None));

            var negativeReserve = Payload(claimId, ClaimEventTypes.ReserveChanged, 2, "UNDER_ASSESSMENT", "MYR",
                claimed: 5_000m, reserve: -1m, approved: 0m, paid: 0m);
            await Assert.ThrowsAsync<InvalidClaimEventException>(() => processor.ProcessAsync(negativeReserve, CancellationToken.None));

            var zeroVersion = Payload(claimId, ClaimEventTypes.ReserveChanged, 0, "UNDER_ASSESSMENT", "MYR",
                claimed: 5_000m, reserve: 1_000m, approved: 0m, paid: 0m);
            await Assert.ThrowsAsync<InvalidClaimEventException>(() => processor.ProcessAsync(zeroVersion, CancellationToken.None));

            var emptyEventId = Payload(claimId, ClaimEventTypes.ReserveChanged, 2, "UNDER_ASSESSMENT", "MYR",
                claimed: 5_000m, reserve: 1_000m, approved: 0m, paid: 0m);
            emptyEventId.EventId = Guid.Empty;
            await Assert.ThrowsAsync<InvalidClaimEventException>(() => processor.ProcessAsync(emptyEventId, CancellationToken.None));

            Assert.Equal(0, await db.Exposures.AsNoTracking().CountAsync(e => e.ClaimId == claimId));
            Assert.Equal(0, await db.ExposureHistory.AsNoTracking().CountAsync(h => h.ClaimId == claimId));
            Assert.Equal(0, await db.ProcessedEvents.AsNoTracking().CountAsync(p => p.ClaimId == claimId));

            var valid = Payload(claimId, ClaimEventTypes.ReserveChanged, 2, "UNDER_ASSESSMENT", "MYR",
                claimed: 5_000m, reserve: 1_000m, approved: 0m, paid: 0m);
            Assert.True(await processor.ProcessAsync(valid, CancellationToken.None));
            Assert.Equal(1, await db.Exposures.AsNoTracking().CountAsync(e => e.ClaimId == claimId));
            Assert.Equal(1, await db.ProcessedEvents.AsNoTracking().CountAsync(p => p.ClaimId == claimId));
        }
        finally
        {
            await DeleteProjectionRowsAsync(claimId);
        }
    }

    [Fact]
    public async Task Given_OutboxEventWithFutureNextAttemptAt_When_PublisherRuns_Then_EventIsNotPublishedEarly()
    {
        await TestSupport.SyncAllPendingProjectionAsync(fixture);
        var claimId = Guid.NewGuid();
        var payload = Payload(claimId, ClaimEventTypes.ReserveChanged, 2, "UNDER_ASSESSMENT", "MYR",
            claimed: 5_000m, reserve: 1_000m, approved: 0m, paid: 0m);
        var outboxId = await AddPendingOutboxAsync(payload, nextAttemptAt: DateTimeOffset.UtcNow.AddMinutes(10));

        try
        {
            var fake = new FakeEventPublisher();
            await using var provider = BuildPublisherProvider(fake);
            var publisher = provider.GetRequiredService<OutboxPublisher>();

            Assert.Equal(0, await publisher.PublishPendingAsync(CancellationToken.None));
            Assert.Empty(fake.Published);
            await using (var db = CreateClaimsDb())
            {
                var row = await db.OutboxEvents.AsNoTracking().SingleAsync(e => e.Id == outboxId);
                Assert.Null(row.PublishedAt);
                Assert.Equal(0, row.Attempts);
            }

            await SetNextAttemptPastAsync(outboxId);
            Assert.Equal(1, await publisher.PublishPendingAsync(CancellationToken.None));
            Assert.Single(fake.Published);
        }
        finally
        {
            await DeleteOutboxRowsAsync(outboxId);
        }
    }

    [Fact]
    public async Task Given_ProjectedExposureHistory_When_TrendAndFiltersAreQueried_Then_TheyMatchTheProjection()
    {
        await TestSupport.SyncAllPendingProjectionAsync(fixture);
        using var manager = await TestHelpers.ManagerClientAsync(fixture);
        var exposure = await manager.GetFromJsonAsync<ExposureResponseDto>("/api/v1/manager/exposure", TestHelpers.Json);
        var history = await manager.GetFromJsonAsync<ExposureHistoryResponseDto>(
            "/api/v1/manager/exposure/history?days=7&pageSize=100", TestHelpers.Json);
        Assert.NotNull(exposure);
        Assert.NotNull(history);

        Assert.Equal(7, history!.Trend.Count);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        Assert.Equal(today.ToString("yyyy-MM-dd"), history.Trend[^1].Date);
        Assert.Equal(exposure!.Summary.EstimatedReserveMyr, history.Trend[^1].EstimatedReserveMyr);
        Assert.Equal(exposure.Summary.TotalPaidMyr, history.Trend[^1].TotalPaidMyr);
        Assert.Equal(exposure.Summary.OutstandingExposureMyr, history.Trend[^1].OutstandingExposureMyr);

        var sgExposure = exposure.ByMarket.Single(m => m.Market == "SG");
        var sgHistory = await manager.GetFromJsonAsync<ExposureHistoryResponseDto>(
            "/api/v1/manager/exposure/history?days=7&market=SG&pageSize=100", TestHelpers.Json);
        Assert.NotNull(sgHistory);
        Assert.NotEmpty(sgHistory!.Events.Items);
        Assert.All(sgHistory.Events.Items, e => Assert.Equal("SG", e.Market));
        Assert.Equal(sgExposure.OutstandingExposureMyr, sgHistory.Trend[^1].OutstandingExposureMyr);

        var settledHistory = await manager.GetFromJsonAsync<ExposureHistoryResponseDto>(
            "/api/v1/manager/exposure/history?days=30&eventType=ClaimSettled&pageSize=100", TestHelpers.Json);
        Assert.NotNull(settledHistory);
        Assert.True(settledHistory!.Events.TotalCount > 0);
        Assert.All(settledHistory.Events.Items, e => Assert.Equal(ClaimEventTypes.ClaimSettled, e.EventType));

        using var customer = await TestHelpers.CustomerClientAsync(fixture);
        using var officer = await TestHelpers.OfficerClientAsync(fixture);
        var policy = await TestHelpers.ActivePolicyAsync(customer, "MOTOR");
        var approved = await TestSupport.CreateApprovedClaimAsync(fixture, customer, officer, policy, 1_200m, 1_200m,
            "Claim-specific exposure history filter scenario.");
        await TestSupport.PayAsync(officer, approved.Id, 1_200m, $"PAY-{Guid.NewGuid():N}"[..20]);
        await TestSupport.ProjectClaimEventsAsync(fixture, approved.Id);

        var claimHistory = await manager.GetFromJsonAsync<ExposureHistoryResponseDto>(
            $"/api/v1/manager/exposure/history?days=7&claimId={approved.Id}&pageSize=100", TestHelpers.Json);
        Assert.NotNull(claimHistory);
        Assert.Equal(4, claimHistory!.Events.TotalCount);
        Assert.All(claimHistory.Events.Items, e => Assert.Equal(approved.Id, e.ClaimId));
        Assert.Equal(0m, claimHistory.Trend[^1].OutstandingExposureMyr);
        Assert.Equal(1_200m, claimHistory.Trend[^1].TotalPaidMyr);

        var oneDay = await manager.GetFromJsonAsync<ExposureHistoryResponseDto>(
            "/api/v1/manager/exposure/history?days=0&pageSize=10", TestHelpers.Json);
        Assert.Single(oneDay!.Trend);
        var ninetyDays = await manager.GetFromJsonAsync<ExposureHistoryResponseDto>(
            "/api/v1/manager/exposure/history?days=200&pageSize=10", TestHelpers.Json);
        Assert.Equal(90, ninetyDays!.Trend.Count);
    }

    [Fact]
    public async Task Given_AllClaimsWithOutboxEvents_When_ProjectionIsCompared_Then_EachClaimMatchesItsLatestSnapshot()
    {
        await TestSupport.SyncAllPendingProjectionAsync(fixture);
        using var scope = fixture.Factory.Services.CreateScope();
        var claimsDb = scope.ServiceProvider.GetRequiredService<ClaimsDbContext>();
        var rates = scope.ServiceProvider.GetRequiredService<IOptions<ExchangeRateOptions>>().Value;

        var claimIds = await claimsDb.Claims.AsNoTracking().Select(c => c.Id).ToListAsync();
        Assert.NotEmpty(claimIds);
        var events = await claimsDb.OutboxEvents.AsNoTracking().OrderBy(e => e.Sequence).ToListAsync();
        var latestByClaim = events
            .GroupBy(e => e.AggregateId)
            .ToDictionary(
                g => g.Key,
                g => g.Select(e => new
                    {
                        Event = e,
                        Payload = JsonSerializer.Deserialize<ClaimEventPayload>(e.Payload, ClaimEventJson.Options)!
                    })
                    .OrderByDescending(x => x.Payload.Version)
                    .ThenByDescending(x => x.Event.Sequence)
                    .First().Payload);

        await using var exposureDb = TestSupport.CreateExposureDb(fixture);
        var exposures = await exposureDb.Exposures.AsNoTracking().ToDictionaryAsync(e => e.ClaimId);

        foreach (var claimId in claimIds)
        {
            Assert.True(latestByClaim.TryGetValue(claimId, out var expected),
                $"Claim {claimId} has no outbox snapshot.");
            Assert.True(exposures.TryGetValue(claimId, out var projected),
                $"Claim {claimId} is missing from the exposure projection.");

            Assert.Equal(expected!.ClaimNumber, projected!.ClaimNumber);
            Assert.Equal(expected.Version, projected.Version);
            Assert.Equal(expected.Market, projected.Market);
            Assert.Equal(expected.ClaimType, projected.ClaimType);
            Assert.Equal(expected.Status, projected.Status);
            Assert.Equal(expected.Currency, projected.Currency);
            Assert.Equal(expected.ClaimedAmount, projected.ClaimedAmount);
            Assert.Equal(expected.EstimatedReserve, projected.EstimatedReserve);
            Assert.Equal(expected.ApprovedAmount, projected.ApprovedAmount);
            Assert.Equal(expected.TotalPaid, projected.TotalPaid);
            Assert.Equal(expected.OutstandingExposure, projected.OutstandingExposure);
            Assert.Equal(MoneyConverter.ToReporting(expected.ClaimedAmount, expected.Currency, rates), projected.ClaimedAmountMyr);
            Assert.Equal(MoneyConverter.ToReporting(expected.EstimatedReserve, expected.Currency, rates), projected.EstimatedReserveMyr);
            Assert.Equal(MoneyConverter.ToReporting(expected.ApprovedAmount, expected.Currency, rates), projected.ApprovedAmountMyr);
            Assert.Equal(MoneyConverter.ToReporting(expected.TotalPaid, expected.Currency, rates), projected.TotalPaidMyr);
            Assert.Equal(MoneyConverter.ToReporting(expected.OutstandingExposure, expected.Currency, rates), projected.OutstandingExposureMyr);
        }
    }

    private static ClaimEventPayload Payload(
        Guid claimId, string eventType, int version, string status, string currency,
        decimal claimed, decimal reserve, decimal approved, decimal paid, string market = "MY", string claimType = "MOTOR")
    {
        return new ClaimEventPayload
        {
            EventId = Guid.NewGuid(),
            EventType = eventType,
            ClaimId = claimId,
            ClaimNumber = $"CLM-TEST-{claimId.ToString("N")[..6].ToUpperInvariant()}",
            Version = version,
            Market = market,
            ClaimType = claimType,
            Status = status,
            Currency = currency,
            ClaimedAmount = claimed,
            EstimatedReserve = reserve,
            ApprovedAmount = approved,
            TotalPaid = paid,
            OutstandingExposure = Math.Max(0m, reserve - paid),
            OccurredAt = DateTimeOffset.UtcNow
        };
    }

    private ClaimsDbContext CreateClaimsDb() =>
        new(new DbContextOptionsBuilder<ClaimsDbContext>().UseNpgsql(fixture.ClaimsConnection).Options);

    private ExchangeRateOptions GetRates()
    {
        using var scope = fixture.Factory.Services.CreateScope();
        return scope.ServiceProvider.GetRequiredService<IOptions<ExchangeRateOptions>>().Value;
    }

    private static ExposureProcessor CreateProcessor(ExposureDbContext db, ExchangeRateOptions rates) =>
        new(db, Options.Create(rates), TimeProvider.System, NullLogger<ExposureProcessor>.Instance);

    private async Task<Guid> AddPendingOutboxAsync(ClaimEventPayload payload, DateTimeOffset? nextAttemptAt = null)
    {
        var outboxEvent = new OutboxEvent
        {
            Id = payload.EventId,
            EventType = payload.EventType,
            AggregateId = payload.ClaimId,
            Payload = JsonSerializer.Serialize(payload, ClaimEventJson.Options),
            OccurredAt = payload.OccurredAt,
            NextAttemptAt = nextAttemptAt ?? DateTimeOffset.UtcNow.AddMinutes(-1),
            Attempts = 0
        };
        await using var db = CreateClaimsDb();
        db.OutboxEvents.Add(outboxEvent);
        await db.SaveChangesAsync();
        return outboxEvent.Id;
    }

    private async Task SetNextAttemptPastAsync(params Guid[] outboxIds)
    {
        await using var db = CreateClaimsDb();
        await db.OutboxEvents.Where(e => outboxIds.Contains(e.Id))
            .ExecuteUpdateAsync(s => s.SetProperty(e => e.NextAttemptAt, DateTimeOffset.UtcNow.AddMinutes(-1)));
    }

    private async Task DeleteOutboxRowsAsync(params Guid[] outboxIds)
    {
        try
        {
            await using var db = CreateClaimsDb();
            await db.OutboxEvents.Where(e => outboxIds.Contains(e.Id)).ExecuteDeleteAsync();
        }
        catch
        {
            // Best-effort cleanup of synthetic outbox rows.
        }
    }

    private async Task DeleteProjectionRowsAsync(Guid claimId)
    {
        try
        {
            await using var db = TestSupport.CreateExposureDb(fixture);
            await db.ProcessedEvents.Where(p => p.ClaimId == claimId).ExecuteDeleteAsync();
            await db.ExposureHistory.Where(h => h.ClaimId == claimId).ExecuteDeleteAsync();
            await db.Exposures.Where(e => e.ClaimId == claimId).ExecuteDeleteAsync();
        }
        catch
        {
            // Best-effort cleanup of synthetic projection rows.
        }
    }

    private ServiceProvider BuildPublisherProvider(FakeEventPublisher fake)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDbContext<ClaimsDbContext>(options => options.UseNpgsql(fixture.ClaimsConnection));
        services.Configure<OutboxOptions>(options =>
        {
            options.Enabled = true;
            options.BatchSize = 500;
            options.MaxRetryDelaySeconds = 30;
        });
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<IEventPublisher>(fake);
        services.AddSingleton<OutboxPublisher>();
        return services.BuildServiceProvider();
    }

    private sealed class FakeEventPublisher : IEventPublisher
    {
        public bool Fail { get; set; }
        public bool FailAfterPublish { get; set; }
        public List<ClaimEventPayload> Published { get; } = new();

        public Task EnsureTopicAsync(CancellationToken ct) => Task.CompletedTask;

        public Task PublishAsync(ClaimEventPayload payload, string key, CancellationToken ct)
        {
            if (Fail)
            {
                throw new InvalidOperationException("Simulated Kafka outage");
            }

            Published.Add(payload);
            if (FailAfterPublish)
            {
                throw new InvalidOperationException("Simulated lost acknowledgement");
            }

            return Task.CompletedTask;
        }
    }
}
