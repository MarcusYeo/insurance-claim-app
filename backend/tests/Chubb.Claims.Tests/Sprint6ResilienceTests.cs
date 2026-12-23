using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using Chubb.Claims.Api.Common;
using Chubb.Claims.Api.Data;
using Chubb.Claims.Api.Dtos;
using Chubb.Contracts;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Chubb.Claims.Tests;

[Collection("api")]
public sealed class Sprint6ResilienceTests(ApiFixture fixture)
{
    [Fact]
    public async Task Given_ConcurrentOfficers_When_PickingUpSameClaim_Then_ExactlyOneWins()
    {
        using var customer = await TestHelpers.CustomerClientAsync(fixture);
        using var manager = await TestHelpers.ManagerClientAsync(fixture);
        using var daniel = await TestHelpers.OfficerClientAsync(fixture);
        using var priya = await TestHelpers.SecondOfficerClientAsync(fixture);
        using var kenji = await TestHelpers.ClientAsync(fixture, "kenji.sato@chubb.com", TestHelpers.OfficerPassword);
        var policy = await TestHelpers.ActivePolicyAsync(customer, "MOTOR");

        for (var i = 0; i < 3; i++)
        {
            var claim = await TestHelpers.SubmitClaimAsync(customer, policy, 2_000m,
                $"Concurrent pickup iteration {i + 1}: only one officer may acquire the claim.");

            var responses = await Task.WhenAll(
                daniel.PostAsync($"/api/v1/claims/{claim.Id}/pickup", null),
                priya.PostAsync($"/api/v1/claims/{claim.Id}/pickup", null),
                kenji.PostAsync($"/api/v1/claims/{claim.Id}/pickup", null));

            Assert.Equal(1, responses.Count(r => r.StatusCode == HttpStatusCode.OK));
            Assert.Equal(2, responses.Count(r => r.StatusCode == HttpStatusCode.Conflict));

            var staffView = await TestHelpers.GetStaffClaimAsync(manager, claim.Id);
            Assert.Equal("ASSIGNED", staffView.Status);
            Assert.NotNull(staffView.AssignedOfficerId);
            var pickupActivities = staffView.Activities.Count(a => a.Action == "Claim picked up");
            Assert.Equal(1, pickupActivities);
        }
    }

    [Fact]
    public async Task Given_ConcurrentPayments_When_Submitted_Then_ClaimIsNotOverpaidAndNoDuplicateRowsExist()
    {
        using var customer = await TestHelpers.CustomerClientAsync(fixture);
        using var setupOfficer = await TestHelpers.OfficerClientAsync(fixture);
        using var officerA = await TestHelpers.OfficerClientAsync(fixture);
        using var officerB = await TestHelpers.OfficerClientAsync(fixture);
        using var manager = await TestHelpers.ManagerClientAsync(fixture);
        var policy = await TestHelpers.ActivePolicyAsync(customer, "MOTOR");

        for (var i = 0; i < 3; i++)
        {
            var approved = await TestSupport.CreateApprovedClaimAsync(fixture, customer, setupOfficer, policy, 5_000m, 5_000m,
                $"Concurrent payment iteration {i + 1}: two 3,000 payments must not overpay a 5,000 claim.");
            var refA = $"PAY-A-{Guid.NewGuid():N}"[..20];
            var refB = $"PAY-B-{Guid.NewGuid():N}"[..20];

            var responses = await Task.WhenAll(
                officerA.PostAsJsonAsync($"/api/v1/claims/{approved.Id}/payments", new { amount = 3_000m, paymentReference = refA }),
                officerB.PostAsJsonAsync($"/api/v1/claims/{approved.Id}/payments", new { amount = 3_000m, paymentReference = refB }));

            Assert.Equal(1, responses.Count(r => r.StatusCode == HttpStatusCode.OK));
            Assert.Equal(1, responses.Count(r => r.StatusCode is HttpStatusCode.Conflict or HttpStatusCode.BadRequest));

            var finalView = await TestHelpers.GetStaffClaimAsync(manager, approved.Id);
            Assert.Equal(3_000m, finalView.TotalPaid);
            Assert.Single(finalView.Payments);
            Assert.True(finalView.Payments.Sum(p => p.Amount) <= finalView.EstimatedReserve);
            Assert.Equal("PAID", finalView.Status);
            Assert.Equal(2_000m, finalView.OutstandingExposure);

            using var scope = fixture.Factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ClaimsDbContext>();
            var paymentEvents = await db.OutboxEvents.AsNoTracking()
                .Where(e => e.AggregateId == approved.Id && e.EventType == ClaimEventTypes.PaymentMade).ToListAsync();
            Assert.Single(paymentEvents);
            Assert.DoesNotContain(await db.ClaimPayments.AsNoTracking().Where(p => p.ClaimId == approved.Id).ToListAsync(),
                p => p.Amount == 0m);
        }
    }

