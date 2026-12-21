namespace Chubb.Claims.Api.Domain;

public sealed class User
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Email { get; set; } = string.Empty;
    public string PasswordHash { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;
    public UserRole Role { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedAt { get; set; }

    public Customer? Customer { get; set; }
    public ClaimsOfficer? Officer { get; set; }
}

public sealed class Customer
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid UserId { get; set; }
    public User User { get; set; } = null!;
    public string FullName { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string Phone { get; set; } = string.Empty;
    public string Market { get; set; } = "MY";
    public DateTimeOffset CreatedAt { get; set; }

    public ICollection<Policy> Policies { get; set; } = new List<Policy>();
    public ICollection<Claim> Claims { get; set; } = new List<Claim>();
}

public sealed class ClaimsOfficer
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid UserId { get; set; }
    public User User { get; set; } = null!;
    public string FullName { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string Market { get; set; } = "APAC";
    public decimal ApprovalLimitMyr { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedAt { get; set; }

    public ICollection<Claim> AssignedClaims { get; set; } = new List<Claim>();
}

public sealed class Policy
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string PolicyNumber { get; set; } = string.Empty;
    public Guid CustomerId { get; set; }
    public Customer Customer { get; set; } = null!;
    public PolicyType PolicyType { get; set; }
    public string ProductName { get; set; } = string.Empty;
    public string Market { get; set; } = "MY";
    public string Currency { get; set; } = "MYR";
    public string RiskDescription { get; set; } = string.Empty;
    public decimal CoverageLimit { get; set; }
    public decimal Excess { get; set; }
    public DateOnly StartDate { get; set; }
    public DateOnly EndDate { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedAt { get; set; }

    public ICollection<Claim> Claims { get; set; } = new List<Claim>();

    public bool CoversIncidentOn(DateOnly incidentDate) =>
        IsActive && incidentDate >= StartDate && incidentDate <= EndDate;
}

public sealed class Claim
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string ClaimNumber { get; set; } = string.Empty;
    public Guid CustomerId { get; set; }
    public Customer Customer { get; set; } = null!;
    public Guid PolicyId { get; set; }
    public Policy Policy { get; set; } = null!;
    public ClaimType ClaimType { get; set; }
    public string Market { get; set; } = "MY";
    public string Currency { get; set; } = "MYR";
    public DateOnly IncidentDate { get; set; }
    public string Description { get; set; } = string.Empty;
    public decimal ClaimedAmount { get; set; }
    public decimal EstimatedReserve { get; set; }
    public decimal ApprovedAmount { get; set; }
    public decimal TotalPaid { get; set; }
    public ClaimStatus Status { get; set; } = ClaimStatus.SUBMITTED;
    public ClaimPriority Priority { get; set; } = ClaimPriority.MEDIUM;

    public Guid? AssignedOfficerId { get; set; }
    public ClaimsOfficer? AssignedOfficer { get; set; }
    public DateTimeOffset? AssignedAt { get; set; }

    public string? InfoRequestMessage { get; set; }
    public DateTimeOffset? InfoRequestedAt { get; set; }
    public string? CustomerResponseMessage { get; set; }
    public DateTimeOffset? CustomerRespondedAt { get; set; }

    public Guid? ApprovedByUserId { get; set; }
    public DateTimeOffset? ApprovedAt { get; set; }
    public DateTimeOffset? RejectedAt { get; set; }
    public string? RejectionReason { get; set; }
    public DateTimeOffset? SettledAt { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public int Version { get; set; } = 1;

    public ICollection<ClaimDocument> Documents { get; set; } = new List<ClaimDocument>();
    public ICollection<ClaimAssessment> Assessments { get; set; } = new List<ClaimAssessment>();
    public ICollection<ClaimPayment> Payments { get; set; } = new List<ClaimPayment>();
    public ICollection<ReserveHistory> ReserveHistory { get; set; } = new List<ReserveHistory>();
    public ICollection<ClaimActivity> Activities { get; set; } = new List<ClaimActivity>();

    public decimal OutstandingExposure => Math.Max(0m, EstimatedReserve - TotalPaid);
}

public sealed class ClaimDocument
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ClaimId { get; set; }
    public Claim Claim { get; set; } = null!;
    public string FileName { get; set; } = string.Empty;
    public string StoredName { get; set; } = string.Empty;
    public string ContentType { get; set; } = "application/octet-stream";
    public long FileSize { get; set; }
    public string DocumentType { get; set; } = "Supporting document";
    public Guid UploadedByUserId { get; set; }
    public string UploadedByName { get; set; } = string.Empty;
    public DateTimeOffset UploadedAt { get; set; }
}

public sealed class ClaimAssessment
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ClaimId { get; set; }
    public Claim Claim { get; set; } = null!;
    public Guid AssessorUserId { get; set; }
    public string AssessorName { get; set; } = string.Empty;
    public string AssessmentNotes { get; set; } = string.Empty;
    public decimal? RecommendedAmount { get; set; }
    public string Decision { get; set; } = "Assessment";
    public DateTimeOffset CreatedAt { get; set; }
}

public sealed class ClaimPayment
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ClaimId { get; set; }
    public Claim Claim { get; set; } = null!;
    public decimal Amount { get; set; }
    public string Currency { get; set; } = "MYR";
    public string PaymentReference { get; set; } = string.Empty;
    public string PaymentMethod { get; set; } = "Bank transfer";
    public string? Notes { get; set; }
    public Guid RecordedByUserId { get; set; }
    public string RecordedByName { get; set; } = string.Empty;
    public DateTimeOffset PaidAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

public sealed class ReserveHistory
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ClaimId { get; set; }
    public Claim Claim { get; set; } = null!;
    public decimal PreviousReserve { get; set; }
    public decimal NewReserve { get; set; }
    public string Reason { get; set; } = string.Empty;
    public Guid ChangedByUserId { get; set; }
    public string ChangedByName { get; set; } = string.Empty;
    public DateTimeOffset ChangedAt { get; set; }
}

public sealed class ClaimActivity
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ClaimId { get; set; }
    public Claim Claim { get; set; } = null!;
    public ClaimStatus? FromStatus { get; set; }
    public ClaimStatus? ToStatus { get; set; }
    public string Action { get; set; } = string.Empty;
    public string? Notes { get; set; }
    public Guid? PerformedByUserId { get; set; }
    public string PerformedByName { get; set; } = "System";
    public DateTimeOffset CreatedAt { get; set; }
}

public sealed class OutboxEvent
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public long Sequence { get; set; }
    public string EventType { get; set; } = string.Empty;
    public Guid AggregateId { get; set; }
    public string Payload { get; set; } = string.Empty;
    public DateTimeOffset OccurredAt { get; set; }
    public DateTimeOffset? PublishedAt { get; set; }
    public int Attempts { get; set; }
    public DateTimeOffset NextAttemptAt { get; set; }
    public string? LastError { get; set; }
}
