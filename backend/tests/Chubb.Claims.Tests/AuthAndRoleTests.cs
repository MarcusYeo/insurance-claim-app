using System.Net;
using System.Net.Http.Json;
using Chubb.Claims.Api.Common;
using Chubb.Claims.Api.Dtos;

namespace Chubb.Claims.Tests;

[Collection("api")]
public sealed class AuthAndRoleTests(ApiFixture fixture)
{
    [Fact]
    public async Task Given_UnauthenticatedUser_When_AccessingProtectedApi_Then_Returns401()
    {
        using var client = fixture.Factory.CreateClient();
        foreach (var path in new[]
                 {
                     "/api/v1/claims/my", "/api/v1/claims/assigned", "/api/v1/claims/queue",
                     "/api/v1/manager/dashboard", "/api/v1/manager/exposure", "/api/v1/manager/exposure/history"
                 })
        {
            var response = await client.GetAsync(path);
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
            Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        }
    }

    [Theory]
    [InlineData(TestHelpers.CustomerEmail, TestHelpers.CustomerPassword, "CUSTOMER")]
    [InlineData(TestHelpers.OfficerEmail, TestHelpers.OfficerPassword, "CLAIMS_OFFICER")]
    [InlineData(TestHelpers.ManagerEmail, TestHelpers.ManagerPassword, "CLAIMS_MANAGER")]
    public async Task Given_ValidCredentials_When_LoggingIn_Then_ReturnsJwtAndProfile(string email, string password, string expectedRole)
    {
        var login = await TestHelpers.LoginAsync(fixture, email, password);
        Assert.False(string.IsNullOrWhiteSpace(login.AccessToken));
        Assert.Equal("Bearer", login.TokenType);
        Assert.Equal(expectedRole, login.User.Role);
        Assert.True(login.ExpiresAt > DateTimeOffset.UtcNow);

        using var client = TestHelpers.ClientWithToken(fixture, login.AccessToken);
        var me = await client.GetFromJsonAsync<AuthUserDto>("/api/v1/auth/me", TestHelpers.Json);
        Assert.NotNull(me);
        Assert.Equal(email, me!.Email);
        Assert.Equal(expectedRole, me.Role);
    }

    [Fact]
    public async Task Given_InvalidPassword_When_LoggingIn_Then_Returns401()
    {
        using var client = fixture.Factory.CreateClient();
        var response = await client.PostAsJsonAsync("/api/v1/auth/login", new { email = TestHelpers.CustomerEmail, password = "wrong-password" });
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Contains("Invalid email or password", await TestHelpers.ProblemDetailAsync(response));
    }

