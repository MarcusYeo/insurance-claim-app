using System.Text.Json;

namespace Chubb.Contracts;

public static class ClaimEventTypes
{
    public const string ClaimSubmitted = "ClaimSubmitted";
    public const string ReserveChanged = "ReserveChanged";
    public const string ClaimApproved = "ClaimApproved";
    public const string ClaimRejected = "ClaimRejected";
    public const string PaymentMade = "PaymentMade";
    public const string ClaimSettled = "ClaimSettled";
}

/// <summary>
/// Self-contained financial snapshot for a claim. Consumers can apply events idempotently
/// and ignore snapshots older than the version they already projected.
/// </summary>
public sealed class ClaimEventPayload
{
    public Guid EventId { get; set; }
    public string EventType { get; set; } = string.Empty;
    public Guid ClaimId { get; set; }
    public string ClaimNumber { get; set; } = string.Empty;
    public int Version { get; set; }
    public string Market { get; set; } = string.Empty;
    public string ClaimType { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public string Currency { get; set; } = string.Empty;
    public decimal ClaimedAmount { get; set; }
    public decimal EstimatedReserve { get; set; }
    public decimal ApprovedAmount { get; set; }
    public decimal TotalPaid { get; set; }
    public decimal OutstandingExposure { get; set; }
    public DateTimeOffset OccurredAt { get; set; }
}

public static class ClaimEventJson
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true
    };
}
