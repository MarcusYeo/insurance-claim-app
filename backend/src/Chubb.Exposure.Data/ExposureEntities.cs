namespace Chubb.Exposure.Data;

public sealed class ExposureRecord
{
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

    public decimal ClaimedAmountMyr { get; set; }
    public decimal EstimatedReserveMyr { get; set; }
    public decimal ApprovedAmountMyr { get; set; }
    public decimal TotalPaidMyr { get; set; }
    public decimal OutstandingExposureMyr { get; set; }

    public DateTimeOffset FirstEventAt { get; set; }
    public DateTimeOffset LastEventAt { get; set; }
    public DateTimeOffset LastProcessedAt { get; set; }
}

public sealed class ExposureHistoryRecord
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

    public DateTimeOffset OccurredAt { get; set; }
    public DateTimeOffset ProcessedAt { get; set; }
}

public sealed class ProcessedEvent
{
    public Guid EventId { get; set; }
    public Guid ClaimId { get; set; }
    public string EventType { get; set; } = string.Empty;
    public DateTimeOffset ProcessedAt { get; set; }
}
