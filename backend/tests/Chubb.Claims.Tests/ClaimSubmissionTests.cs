using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Chubb.Claims.Api.Common;
using Chubb.Claims.Api.Data;
using Chubb.Claims.Api.Dtos;
using Chubb.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Chubb.Claims.Tests;

[Collection("api")]
public sealed class ClaimSubmissionTests(ApiFixture fixture)
{
    [Fact]
    public async Task Given_CustomerWithActiveMotorPolicy_When_SubmittingMotorClaim_Then_CreatesNewClaimAndOutboxEvent()
    {
        using var customer = await TestHelpers.CustomerClientAsync(fixture);
        var motor = await TestHelpers.ActivePolicyAsync(customer, "MOTOR");
        var claim = await TestHelpers.SubmitClaimAsync(customer, motor, 5_000m, "Windscreen shattered by road debris on the highway.");

        Assert.StartsWith("CLM-", claim.ClaimNumber);
        Assert.Equal("NEW", claim.Status);
        Assert.Equal("MOTOR", claim.ClaimType);
        Assert.Equal(motor.PolicyNumber, claim.PolicyNumber);
        Assert.Equal(5_000m, claim.ClaimedAmount);
        Assert.Equal(5_000m, claim.ClaimedAmountMyr);
        Assert.Contains(claim.Activities, a => a.Action == "Claim submitted" && a.ToStatus == "SUBMITTED");
        Assert.Contains(claim.Activities, a => a.Action == "Queued for triage" && a.FromStatus == "SUBMITTED" && a.ToStatus == "NEW");

        using var scope = fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ClaimsDbContext>();
        var outbox = await db.OutboxEvents.AsNoTracking().SingleAsync(e => e.AggregateId == claim.Id);
        Assert.Equal(ClaimEventTypes.ClaimSubmitted, outbox.EventType);
        Assert.Null(outbox.PublishedAt);
        var payload = JsonSerializer.Deserialize<ClaimEventPayload>(outbox.Payload, ClaimEventJson.Options)!;
        Assert.Equal(claim.Id, payload.ClaimId);
        Assert.Equal("NEW", payload.Status);
        Assert.Equal(0m, payload.EstimatedReserve);
        Assert.Equal(0m, payload.OutstandingExposure);

        var myClaims = await customer.GetFromJsonAsync<PagedResult<CustomerClaimSummaryDto>>("/api/v1/claims/my?pageSize=50", TestHelpers.Json);
        Assert.Contains(myClaims!.Items, c => c.Id == claim.Id);
    }

    [Fact]
    public async Task Given_CustomerWithActivePropertyPolicy_When_SubmittingPropertyClaim_Then_ClaimIsCreated()
    {
        using var customer = await TestHelpers.CustomerClientAsync(fixture);
        var property = await TestHelpers.ActivePolicyAsync(customer, "PROPERTY");
        var claim = await TestHelpers.SubmitClaimAsync(customer, property, 12_500m, "Kitchen fire damaged cabinets and ceiling; smoke spread to the living room.");

        Assert.Equal("NEW", claim.Status);
        Assert.Equal("PROPERTY", claim.ClaimType);
        Assert.Equal(property.PolicyNumber, claim.PolicyNumber);
        Assert.True(claim.ClaimedAmount == 12_500m);
    }

