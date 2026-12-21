using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Chubb.Claims.Api.Dtos;

namespace Chubb.Claims.Tests;

internal static class TestHelpers
{
    public const string CustomerEmail = "aisha.rahman@example.com";
    public const string CustomerPassword = "Customer@123";
    public const string OtherCustomerEmail = "minh.tran@example.com";
    public const string ThirdCustomerEmail = "maria.santos@example.com";
    public const string OfficerEmail = "daniel.lim@chubb.com";
    public const string OfficerPassword = "Officer@123";
    public const string SecondOfficerEmail = "priya.nair@chubb.com";
    public const string ManagerEmail = "sarah.tan@chubb.com";
    public const string ManagerPassword = "Manager@123";

    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static async Task<LoginResponse> LoginAsync(ApiFixture fixture, string email, string password)
    {
        using var client = fixture.Factory.CreateClient();
        var response = await client.PostAsJsonAsync("/api/v1/auth/login", new { email, password });
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<LoginResponse>(Json))!;
    }

    public static async Task<HttpClient> ClientAsync(ApiFixture fixture, string email, string password)
    {
        var login = await LoginAsync(fixture, email, password);
        return ClientWithToken(fixture, login.AccessToken);
    }

    public static HttpClient ClientWithToken(ApiFixture fixture, string token)
    {
        var client = fixture.Factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    public static async Task<HttpClient> CustomerClientAsync(ApiFixture fixture) =>
        await ClientAsync(fixture, CustomerEmail, CustomerPassword);

    public static async Task<HttpClient> OtherCustomerClientAsync(ApiFixture fixture) =>
        await ClientAsync(fixture, OtherCustomerEmail, CustomerPassword);

    public static async Task<HttpClient> OfficerClientAsync(ApiFixture fixture) =>
        await ClientAsync(fixture, OfficerEmail, OfficerPassword);

    public static async Task<HttpClient> SecondOfficerClientAsync(ApiFixture fixture) =>
        await ClientAsync(fixture, SecondOfficerEmail, OfficerPassword);

    public static async Task<HttpClient> ManagerClientAsync(ApiFixture fixture) =>
        await ClientAsync(fixture, ManagerEmail, ManagerPassword);

    public static async Task<PolicyDto[]> PoliciesAsync(HttpClient customerClient)
    {
        return (await customerClient.GetFromJsonAsync<PolicyDto[]>("/api/v1/policies/my", Json))!;
    }

    public static async Task<PolicyDto> ActivePolicyAsync(HttpClient customerClient, string policyType) =>
        (await PoliciesAsync(customerClient)).First(p => p.PolicyType == policyType && p.IsCurrentlyActive);

    public static async Task<CustomerClaimDetailDto> SubmitClaimAsync(
        HttpClient customerClient, PolicyDto policy, decimal amount, string? description = null, string? incidentDate = null)
    {
        var body = new
        {
            policyId = policy.Id,
            claimType = policy.PolicyType,
            incidentDate = incidentDate ?? DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-1)).ToString("yyyy-MM-dd"),
            description = description ?? "Automated test claim: damage occurred during a covered incident and is described in detail.",
            claimedAmount = amount
        };
        var response = await customerClient.PostAsJsonAsync("/api/v1/claims", body);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<CustomerClaimDetailDto>(Json))!;
    }

    public static async Task<ClaimDetailDto> GetStaffClaimAsync(HttpClient staffClient, Guid claimId)
    {
        return (await staffClient.GetFromJsonAsync<ClaimDetailDto>($"/api/v1/claims/{claimId}", Json))!;
    }

    public static async Task<JsonElement> JsonAsync(HttpResponseMessage response)
    {
        var document = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        return document.RootElement.Clone();
    }

    public static async Task<string> ProblemDetailAsync(HttpResponseMessage response)
    {
        var json = await JsonAsync(response);
        return json.TryGetProperty("detail", out var detail) ? detail.GetString() ?? string.Empty : string.Empty;
    }
}
