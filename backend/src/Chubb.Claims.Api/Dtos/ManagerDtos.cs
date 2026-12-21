using Chubb.Claims.Api.Common;

namespace Chubb.Claims.Api.Dtos;

public sealed class ManagerDashboardDto
{
    public int TotalClaims { get; set; }
    public int NewClaims { get; set; }
    public int OutstandingClaims { get; set; }
    public int PendingApprovalClaims { get; set; }
    public int OverdueClaims { get; set; }
    public int HighValueClaims { get; set; }
    public int SettledClaims { get; set; }
    public int RejectedClaims { get; set; }
    public decimal TotalClaimedMyr { get; set; }
    public decimal TotalEstimatedReservesMyr { get; set; }
    public decimal TotalPaymentsMyr { get; set; }
    public decimal TotalApprovedMyr { get; set; }
    public double AverageProcessingDays { get; set; }
    public int DecidedClaims { get; set; }
    public decimal OutstandingLiabilityExposureMyr { get; set; }
    public DateTimeOffset? LastExposureUpdateAt { get; set; }
    public string ReportingCurrency { get; set; } = "MYR";
    public List<StatusCountDto> ClaimsByStatus { get; set; } = new();
    public List<MarketBreakdownDto> ClaimsByMarket { get; set; } = new();
    public List<ClaimTypeBreakdownDto> ClaimsByType { get; set; } = new();
    public List<ClaimSummaryDto> RecentHighValueClaims { get; set; } = new();
}

public sealed class StatusCountDto
{
    public string Status { get; set; } = string.Empty;
    public int Count { get; set; }
}

public sealed class MarketBreakdownDto
{
    public string Market { get; set; } = string.Empty;
    public int Count { get; set; }
    public decimal ClaimedMyr { get; set; }
    public decimal ReserveMyr { get; set; }
    public decimal PaidMyr { get; set; }
    public decimal ExposureMyr { get; set; }
}

public sealed class ClaimTypeBreakdownDto
{
    public string ClaimType { get; set; } = string.Empty;
    public int Count { get; set; }
    public decimal ClaimedMyr { get; set; }
    public decimal ReserveMyr { get; set; }
    public decimal PaidMyr { get; set; }
    public decimal ExposureMyr { get; set; }
}

public sealed class ManagerWorkloadDto
{
    public int UnassignedNewClaims { get; set; }
    public int TotalActiveClaims { get; set; }
    public DateTimeOffset GeneratedAt { get; set; }
    public List<OfficerWorkloadDto> Officers { get; set; } = new();
}