    [Fact]
    public async Task Given_ConcurrentDuplicatePaymentReference_When_Submitted_Then_Returns409Not500()
    {
        using var customer = await TestHelpers.CustomerClientAsync(fixture);
        using var setupOfficer = await TestHelpers.OfficerClientAsync(fixture);
        using var officerA = await TestHelpers.OfficerClientAsync(fixture);
        using var officerB = await TestHelpers.OfficerClientAsync(fixture);
        using var manager = await TestHelpers.ManagerClientAsync(fixture);
        var policy = await TestHelpers.ActivePolicyAsync(customer, "MOTOR");
        var approved = await TestSupport.CreateApprovedClaimAsync(fixture, customer, setupOfficer, policy, 4_000m, 4_000m,
            "Concurrent duplicate payment reference scenario.");
        var sharedReference = $"PAY-SAME-{Guid.NewGuid():N}"[..20];

        var responses = await Task.WhenAll(
            officerA.PostAsJsonAsync($"/api/v1/claims/{approved.Id}/payments", new { amount = 1_000m, paymentReference = sharedReference }),
            officerB.PostAsJsonAsync($"/api/v1/claims/{approved.Id}/payments", new { amount = 1_000m, paymentReference = sharedReference }));

        Assert.Equal(1, responses.Count(r => r.StatusCode == HttpStatusCode.OK));
        Assert.Equal(1, responses.Count(r => r.StatusCode == HttpStatusCode.Conflict));
        Assert.DoesNotContain(responses, r => r.StatusCode == HttpStatusCode.InternalServerError);

        var finalView = await TestHelpers.GetStaffClaimAsync(manager, approved.Id);
        Assert.Single(finalView.Payments);
        Assert.Equal(1_000m, finalView.TotalPaid);
    }

    [Fact]
    public async Task Given_ConcurrentApprovals_When_Submitted_Then_OnlyOneApprovalAndOneOutboxEventAreCreated()
    {
        using var customer = await TestHelpers.CustomerClientAsync(fixture);
        using var officer = await TestHelpers.OfficerClientAsync(fixture);
        using var officerA = await TestHelpers.OfficerClientAsync(fixture);
        using var manager = await TestHelpers.ManagerClientAsync(fixture);
        var policy = await TestHelpers.ActivePolicyAsync(customer, "MOTOR");

        for (var i = 0; i < 3; i++)
        {
            var claim = await TestHelpers.SubmitClaimAsync(customer, policy, 4_000m,
                $"Concurrent approval iteration {i + 1}: only one approval may succeed.");
            await TestSupport.PickupAsync(officer, claim.Id);
            await TestSupport.AssessAsync(officer, claim.Id, "Assessment submitted for concurrent approval.", 3_000m, submitForApproval: true);

            var responses = await Task.WhenAll(
                officerA.PostAsJsonAsync($"/api/v1/claims/{claim.Id}/approve", new { approvedAmount = 3_000m }),
                manager.PostAsJsonAsync($"/api/v1/claims/{claim.Id}/approve", new { approvedAmount = 3_000m }));

            Assert.Equal(1, responses.Count(r => r.StatusCode == HttpStatusCode.OK));
            Assert.Equal(1, responses.Count(r => r.StatusCode == HttpStatusCode.Conflict));

            var finalView = await TestHelpers.GetStaffClaimAsync(manager, claim.Id);
            Assert.Equal("APPROVED", finalView.Status);
            Assert.Equal(3_000m, finalView.ApprovedAmount);
            Assert.Equal(3_000m, finalView.EstimatedReserve);

            using var scope = fixture.Factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ClaimsDbContext>();
            var approvalEvents = await db.OutboxEvents.AsNoTracking()
                .Where(e => e.AggregateId == claim.Id && e.EventType == ClaimEventTypes.ClaimApproved).ToListAsync();
            Assert.Single(approvalEvents);
            var reserveEvents = await db.OutboxEvents.AsNoTracking()
                .Where(e => e.AggregateId == claim.Id && e.EventType == ClaimEventTypes.ReserveChanged).ToListAsync();
            Assert.Empty(reserveEvents);
        }
    }

