using System.Data;
using Chubb.Claims.Api.Common;
using Chubb.Claims.Api.Dtos;
using Chubb.Contracts;
using Chubb.Exposure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;

namespace Chubb.Claims.Api.Services;

public sealed class ExposureReadService(
    ExposureDbContext exposureDb,
    IOptions<ExchangeRateOptions> exchangeRates,
    TimeProvider timeProvider,
    ILogger<ExposureReadService> logger)
{
    private readonly string _reportingCurrency = exchangeRates.Value.ReportingCurrency;

    public async Task<ExposureResponseDto> GetExposureAsync(CancellationToken ct)
    {
        if (!await SchemaExistsAsync(ct))
        {
            return EmptyExposure();
        }

        try
        {
            var exposures = await exposureDb.Exposures.AsNoTracking().ToListAsync(ct);
            var lastUpdated = exposures.Count == 0 ? (DateTimeOffset?)null : exposures.Max(e => e.LastProcessedAt);

            return new ExposureResponseDto
            {
                ReportingCurrency = _reportingCurrency,
                Summary = new ExposureSummaryDto
                {
                    ClaimCount = exposures.Count,
                    OpenClaimCount = exposures.Count(e => e.Status != "REJECTED" && e.Status != "SETTLED"),
                    ClaimedMyr = Round(exposures.Sum(e => e.ClaimedAmountMyr)),
                    EstimatedReserveMyr = Round(exposures.Sum(e => e.EstimatedReserveMyr)),
                    ApprovedMyr = Round(exposures.Sum(e => e.ApprovedAmountMyr)),
                    TotalPaidMyr = Round(exposures.Sum(e => e.TotalPaidMyr)),
                    OutstandingExposureMyr = Round(exposures.Sum(e => e.OutstandingExposureMyr)),
                    LastUpdatedAt = lastUpdated
                },
                ByMarket = exposures.GroupBy(e => e.Market)
                    .Select(g => new MarketExposureDto
                    {
                        Market = g.Key,
                        ClaimCount = g.Count(),
                        ClaimedMyr = Round(g.Sum(x => x.ClaimedAmountMyr)),
                        EstimatedReserveMyr = Round(g.Sum(x => x.EstimatedReserveMyr)),
                        ApprovedMyr = Round(g.Sum(x => x.ApprovedAmountMyr)),
                        TotalPaidMyr = Round(g.Sum(x => x.TotalPaidMyr)),
                        OutstandingExposureMyr = Round(g.Sum(x => x.OutstandingExposureMyr))
                    })
                    .OrderByDescending(x => x.OutstandingExposureMyr).ThenBy(x => x.Market).ToList(),
                ByClaimType = exposures.GroupBy(e => e.ClaimType)
                    .Select(g => new ClaimTypeExposureDto
                    {
                        ClaimType = g.Key,
                        ClaimCount = g.Count(),
                        ClaimedMyr = Round(g.Sum(x => x.ClaimedAmountMyr)),
                        EstimatedReserveMyr = Round(g.Sum(x => x.EstimatedReserveMyr)),
                        ApprovedMyr = Round(g.Sum(x => x.ApprovedAmountMyr)),
                        TotalPaidMyr = Round(g.Sum(x => x.TotalPaidMyr)),
                        OutstandingExposureMyr = Round(g.Sum(x => x.OutstandingExposureMyr))
                    })
                    .OrderByDescending(x => x.OutstandingExposureMyr).ThenBy(x => x.ClaimType).ToList(),
                ByStatus = exposures.GroupBy(e => e.Status)
                    .Select(g => new StatusExposureDto
                    {
                        Status = g.Key,
                        ClaimCount = g.Count(),
                        ClaimedMyr = Round(g.Sum(x => x.ClaimedAmountMyr)),
                        EstimatedReserveMyr = Round(g.Sum(x => x.EstimatedReserveMyr)),
                        ApprovedMyr = Round(g.Sum(x => x.ApprovedAmountMyr)),
                        TotalPaidMyr = Round(g.Sum(x => x.TotalPaidMyr)),
                        OutstandingExposureMyr = Round(g.Sum(x => x.OutstandingExposureMyr))
                    })
                    .OrderByDescending(x => x.OutstandingExposureMyr).ThenBy(x => x.Status).ToList(),
                ByClaim = exposures
                    .OrderByDescending(e => e.OutstandingExposureMyr)
                    .ThenByDescending(e => e.ClaimedAmountMyr)
                    .Take(500)
                    .Select(e => new ClaimExposureDto
                    {
                        ClaimId = e.ClaimId,
                        ClaimNumber = e.ClaimNumber,
                        Market = e.Market,
                        ClaimType = e.ClaimType,
                        Status = e.Status,
                        Currency = e.Currency,
                        Version = e.Version,
                        ClaimedAmount = e.ClaimedAmount,
                        EstimatedReserve = e.EstimatedReserve,
                        ApprovedAmount = e.ApprovedAmount,
                        TotalPaid = e.TotalPaid,
                        OutstandingExposure = e.OutstandingExposure,
                        ClaimedAmountMyr = e.ClaimedAmountMyr,
                        EstimatedReserveMyr = e.EstimatedReserveMyr,
                        ApprovedAmountMyr = e.ApprovedAmountMyr,
                        TotalPaidMyr = e.TotalPaidMyr,
                        OutstandingExposureMyr = e.OutstandingExposureMyr,
                        LastEventAt = e.LastEventAt,
                        LastProcessedAt = e.LastProcessedAt
                    })
                    .ToList()
            };
        }
        catch (Exception ex) when (ex is NpgsqlException or TimeoutException)
        {
            logger.LogError(ex, "Exposure projection database is unavailable");
            throw new ApiException(StatusCodes.Status503ServiceUnavailable,
                "The exposure projection is temporarily unavailable. Check that the Exposure Worker database is running.");
        }
    }

    public async Task<ExposureHistoryResponseDto> GetHistoryAsync(
        int days, string? eventType, string? market, Guid? claimId, int page, int pageSize, CancellationToken ct)
    {
        var normalizedDays = Math.Clamp(days, 1, 90);
        if (!await SchemaExistsAsync(ct))
        {
            return new ExposureHistoryResponseDto
            {
                ReportingCurrency = _reportingCurrency,
                Events = new PagedResult<ExposureHistoryItemDto> { Page = 1, PageSize = pageSize }
            };
        }

        try
        {
            var today = DateOnly.FromDateTime(timeProvider.GetUtcNow().UtcDateTime);
            var startDate = today.AddDays(-(normalizedDays - 1));
            var startAt = new DateTimeOffset(startDate.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
            var endExclusive = new DateTimeOffset(today.AddDays(1).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);

            var lastUpdated = await exposureDb.Exposures.AsNoTracking()
                .MaxAsync(e => (DateTimeOffset?)e.LastProcessedAt, ct);

            // Trend needs every snapshot before the window end so each day carries forward each claim's latest position.
            var trendQuery = exposureDb.ExposureHistory.AsNoTracking()
                .Where(h => h.OccurredAt < endExclusive);
            if (!string.IsNullOrWhiteSpace(market))
            {
                var normalizedMarket = market.Trim().ToUpperInvariant();
                trendQuery = trendQuery.Where(h => h.Market == normalizedMarket);
            }

            if (claimId.HasValue)
            {
                trendQuery = trendQuery.Where(h => h.ClaimId == claimId.Value);
            }

            var trendRecords = await trendQuery.ToListAsync(ct);
            var trend = BuildTrend(trendRecords, startDate, today);

            var eventsQuery = exposureDb.ExposureHistory.AsNoTracking().AsQueryable();
            if (!string.IsNullOrWhiteSpace(eventType))
            {
                var normalizedEventType = eventType.Trim();
                eventsQuery = eventsQuery.Where(h => h.EventType == normalizedEventType);
            }

            if (!string.IsNullOrWhiteSpace(market))
            {
                var normalizedMarket = market.Trim().ToUpperInvariant();
                eventsQuery = eventsQuery.Where(h => h.Market == normalizedMarket);
            }

            if (claimId.HasValue)
            {
                eventsQuery = eventsQuery.Where(h => h.ClaimId == claimId.Value);
            }

            var (normalizedPage, normalizedSize, skip) = Paging.Normalize(page, pageSize);
            var total = await eventsQuery.CountAsync(ct);
            var events = await eventsQuery
                .OrderByDescending(h => h.OccurredAt).ThenByDescending(h => h.ProcessedAt)
                .Skip(skip).Take(normalizedSize).ToListAsync(ct);

            return new ExposureHistoryResponseDto
            {
                ReportingCurrency = _reportingCurrency,
                LastUpdatedAt = lastUpdated,
                Trend = trend,
                Events = new PagedResult<ExposureHistoryItemDto>
                {
                    Page = normalizedPage,
                    PageSize = normalizedSize,
                    TotalCount = total,
                    Items = events.Select(h => new ExposureHistoryItemDto
                    {
                        EventId = h.EventId,
                        ClaimId = h.ClaimId,
                        ClaimNumber = h.ClaimNumber,
                        EventType = h.EventType,
                        Version = h.Version,
                        Market = h.Market,
                        ClaimType = h.ClaimType,
                        Status = h.Status,
                        Currency = h.Currency,
                        EstimatedReserveMyr = h.EstimatedReserveMyr,
                        ApprovedAmountMyr = h.ApprovedAmountMyr,
                        TotalPaidMyr = h.TotalPaidMyr,
                        OutstandingExposureMyr = h.OutstandingExposureMyr,
                        OccurredAt = h.OccurredAt,
                        ProcessedAt = h.ProcessedAt
                    }).ToList()
                }
            };
        }
        catch (Exception ex) when (ex is NpgsqlException or TimeoutException)
        {
            logger.LogError(ex, "Exposure history database is unavailable");
            throw new ApiException(StatusCodes.Status503ServiceUnavailable,
                "The exposure projection is temporarily unavailable. Check that the Exposure Worker database is running.");
        }
    }

    private static List<ExposureTrendPointDto> BuildTrend(
        List<ExposureHistoryRecord> records, DateOnly startDate, DateOnly today)
    {
        var points = new List<ExposureTrendPointDto>();
        for (var date = startDate; date <= today; date = date.AddDays(1))
        {
            var dayEnd = new DateTimeOffset(date.AddDays(1).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
            var latestPerClaim = records
                .Where(r => r.OccurredAt < dayEnd)
                .GroupBy(r => r.ClaimId)
                .Select(g => g.OrderByDescending(r => r.Version).ThenByDescending(r => r.OccurredAt)
                    .ThenByDescending(r => r.ProcessedAt).First())
                .ToList();

            points.Add(new ExposureTrendPointDto
            {
                Date = date.ToString("yyyy-MM-dd"),
                EstimatedReserveMyr = Round(latestPerClaim.Sum(r => r.EstimatedReserveMyr)),
                TotalPaidMyr = Round(latestPerClaim.Sum(r => r.TotalPaidMyr)),
                OutstandingExposureMyr = Round(latestPerClaim.Sum(r => r.OutstandingExposureMyr)),
                Events = records.Count(r => DateOnly.FromDateTime(r.OccurredAt.UtcDateTime) == date)
            });
        }

        return points;
    }

    private async Task<bool> SchemaExistsAsync(CancellationToken ct)
    {
        try
        {
            var connection = exposureDb.Database.GetDbConnection();
            if (connection.State != ConnectionState.Open)
            {
                await connection.OpenAsync(ct);
            }

            await using var command = connection.CreateCommand();
            command.CommandText = "SELECT to_regclass('public.exposures') IS NOT NULL";
            var result = await command.ExecuteScalarAsync(ct);
            return result is true;
        }
        catch (Exception ex) when (ex is NpgsqlException or TimeoutException or InvalidOperationException)
        {
            logger.LogError(ex, "Unable to connect to the exposure projection database");
            throw new ApiException(StatusCodes.Status503ServiceUnavailable,
                "The exposure projection is temporarily unavailable. Check that the Exposure Worker database is running.");
        }
    }

    private ExposureResponseDto EmptyExposure() => new()
    {
        ReportingCurrency = _reportingCurrency,
        Summary = new ExposureSummaryDto()
    };

    private static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);
}