public sealed class OfficerWorkloadDto
{
    public Guid OfficerId { get; set; }
    public string OfficerName { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string Market { get; set; } = string.Empty;
    public decimal ApprovalLimitMyr { get; set; }
    public int ActiveClaims { get; set; }
    public int UnderAssessmentClaims { get; set; }
    public int PendingInformationClaims { get; set; }
    public int PendingApprovalClaims { get; set; }
    public int OverdueClaims { get; set; }
    public int HighValueClaims { get; set; }
    public int ClosedClaims { get; set; }
    public decimal TotalReserveMyr { get; set; }
    public decimal TotalPaidMyr { get; set; }
    public decimal OutstandingExposureMyr { get; set; }
}

public sealed class ManagerPerformanceDto
{
    public DateTimeOffset? From { get; set; }
    public DateTimeOffset? To { get; set; }
    public double TeamAverageProcessingDays { get; set; }
    public double TeamApprovalRate { get; set; }
    public int TotalDecidedClaims { get; set; }
    public List<OfficerPerformanceDto> Officers { get; set; } = new();
}

public sealed class OfficerPerformanceDto
{
    public Guid OfficerId { get; set; }
    public string OfficerName { get; set; } = string.Empty;
    public int TotalClaimsHandled { get; set; }
    public int Approved { get; set; }
    public int Rejected { get; set; }
    public int Settled { get; set; }
    public int Active { get; set; }
    public double ApprovalRate { get; set; }
    public double AverageProcessingDays { get; set; }
    public decimal TotalApprovedMyr { get; set; }
    public decimal TotalPaidMyr { get; set; }
}

public sealed class ExposureSummaryDto
{
    public int ClaimCount { get; set; }
    public int OpenClaimCount { get; set; }
    public decimal ClaimedMyr { get; set; }
    public decimal EstimatedReserveMyr { get; set; }
    public decimal ApprovedMyr { get; set; }
    public decimal TotalPaidMyr { get; set; }
    public decimal OutstandingExposureMyr { get; set; }
    public DateTimeOffset? LastUpdatedAt { get; set; }
}

public sealed class MarketExposureDto
{
    public string Market { get; set; } = string.Empty;
    public int ClaimCount { get; set; }
    public decimal ClaimedMyr { get; set; }
    public decimal EstimatedReserveMyr { get; set; }
    public decimal ApprovedMyr { get; set; }
    public decimal TotalPaidMyr { get; set; }
    public decimal OutstandingExposureMyr { get; set; }
}

public sealed class ClaimTypeExposureDto
{
    public string ClaimType { get; set; } = string.Empty;
    public int ClaimCount { get; set; }
    public decimal ClaimedMyr { get; set; }
    public decimal EstimatedReserveMyr { get; set; }
    public decimal ApprovedMyr { get; set; }
    public decimal TotalPaidMyr { get; set; }
    public decimal OutstandingExposureMyr { get; set; }
}

public sealed class StatusExposureDto
{
    public string Status { get; set; } = string.Empty;
    public int ClaimCount { get; set; }
    public decimal ClaimedMyr { get; set; }
    public decimal EstimatedReserveMyr { get; set; }
    public decimal ApprovedMyr { get; set; }
    public decimal TotalPaidMyr { get; set; }
    public decimal OutstandingExposureMyr { get; set; }
}

public sealed class ClaimExposureDto
{
    public Guid ClaimId { get; set; }
    public string ClaimNumber { get; set; } = string.Empty;
    public string Market { get; set; } = string.Empty;
    public string ClaimType { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public string Currency { get; set; } = string.Empty;
    public int Version { get; set; }
    public decimal ClaimedAmount { get; set; }
    public decimal EstimatedReserve { get; set; }
    public decimal ApprovedAmount { get; set; }
    public decimal TotalPaid { get; set; }
    public decimal OutstandingExposure { get; set; }
    public decimal ClaimedAmountMyr { get; set; }
    public decimal EstimatedReserveMyr { get; set; }
    public decimal ApprovedAmountMyr { get; set; }
    public decimal TotalPaidMyr { get; set; }
    public decimal OutstandingExposureMyr { get; set; }
    public DateTimeOffset LastEventAt { get; set; }
    public DateTimeOffset LastProcessedAt { get; set; }
}

public sealed class ExposureResponseDto
{
    public string ReportingCurrency { get; set; } = "MYR";
    public ExposureSummaryDto Summary { get; set; } = new();
    public List<MarketExposureDto> ByMarket { get; set; } = new();
    public List<ClaimTypeExposureDto> ByClaimType { get; set; } = new();
    public List<StatusExposureDto> ByStatus { get; set; } = new();
    public List<ClaimExposureDto> ByClaim { get; set; } = new();
}

public sealed class ExposureHistoryItemDto
{
    public Guid EventId { get; set; }
    public Guid ClaimId { get; set; }
    public string ClaimNumber { get; set; } = string.Empty;
    public string EventType { get; set; } = string.Empty;
    public int Version { get; set; }
    public string Market { get; set; } = string.Empty;
    public string ClaimType { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public string Currency { get; set; } = string.Empty;
    public decimal EstimatedReserveMyr { get; set; }
    public decimal ApprovedAmountMyr { get; set; }
    public decimal TotalPaidMyr { get; set; }
    public decimal OutstandingExposureMyr { get; set; }
    public DateTimeOffset OccurredAt { get; set; }
    public DateTimeOffset ProcessedAt { get; set; }
}

public sealed class ExposureTrendPointDto
{
    public string Date { get; set; } = string.Empty;
    public decimal EstimatedReserveMyr { get; set; }
    public decimal TotalPaidMyr { get; set; }
    public decimal OutstandingExposureMyr { get; set; }
    public int Events { get; set; }
}

public sealed class ExposureHistoryResponseDto
{
    public string ReportingCurrency { get; set; } = "MYR";
    public DateTimeOffset? LastUpdatedAt { get; set; }
    public List<ExposureTrendPointDto> Trend { get; set; } = new();
    public PagedResult<ExposureHistoryItemDto> Events { get; set; } = new();
}
