using Chubb.Claims.Api.Domain;
using Microsoft.AspNetCore.Http;

namespace Chubb.Claims.Api.Dtos;

public sealed class LoginRequest
{
    public string Email { get; set; } = string.Empty;
    public string Password { get; set; } = string.Empty;
}

public sealed class AuthUserDto
{
    public Guid Id { get; set; }
    public string Email { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;
    public string Role { get; set; } = string.Empty;
    public Guid? CustomerId { get; set; }
    public Guid? OfficerId { get; set; }
    public string? Market { get; set; }
}

public sealed class LoginResponse
{
    public string AccessToken { get; set; } = string.Empty;
    public string TokenType { get; set; } = "Bearer";
    public DateTimeOffset ExpiresAt { get; set; }
    public AuthUserDto User { get; set; } = new();
}

public sealed class PolicyDto
{
    public Guid Id { get; set; }
    public string PolicyNumber { get; set; } = string.Empty;
    public string PolicyType { get; set; } = string.Empty;
    public string ProductName { get; set; } = string.Empty;
    public string Market { get; set; } = string.Empty;
    public string Currency { get; set; } = string.Empty;
    public string RiskDescription { get; set; } = string.Empty;
    public decimal CoverageLimit { get; set; }
    public decimal CoverageLimitMyr { get; set; }
    public decimal Excess { get; set; }
    public DateOnly StartDate { get; set; }
    public DateOnly EndDate { get; set; }
    public bool IsActive { get; set; }
    public bool IsCurrentlyActive { get; set; }
    public string Status { get; set; } = string.Empty;
    public int ClaimsCount { get; set; }
}

public sealed class CustomerProfileDto
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public string FullName { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string Phone { get; set; } = string.Empty;
    public string Market { get; set; } = string.Empty;
    public DateTimeOffset MemberSince { get; set; }
    public int ActivePolicies { get; set; }
    public int TotalPolicies { get; set; }
}

public sealed class DocumentDto
{
    public Guid Id { get; set; }
    public Guid ClaimId { get; set; }
    public string FileName { get; set; } = string.Empty;
    public string ContentType { get; set; } = string.Empty;
    public long FileSize { get; set; }
    public string DocumentType { get; set; } = string.Empty;
    public string UploadedByName { get; set; } = string.Empty;
    public DateTimeOffset UploadedAt { get; set; }
}

public sealed class AssessmentDto
{
    public Guid Id { get; set; }
    public string AssessorName { get; set; } = string.Empty;
    public string AssessmentNotes { get; set; } = string.Empty;
    public decimal? RecommendedAmount { get; set; }
    public string Decision { get; set; } = string.Empty;
    public DateTimeOffset CreatedAt { get; set; }
}

public sealed class PaymentDto
{
    public Guid Id { get; set; }
    public decimal Amount { get; set; }
    public string Currency { get; set; } = string.Empty;
    public decimal AmountMyr { get; set; }
    public string PaymentReference { get; set; } = string.Empty;
    public string PaymentMethod { get; set; } = string.Empty;
    public string? Notes { get; set; }
    public string RecordedByName { get; set; } = string.Empty;
    public DateTimeOffset PaidAt { get; set; }
}

public sealed class ReserveHistoryDto
{
    public Guid Id { get; set; }
    public decimal PreviousReserve { get; set; }
    public decimal NewReserve { get; set; }
    public string Reason { get; set; } = string.Empty;
    public string ChangedByName { get; set; } = string.Empty;
    public DateTimeOffset ChangedAt { get; set; }
}

public sealed class ActivityDto
{
    public Guid Id { get; set; }
    public string? FromStatus { get; set; }
    public string? ToStatus { get; set; }
    public string Action { get; set; } = string.Empty;
    public string? Notes { get; set; }
    public string PerformedByName { get; set; } = string.Empty;
    public DateTimeOffset CreatedAt { get; set; }
}

public class CustomerClaimSummaryDto
{
    public Guid Id { get; set; }
    public string ClaimNumber { get; set; } = string.Empty;
    public string ClaimType { get; set; } = string.Empty;
    public string Market { get; set; } = string.Empty;
    public string Currency { get; set; } = string.Empty;
    public Guid PolicyId { get; set; }
    public string PolicyNumber { get; set; } = string.Empty;
    public DateOnly IncidentDate { get; set; }
    public string Description { get; set; } = string.Empty;
    public decimal ClaimedAmount { get; set; }
    public decimal ClaimedAmountMyr { get; set; }
    public decimal ApprovedAmount { get; set; }
    public decimal TotalPaid { get; set; }
    public string Status { get; set; } = string.Empty;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

public sealed class CustomerClaimDetailDto : CustomerClaimSummaryDto
{
    public PolicyDto Policy { get; set; } = new();
    public List<DocumentDto> Documents { get; set; } = new();
    public List<AssessmentDto> Assessments { get; set; } = new();
    public List<PaymentDto> Payments { get; set; } = new();
    public List<ActivityDto> Activities { get; set; } = new();
    public string? InfoRequestMessage { get; set; }
    public DateTimeOffset? InfoRequestedAt { get; set; }
    public string? CustomerResponseMessage { get; set; }
    public DateTimeOffset? CustomerRespondedAt { get; set; }
    public DateTimeOffset? ApprovedAt { get; set; }
    public DateTimeOffset? RejectedAt { get; set; }
    public string? RejectionReason { get; set; }
    public DateTimeOffset? SettledAt { get; set; }
    public decimal ApprovedAmountMyr { get; set; }
    public decimal TotalPaidMyr { get; set; }
}

public sealed class CustomerDashboardDto
{
    public int ActivePolicies { get; set; }
    public int TotalSubmittedClaims { get; set; }
    public int UnderAssessmentClaims { get; set; }
    public int PendingInformationClaims { get; set; }
    public int ApprovedClaims { get; set; }
    public int RejectedClaims { get; set; }
    public int SettledClaims { get; set; }
    public List<CustomerClaimSummaryDto> RecentClaims { get; set; } = new();
}

public sealed class CustomerSummaryDto
{
    public Guid Id { get; set; }
    public string FullName { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string Phone { get; set; } = string.Empty;
    public string Market { get; set; } = string.Empty;
}

public class ClaimSummaryDto
{
    public Guid Id { get; set; }
    public string ClaimNumber { get; set; } = string.Empty;
    public string ClaimType { get; set; } = string.Empty;
    public string Market { get; set; } = string.Empty;
    public string Currency { get; set; } = string.Empty;
    public DateOnly IncidentDate { get; set; }
    public string Description { get; set; } = string.Empty;
    public decimal ClaimedAmount { get; set; }
    public decimal ClaimedAmountMyr { get; set; }
    public decimal EstimatedReserve { get; set; }
    public decimal EstimatedReserveMyr { get; set; }
    public decimal ApprovedAmount { get; set; }
    public decimal ApprovedAmountMyr { get; set; }
    public decimal TotalPaid { get; set; }
    public decimal TotalPaidMyr { get; set; }
    public decimal OutstandingExposure { get; set; }
    public decimal OutstandingExposureMyr { get; set; }
    public string Status { get; set; } = string.Empty;
    public string Priority { get; set; } = string.Empty;
    public Guid CustomerId { get; set; }
    public string CustomerName { get; set; } = string.Empty;
    public Guid PolicyId { get; set; }
    public string PolicyNumber { get; set; } = string.Empty;
    public Guid? AssignedOfficerId { get; set; }
    public string? AssignedOfficerName { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public DateTimeOffset? AssignedAt { get; set; }
    public bool IsOverdue { get; set; }
    public int DaysOpen { get; set; }
}

public sealed class ClaimDetailDto : ClaimSummaryDto
{
    public CustomerSummaryDto Customer { get; set; } = new();
    public PolicyDto Policy { get; set; } = new();
    public List<DocumentDto> Documents { get; set; } = new();
    public List<AssessmentDto> Assessments { get; set; } = new();
    public List<PaymentDto> Payments { get; set; } = new();
    public List<ReserveHistoryDto> ReserveHistory { get; set; } = new();
    public List<ActivityDto> Activities { get; set; } = new();
    public string? InfoRequestMessage { get; set; }
    public DateTimeOffset? InfoRequestedAt { get; set; }
    public string? CustomerResponseMessage { get; set; }
    public DateTimeOffset? CustomerRespondedAt { get; set; }
    public DateTimeOffset? ApprovedAt { get; set; }
    public Guid? ApprovedByUserId { get; set; }
    public DateTimeOffset? RejectedAt { get; set; }
    public string? RejectionReason { get; set; }
    public DateTimeOffset? SettledAt { get; set; }
    public int Version { get; set; }
}

public sealed class OfficerDashboardDto
{
    public int TotalAssignedClaims { get; set; }
    public int NewClaimsInQueue { get; set; }
    public int UnderAssessmentClaims { get; set; }
    public int PendingDocumentsClaims { get; set; }
    public int PendingApprovalClaims { get; set; }
    public int OverdueClaims { get; set; }
    public int HighValueClaims { get; set; }
    public decimal ApprovalLimitMyr { get; set; }
}

public sealed class OfficerDto
{
    public Guid Id { get; set; }
    public string FullName { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string Market { get; set; } = string.Empty;
    public decimal ApprovalLimitMyr { get; set; }
    public bool IsActive { get; set; }
}

public sealed class SubmitClaimRequest
{
    public Guid PolicyId { get; set; }
    public ClaimType ClaimType { get; set; }
    public DateOnly IncidentDate { get; set; }
    public string Description { get; set; } = string.Empty;
    public decimal ClaimedAmount { get; set; }
}

public sealed class AdditionalInformationRequest
{
    public string Message { get; set; } = string.Empty;
}

public sealed class AssignClaimRequest
{
    public Guid OfficerId { get; set; }
    public string? Notes { get; set; }
}

public sealed class AssessClaimRequest
{
    public string AssessmentNotes { get; set; } = string.Empty;
    public decimal? RecommendedAmount { get; set; }
    public bool SubmitForApproval { get; set; }
}

public sealed class RequestInformationRequest
{
    public string Message { get; set; } = string.Empty;
}

public sealed class UpdateReserveRequest
{
    public decimal EstimatedReserve { get; set; }
    public string Reason { get; set; } = string.Empty;
}

public sealed class ApproveClaimRequest
{
    public decimal? ApprovedAmount { get; set; }
    public string? Notes { get; set; }
}

public sealed class RejectClaimRequest
{
    public string Reason { get; set; } = string.Empty;
}

public sealed class RecordPaymentRequest
{
    public decimal Amount { get; set; }
    public string PaymentReference { get; set; } = string.Empty;
    public string? PaymentMethod { get; set; }
    public string? Notes { get; set; }
}

public sealed class UploadDocumentRequest
{
    public IFormFile? File { get; set; }
    public string? DocumentType { get; set; }
}
