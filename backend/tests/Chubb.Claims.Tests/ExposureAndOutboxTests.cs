using System.Text.Json;
using Chubb.Claims.Api.Auth;
using Chubb.Claims.Api.Data;
using Chubb.Claims.Api.Domain;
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
public sealed class ExposureAndOutboxTests(ApiFixture fixture)
{
    private static readonly ExchangeRateOptions ExchangeRates = new()
    {
        ReportingCurrency = "MYR",
        Rates = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase)
        {
            ["MYR"] = 1.0m,
            ["SGD"] = 0.3106m,
            ["IDR"] = 4393m,
            ["THB"] = 8.1537m,
            ["PHP"] = 15.3178m,
            ["VND"] = 6230m
        }
    };

    private ExposureDbContext CreateExposureDb() =>
        new(new DbContextOptionsBuilder<ExposureDbContext>().UseNpgsql(fixture.ExposureConnection).Options);

    private static ExposureProcessor CreateProcessor(ExposureDbContext db) =>
        new(db, Options.Create(ExchangeRates), TimeProvider.System, NullLogger<ExposureProcessor>.Instance);

    private static ClaimEventPayload Event(
        Guid claimId, string eventType, int version, string status, string currency,
        decimal claimed, decimal reserve, decimal approved, decimal paid, string market = "SG", string claimType = "MOTOR")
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

    [Theory]
    [InlineData("MYR", 1.0, 1.00)]
    [InlineData("SGD", 0.3106, 1.00)]
    [InlineData("IDR", 4393, 1.00)]
    [InlineData("THB", 8.1537, 1.00)]
    [InlineData("PHP", 15.3178, 1.00)]
    [InlineData("VND", 6230, 1.00)]
    public void Given_ConfiguredRm1Rates_When_MoneyConverterConverts_Then_UsesConfiguredRates(string currency, decimal unitsPerMyr, decimal expectedMyr)
    {
        var converted = MoneyConverter.ToReporting(unitsPerMyr, currency, ExchangeRates);
        Assert.Equal(expectedMyr, converted);
    }

    [Fact]
    public void Given_ForeignCurrencyClaims_When_MoneyConverterConverts_Then_ReturnsReportingCurrency()
    {
        Assert.Equal(3_219.58m, MoneyConverter.ToReporting(1_000m, "SGD", ExchangeRates));
        Assert.Equal(122.64m, MoneyConverter.ToReporting(1_000m, "THB", ExchangeRates));
        Assert.Equal(227.63m, MoneyConverter.ToReporting(1_000_000m, "IDR", ExchangeRates));
        Assert.Equal(160.51m, MoneyConverter.ToReporting(1_000_000m, "VND", ExchangeRates));
    }

    [Fact]
    public void Given_MixedCaseCurrency_When_GetRateIsCalled_Then_UsesCaseInsensitiveLookupWithoutCopyingRates()
    {
        var options = new ExchangeRateOptions
        {
            Rates = new Dictionary<string, decimal> { ["sGd"] = 0.3106m }
        };

        Assert.Equal(0.3106m, MoneyConverter.GetRate("  SGD  ", options));
        Assert.Throws<InvalidOperationException>(() => MoneyConverter.GetRate("USD", options));

        options.Rates["sGd"] = 0m;
        Assert.Throws<InvalidOperationException>(() => MoneyConverter.GetRate("SGD", options));
    }

    [Fact]
    public async Task Given_ClaimEvent_When_ProcessedTwice_Then_ExposureIsCalculatedInMyrAndDuplicateIsIgnored()
    {
        var claimId = Guid.NewGuid();
        var payload = Event(claimId, ClaimEventTypes.ReserveChanged, 2, "UNDER_ASSESSMENT", "SGD",
            claimed: 10_000m, reserve: 1_000m, approved: 0m, paid: 0m);
        await using var db = CreateExposureDb();
        var processor = CreateProcessor(db);

        var first = await processor.ProcessAsync(payload, CancellationToken.None);
        var duplicate = await processor.ProcessAsync(payload, CancellationToken.None);

        Assert.True(first);
        Assert.False(duplicate);

        var exposure = await db.Exposures.AsNoTracking().SingleAsync(e => e.ClaimId == claimId);
        Assert.Equal(1_000m, exposure.EstimatedReserve);
        Assert.Equal(3_219.58m, exposure.EstimatedReserveMyr);
        Assert.Equal(3_219.58m, exposure.OutstandingExposureMyr);
        Assert.Equal(2, exposure.Version);
        Assert.Equal(1, await db.ExposureHistory.AsNoTracking().CountAsync(h => h.ClaimId == claimId));
        Assert.Equal(1, await db.ProcessedEvents.AsNoTracking().CountAsync(p => p.ClaimId == claimId));
    }

    [Fact]
    public async Task Given_ProjectedClaim_When_StaleVersionEventArrives_Then_ItIsIgnored()
    {
        var claimId = Guid.NewGuid();
        var newer = Event(claimId, ClaimEventTypes.ReserveChanged, 3, "UNDER_ASSESSMENT", "THB",
            claimed: 900_000m, reserve: 500_000m, approved: 0m, paid: 0m, market: "TH", claimType: "PROPERTY");
        var stale = Event(claimId, ClaimEventTypes.ReserveChanged, 2, "UNDER_ASSESSMENT", "THB",
            claimed: 900_000m, reserve: 900_000m, approved: 0m, paid: 0m, market: "TH", claimType: "PROPERTY");
        await using var db = CreateExposureDb();
        var processor = CreateProcessor(db);

        Assert.True(await processor.ProcessAsync(newer, CancellationToken.None));
        Assert.False(await processor.ProcessAsync(stale, CancellationToken.None));

        var exposure = await db.Exposures.AsNoTracking().SingleAsync(e => e.ClaimId == claimId);
        Assert.Equal(3, exposure.Version);
        Assert.Equal(500_000m, exposure.EstimatedReserve);
        Assert.Equal(MoneyConverter.ToReporting(500_000m, "THB", ExchangeRates), exposure.OutstandingExposureMyr);
        Assert.Equal(1, await db.ExposureHistory.AsNoTracking().CountAsync(h => h.ClaimId == claimId));
    }

    [Fact]
    public async Task Given_ProjectedClaim_When_PartialAndFinalPaymentsArrive_Then_ExposureTracksUntilCleared()
    {
        var claimId = Guid.NewGuid();
        var approved = Event(claimId, ClaimEventTypes.ClaimApproved, 3, "APPROVED", "MYR",
            claimed: 5_000m, reserve: 4_200m, approved: 4_200m, paid: 0m, market: "MY");
        var partial = Event(claimId, ClaimEventTypes.PaymentMade, 4, "PAID", "MYR",
            claimed: 5_000m, reserve: 4_200m, approved: 4_200m, paid: 2_000m, market: "MY");
        var settled = Event(claimId, ClaimEventTypes.ClaimSettled, 5, "SETTLED", "MYR",
            claimed: 5_000m, reserve: 4_200m, approved: 4_200m, paid: 4_200m, market: "MY");
        await using var db = CreateExposureDb();
        var processor = CreateProcessor(db);

        Assert.True(await processor.ProcessAsync(approved, CancellationToken.None));
        Assert.True(await processor.ProcessAsync(partial, CancellationToken.None));
        var afterPartial = await db.Exposures.AsNoTracking().SingleAsync(e => e.ClaimId == claimId);
        Assert.Equal("PAID", afterPartial.Status);
        Assert.Equal(2_000m, afterPartial.TotalPaidMyr);
        Assert.Equal(2_200m, afterPartial.OutstandingExposureMyr);

        Assert.True(await processor.ProcessAsync(settled, CancellationToken.None));
        var afterSettlement = await db.Exposures.AsNoTracking().SingleAsync(e => e.ClaimId == claimId);
        Assert.Equal("SETTLED", afterSettlement.Status);
        Assert.Equal(4_200m, afterSettlement.TotalPaidMyr);
        Assert.Equal(0m, afterSettlement.OutstandingExposureMyr);
        Assert.Equal(3, await db.ExposureHistory.AsNoTracking().CountAsync(h => h.ClaimId == claimId));
        Assert.Equal(3, await db.ProcessedEvents.AsNoTracking().CountAsync(p => p.ClaimId == claimId));
    }

    [Fact]
    public async Task Given_PendingOutboxEvent_When_PublisherSucceeds_Then_EventIsMarkedPublishedAfterAcknowledgement()
    {
        var claimId = Guid.NewGuid();
        var outboxId = await AddPendingOutboxEventAsync(claimId, "Publish success test");
        var fake = new FakeEventPublisher();
        await using var provider = BuildPublisherProvider(fake);
        var publisher = provider.GetRequiredService<OutboxPublisher>();

        var publishedCount = await publisher.PublishPendingAsync(CancellationToken.None);

        Assert.True(publishedCount >= 1);
        Assert.Contains(fake.Published, p => p.EventId == outboxId);
        await using var verifyDb = new ClaimsDbContext(new DbContextOptionsBuilder<ClaimsDbContext>().UseNpgsql(fixture.ClaimsConnection).Options);
        var row = await verifyDb.OutboxEvents.AsNoTracking().SingleAsync(e => e.Id == outboxId);
        Assert.NotNull(row.PublishedAt);
        Assert.Equal(1, row.Attempts);
        Assert.Null(row.LastError);
    }

    [Fact]
    public async Task Given_OutboxEvent_When_FirstPublishFails_Then_PublisherRetriesAndSucceedsLater()
    {
        var claimId = Guid.NewGuid();
        var outboxId = await AddPendingOutboxEventAsync(claimId, "Publish retry test");
        var fake = new FakeEventPublisher { Fail = true };
        await using var provider = BuildPublisherProvider(fake);
        var publisher = provider.GetRequiredService<OutboxPublisher>();
        var before = DateTimeOffset.UtcNow;

        var firstAttempt = await publisher.PublishPendingAsync(CancellationToken.None);

        Assert.Equal(0, firstAttempt);
        Assert.DoesNotContain(fake.Published, p => p.EventId == outboxId);
        var dbOptions = new DbContextOptionsBuilder<ClaimsDbContext>().UseNpgsql(fixture.ClaimsConnection).Options;
        await using (var verifyDb = new ClaimsDbContext(dbOptions))
        {
            var row = await verifyDb.OutboxEvents.AsNoTracking().SingleAsync(e => e.Id == outboxId);
            Assert.Null(row.PublishedAt);
            Assert.Equal(1, row.Attempts);
            Assert.Contains("Simulated Kafka outage", row.LastError);
            Assert.True(row.NextAttemptAt > before);
        }

        // Simulate the retry window becoming due and the broker recovering.
        fake.Fail = false;
        await using (var updateDb = new ClaimsDbContext(dbOptions))
        {
            await updateDb.OutboxEvents.Where(e => e.Id == outboxId)
                .ExecuteUpdateAsync(s => s.SetProperty(e => e.NextAttemptAt, DateTimeOffset.UtcNow.AddMinutes(-1)));
        }

        var secondAttempt = await publisher.PublishPendingAsync(CancellationToken.None);

        Assert.True(secondAttempt >= 1);
        Assert.Contains(fake.Published, p => p.EventId == outboxId);
        await using (var verifyDb = new ClaimsDbContext(dbOptions))
        {
            var row = await verifyDb.OutboxEvents.AsNoTracking().SingleAsync(e => e.Id == outboxId);
            Assert.NotNull(row.PublishedAt);
            Assert.Equal(2, row.Attempts);
            Assert.Null(row.LastError);
        }
    }

    private async Task<Guid> AddPendingOutboxEventAsync(Guid claimId, string notes)
    {
        var eventId = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        var payload = new ClaimEventPayload
        {
            EventId = eventId,
            EventType = ClaimEventTypes.ReserveChanged,
            ClaimId = claimId,
            ClaimNumber = "CLM-OUTBOX-TEST",
            Version = 2,
            Market = "MY",
            ClaimType = "MOTOR",
            Status = "UNDER_ASSESSMENT",
            Currency = "MYR",
            ClaimedAmount = 10_000m,
            EstimatedReserve = 7_500m,
            OutstandingExposure = 7_500m,
            OccurredAt = now
        };

        await using var db = new ClaimsDbContext(new DbContextOptionsBuilder<ClaimsDbContext>().UseNpgsql(fixture.ClaimsConnection).Options);
        db.OutboxEvents.Add(new OutboxEvent
        {
            Id = eventId,
            EventType = ClaimEventTypes.ReserveChanged,
            AggregateId = claimId,
            Payload = JsonSerializer.Serialize(payload, ClaimEventJson.Options),
            OccurredAt = now,
            NextAttemptAt = now.AddMinutes(-1),
            Attempts = 0
        });
        await db.SaveChangesAsync();
        return eventId;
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
        public List<ClaimEventPayload> Published { get; } = new();

        public Task EnsureTopicAsync(CancellationToken ct) => Task.CompletedTask;

        public Task PublishAsync(ClaimEventPayload payload, string key, CancellationToken ct)
        {
            if (Fail)
            {
                throw new InvalidOperationException("Simulated Kafka outage");
            }

            Published.Add(payload);
            return Task.CompletedTask;
        }
    }
}