    [Fact]
    public async Task Given_Customer_When_SubmittingClaimAgainstAnotherCustomersPolicy_Then_Returns404()
    {
        using var otherCustomer = await TestHelpers.OtherCustomerClientAsync(fixture);
        var otherPolicy = await TestHelpers.ActivePolicyAsync(otherCustomer, "MOTOR");

        using var customer = await TestHelpers.CustomerClientAsync(fixture);
        var response = await customer.PostAsJsonAsync("/api/v1/claims", new
        {
            policyId = otherPolicy.Id,
            claimType = "MOTOR",
            incidentDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-1)).ToString("yyyy-MM-dd"),
            description = "Attempting to claim against a policy owned by another customer.",
            claimedAmount = 1_000m
        });

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Contains("does not belong to you", await TestHelpers.ProblemDetailAsync(response));
    }

    [Fact]
    public async Task Given_CustomerWithExpiredPolicy_When_SubmittingClaim_Then_Returns400()
    {
        using var customer = await TestHelpers.CustomerClientAsync(fixture);
        var expired = (await TestHelpers.PoliciesAsync(customer)).Single(p => p.Status == "EXPIRED");

        var response = await customer.PostAsJsonAsync("/api/v1/claims", new
        {
            policyId = expired.Id,
            claimType = expired.PolicyType,
            incidentDate = expired.EndDate,
            description = "Claim submitted against a policy whose coverage period has already ended.",
            claimedAmount = 1_000m
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("not active today", await TestHelpers.ProblemDetailAsync(response));
    }

    [Fact]
    public async Task Given_Customer_When_IncidentDateIsOutsideCoveragePeriod_Then_SubmissionReturns400()
    {
        using var customer = await TestHelpers.CustomerClientAsync(fixture);
        var motor = await TestHelpers.ActivePolicyAsync(customer, "MOTOR");

        var beforeCoverage = motor.StartDate.AddDays(-1).ToString("yyyy-MM-dd");
        var response = await customer.PostAsJsonAsync("/api/v1/claims", new
        {
            policyId = motor.Id,
            claimType = "MOTOR",
            incidentDate = beforeCoverage,
            description = "Incident occurred before the policy coverage period started.",
            claimedAmount = 1_000m
        });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("within the policy coverage period", await TestHelpers.ProblemDetailAsync(response));

        var future = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(1)).ToString("yyyy-MM-dd");
        var futureResponse = await customer.PostAsJsonAsync("/api/v1/claims", new
        {
            policyId = motor.Id,
            claimType = "MOTOR",
            incidentDate = future,
            description = "Incident date is in the future and must be rejected.",
            claimedAmount = 1_000m
        });
        Assert.Equal(HttpStatusCode.BadRequest, futureResponse.StatusCode);
    }

    [Fact]
    public async Task Given_Customer_When_ClaimTypeDoesNotMatchPolicyType_Then_Returns400()
    {
        using var customer = await TestHelpers.CustomerClientAsync(fixture);
        var motor = await TestHelpers.ActivePolicyAsync(customer, "MOTOR");

        var response = await customer.PostAsJsonAsync("/api/v1/claims", new
        {
            policyId = motor.Id,
            claimType = "PROPERTY",
            incidentDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-1)).ToString("yyyy-MM-dd"),
            description = "Property claim attempted against a motor policy.",
            claimedAmount = 1_000m
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("does not match", await TestHelpers.ProblemDetailAsync(response));
    }

    [Fact]
    public async Task Given_Customer_When_AmountOrDescriptionIsInvalid_Then_SubmissionReturns400()
    {
        using var customer = await TestHelpers.CustomerClientAsync(fixture);
        var motor = await TestHelpers.ActivePolicyAsync(customer, "MOTOR");
        var incidentDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-1)).ToString("yyyy-MM-dd");

        var zeroAmount = await customer.PostAsJsonAsync("/api/v1/claims", new
        {
            policyId = motor.Id, claimType = "MOTOR", incidentDate, description = "Valid length description for the claim.", claimedAmount = 0m
        });
        Assert.Equal(HttpStatusCode.BadRequest, zeroAmount.StatusCode);

        var shortDescription = await customer.PostAsJsonAsync("/api/v1/claims", new
        {
            policyId = motor.Id, claimType = "MOTOR", incidentDate, description = "short", claimedAmount = 100m
        });
        Assert.Equal(HttpStatusCode.BadRequest, shortDescription.StatusCode);

        var aboveLimit = await customer.PostAsJsonAsync("/api/v1/claims", new
        {
            policyId = motor.Id, claimType = "MOTOR", incidentDate, description = "Valid length description but above coverage limit.", claimedAmount = motor.CoverageLimit + 1
        });
        Assert.Equal(HttpStatusCode.BadRequest, aboveLimit.StatusCode);
        Assert.Contains("coverage limit", await TestHelpers.ProblemDetailAsync(aboveLimit));
    }

    [Fact]
    public async Task Given_ClaimsOfficer_When_SubmittingClaim_Then_Returns403()
    {
        using var officer = await TestHelpers.OfficerClientAsync(fixture);
        var response = await officer.PostAsJsonAsync("/api/v1/claims", new
        {
            policyId = Guid.NewGuid(), claimType = "MOTOR",
            incidentDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-1)).ToString("yyyy-MM-dd"),
            description = "Officers cannot submit claims on behalf of customers.", claimedAmount = 100m
        });
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }
}
