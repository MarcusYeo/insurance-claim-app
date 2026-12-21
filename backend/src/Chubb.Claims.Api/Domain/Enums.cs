namespace Chubb.Claims.Api.Domain;

public enum UserRole
{
    CUSTOMER,
    CLAIMS_OFFICER,
    CLAIMS_MANAGER
}

public enum PolicyType
{
    MOTOR,
    PROPERTY
}

public enum ClaimType
{
    MOTOR,
    PROPERTY
}

public enum ClaimPriority
{
    LOW,
    MEDIUM,
    HIGH,
    CRITICAL
}

public enum ClaimStatus
{
    SUBMITTED,
    NEW,
    ASSIGNED,
    UNDER_ASSESSMENT,
    PENDING_INFORMATION,
    CUSTOMER_RESPONDS,
    ASSESSED,
    PENDING_APPROVAL,
    APPROVED,
    REJECTED,
    SETTLEMENT,
    PAID,
    SETTLED
}

public static class ClaimStatusRules
{
    public const int OverdueAfterDays = 7;
    public const decimal HighValueThresholdMyr = 25_000m;

    public static bool IsTerminal(this ClaimStatus status) =>
        status is ClaimStatus.REJECTED or ClaimStatus.SETTLED;

    public static bool IsActive(this ClaimStatus status) => !status.IsTerminal();

    public static bool IsUnderAssessment(this ClaimStatus status) =>
        status is ClaimStatus.UNDER_ASSESSMENT or ClaimStatus.ASSESSED or ClaimStatus.CUSTOMER_RESPONDS;
}
