using Chubb.Claims.Api.Common;
using Chubb.Claims.Api.Data;
using Chubb.Claims.Api.Domain;
using Chubb.Claims.Api.Dtos;
using Chubb.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Chubb.Claims.Api.Services;

public sealed class ManagerService(
    ClaimsDbContext db,
    ExposureReadService exposureRead,
    IOptions<ExchangeRateOptions> exchangeRates,
    TimeProvider timeProvider)
{
    private readonly ExchangeRateOptions _fx = exchangeRates.Value;
    private DateTimeOffset Now => timeProvider.GetUtcNow();

    public async Task<ManagerDashboardDto> GetDashboardAsync(CancellationToken ct)
    {
        var now = Now;
        var claims = await db.Claims.AsNoTracking()
            .Include(c => c.Customer).Include(c => c.Policy).Include(c => c.AssignedOfficer)
            .ToListAsync(ct);
        var rows = claims.Select(ToRow).ToList();
        var exposure = await exposureRead.GetExposureAsync(ct);

        var active = rows.Where(r => r.Claim.Status.IsActive()).ToList();
        var decided = rows.Where(r => r.Claim.ApprovedAt.HasValue || r.Claim.RejectedAt.HasValue).ToList();
        var averageDays = decided.Count == 0
            ? 0
            : Math.Round(decided.Average(r =>
            {
                var end = r.Claim.ApprovedAt ?? r.Claim.RejectedAt!.Value;
                return Math.Max(0, (end - r.Claim.CreatedAt).TotalDays);
            }), 1);

        return new ManagerDashboardDto
        {
            TotalClaims = claims.Count,
            NewClaims = claims.Count(c => c.Status == ClaimStatus.NEW),
            OutstandingClaims = active.Count,
            PendingApprovalClaims = claims.Count(c => c.Status == ClaimStatus.PENDING_APPROVAL),
            OverdueClaims = active.Count(r => (now - r.Claim.CreatedAt).TotalDays > ClaimStatusRules.OverdueAfterDays),
            HighValueClaims = active.Count(r => r.ClaimedMyr >= ClaimStatusRules.HighValueThresholdMyr),
            SettledClaims = claims.Count(c => c.Status == ClaimStatus.SETTLED),
            RejectedClaims = claims.Count(c => c.Status == ClaimStatus.REJECTED),
            TotalClaimedMyr = Round(rows.Sum(r => r.ClaimedMyr)),
            TotalEstimatedReservesMyr = Round(rows.Sum(r => r.ReserveMyr)),
            TotalPaymentsMyr = Round(rows.Sum(r => r.PaidMyr)),
            TotalApprovedMyr = Round(rows.Sum(r => r.ApprovedMyr)),
            AverageProcessingDays = averageDays,
            DecidedClaims = decided.Count,
            OutstandingLiabilityExposureMyr = exposure.Summary.OutstandingExposureMyr,
            LastExposureUpdateAt = exposure.Summary.LastUpdatedAt,
            ReportingCurrency = _fx.ReportingCurrency,
            ClaimsByStatus = Enum.GetValues<ClaimStatus>()
                .Select(status => new StatusCountDto
                {
                    Status = status.ToString(),
                    Count = claims.Count(c => c.Status == status)
                })
                .Where(x => x.Count > 0).ToList(),
            ClaimsByMarket = rows.GroupBy(r => r.Claim.Market)
                .Select(g => new MarketBreakdownDto
                {
                    Market = g.Key,
                    Count = g.Count(),
                    ClaimedMyr = Round(g.Sum(x => x.ClaimedMyr)),
                    ReserveMyr = Round(g.Sum(x => x.ReserveMyr)),
                    PaidMyr = Round(g.Sum(x => x.PaidMyr)),
                    ExposureMyr = Round(g.Sum(x => x.ExposureMyr))
                })
                .OrderByDescending(x => x.ClaimedMyr).ThenBy(x => x.Market).ToList(),
            ClaimsByType = rows.GroupBy(r => r.Claim.ClaimType.ToString())
                .Select(g => new ClaimTypeBreakdownDto
                {
                    ClaimType = g.Key,
                    Count = g.Count(),
                    ClaimedMyr = Round(g.Sum(x => x.ClaimedMyr)),
                    ReserveMyr = Round(g.Sum(x => x.ReserveMyr)),
                    PaidMyr = Round(g.Sum(x => x.PaidMyr)),
                    ExposureMyr = Round(g.Sum(x => x.ExposureMyr))
                })
                .OrderByDescending(x => x.ClaimedMyr).ThenBy(x => x.ClaimType).ToList(),
            RecentHighValueClaims = active
                .Where(r => r.ClaimedMyr >= ClaimStatusRules.HighValueThresholdMyr)
                .OrderByDescending(r => r.ClaimedMyr).Take(6)
                .Select(r => ClaimMapper.ToStaffSummary(r.Claim, _fx, now)).ToList()
        };
    }

    public async Task<PagedResult<ClaimSummaryDto>> GetClaimsAsync(
        string? status, string? market, string? claimType, string? priority, Guid? assignedOfficerId,
        bool? unassigned, bool? overdue, string? search, DateOnly? dateFrom, DateOnly? dateTo,
        int page, int pageSize, CancellationToken ct)
    {
        var now = Now;
        var statusFilter = ParseOptionalEnum<ClaimStatus>(status, "status");
        var typeFilter = ParseOptionalEnum<ClaimType>(claimType, "claimType");
        var priorityFilter = ParseOptionalEnum<ClaimPriority>(priority, "priority");

        var query = db.Claims.AsNoTracking()
            .Include(c => c.Customer).Include(c => c.Policy).Include(c => c.AssignedOfficer)
            .AsQueryable();

        if (statusFilter.HasValue)
        {
            query = query.Where(c => c.Status == statusFilter.Value);
        }

        if (typeFilter.HasValue)
        {
            query = query.Where(c => c.ClaimType == typeFilter.Value);
        }

        if (priorityFilter.HasValue)
        {
            query = query.Where(c => c.Priority == priorityFilter.Value);
        }

        if (!string.IsNullOrWhiteSpace(market))
        {
            var normalizedMarket = market.Trim().ToUpperInvariant();
            query = query.Where(c => c.Market == normalizedMarket);
        }

        if (assignedOfficerId.HasValue)
        {
            query = query.Where(c => c.AssignedOfficerId == assignedOfficerId.Value);
        }

        if (unassigned == true)
        {
            query = query.Where(c => c.AssignedOfficerId == null);
        }

        if (overdue == true)
        {
            var cutoff = now.AddDays(-ClaimStatusRules.OverdueAfterDays);
            query = query.Where(c => c.Status != ClaimStatus.REJECTED && c.Status != ClaimStatus.SETTLED && c.CreatedAt < cutoff);
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim().ToLowerInvariant();
            query = query.Where(c =>
                c.ClaimNumber.ToLower().Contains(term) ||
                c.Customer.FullName.ToLower().Contains(term) ||
                c.Policy.PolicyNumber.ToLower().Contains(term) ||
                c.Description.ToLower().Contains(term));
        }

        if (dateFrom.HasValue)
        {
            var from = new DateTimeOffset(dateFrom.Value.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
            query = query.Where(c => c.CreatedAt >= from);
        }

        if (dateTo.HasValue)
        {
            var toExclusive = new DateTimeOffset(dateTo.Value.AddDays(1).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
            query = query.Where(c => c.CreatedAt < toExclusive);
        }

        var (normalizedPage, normalizedSize, skip) = Paging.Normalize(page, pageSize);
        var total = await query.CountAsync(ct);
        var items = await query.OrderByDescending(c => c.UpdatedAt).ThenByDescending(c => c.CreatedAt)
            .ThenByDescending(c => c.ClaimNumber)
            .Skip(skip).Take(normalizedSize).ToListAsync(ct);

        return new PagedResult<ClaimSummaryDto>
        {
            Items = items.Select(c => ClaimMapper.ToStaffSummary(c, _fx, now)).ToList(),
            Page = normalizedPage,
            PageSize = normalizedSize,
            TotalCount = total
        };
    }

    public async Task<ManagerWorkloadDto> GetWorkloadAsync(CancellationToken ct)
    {
        var now = Now;
        var officers = await db.Officers.AsNoTracking().Where(o => o.IsActive).OrderBy(o => o.FullName).ToListAsync(ct);
        var claims = await db.Claims.AsNoTracking().Where(c => c.AssignedOfficerId != null).ToListAsync(ct);

        var officerRows = officers.Select(officer =>
        {
            var assigned = claims.Where(c => c.AssignedOfficerId == officer.Id).ToList();
            var active = assigned.Where(c => c.Status.IsActive()).ToList();
            var activeFinancials = active.Select(ToRow).ToList();
            return new OfficerWorkloadDto
            {
                OfficerId = officer.Id,
                OfficerName = officer.FullName,
                Email = officer.Email,
                Market = officer.Market,
                ApprovalLimitMyr = officer.ApprovalLimitMyr,
                ActiveClaims = active.Count,
                UnderAssessmentClaims = active.Count(c => c.Status.IsUnderAssessment()),
                PendingInformationClaims = active.Count(c => c.Status == ClaimStatus.PENDING_INFORMATION),
                PendingApprovalClaims = active.Count(c => c.Status == ClaimStatus.PENDING_APPROVAL),
                OverdueClaims = active.Count(c => (now - c.CreatedAt).TotalDays > ClaimStatusRules.OverdueAfterDays),
                HighValueClaims = activeFinancials.Count(r => r.ClaimedMyr >= ClaimStatusRules.HighValueThresholdMyr),
                ClosedClaims = assigned.Count(c => c.Status.IsTerminal()),
                TotalReserveMyr = Round(activeFinancials.Sum(r => r.ReserveMyr)),
                TotalPaidMyr = Round(activeFinancials.Sum(r => r.PaidMyr)),
                OutstandingExposureMyr = Round(activeFinancials.Sum(r => r.ExposureMyr))
            };
        }).ToList();

        return new ManagerWorkloadDto
        {
            UnassignedNewClaims = await db.Claims.AsNoTracking().CountAsync(c => c.AssignedOfficerId == null && c.Status == ClaimStatus.NEW, ct),
            TotalActiveClaims = await db.Claims.AsNoTracking().CountAsync(c => c.Status != ClaimStatus.REJECTED && c.Status != ClaimStatus.SETTLED, ct),
            GeneratedAt = now,
            Officers = officerRows
        };
    }

    public async Task<ManagerPerformanceDto> GetPerformanceAsync(DateTimeOffset? from, DateTimeOffset? to, CancellationToken ct)
    {
        var officers = await db.Officers.AsNoTracking().Where(o => o.IsActive).OrderBy(o => o.FullName).ToListAsync(ct);
        var query = db.Claims.AsNoTracking().Where(c => c.AssignedOfficerId != null);
        if (from.HasValue)
        {
            query = query.Where(c => c.CreatedAt >= from.Value);
        }

        if (to.HasValue)
        {
            query = query.Where(c => c.CreatedAt <= to.Value);
        }

        var claims = await query.ToListAsync(ct);
        var officerRows = officers.Select(officer =>
        {
            var assigned = claims.Where(c => c.AssignedOfficerId == officer.Id).ToList();
            var approved = assigned.Where(c => c.ApprovedAt.HasValue).ToList();
            var rejected = assigned.Where(c => c.RejectedAt.HasValue).ToList();
            var decided = approved.Concat(rejected).ToList();
            var approvalRate = decided.Count == 0 ? 0 : Math.Round(approved.Count * 100.0 / decided.Count, 1);
            var avgDays = decided.Count == 0
                ? 0
                : Math.Round(decided.Average(c => Math.Max(0, ((c.ApprovedAt ?? c.RejectedAt!.Value) - c.CreatedAt).TotalDays)), 1);
            return new OfficerPerformanceDto
            {
                OfficerId = officer.Id,
                OfficerName = officer.FullName,
                TotalClaimsHandled = assigned.Count,
                Approved = approved.Count,
                Rejected = rejected.Count,
                Settled = assigned.Count(c => c.SettledAt.HasValue),
                Active = assigned.Count(c => c.Status.IsActive()),
                ApprovalRate = approvalRate,
                AverageProcessingDays = avgDays,
                TotalApprovedMyr = Round(approved.Sum(c => MoneyConverter.ToReporting(c.ApprovedAmount, c.Currency, _fx))),
                TotalPaidMyr = Round(assigned.Sum(c => MoneyConverter.ToReporting(c.TotalPaid, c.Currency, _fx)))
            };
        }).ToList();

        var teamApproved = claims.Count(c => c.ApprovedAt.HasValue);
        var teamRejected = claims.Count(c => c.RejectedAt.HasValue);
        var teamDecided = teamApproved + teamRejected;
        var teamAverageDays = teamDecided == 0
            ? 0
            : Math.Round(claims.Where(c => c.ApprovedAt.HasValue || c.RejectedAt.HasValue)
                .Average(c => Math.Max(0, ((c.ApprovedAt ?? c.RejectedAt!.Value) - c.CreatedAt).TotalDays)), 1);

        return new ManagerPerformanceDto
        {
            From = from,
            To = to,
            TeamAverageProcessingDays = teamAverageDays,
            TeamApprovalRate = teamDecided == 0 ? 0 : Math.Round(teamApproved * 100.0 / teamDecided, 1),
            TotalDecidedClaims = teamDecided,
            Officers = officerRows
        };
    }

    public async Task<List<OfficerDto>> GetOfficersAsync(CancellationToken ct)
    {
        return await db.Officers.AsNoTracking()
            .Where(o => o.IsActive)
            .OrderBy(o => o.FullName)
            .Select(o => new OfficerDto
            {
                Id = o.Id,
                FullName = o.FullName,
                Email = o.Email,
                Market = o.Market,
                ApprovalLimitMyr = o.ApprovalLimitMyr,
                IsActive = o.IsActive
            })
            .ToListAsync(ct);
    }

    private ClaimRow ToRow(Claim claim)
    {
        var claimedMyr = MoneyConverter.ToReporting(claim.ClaimedAmount, claim.Currency, _fx);
        var reserveMyr = MoneyConverter.ToReporting(claim.EstimatedReserve, claim.Currency, _fx);
        var approvedMyr = MoneyConverter.ToReporting(claim.ApprovedAmount, claim.Currency, _fx);
        var paidMyr = MoneyConverter.ToReporting(claim.TotalPaid, claim.Currency, _fx);
        // Convert the local outstanding exposure directly so dashboard/workload figures
        // reconcile with ClaimMapper and the Exposure Worker projection.
        var exposureMyr = MoneyConverter.ToReporting(claim.OutstandingExposure, claim.Currency, _fx);
        return new ClaimRow(claim, claimedMyr, reserveMyr, approvedMyr, paidMyr, exposureMyr);
    }

    private static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);

    private static TEnum? ParseOptionalEnum<TEnum>(string? value, string parameterName) where TEnum : struct, Enum
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        if (!Enum.TryParse<TEnum>(value.Trim(), ignoreCase: true, out var parsed))
        {
            throw new ApiException(StatusCodes.Status400BadRequest,
                $"Invalid {parameterName} '{value}'. Allowed values: {string.Join(", ", Enum.GetNames<TEnum>())}.");
        }

        return parsed;
    }

    private sealed record ClaimRow(
        Claim Claim, decimal ClaimedMyr, decimal ReserveMyr, decimal ApprovedMyr, decimal PaidMyr, decimal ExposureMyr);
}
