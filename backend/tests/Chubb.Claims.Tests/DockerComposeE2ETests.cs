using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit;

namespace Chubb.Claims.Tests;

/// <summary>
/// Full end-to-end validation against the real API, Worker, PostgreSQL and Kafka started by
/// docker-compose.e2e.yml. The test is opt-in: it is skipped unless CHUBB_E2E_BASE_URL points
/// at a running stack. Run it with scripts/run-e2e-docker.ps1.
/// </summary>
[Trait("Category", "E2E")]
public sealed class DockerComposeE2ETests
{
    [Fact]
    public async Task Given_DockerComposePostgresAndKafkaStack_When_FullClaimLifecycleRuns_Then_ExposureProjectionReachesSettledWithZeroExposure()
    {
        var baseUrl = Environment.GetEnvironmentVariable("CHUBB_E2E_BASE_URL");
        if (string.IsNullOrWhiteSpace(baseUrl))
        {
            Assert.Skip("Set CHUBB_E2E_BASE_URL (or run scripts/run-e2e-docker.ps1) to execute the Docker Compose end-to-end test.");
            return;
        }

        using var http = new HttpClient
        {
            BaseAddress = new Uri(baseUrl.TrimEnd('/') + "/"),
            Timeout = TimeSpan.FromSeconds(30)
        };

        var customerToken = await LoginAsync(http, "aisha.rahman@example.com", "Customer@123");
        var officerToken = await LoginAsync(http, "daniel.lim@chubb.com", "Officer@123");
        var managerToken = await LoginAsync(http, "sarah.tan@chubb.com", "Manager@123");

        // 1. Customer picks an active motor policy (Aisha's active motor policy is denominated in MYR).
        using var policies = await GetJsonAsync(http, customerToken, "api/v1/policies/my?type=MOTOR");
        var policy = policies.RootElement.EnumerateArray()
            .First(p => p.GetProperty("isCurrentlyActive").GetBoolean());
        var policyId = policy.GetProperty("id").GetString()!;
        Assert.Equal("MYR", policy.GetProperty("currency").GetString());

        var suffix = Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        var today = DateOnly.FromDateTime(DateTime.UtcNow);

        // 2. Submit claim -> NEW (v1, ClaimSubmitted outbox event).
        using var submitResponse = await SendAsync(http, HttpMethod.Post, customerToken, "api/v1/claims", new
        {
            policyId,
            claimType = "MOTOR",
            incidentDate = today.ToString("yyyy-MM-dd"),
            description = $"Docker Compose E2E claim {suffix}: rear-end collision with minor bumper damage.",
            claimedAmount = 4321.00m
        });
        Assert.Equal(HttpStatusCode.Created, submitResponse.StatusCode);
        using var submitted = JsonDocument.Parse(await submitResponse.Content.ReadAsStringAsync());
        var claimId = submitted.RootElement.GetProperty("id").GetString()!;
        Assert.Equal("NEW", submitted.RootElement.GetProperty("status").GetString());

        // 3. Officer picks up -> ASSIGNED.
        using var pickupResponse = await SendAsync(http, HttpMethod.Post, officerToken, $"api/v1/claims/{claimId}/pickup");
        Assert.Equal(HttpStatusCode.OK, pickupResponse.StatusCode);
        using var pickedUp = JsonDocument.Parse(await pickupResponse.Content.ReadAsStringAsync());
        Assert.Equal("ASSIGNED", pickedUp.RootElement.GetProperty("status").GetString());

        // 4. Officer assesses and submits for approval -> PENDING_APPROVAL.
        using var assessResponse = await SendAsync(http, HttpMethod.Post, officerToken, $"api/v1/claims/{claimId}/assess", new
        {
            assessmentNotes = "Docker Compose E2E assessment: damage is repairable; recommended amount is 4,000.00 MYR.",
            recommendedAmount = 4000.00m,
            submitForApproval = true
        });
        Assert.Equal(HttpStatusCode.OK, assessResponse.StatusCode);
        using var assessed = JsonDocument.Parse(await assessResponse.Content.ReadAsStringAsync());
        Assert.Equal("PENDING_APPROVAL", assessed.RootElement.GetProperty("status").GetString());

        // 5. Officer approves within delegated authority -> APPROVED (v2, ClaimApproved outbox event).
        using var approveResponse = await SendAsync(http, HttpMethod.Post, officerToken, $"api/v1/claims/{claimId}/approve", new
        {
            approvedAmount = 4000.00m,
            notes = "Docker Compose E2E approval within delegated authority."
        });
        Assert.Equal(HttpStatusCode.OK, approveResponse.StatusCode);
        using var approved = JsonDocument.Parse(await approveResponse.Content.ReadAsStringAsync());
        Assert.Equal("APPROVED", approved.RootElement.GetProperty("status").GetString());
        Assert.Equal(4000.00m, approved.RootElement.GetProperty("estimatedReserve").GetDecimal());
        Assert.Equal(2, approved.RootElement.GetProperty("version").GetInt32());

        // 6. Officer records the full payment -> SETTLED (v3 PaymentMade, v4 ClaimSettled outbox events).
        var paymentReference = $"E2E-{suffix}";
        using var paymentResponse = await SendAsync(http, HttpMethod.Post, officerToken, $"api/v1/claims/{claimId}/payments", new
        {
            amount = 4000.00m,
            paymentReference,
            paymentMethod = "Bank transfer",
            notes = "Docker Compose E2E full settlement."
        });
        Assert.Equal(HttpStatusCode.OK, paymentResponse.StatusCode);
        using var settled = JsonDocument.Parse(await paymentResponse.Content.ReadAsStringAsync());
        Assert.Equal("SETTLED", settled.RootElement.GetProperty("status").GetString());
        Assert.Equal(4000.00m, settled.RootElement.GetProperty("totalPaid").GetDecimal());
        Assert.Equal(0m, settled.RootElement.GetProperty("outstandingExposure").GetDecimal());
        Assert.Equal(4, settled.RootElement.GetProperty("version").GetInt32());

        // 7. Manager polls the exposure projection until the Worker has consumed all four events.
        var deadline = DateTime.UtcNow.AddSeconds(90);
        JsonElement? projectedClaim = null;
        while (DateTime.UtcNow < deadline)
        {
            using var exposureResponse = await SendAsync(http, HttpMethod.Get, managerToken, "api/v1/manager/exposure");
            Assert.Equal(HttpStatusCode.OK, exposureResponse.StatusCode);
            using var exposure = JsonDocument.Parse(await exposureResponse.Content.ReadAsStringAsync());
            foreach (var item in exposure.RootElement.GetProperty("byClaim").EnumerateArray())
            {
                if (item.GetProperty("claimId").GetString() == claimId)
                {
                    projectedClaim = item.Clone();
                    break;
                }
            }

            if (projectedClaim.HasValue && projectedClaim.Value.GetProperty("status").GetString() == "SETTLED")
            {
                break;
            }

            await Task.Delay(TimeSpan.FromSeconds(1));
        }

        Assert.True(projectedClaim.HasValue,
            "The claim was not projected into chubb_exposure within 90 seconds. Check that the Exposure Worker is running and Kafka is reachable.");
        Assert.Equal("SETTLED", projectedClaim!.Value.GetProperty("status").GetString());
        Assert.Equal(4000.00m, projectedClaim.Value.GetProperty("estimatedReserveMyr").GetDecimal());
        Assert.Equal(4000.00m, projectedClaim.Value.GetProperty("totalPaidMyr").GetDecimal());
        Assert.Equal(0m, projectedClaim.Value.GetProperty("outstandingExposureMyr").GetDecimal());
        Assert.Equal(4, projectedClaim.Value.GetProperty("version").GetInt32());

        // 8. Manager exposure history contains the four lifecycle events.
        using var historyResponse = await SendAsync(http, HttpMethod.Get, managerToken,
            $"api/v1/manager/exposure/history?claimId={claimId}&days=7&pageSize=50");
        Assert.Equal(HttpStatusCode.OK, historyResponse.StatusCode);
        using var history = JsonDocument.Parse(await historyResponse.Content.ReadAsStringAsync());
        var eventTypes = history.RootElement.GetProperty("events").GetProperty("items").EnumerateArray()
            .Select(item => item.GetProperty("eventType").GetString())
            .ToList();
        Assert.Contains("ClaimSubmitted", eventTypes);
        Assert.Contains("ClaimApproved", eventTypes);
        Assert.Contains("PaymentMade", eventTypes);
        Assert.Contains("ClaimSettled", eventTypes);

        // 9. Customer final view shows SETTLED and the payment reference without reserve/exposure fields.
        using var finalResponse = await SendAsync(http, HttpMethod.Get, customerToken, $"api/v1/claims/{claimId}");
        Assert.Equal(HttpStatusCode.OK, finalResponse.StatusCode);
        using var finalClaim = JsonDocument.Parse(await finalResponse.Content.ReadAsStringAsync());
        var finalRoot = finalClaim.RootElement;
        Assert.Equal("SETTLED", finalRoot.GetProperty("status").GetString());
        Assert.False(finalRoot.TryGetProperty("estimatedReserve", out _));
        Assert.False(finalRoot.TryGetProperty("outstandingExposure", out _));
        Assert.False(finalRoot.TryGetProperty("reserveHistory", out _));
        Assert.Contains(
            finalRoot.GetProperty("payments").EnumerateArray(),
            payment => payment.GetProperty("paymentReference").GetString() == paymentReference);
    }

    private static async Task<string> LoginAsync(HttpClient http, string email, string password)
    {
        using var response = await http.PostAsJsonAsync("api/v1/auth/login", new { email, password });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement.GetProperty("accessToken").GetString()!;
    }

    private static async Task<JsonDocument> GetJsonAsync(HttpClient http, string token, string path)
    {
        using var response = await SendAsync(http, HttpMethod.Get, token, path);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync());
    }

    private static async Task<HttpResponseMessage> SendAsync(HttpClient http, HttpMethod method, string token, string path, object? body = null)
    {
        using var request = new HttpRequestMessage(method, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        return await http.SendAsync(request);
    }
}
