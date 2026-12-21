using Chubb.Claims.Api.Domain;
using Chubb.Claims.Api.Dtos;
using Chubb.Contracts;

namespace Chubb.Claims.Api.Services;

public static class ClaimMapper
{
    public static PolicyDto ToPolicyDto(Policy policy, ExchangeRateOptions fx, DateOnly today, int claimsCount = 0)
    {
        var isCurrentlyActive = policy.CoversIncidentOn(today);
        var status = !policy.IsActive ? "INACTIVE"
            : today < policy.StartDate ? "NOT_YET_ACTIVE"
            : today > policy.EndDate ? "EXPIRED"
            : "ACTIVE";

        return new PolicyDto
        {
            Id = policy.Id,
            PolicyNumber = policy.PolicyNumber,
            PolicyType = policy.PolicyType.ToString(),
            ProductName = policy.ProductName,
            Market = policy.Market,
            Currency = policy.Currency,
            RiskDescription = policy.RiskDescription,
            CoverageLimit = policy.CoverageLimit,
            CoverageLimitMyr = MoneyConverter.ToReporting(policy.CoverageLimit, policy.Currency, fx),
            Excess = policy.Excess,
            StartDate = policy.StartDate,
            EndDate = policy.EndDate,
            IsActive = policy.IsActive,
            IsCurrentlyActive = isCurrentlyActive,
            Status = status,
            ClaimsCount = claimsCount
        };
    }

    public static CustomerClaimSummaryDto ToCustomerSummary(Claim claim, ExchangeRateOptions fx) => FillCustomerSummary(new CustomerClaimSummaryDto(), claim, fx);

    public static CustomerClaimDetailDto ToCustomerDetail(Claim claim, ExchangeRateOptions fx)
    {
        var dto = FillCustomerSummary(new CustomerClaimDetailDto(), claim, fx);
        dto.Policy = ToPolicyDto(claim.Policy, fx, DateOnly.FromDateTime(DateTime.UtcNow));
        dto.Documents = claim.Documents.OrderByDescending(d => d.UploadedAt).Select(ToDocumentDto).ToList();
        dto.Assessments = claim.Assessments.OrderByDescending(a => a.CreatedAt).Select(ToAssessmentDto).ToList();
        dto.Payments = claim.Payments.OrderByDescending(p => p.PaidAt).Select(p => ToPaymentDto(p, fx)).ToList();
        dto.Activities = claim.Activities.OrderByDescending(a => a.CreatedAt).Select(ToActivityDto).ToList();
        dto.InfoRequestMessage = claim.InfoRequestMessage;
        dto.InfoRequestedAt = claim.InfoRequestedAt;
        dto.CustomerResponseMessage = claim.CustomerResponseMessage;
        dto.CustomerRespondedAt = claim.CustomerRespondedAt;
        dto.ApprovedAt = claim.ApprovedAt;
        dto.RejectedAt = claim.RejectedAt;
        dto.RejectionReason = claim.RejectionReason;
        dto.SettledAt = claim.SettledAt;
        dto.ApprovedAmountMyr = MoneyConverter.ToReporting(claim.ApprovedAmount, claim.Currency, fx);
        dto.TotalPaidMyr = MoneyConverter.ToReporting(claim.TotalPaid, claim.Currency, fx);
        return dto;
    }

    public static ClaimSummaryDto ToStaffSummary(Claim claim, ExchangeRateOptions fx, DateTimeOffset now)
    {
        var dto = FillStaffSummary(new ClaimSummaryDto(), claim, fx, now);
        return dto;
    }

    public static ClaimDetailDto ToStaffDetail(Claim claim, ExchangeRateOptions fx, DateTimeOffset now)
    {
        var dto = FillStaffSummary(new ClaimDetailDto(), claim, fx, now);
        dto.Customer = new CustomerSummaryDto
        {
            Id = claim.Customer.Id,
            FullName = claim.Customer.FullName,
            Email = claim.Customer.Email,
            Phone = claim.Customer.Phone,
            Market = claim.Customer.Market
        };
        dto.Policy = ToPolicyDto(claim.Policy, fx, DateOnly.FromDateTime(now.UtcDateTime));
        dto.Documents = claim.Documents.OrderByDescending(d => d.UploadedAt).Select(ToDocumentDto).ToList();
        dto.Assessments = claim.Assessments.OrderByDescending(a => a.CreatedAt).Select(ToAssessmentDto).ToList();
        dto.Payments = claim.Payments.OrderByDescending(p => p.PaidAt).Select(p => ToPaymentDto(p, fx)).ToList();
        dto.ReserveHistory = claim.ReserveHistory.OrderByDescending(r => r.ChangedAt).Select(r => new ReserveHistoryDto
        {
            Id = r.Id,
            PreviousReserve = r.PreviousReserve,
            NewReserve = r.NewReserve,
            Reason = r.Reason,
            ChangedByName = r.ChangedByName,
            ChangedAt = r.ChangedAt
        }).ToList();
        dto.Activities = claim.Activities.OrderByDescending(a => a.CreatedAt).Select(ToActivityDto).ToList();
        dto.InfoRequestMessage = claim.InfoRequestMessage;
        dto.InfoRequestedAt = claim.InfoRequestedAt;
        dto.CustomerResponseMessage = claim.CustomerResponseMessage;
        dto.CustomerRespondedAt = claim.CustomerRespondedAt;
        dto.ApprovedAt = claim.ApprovedAt;
        dto.ApprovedByUserId = claim.ApprovedByUserId;
        dto.RejectedAt = claim.RejectedAt;
        dto.RejectionReason = claim.RejectionReason;
        dto.SettledAt = claim.SettledAt;
        dto.Version = claim.Version;
        return dto;
    }