    [Fact]
    public async Task Given_TamperedJwt_When_AccessingProtectedApi_Then_Returns401()
    {
        var login = await TestHelpers.LoginAsync(fixture, TestHelpers.CustomerEmail, TestHelpers.CustomerPassword);
        using var client = TestHelpers.ClientWithToken(fixture, login.AccessToken + "tampered");
        var response = await client.GetAsync("/api/v1/claims/my");
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Given_Customer_When_AccessingOwnClaims_Then_Returns200()
    {
        using var customer = await TestHelpers.CustomerClientAsync(fixture);
        var myClaims = await customer.GetFromJsonAsync<PagedResult<CustomerClaimSummaryDto>>("/api/v1/claims/my?pageSize=50", TestHelpers.Json);
        Assert.NotNull(myClaims);
        Assert.True(myClaims!.TotalCount >= 3);
        Assert.All(myClaims.Items, claim => Assert.StartsWith("MY-", claim.PolicyNumber));

        var ownClaim = await customer.GetAsync($"/api/v1/claims/{myClaims.Items[0].Id}");
        Assert.Equal(HttpStatusCode.OK, ownClaim.StatusCode);
    }

    [Fact]
    public async Task Given_Customer_When_AccessingAnotherCustomersClaim_Then_Returns404()
    {
        using var otherCustomer = await TestHelpers.OtherCustomerClientAsync(fixture);
        var otherClaims = await otherCustomer.GetFromJsonAsync<PagedResult<CustomerClaimSummaryDto>>("/api/v1/claims/my", TestHelpers.Json);
        Assert.NotNull(otherClaims);
        var otherClaimId = otherClaims!.Items[0].Id;

        using var customer = await TestHelpers.CustomerClientAsync(fixture);
        var response = await customer.GetAsync($"/api/v1/claims/{otherClaimId}");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Given_ClaimsOfficer_When_AccessingAssignedClaims_Then_Returns200()
    {
        using var officer = await TestHelpers.OfficerClientAsync(fixture);
        var assigned = await officer.GetFromJsonAsync<PagedResult<ClaimSummaryDto>>("/api/v1/claims/assigned?pageSize=50", TestHelpers.Json);
        Assert.NotNull(assigned);
        Assert.True(assigned!.TotalCount >= 4);
        Assert.All(assigned.Items, claim => Assert.Equal("Daniel Lim", claim.AssignedOfficerName));

        var detail = await officer.GetAsync($"/api/v1/claims/{assigned.Items[0].Id}");
        Assert.Equal(HttpStatusCode.OK, detail.StatusCode);

        var queue = await officer.GetAsync("/api/v1/claims/queue");
        Assert.Equal(HttpStatusCode.OK, queue.StatusCode);
    }

    [Fact]
    public async Task Given_ClaimsOfficer_When_AccessingManagerDashboard_Then_Returns403()
    {
        using var officer = await TestHelpers.OfficerClientAsync(fixture);
        var response = await officer.GetAsync("/api/v1/manager/dashboard");
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task Given_ClaimsOfficer_When_AccessingExposureApi_Then_Returns403()
    {
        using var officer = await TestHelpers.OfficerClientAsync(fixture);
        var response = await officer.GetAsync("/api/v1/manager/exposure");
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Given_ClaimsOfficer_When_AccessingExposureHistory_Then_Returns403()
    {
        using var officer = await TestHelpers.OfficerClientAsync(fixture);
        var response = await officer.GetAsync("/api/v1/manager/exposure/history");
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Theory]
    [InlineData("/api/v1/manager/workload")]
    [InlineData("/api/v1/manager/performance")]
    [InlineData("/api/v1/manager/claims")]
    [InlineData("/api/v1/manager/officers")]
    public async Task Given_ClaimsOfficer_When_AccessingOtherManagerApis_Then_Returns403(string path)
    {
        using var officer = await TestHelpers.OfficerClientAsync(fixture);
        var response = await officer.GetAsync(path);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Given_ClaimsOfficer_When_AccessingAnotherOfficersClaim_Then_Returns403()
    {
        using var manager = await TestHelpers.ManagerClientAsync(fixture);
        var found = await manager.GetFromJsonAsync<PagedResult<ClaimSummaryDto>>("/api/v1/manager/claims?search=CLM-2026-0006", TestHelpers.Json);
        var claim = Assert.Single(found!.Items);

        using var daniel = await TestHelpers.OfficerClientAsync(fixture);
        var response = await daniel.GetAsync($"/api/v1/claims/{claim.Id}");
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Given_Customer_When_AccessingManagerApis_Then_Returns403()
    {
        using var customer = await TestHelpers.CustomerClientAsync(fixture);
        foreach (var path in new[]
                 {
                     "/api/v1/manager/dashboard", "/api/v1/manager/exposure", "/api/v1/manager/exposure/history",
                     "/api/v1/manager/workload", "/api/v1/manager/claims", "/api/v1/manager/performance"
                 })
        {
            var response = await customer.GetAsync(path);
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        }
    }

    [Fact]
    public async Task Given_ClaimsManager_When_AccessingManagerDashboard_Then_Returns200()
    {
        using var manager = await TestHelpers.ManagerClientAsync(fixture);
        var response = await manager.GetAsync("/api/v1/manager/dashboard");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var dashboard = await response.Content.ReadFromJsonAsync<ManagerDashboardDto>(TestHelpers.Json);
        Assert.NotNull(dashboard);
        Assert.True(dashboard!.TotalClaims >= 15);
        Assert.True(dashboard.TotalClaimedMyr > 0);
        Assert.Equal("MYR", dashboard.ReportingCurrency);
        Assert.NotEmpty(dashboard.ClaimsByStatus);
        Assert.Equal(6, dashboard.ClaimsByMarket.Count);
    }

    [Fact]
    public async Task Given_ClaimsManager_When_AccessingExposureApi_Then_Returns200()
    {
        using var manager = await TestHelpers.ManagerClientAsync(fixture);
        var response = await manager.GetAsync("/api/v1/manager/exposure");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var exposure = await response.Content.ReadFromJsonAsync<ExposureResponseDto>(TestHelpers.Json);
        Assert.NotNull(exposure);
        Assert.Equal("MYR", exposure!.ReportingCurrency);
        Assert.True(exposure.Summary.ClaimCount >= 15);
        Assert.True(exposure.Summary.OutstandingExposureMyr > 0);
        Assert.NotNull(exposure.Summary.LastUpdatedAt);
        Assert.Equal(6, exposure.ByMarket.Count);
        Assert.NotEmpty(exposure.ByClaimType);
        Assert.NotEmpty(exposure.ByStatus);
        Assert.NotEmpty(exposure.ByClaim);
    }

    [Fact]
    public async Task Given_ClaimsManager_When_AccessingTeamWorkload_Then_Returns200()
    {
        using var manager = await TestHelpers.ManagerClientAsync(fixture);
        var response = await manager.GetAsync("/api/v1/manager/workload");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var workload = await response.Content.ReadFromJsonAsync<ManagerWorkloadDto>(TestHelpers.Json);
        Assert.NotNull(workload);
        Assert.True(workload!.Officers.Count >= 3);
        Assert.True(workload.UnassignedNewClaims >= 3);
        Assert.True(workload.TotalActiveClaims > 0);
        Assert.Contains(workload.Officers, officer => officer.OfficerName == "Daniel Lim" && officer.ActiveClaims > 0);
    }

    [Fact]
    public async Task Given_ClaimsManager_When_AccessingAllManagerReadApis_Then_Returns200()
    {
        using var manager = await TestHelpers.ManagerClientAsync(fixture);
        foreach (var path in new[]
                 {
                     "/api/v1/manager/performance", "/api/v1/manager/claims?pageSize=5", "/api/v1/manager/officers",
                     "/api/v1/manager/exposure/history?days=14"
                 })
        {
            var response = await manager.GetAsync(path);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }
    }
}
