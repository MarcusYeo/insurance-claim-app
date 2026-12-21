using Chubb.Contracts;
using Chubb.Exposure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Chubb.Exposure.Worker;

/// <summary>
/// Applies one claim event snapshot to the exposure projection inside a database transaction.
/// Duplicate event ids are ignored, and snapshots older than the projected version are discarded.
/// </summary>
public sealed class ExposureProcessor(
    ExposureDbContext db,
    IOptions<ExchangeRateOptions> exchangeRates,
    TimeProvider timeProvider,
    ILogger<ExposureProcessor> logger)
{
    private readonly ExchangeRateOptions _fx = exchangeRates.Value;

    public async Task<bool> ProcessAsync(ClaimEventPayload payload, CancellationToken ct)
    {
        if (payload.EventId == Guid.Empty || payload.ClaimId == Guid.Empty)
        {
            throw new InvalidClaimEventException("Claim event must contain a valid event id and claim id.");
        }

        if (payload.Version <= 0)
        {
            throw new InvalidClaimEventException("Claim event version must be greater than zero.");
        }

        if (string.IsNullOrWhiteSpace(payload.Status) || string.IsNullOrWhiteSpace(payload.Market) ||
            string.IsNullOrWhiteSpace(payload.ClaimType))
        {
            throw new InvalidClaimEventException("Claim event must contain a status, market and claim type.");
        }

        if (payload.ClaimedAmount < 0 || payload.EstimatedReserve < 0 || payload.ApprovedAmount < 0 ||
            payload.TotalPaid < 0 || payload.OutstandingExposure < 0)
        {
            throw new InvalidClaimEventException("Claim event financial amounts cannot be negative.");
        }

        try
        {
            MoneyConverter.GetRate(payload.Currency, _fx);
        }
        catch (InvalidOperationException ex)
        {
            throw new InvalidClaimEventException($"Claim event has an unsupported currency: {ex.Message}");
        }

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        if (await db.ProcessedEvents.AnyAsync(p => p.EventId == payload.EventId, ct))
        {
            await transaction.CommitAsync(ct);
            logger.LogInformation("Skipping duplicate event {EventId} for claim {ClaimNumber}",
                payload.EventId, payload.ClaimNumber);
            return false;
        }

        var processedAt = timeProvider.GetUtcNow();
        var existing = await db.Exposures.FirstOrDefaultAsync(e => e.ClaimId == payload.ClaimId, ct);
        if (existing is not null && payload.Version <= existing.Version)
        {
            db.ProcessedEvents.Add(new ProcessedEvent
            {
                EventId = payload.EventId,
                ClaimId = payload.ClaimId,
                EventType = payload.EventType,
                ProcessedAt = processedAt
            });
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            logger.LogWarning("Ignoring stale event {EventId} v{Version}; projection is already at v{CurrentVersion}",
                payload.EventId, payload.Version, existing.Version);
            return false;
        }

        var claimedMyr = MoneyConverter.ToReporting(payload.ClaimedAmount, payload.Currency, _fx);
        var reserveMyr = MoneyConverter.ToReporting(payload.EstimatedReserve, payload.Currency, _fx);
        var approvedMyr = MoneyConverter.ToReporting(payload.ApprovedAmount, payload.Currency, _fx);
        var paidMyr = MoneyConverter.ToReporting(payload.TotalPaid, payload.Currency, _fx);
        var exposureMyr = MoneyConverter.ToReporting(payload.OutstandingExposure, payload.Currency, _fx);

        if (existing is null)
        {
            existing = new ExposureRecord
            {
                ClaimId = payload.ClaimId,
                FirstEventAt = payload.OccurredAt
            };
            db.Exposures.Add(existing);
        }

        existing.ClaimNumber = payload.ClaimNumber;
        existing.Version = payload.Version;
        existing.Market = payload.Market;
        existing.ClaimType = payload.ClaimType;
        existing.Status = payload.Status;
        existing.Currency = payload.Currency;
        existing.ClaimedAmount = payload.ClaimedAmount;
        existing.EstimatedReserve = payload.EstimatedReserve;
        existing.ApprovedAmount = payload.ApprovedAmount;
        existing.TotalPaid = payload.TotalPaid;
        existing.OutstandingExposure = payload.OutstandingExposure;
        existing.ClaimedAmountMyr = claimedMyr;
        existing.EstimatedReserveMyr = reserveMyr;
        existing.ApprovedAmountMyr = approvedMyr;
        existing.TotalPaidMyr = paidMyr;
        existing.OutstandingExposureMyr = exposureMyr;
        existing.LastEventAt = payload.OccurredAt;
        existing.LastProcessedAt = processedAt;

        db.ExposureHistory.Add(new ExposureHistoryRecord
        {
            EventId = payload.EventId,
            ClaimId = payload.ClaimId,
            ClaimNumber = payload.ClaimNumber,
            EventType = payload.EventType,
            Version = payload.Version,
            Market = payload.Market,
            ClaimType = payload.ClaimType,
            Status = payload.Status,
            Currency = payload.Currency,
            ClaimedAmount = payload.ClaimedAmount,
            EstimatedReserve = payload.EstimatedReserve,
            ApprovedAmount = payload.ApprovedAmount,
            TotalPaid = payload.TotalPaid,
            OutstandingExposure = payload.OutstandingExposure,
            ClaimedAmountMyr = claimedMyr,
            EstimatedReserveMyr = reserveMyr,
            ApprovedAmountMyr = approvedMyr,
            TotalPaidMyr = paidMyr,
            OutstandingExposureMyr = exposureMyr,
            OccurredAt = payload.OccurredAt,
            ProcessedAt = processedAt
        });

        db.ProcessedEvents.Add(new ProcessedEvent
        {
            EventId = payload.EventId,
            ClaimId = payload.ClaimId,
            EventType = payload.EventType,
            ProcessedAt = processedAt
        });

        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        logger.LogInformation("Projected {EventType} v{Version} for {ClaimNumber}: outstanding exposure {Exposure} MYR",
            payload.EventType, payload.Version, payload.ClaimNumber, exposureMyr);
        return true;
    }
}
