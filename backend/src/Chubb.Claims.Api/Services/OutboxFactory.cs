using System.Text.Json;
using Chubb.Claims.Api.Domain;
using Chubb.Contracts;

namespace Chubb.Claims.Api.Services;

public static class OutboxFactory
{
    public static OutboxEvent Create(Claim claim, string eventType, DateTimeOffset now, string? statusOverride = null)
    {
        var eventId = Guid.NewGuid();
        var payload = new ClaimEventPayload
        {
            EventId = eventId,
            EventType = eventType,
            ClaimId = claim.Id,
            ClaimNumber = claim.ClaimNumber,
            Version = claim.Version,
            Market = claim.Market,
            ClaimType = claim.ClaimType.ToString(),
            Status = statusOverride ?? claim.Status.ToString(),
            Currency = claim.Currency,
            ClaimedAmount = claim.ClaimedAmount,
            EstimatedReserve = claim.EstimatedReserve,
            ApprovedAmount = claim.ApprovedAmount,
            TotalPaid = claim.TotalPaid,
            OutstandingExposure = Math.Max(0m, claim.EstimatedReserve - claim.TotalPaid),
            OccurredAt = now
        };

        return new OutboxEvent
        {
            Id = eventId,
            EventType = eventType,
            AggregateId = claim.Id,
            Payload = JsonSerializer.Serialize(payload, ClaimEventJson.Options),
            OccurredAt = now,
            NextAttemptAt = now,
            Attempts = 0
        };
    }
}