    [Fact]
    public async Task Given_ConcurrentReserveUpdates_When_Submitted_Then_HistoryAndOutboxRemainConsistent()
    {
        using var customer = await TestHelpers.CustomerClientAsync(fixture);
        using var setupOfficer = await TestHelpers.OfficerClientAsync(fixture);
        using var officer = await TestHelpers.OfficerClientAsync(fixture);
        using var manager = await TestHelpers.ManagerClientAsync(fixture);
        var policy = await TestHelpers.ActivePolicyAsync(customer, "MOTOR");

        for (var i = 0; i < 3; i++)
        {
            var claim = await TestHelpers.SubmitClaimAsync(customer, policy, 5_000m,
                $"Concurrent reserve iteration {i + 1}: competing reserve updates must not lose history.");
            await TestSupport.PickupAsync(setupOfficer, claim.Id);

            var responses = await Task.WhenAll(
                officer.PostAsJsonAsync($"/api/v1/claims/{claim.Id}/reserve", new { estimatedReserve = 4_000m, reason = "Officer reserve proposal." }),
                manager.PostAsJsonAsync($"/api/v1/claims/{claim.Id}/reserve", new { estimatedReserve = 3_000m, reason = "Manager reserve proposal." }));

            var successes = responses.Count(r => r.StatusCode == HttpStatusCode.OK);
            Assert.InRange(successes, 1, 2);
            Assert.Equal(responses.Length - successes, responses.Count(r => r.StatusCode == HttpStatusCode.Conflict));

            var finalView = await TestHelpers.GetStaffClaimAsync(manager, claim.Id);
            Assert.Equal(successes, finalView.ReserveHistory.Count);
            Assert.Contains(finalView.EstimatedReserve, new[] { 3_000m, 4_000m });

            using var scope = fixture.Factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ClaimsDbContext>();
            var reserveEvents = await db.OutboxEvents.AsNoTracking()
                .Where(e => e.AggregateId == claim.Id && e.EventType == ClaimEventTypes.ReserveChanged)
                .OrderBy(e => e.Sequence).ToListAsync();
            Assert.Equal(successes, reserveEvents.Count);
            var payloads = reserveEvents.Select(e => System.Text.Json.JsonSerializer.Deserialize<ClaimEventPayload>(e.Payload, ClaimEventJson.Options)!).ToList();
            Assert.Equal(successes, payloads.Select(p => p.Version).Distinct().Count());
            Assert.Equal(finalView.EstimatedReserve, payloads[^1].EstimatedReserve);
            Assert.Equal(finalView.EstimatedReserve, payloads[^1].OutstandingExposure);
        }
    }