    public static DocumentDto ToDocumentDto(ClaimDocument document) => new()
    {
        Id = document.Id,
        ClaimId = document.ClaimId,
        FileName = document.FileName,
        ContentType = document.ContentType,
        FileSize = document.FileSize,
        DocumentType = document.DocumentType,
        UploadedByName = document.UploadedByName,
        UploadedAt = document.UploadedAt
    };

    private static T FillCustomerSummary<T>(T dto, Claim claim, ExchangeRateOptions fx) where T : CustomerClaimSummaryDto
    {
        dto.Id = claim.Id;
        dto.ClaimNumber = claim.ClaimNumber;
        dto.ClaimType = claim.ClaimType.ToString();
        dto.Market = claim.Market;
        dto.Currency = claim.Currency;
        dto.PolicyId = claim.PolicyId;
        dto.PolicyNumber = claim.Policy?.PolicyNumber ?? string.Empty;
        dto.IncidentDate = claim.IncidentDate;
        dto.Description = claim.Description;
        dto.ClaimedAmount = claim.ClaimedAmount;
        dto.ClaimedAmountMyr = MoneyConverter.ToReporting(claim.ClaimedAmount, claim.Currency, fx);
        dto.ApprovedAmount = claim.ApprovedAmount;
        dto.TotalPaid = claim.TotalPaid;
        dto.Status = claim.Status.ToString();
        dto.CreatedAt = claim.CreatedAt;
        dto.UpdatedAt = claim.UpdatedAt;
        return dto;
    }

    private static T FillStaffSummary<T>(T dto, Claim claim, ExchangeRateOptions fx, DateTimeOffset now) where T : ClaimSummaryDto
    {
        dto.Id = claim.Id;
        dto.ClaimNumber = claim.ClaimNumber;
        dto.ClaimType = claim.ClaimType.ToString();
        dto.Market = claim.Market;
        dto.Currency = claim.Currency;
        dto.IncidentDate = claim.IncidentDate;
        dto.Description = claim.Description;
        dto.ClaimedAmount = claim.ClaimedAmount;
        dto.ClaimedAmountMyr = MoneyConverter.ToReporting(claim.ClaimedAmount, claim.Currency, fx);
        dto.EstimatedReserve = claim.EstimatedReserve;
        dto.EstimatedReserveMyr = MoneyConverter.ToReporting(claim.EstimatedReserve, claim.Currency, fx);
        dto.ApprovedAmount = claim.ApprovedAmount;
        dto.ApprovedAmountMyr = MoneyConverter.ToReporting(claim.ApprovedAmount, claim.Currency, fx);
        dto.TotalPaid = claim.TotalPaid;
        dto.TotalPaidMyr = MoneyConverter.ToReporting(claim.TotalPaid, claim.Currency, fx);
        dto.OutstandingExposure = claim.OutstandingExposure;
        dto.OutstandingExposureMyr = MoneyConverter.ToReporting(claim.OutstandingExposure, claim.Currency, fx);
        dto.Status = claim.Status.ToString();
        dto.Priority = claim.Priority.ToString();
        dto.CustomerId = claim.CustomerId;
        dto.CustomerName = claim.Customer?.FullName ?? string.Empty;
        dto.PolicyId = claim.PolicyId;
        dto.PolicyNumber = claim.Policy?.PolicyNumber ?? string.Empty;
        dto.AssignedOfficerId = claim.AssignedOfficerId;
        dto.AssignedOfficerName = claim.AssignedOfficer?.FullName;
        dto.CreatedAt = claim.CreatedAt;
        dto.UpdatedAt = claim.UpdatedAt;
        dto.AssignedAt = claim.AssignedAt;
        dto.IsOverdue = claim.Status.IsActive() && (now - claim.CreatedAt).TotalDays > ClaimStatusRules.OverdueAfterDays;
        dto.DaysOpen = Math.Max(0, (int)(now - claim.CreatedAt).TotalDays);
        return dto;
    }

    private static AssessmentDto ToAssessmentDto(ClaimAssessment assessment) => new()
    {
        Id = assessment.Id,
        AssessorName = assessment.AssessorName,
        AssessmentNotes = assessment.AssessmentNotes,
        RecommendedAmount = assessment.RecommendedAmount,
        Decision = assessment.Decision,
        CreatedAt = assessment.CreatedAt
    };

    private static PaymentDto ToPaymentDto(ClaimPayment payment, ExchangeRateOptions fx) => new()
    {
        Id = payment.Id,
        Amount = payment.Amount,
        Currency = payment.Currency,
        AmountMyr = MoneyConverter.ToReporting(payment.Amount, payment.Currency, fx),
        PaymentReference = payment.PaymentReference,
        PaymentMethod = payment.PaymentMethod,
        Notes = payment.Notes,
        RecordedByName = payment.RecordedByName,
        PaidAt = payment.PaidAt
    };

    private static ActivityDto ToActivityDto(ClaimActivity activity) => new()
    {
        Id = activity.Id,
        FromStatus = activity.FromStatus?.ToString(),
        ToStatus = activity.ToStatus?.ToString(),
        Action = activity.Action,
        Notes = activity.Notes,
        PerformedByName = activity.PerformedByName,
        CreatedAt = activity.CreatedAt
    };
}
