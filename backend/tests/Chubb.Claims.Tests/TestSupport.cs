using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Chubb.Claims.Api.Data;
using Chubb.Claims.Api.Dtos;
using Chubb.Contracts;
using Chubb.Exposure.Data;
using Chubb.Exposure.Worker;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Chubb.Claims.Tests;

internal static class TestSupport
{
    public const string JamesEmail = "james.wong@example.com";
    public const string CustomerPassword = "Customer@123";

    public static async Task<HttpClient> CustomerClientAsync(ApiFixture fixture, string email) =>
        await TestHelpers.ClientAsync(fixture, email, CustomerPassword);

    public static async Task<ClaimDetailDto> PickupAsync(HttpClient officer, Guid claimId)
    {
        var response = await officer.PostAsync($"/api/v1/claims/{claimId}/pickup", null);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<ClaimDetailDto>(TestHelpers.Json))!;
    }

    public static async Task<ClaimDetailDto> AssignAsync(
        HttpClient manager, Guid claimId, Guid officerId, string? notes = null)
    {
        var response = await manager.PostAsJsonAsync($"/api/v1/claims/{claimId}/assign", new { officerId, notes });
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<ClaimDetailDto>(TestHelpers.Json))!;
    }

    public static async Task<ClaimDetailDto> AssessAsync(
        HttpClient staff, Guid claimId, string notes, decimal? recommendedAmount, bool submitForApproval = false)
    {
        var response = await staff.PostAsJsonAsync($"/api/v1/claims/{claimId}/assess", new
        {
            assessmentNotes = notes,
            recommendedAmount,
            submitForApproval
        });
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<ClaimDetailDto>(TestHelpers.Json))!;
    }

    public static async Task<ClaimDetailDto> ReserveAsync(
        HttpClient staff, Guid claimId, decimal amount, string reason = "Reserve updated for test scenario.")
    {
        var response = await staff.PostAsJsonAsync($"/api/v1/claims/{claimId}/reserve", new
        {
            estimatedReserve = amount,
            reason
        });
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<ClaimDetailDto>(TestHelpers.Json))!;
    }

    public static async Task<ClaimDetailDto> ApproveAsync(
        HttpClient staff, Guid claimId, decimal? amount, string? notes = "Approved for test scenario.")
    {
        var response = await staff.PostAsJsonAsync($"/api/v1/claims/{claimId}/approve", new
        {
            approvedAmount = amount,
            notes
        });
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<ClaimDetailDto>(TestHelpers.Json))!;
    }

    public static async Task<ClaimDetailDto> PayAsync(
        HttpClient officer, Guid claimId, decimal amount, string reference, string? method = "Bank transfer")
    {
        var response = await officer.PostAsJsonAsync($"/api/v1/claims/{claimId}/payments", new
        {
            amount,
            paymentReference = reference,
            paymentMethod = method
        });
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<ClaimDetailDto>(TestHelpers.Json))!;
    }

    public static async Task<ClaimDetailDto> CreateApprovedClaimAsync(
        ApiFixture fixture, HttpClient customer, HttpClient approver, PolicyDto policy,
        decimal claimedAmount, decimal approvedAmount, string? description = null)
    {
        var claim = await TestHelpers.SubmitClaimAsync(customer, policy, claimedAmount,
            description ?? "Test claim prepared through assessment and approval for financial scenario.");
        await PickupAsync(approver, claim.Id);
        await AssessAsync(approver, claim.Id, "Coverage verified and recommended amount recorded.", approvedAmount, submitForApproval: true);
        return await ApproveAsync(approver, claim.Id, approvedAmount);
    }

    public static async Task<HttpResponseMessage> UploadAsync(
        HttpClient client, Guid claimId, string fileName, byte[] content,
        string contentType = "application/pdf", string? documentType = null)
    {
        using var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(content);
        file.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        form.Add(file, "File", fileName);
        if (documentType is not null)
        {
            form.Add(new StringContent(documentType), "DocumentType");
        }

        return await client.PostAsync($"/api/v1/claims/{claimId}/documents", form);
    }

    public static async Task<ClaimSummaryDto?> FindClaimAsync(HttpClient manager, string claimNumber)
    {
        var page = await manager.GetFromJsonAsync<Chubb.Claims.Api.Common.PagedResult<ClaimSummaryDto>>(
            $"/api/v1/manager/claims?search={Uri.EscapeDataString(claimNumber)}&pageSize=50", TestHelpers.Json);
        return page?.Items.FirstOrDefault(c => c.ClaimNumber == claimNumber) ?? page?.Items.FirstOrDefault();
    }

    public static ExposureDbContext CreateExposureDb(ApiFixture fixture) =>
        new(new DbContextOptionsBuilder<ExposureDbContext>().UseNpgsql(fixture.ExposureConnection).Options);

    /// <summary>
    /// Runs the real ExposureProcessor over the outbox rows for one claim, in sequence order.
    /// Used by integration tests to verify projection consistency without a live Kafka broker.
    /// </summary>
    public static async Task<List<ClaimEventPayload>> ProjectClaimEventsAsync(
        ApiFixture fixture, Guid claimId, bool markPublished = true)
    {
        using var scope = fixture.Factory.Services.CreateScope();
        var claimsDb = scope.ServiceProvider.GetRequiredService<ClaimsDbContext>();
        var exchangeRates = scope.ServiceProvider.GetRequiredService<IOptions<ExchangeRateOptions>>().Value;
        var events = await claimsDb.OutboxEvents
            .Where(e => e.AggregateId == claimId)
            .OrderBy(e => e.Sequence)
            .ToListAsync();

        var payloads = new List<ClaimEventPayload>();
        await using var exposureDb = CreateExposureDb(fixture);
        var processor = new ExposureProcessor(exposureDb, Options.Create(exchangeRates), TimeProvider.System,
            NullLogger<ExposureProcessor>.Instance);
        foreach (var outboxEvent in events)
        {
            var payload = JsonSerializer.Deserialize<ClaimEventPayload>(outboxEvent.Payload, ClaimEventJson.Options)!;
            payloads.Add(payload);
            await processor.ProcessAsync(payload, CancellationToken.None);
        }

        if (markPublished)
        {
            var publishedAt = DateTimeOffset.UtcNow;
            foreach (var outboxEvent in events.Where(e => e.PublishedAt is null))
            {
                outboxEvent.PublishedAt = publishedAt;
                outboxEvent.Attempts++;
            }

            await claimsDb.SaveChangesAsync();
        }

        return payloads;
    }

    /// <summary>
    /// Projects every currently pending outbox event. This is used by reconciliation tests to
    /// bring the projection database up to date with all claims created by earlier tests.
    /// </summary>
    public static async Task<int> SyncAllPendingProjectionAsync(ApiFixture fixture)
    {
        using var scope = fixture.Factory.Services.CreateScope();
        var claimsDb = scope.ServiceProvider.GetRequiredService<ClaimsDbContext>();
        var exchangeRates = scope.ServiceProvider.GetRequiredService<IOptions<ExchangeRateOptions>>().Value;
        var pending = await claimsDb.OutboxEvents
            .Where(e => e.PublishedAt == null)
            .OrderBy(e => e.Sequence)
            .ToListAsync();

        await using var exposureDb = CreateExposureDb(fixture);
        var processor = new ExposureProcessor(exposureDb, Options.Create(exchangeRates), TimeProvider.System,
            NullLogger<ExposureProcessor>.Instance);
        foreach (var outboxEvent in pending)
        {
            var payload = JsonSerializer.Deserialize<ClaimEventPayload>(outboxEvent.Payload, ClaimEventJson.Options)!;
            await processor.ProcessAsync(payload, CancellationToken.None);
        }

        var publishedAt = DateTimeOffset.UtcNow;
        foreach (var outboxEvent in pending)
        {
            outboxEvent.PublishedAt = publishedAt;
            outboxEvent.Attempts++;
        }

        await claimsDb.SaveChangesAsync();
        return pending.Count;
    }
}