    [Fact]
    public async Task Given_ConcurrentSubmissions_When_Completed_Then_ClaimNumbersAreUniqueAndPaginationIsStable()
    {
        using var customer = await TestHelpers.CustomerClientAsync(fixture);
        using var manager = await TestHelpers.ManagerClientAsync(fixture);
        var policy = await TestHelpers.ActivePolicyAsync(customer, "MOTOR");
        var batchTag = $"BATCH-{Guid.NewGuid():N}"[..16];
        var stopwatch = Stopwatch.StartNew();

        var tasks = Enumerable.Range(0, 10).Select(i => customer.PostAsJsonAsync("/api/v1/claims", new
        {
            policyId = policy.Id,
            claimType = "MOTOR",
            incidentDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-1)).ToString("yyyy-MM-dd"),
            description = $"{batchTag} concurrent submission {i} for pagination and uniqueness verification.",
            claimedAmount = 500m + i
        })).ToArray();

        var responses = await Task.WhenAll(tasks);
        stopwatch.Stop();
        Assert.All(responses, r => Assert.Equal(HttpStatusCode.Created, r.StatusCode));
        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(30), $"Concurrent submissions took {stopwatch.Elapsed}.");

        var created = new List<CustomerClaimDetailDto>();
        foreach (var response in responses)
        {
            created.Add((await response.Content.ReadFromJsonAsync<CustomerClaimDetailDto>(TestHelpers.Json))!);
        }

        Assert.Equal(10, created.Select(c => c.Id).Distinct().Count());
        Assert.Equal(10, created.Select(c => c.ClaimNumber).Distinct().Count());
        Assert.All(created, c => Assert.StartsWith("CLM-", c.ClaimNumber));

        var collected = new List<ClaimSummaryDto>();
        for (var page = 1; page <= 10; page++)
        {
            var result = await manager.GetFromJsonAsync<PagedResult<ClaimSummaryDto>>(
                $"/api/v1/manager/claims?search={Uri.EscapeDataString(batchTag)}&page={page}&pageSize=3", TestHelpers.Json);
            Assert.NotNull(result);
            Assert.Equal(10, result!.TotalCount);
            Assert.Equal(4, result.TotalPages);
            if (result.Items.Count == 0) break;
            collected.AddRange(result.Items);
        }

        Assert.Equal(10, collected.Count);
        Assert.Equal(10, collected.Select(c => c.Id).Distinct().Count());
        Assert.All(collected, c => Assert.Contains(batchTag, c.Description));
    }

    [Fact]
    public async Task Given_InvalidOrOutOfRangePagination_When_ListsAreQueried_Then_PageAndSizeAreNormalisedAndEmptyItemsReturned()
    {
        using var manager = await TestHelpers.ManagerClientAsync(fixture);
        using var officer = await TestHelpers.OfficerClientAsync(fixture);

        var zero = await manager.GetFromJsonAsync<PagedResult<ClaimSummaryDto>>(
            "/api/v1/manager/claims?page=0&pageSize=0", TestHelpers.Json);
        Assert.Equal(1, zero!.Page);
        Assert.Equal(20, zero.PageSize);
        Assert.Equal(20, zero.Items.Count);

        var negative = await manager.GetFromJsonAsync<PagedResult<ClaimSummaryDto>>(
            "/api/v1/manager/claims?page=-5&pageSize=1000", TestHelpers.Json);
        Assert.Equal(1, negative!.Page);
        Assert.Equal(20, negative.PageSize);

        var outOfRange = await manager.GetFromJsonAsync<PagedResult<ClaimSummaryDto>>(
            "/api/v1/manager/claims?page=9999&pageSize=10", TestHelpers.Json);
        Assert.Equal(9999, outOfRange!.Page);
        Assert.Equal(10, outOfRange.PageSize);
        Assert.True(outOfRange.TotalCount > 0);
        Assert.Empty(outOfRange.Items);

        var queueZero = await officer.GetFromJsonAsync<PagedResult<ClaimSummaryDto>>(
            "/api/v1/claims/queue?page=0&pageSize=500", TestHelpers.Json);
        Assert.Equal(1, queueZero!.Page);
        Assert.Equal(20, queueZero.PageSize);
    }

    [Fact]
    public async Task Given_InvalidFiltersOrMalformedRequests_When_Called_Then_ProblemDetailsAreReturned()
    {
        using var manager = await TestHelpers.ManagerClientAsync(fixture);
        using var officer = await TestHelpers.OfficerClientAsync(fixture);
        using var anonymous = fixture.Factory.CreateClient();

        using var customer = await TestHelpers.CustomerClientAsync(fixture);
        foreach (var path in new[]
                 {
                     "/api/v1/manager/claims?status=NOT_A_STATUS",
                     "/api/v1/manager/claims?claimType=SPACESHIP",
                     "/api/v1/manager/claims?priority=URGENT",
                     "/api/v1/claims/queue?claimType=SPACESHIP",
                     "/api/v1/claims/assigned?priority=URGENT"
                 })
        {
            var client = path.StartsWith("/api/v1/manager") ? manager : officer;
            var response = await client.GetAsync(path);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
            Assert.Contains("Allowed values", await TestHelpers.ProblemDetailAsync(response));
        }

        var badDate = await manager.GetAsync("/api/v1/manager/claims?dateFrom=not-a-date");
        Assert.Equal(HttpStatusCode.BadRequest, badDate.StatusCode);
        Assert.Equal("application/problem+json", badDate.Content.Headers.ContentType?.MediaType);

        var malformedJson = await anonymous.PostAsync("/api/v1/auth/login",
            new StringContent("{", Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.BadRequest, malformedJson.StatusCode);
        Assert.Equal("application/problem+json", malformedJson.Content.Headers.ContentType?.MediaType);

        var policy = await TestHelpers.ActivePolicyAsync(customer, "MOTOR");
        var badEnum = await customer.PostAsJsonAsync("/api/v1/claims", new
        {
            policyId = policy.Id,
            claimType = "SPACESHIP",
            incidentDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-1)).ToString("yyyy-MM-dd"),
            description = "Submission with an unknown claim type must fail validation.",
            claimedAmount = 100m
        });
        Assert.Equal(HttpStatusCode.BadRequest, badEnum.StatusCode);
        Assert.Equal("application/problem+json", badEnum.Content.Headers.ContentType?.MediaType);

        var missingClaim = await manager.GetAsync($"/api/v1/claims/{Guid.NewGuid()}");
        Assert.Equal(HttpStatusCode.NotFound, missingClaim.StatusCode);
        Assert.Equal("application/problem+json", missingClaim.Content.Headers.ContentType?.MediaType);

        var invalidGuid = await manager.GetAsync("/api/v1/claims/not-a-guid");
        Assert.Equal(HttpStatusCode.NotFound, invalidGuid.StatusCode);

        var pickupMissing = await officer.PostAsync($"/api/v1/claims/{Guid.NewGuid()}/pickup", null);
        Assert.Equal(HttpStatusCode.NotFound, pickupMissing.StatusCode);
        Assert.Equal("application/problem+json", pickupMissing.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task Given_ProjectionDatabaseUnavailable_When_ExposureEndpointsAreCalled_Then_Returns503WhileClaimsApisRemainAvailable()
    {
        var managerLogin = await TestHelpers.LoginAsync(fixture, TestHelpers.ManagerEmail, TestHelpers.ManagerPassword);
        var badExposureConnection =
            "Host=127.0.0.1;Port=59999;Database=chubb_exposure;Username=chubb;Password=chubb_dev;Timeout=1;Command Timeout=1";
        using var factory = fixture.Factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ConnectionStrings:ExposureDb", badExposureConnection);
            builder.UseSetting("Outbox:Enabled", "false");
            builder.UseSetting("Database:SeedDemoData", "false");
        });
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", managerLogin.AccessToken);

        var exposureResponse = await client.GetAsync("/api/v1/manager/exposure");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, exposureResponse.StatusCode);
        Assert.Equal("application/problem+json", exposureResponse.Content.Headers.ContentType?.MediaType);
        Assert.Contains("temporarily unavailable", await TestHelpers.ProblemDetailAsync(exposureResponse));

        var historyResponse = await client.GetAsync("/api/v1/manager/exposure/history?days=7");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, historyResponse.StatusCode);
        Assert.Equal("application/problem+json", historyResponse.Content.Headers.ContentType?.MediaType);

        // Claims APIs remain available even while the projection database is down.
        var claimsResponse = await client.GetAsync("/api/v1/manager/claims?pageSize=1");
        Assert.Equal(HttpStatusCode.OK, claimsResponse.StatusCode);
    }

    [Fact]
    public async Task Given_AnonymousCaller_When_HealthAndSwaggerAreRequested_Then_TheyAreReachable()
    {
        using var anonymous = fixture.Factory.CreateClient();
        var health = await anonymous.GetAsync("/health");
        Assert.Equal(HttpStatusCode.OK, health.StatusCode);
        var swagger = await anonymous.GetAsync("/swagger/v1/swagger.json");
        Assert.Equal(HttpStatusCode.OK, swagger.StatusCode);
    }
}
