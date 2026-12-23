using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Chubb.Claims.Api.Data;
using Chubb.Claims.Api.Dtos;
using Chubb.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Chubb.Claims.Tests;

[Collection("api")]
public sealed class ClaimWorkflowTests(ApiFixture fixture)
{
    [Fact]
    public async Task Given_NewClaim_When_FullLifecycleRunsFromSubmissionToSettlement_Then_ReservesPaymentsAndOutboxAreUpdated()
    {
        using var customer = await TestHelpers.CustomerClientAsync(fixture);
        using var officer = await TestHelpers.OfficerClientAsync(fixture);
        using var manager = await TestHelpers.ManagerClientAsync(fixture);
        using var otherOfficer = await TestHelpers.SecondOfficerClientAsync(fixture);

        var policy = await TestHelpers.ActivePolicyAsync(customer, "MOTOR");
        var submitted = await TestHelpers.SubmitClaimAsync(customer, policy, 6_000m, "Full lifecycle test: collision damage to front bumper and headlamp.");
        var id = submitted.Id;

        // Pickup
        var pickupResponse = await officer.PostAsync($"/api/v1/claims/{id}/pickup", null);
        Assert.Equal(HttpStatusCode.OK, pickupResponse.StatusCode);
        var picked = (await pickupResponse.Content.ReadFromJsonAsync<ClaimDetailDto>(TestHelpers.Json))!;
        Assert.Equal("ASSIGNED", picked.Status);
        Assert.Equal("Daniel Lim", picked.AssignedOfficerName);

        var secondPickup = await otherOfficer.PostAsync($"/api/v1/claims/{id}/pickup", null);
        Assert.Equal(HttpStatusCode.Conflict, secondPickup.StatusCode);

        // Assess (save only)
        var assessResponse = await officer.PostAsJsonAsync($"/api/v1/claims/{id}/assess", new
        {
            assessmentNotes = "Coverage confirmed. Workshop estimate and photographs reviewed.",
            recommendedAmount = 5_000m,
            submitForApproval = false
        });
        Assert.Equal(HttpStatusCode.OK, assessResponse.StatusCode);
        var assessed = (await assessResponse.Content.ReadFromJsonAsync<ClaimDetailDto>(TestHelpers.Json))!;
        Assert.Equal("UNDER_ASSESSMENT", assessed.Status);
        Assert.Single(assessed.Assessments);

        // Reserve update
        var reserveResponse = await officer.PostAsJsonAsync($"/api/v1/claims/{id}/reserve", new
        {
            estimatedReserve = 5_000m,
            reason = "Reserve aligned with verified workshop estimate."
        });
        Assert.Equal(HttpStatusCode.OK, reserveResponse.StatusCode);
        var reserved = (await reserveResponse.Content.ReadFromJsonAsync<ClaimDetailDto>(TestHelpers.Json))!;
        Assert.Equal(5_000m, reserved.EstimatedReserve);
        Assert.Equal(5_000m, reserved.OutstandingExposure);
        Assert.Equal(2, reserved.Version);
        Assert.Single(reserved.ReserveHistory);

        // Submit for approval
        var approvalSubmitResponse = await officer.PostAsJsonAsync($"/api/v1/claims/{id}/assess", new
        {
            assessmentNotes = "Final recommendation submitted for approval.",
            recommendedAmount = 5_000m,
            submitForApproval = true
        });
        Assert.Equal(HttpStatusCode.OK, approvalSubmitResponse.StatusCode);
        var pendingApproval = (await approvalSubmitResponse.Content.ReadFromJsonAsync<ClaimDetailDto>(TestHelpers.Json))!;
        Assert.Equal("PENDING_APPROVAL", pendingApproval.Status);

        // Approve within delegated authority
        var approveResponse = await officer.PostAsJsonAsync($"/api/v1/claims/{id}/approve", new
        {
            approvedAmount = 5_000m,
            notes = "Approved within delegated authority."
        });
        Assert.Equal(HttpStatusCode.OK, approveResponse.StatusCode);
        var approved = (await approveResponse.Content.ReadFromJsonAsync<ClaimDetailDto>(TestHelpers.Json))!;
        Assert.Equal("APPROVED", approved.Status);
        Assert.Equal(5_000m, approved.ApprovedAmount);
        Assert.Equal(5_000m, approved.EstimatedReserve);
        Assert.Equal(3, approved.Version);

        // Begin settlement
        var settlementResponse = await officer.PostAsync($"/api/v1/claims/{id}/settlement", null);
        Assert.Equal(HttpStatusCode.OK, settlementResponse.StatusCode);
        var settlement = (await settlementResponse.Content.ReadFromJsonAsync<ClaimDetailDto>(TestHelpers.Json))!;
        Assert.Equal("SETTLEMENT", settlement.Status);

        // Payment restrictions: manager and non-assigned officer cannot record payments.
        var managerPayment = await manager.PostAsJsonAsync($"/api/v1/claims/{id}/payments", new
        {
            amount = 2_000m, paymentReference = $"PAY-MGR-{Guid.NewGuid():N}", paymentMethod = "Bank transfer"
        });
        Assert.Equal(HttpStatusCode.Forbidden, managerPayment.StatusCode);
        var otherOfficerPayment = await otherOfficer.PostAsJsonAsync($"/api/v1/claims/{id}/payments", new
        {
            amount = 2_000m, paymentReference = $"PAY-OTH-{Guid.NewGuid():N}", paymentMethod = "Bank transfer"
        });
        Assert.Equal(HttpStatusCode.Forbidden, otherOfficerPayment.StatusCode);

        // Partial payment
        var referenceA = $"PAY-{Guid.NewGuid():N}"[..20];
        var partialResponse = await officer.PostAsJsonAsync($"/api/v1/claims/{id}/payments", new
        {
            amount = 2_000m, paymentReference = referenceA, paymentMethod = "Bank transfer", notes = "First instalment"
        });
        Assert.Equal(HttpStatusCode.OK, partialResponse.StatusCode);
        var partial = (await partialResponse.Content.ReadFromJsonAsync<ClaimDetailDto>(TestHelpers.Json))!;
        Assert.Equal("PAID", partial.Status);
        Assert.Equal(2_000m, partial.TotalPaid);
        Assert.Equal(3_000m, partial.OutstandingExposure);
        Assert.Equal(4, partial.Version);

        // Overpayment rejected
        var overpayment = await officer.PostAsJsonAsync($"/api/v1/claims/{id}/payments", new
        {
            amount = 3_500m, paymentReference = $"PAY-{Guid.NewGuid():N}"[..20], paymentMethod = "Bank transfer"
        });
        Assert.Equal(HttpStatusCode.BadRequest, overpayment.StatusCode);
        Assert.Contains("remaining approved balance", await TestHelpers.ProblemDetailAsync(overpayment));

        // Duplicate reference rejected
        var duplicateReference = await officer.PostAsJsonAsync($"/api/v1/claims/{id}/payments", new
        {
            amount = 100m, paymentReference = referenceA, paymentMethod = "Bank transfer"
        });
        Assert.Equal(HttpStatusCode.Conflict, duplicateReference.StatusCode);

        // Final payment settles the claim
        var finalResponse = await officer.PostAsJsonAsync($"/api/v1/claims/{id}/payments", new
        {
            amount = 3_000m, paymentReference = $"PAY-{Guid.NewGuid():N}"[..20], paymentMethod = "Bank transfer", notes = "Final instalment"
        });
        Assert.Equal(HttpStatusCode.OK, finalResponse.StatusCode);
        var settled = (await finalResponse.Content.ReadFromJsonAsync<ClaimDetailDto>(TestHelpers.Json))!;
        Assert.Equal("SETTLED", settled.Status);
        Assert.Equal(5_000m, settled.TotalPaid);
        Assert.Equal(0m, settled.OutstandingExposure);
        Assert.NotNull(settled.SettledAt);
        Assert.Equal(6, settled.Version);
        Assert.Equal(2, settled.Payments.Count);
        Assert.Contains(settled.Activities, a => a.Action == "Claim settled" && a.FromStatus == "PAID" && a.ToStatus == "SETTLED");
        Assert.Contains(settled.Activities, a => a.Action == "Reserve updated");
        Assert.Contains(settled.Activities, a => a.Action == "Claim approved");
        Assert.Contains(settled.Activities, a => a.Action == "Claim picked up");

        // Outbox events: one per financial transition, strictly increasing versions, final snapshot settled.
        using var scope = fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ClaimsDbContext>();
        var outbox = await db.OutboxEvents.AsNoTracking().Where(e => e.AggregateId == id).OrderBy(e => e.Sequence).ToListAsync();
        Assert.Equal(new[]
        {
            ClaimEventTypes.ClaimSubmitted, ClaimEventTypes.ReserveChanged, ClaimEventTypes.ClaimApproved,
            ClaimEventTypes.PaymentMade, ClaimEventTypes.PaymentMade, ClaimEventTypes.ClaimSettled
        }, outbox.Select(e => e.EventType).ToArray());

        var payloads = outbox.Select(e => JsonSerializer.Deserialize<ClaimEventPayload>(e.Payload, ClaimEventJson.Options)!).ToList();
        Assert.Equal(new[] { 1, 2, 3, 4, 5, 6 }, payloads.Select(p => p.Version).ToArray());
        Assert.All(outbox, e => Assert.Null(e.PublishedAt));

        var partialPayload = payloads[3];
        Assert.Equal("PAID", partialPayload.Status);
        Assert.Equal(2_000m, partialPayload.TotalPaid);
        Assert.Equal(3_000m, partialPayload.OutstandingExposure);

        var paymentPayload = payloads[4];
        Assert.Equal("PAID", paymentPayload.Status);
        Assert.Equal(5_000m, paymentPayload.TotalPaid);
        Assert.Equal(0m, paymentPayload.OutstandingExposure);

        var settledPayload = payloads[5];
        Assert.Equal("SETTLED", settledPayload.Status);
        Assert.Equal(5_000m, settledPayload.EstimatedReserve);
        Assert.Equal(5_000m, settledPayload.TotalPaid);
        Assert.Equal(0m, settledPayload.OutstandingExposure);

        // Customer view exposes settlement/payment information but never internal reserve or exposure fields.
        var rawCustomerJson = await customer.GetStringAsync($"/api/v1/claims/{id}");
        Assert.DoesNotContain("estimatedReserve", rawCustomerJson, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("outstandingExposure", rawCustomerJson, StringComparison.OrdinalIgnoreCase);
        var customerView = JsonSerializer.Deserialize<CustomerClaimDetailDto>(rawCustomerJson, TestHelpers.Json)!;
        Assert.Equal("SETTLED", customerView.Status);
        Assert.Equal(5_000m, customerView.TotalPaid);
        Assert.Equal(2, customerView.Payments.Count);
        Assert.Equal(5_000m, customerView.ApprovedAmount);
    }

    [Fact]
    public async Task Given_OfficerApprovalAboveDelegatedLimit_When_OfficerApproves_Then_Returns403_And_ManagerApprovalSucceeds()
    {
        using var customer = await TestHelpers.CustomerClientAsync(fixture);
        using var manager = await TestHelpers.ManagerClientAsync(fixture);
        var priyaLogin = await TestHelpers.LoginAsync(fixture, TestHelpers.SecondOfficerEmail, TestHelpers.OfficerPassword);
        using var priya = TestHelpers.ClientWithToken(fixture, priyaLogin.AccessToken);
        var priyaId = priyaLogin.User.OfficerId!.Value;

        var policy = await TestHelpers.ActivePolicyAsync(customer, "MOTOR");
        var claim = await TestHelpers.SubmitClaimAsync(customer, policy, 30_000m, "High-value collision claim requiring escalation above the officer limit.");
        var id = claim.Id;

        var assignResponse = await manager.PostAsJsonAsync($"/api/v1/claims/{id}/assign", new { officerId = priyaId, notes = "Assign to Priya for assessment." });
        Assert.Equal(HttpStatusCode.OK, assignResponse.StatusCode);
        var assigned = (await assignResponse.Content.ReadFromJsonAsync<ClaimDetailDto>(TestHelpers.Json))!;
        Assert.Equal("ASSIGNED", assigned.Status);
        Assert.Equal("Priya Nair", assigned.AssignedOfficerName);

        var assessResponse = await priya.PostAsJsonAsync($"/api/v1/claims/{id}/assess", new
        {
            assessmentNotes = "Repair estimate verified. Recommended settlement exceeds delegated authority.",
            recommendedAmount = 30_000m,
            submitForApproval = true
        });
        Assert.Equal(HttpStatusCode.OK, assessResponse.StatusCode);

        var reserveResponse = await priya.PostAsJsonAsync($"/api/v1/claims/{id}/reserve", new
        {
            estimatedReserve = 30_000m, reason = "Reserve aligned with recommended settlement."
        });
        Assert.Equal(HttpStatusCode.OK, reserveResponse.StatusCode);

        var officerApproval = await priya.PostAsJsonAsync($"/api/v1/claims/{id}/approve", new
        {
            approvedAmount = 30_000m, notes = "Attempting approval above authority."
        });
        Assert.Equal(HttpStatusCode.Forbidden, officerApproval.StatusCode);
        Assert.Contains("exceeds your delegated authority", await TestHelpers.ProblemDetailAsync(officerApproval));

        var managerApproval = await manager.PostAsJsonAsync($"/api/v1/claims/{id}/approve", new
        {
            approvedAmount = 30_000m, notes = "Approved by Claims Manager."
        });
        Assert.Equal(HttpStatusCode.OK, managerApproval.StatusCode);
        var approved = (await managerApproval.Content.ReadFromJsonAsync<ClaimDetailDto>(TestHelpers.Json))!;
        Assert.Equal("APPROVED", approved.Status);
        Assert.Equal(30_000m, approved.ApprovedAmount);
        Assert.Equal(30_000m, approved.EstimatedReserve);
        Assert.NotNull(approved.ApprovedByUserId);
    }

    [Fact]
    public async Task Given_AssessedClaim_When_OfficerRejects_Then_ReserveAndExposureClear()
    {
        using var customer = await TestHelpers.CustomerClientAsync(fixture);
        using var officer = await TestHelpers.OfficerClientAsync(fixture);
        var policy = await TestHelpers.ActivePolicyAsync(customer, "MOTOR");
        var claim = await TestHelpers.SubmitClaimAsync(customer, policy, 4_000m, "Claim that will be assessed and rejected after review.");
        var id = claim.Id;

        await officer.PostAsync($"/api/v1/claims/{id}/pickup", null);
        await officer.PostAsJsonAsync($"/api/v1/claims/{id}/assess", new
        {
            assessmentNotes = "Reviewed the policy wording and incident circumstances.",
            recommendedAmount = 3_000m,
            submitForApproval = false
        });
        var reserveResponse = await officer.PostAsJsonAsync($"/api/v1/claims/{id}/reserve", new
        {
            estimatedReserve = 3_000m, reason = "Provisional reserve before coverage decision."
        });
        Assert.Equal(HttpStatusCode.OK, reserveResponse.StatusCode);

        var rejectResponse = await officer.PostAsJsonAsync($"/api/v1/claims/{id}/reject", new
        {
            reason = "The incident falls outside the covered perils in the policy wording."
        });
        Assert.Equal(HttpStatusCode.OK, rejectResponse.StatusCode);
        var rejected = (await rejectResponse.Content.ReadFromJsonAsync<ClaimDetailDto>(TestHelpers.Json))!;
        Assert.Equal("REJECTED", rejected.Status);
        Assert.Equal(0m, rejected.EstimatedReserve);
        Assert.Equal(0m, rejected.ApprovedAmount);
        Assert.Equal(0m, rejected.OutstandingExposure);
        Assert.NotNull(rejected.RejectedAt);
        Assert.Contains("outside the covered perils", rejected.RejectionReason);

        using var scope = fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ClaimsDbContext>();
        var lastOutbox = await db.OutboxEvents.AsNoTracking().Where(e => e.AggregateId == id).OrderBy(e => e.Sequence).LastAsync();
        Assert.Equal(ClaimEventTypes.ClaimRejected, lastOutbox.EventType);
        var payload = JsonSerializer.Deserialize<ClaimEventPayload>(lastOutbox.Payload, ClaimEventJson.Options)!;
        Assert.Equal("REJECTED", payload.Status);
        Assert.Equal(0m, payload.EstimatedReserve);
        Assert.Equal(0m, payload.OutstandingExposure);

        var reserveAfterRejection = await officer.PostAsJsonAsync($"/api/v1/claims/{id}/reserve", new
        {
            estimatedReserve = 1_000m, reason = "Should not be permitted after rejection."
        });
        Assert.Equal(HttpStatusCode.Conflict, reserveAfterRejection.StatusCode);
    }

    [Fact]
    public async Task Given_UnassignedClaim_When_ManagerAssignsAndReassigns_Then_AssignmentChanges_And_OfficerAssignIsForbidden()
    {
        using var customer = await TestHelpers.CustomerClientAsync(fixture);
        using var manager = await TestHelpers.ManagerClientAsync(fixture);
        using var daniel = await TestHelpers.OfficerClientAsync(fixture);
        var priyaLogin = await TestHelpers.LoginAsync(fixture, TestHelpers.SecondOfficerEmail, TestHelpers.OfficerPassword);
        using var priya = TestHelpers.ClientWithToken(fixture, priyaLogin.AccessToken);
        var danielLogin = await TestHelpers.LoginAsync(fixture, TestHelpers.OfficerEmail, TestHelpers.OfficerPassword);

        var policy = await TestHelpers.ActivePolicyAsync(customer, "MOTOR");
        var claim = await TestHelpers.SubmitClaimAsync(customer, policy, 2_500m, "Assignment test claim for manager reassignment checks.");
        var id = claim.Id;

        var officerAssign = await daniel.PostAsJsonAsync($"/api/v1/claims/{id}/assign", new { officerId = priyaLogin.User.OfficerId });
        Assert.Equal(HttpStatusCode.Forbidden, officerAssign.StatusCode);

        var assignResponse = await manager.PostAsJsonAsync($"/api/v1/claims/{id}/assign", new { officerId = danielLogin.User.OfficerId, notes = "Initial assignment." });
        Assert.Equal(HttpStatusCode.OK, assignResponse.StatusCode);
        var assigned = (await assignResponse.Content.ReadFromJsonAsync<ClaimDetailDto>(TestHelpers.Json))!;
        Assert.Equal("ASSIGNED", assigned.Status);
        Assert.Equal("Daniel Lim", assigned.AssignedOfficerName);
        Assert.Contains(assigned.Activities, a => a.Action == "Claim assigned");

        var reassignResponse = await manager.PostAsJsonAsync($"/api/v1/claims/{id}/assign", new { officerId = priyaLogin.User.OfficerId, notes = "Rebalancing workload." });
        Assert.Equal(HttpStatusCode.OK, reassignResponse.StatusCode);
        var reassigned = (await reassignResponse.Content.ReadFromJsonAsync<ClaimDetailDto>(TestHelpers.Json))!;
        Assert.Equal("ASSIGNED", reassigned.Status);
        Assert.Equal("Priya Nair", reassigned.AssignedOfficerName);
        Assert.Contains(reassigned.Activities, a => a.Action == "Claim reassigned" && a.Notes!.Contains("Daniel Lim") && a.Notes.Contains("Priya Nair"));

        var sameOfficer = await manager.PostAsJsonAsync($"/api/v1/claims/{id}/assign", new { officerId = priyaLogin.User.OfficerId });
        Assert.Equal(HttpStatusCode.Conflict, sameOfficer.StatusCode);

        var previousOfficerAccess = await daniel.GetAsync($"/api/v1/claims/{id}");
        Assert.Equal(HttpStatusCode.Forbidden, previousOfficerAccess.StatusCode);
        var newOfficerAccess = await priya.GetAsync($"/api/v1/claims/{id}");
        Assert.Equal(HttpStatusCode.OK, newOfficerAccess.StatusCode);

        var workload = await manager.GetFromJsonAsync<ManagerWorkloadDto>("/api/v1/manager/workload", TestHelpers.Json);
        Assert.NotNull(workload);
        Assert.Contains(workload!.Officers, o => o.OfficerName == "Priya Nair" && o.ActiveClaims > 0);
    }

    [Fact]
    public async Task Given_ClaimUnderAssessment_When_InformationIsRequestedAndCustomerResponds_Then_AssessmentResumes()
    {
        using var customer = await TestHelpers.CustomerClientAsync(fixture);
        using var officer = await TestHelpers.OfficerClientAsync(fixture);
        using var manager = await TestHelpers.ManagerClientAsync(fixture);
        var policy = await TestHelpers.ActivePolicyAsync(customer, "PROPERTY");
        var claim = await TestHelpers.SubmitClaimAsync(customer, policy, 8_000m, "Property damage claim requiring additional documents from the customer.");
        var id = claim.Id;

        await officer.PostAsync($"/api/v1/claims/{id}/pickup", null);
        await officer.PostAsJsonAsync($"/api/v1/claims/{id}/assess", new
        {
            assessmentNotes = "Initial review complete; awaiting supporting documents.", recommendedAmount = 6_000m, submitForApproval = false
        });

        var earlyResponse = await customer.PostAsJsonAsync($"/api/v1/claims/{id}/additional-information", new { message = "Responding before any request was made." });
        Assert.Equal(HttpStatusCode.Conflict, earlyResponse.StatusCode);

        var managerRequest = await manager.PostAsJsonAsync($"/api/v1/claims/{id}/request-information", new { message = "Managers cannot request information from customers." });
        Assert.Equal(HttpStatusCode.Forbidden, managerRequest.StatusCode);

        var requestResponse = await officer.PostAsJsonAsync($"/api/v1/claims/{id}/request-information", new { message = "Please upload the repair quotation and photographs of the damaged ceiling." });
        Assert.Equal(HttpStatusCode.OK, requestResponse.StatusCode);
        var pendingInfo = (await requestResponse.Content.ReadFromJsonAsync<ClaimDetailDto>(TestHelpers.Json))!;
        Assert.Equal("PENDING_INFORMATION", pendingInfo.Status);
        Assert.Contains("repair quotation", pendingInfo.InfoRequestMessage);

        var blockedAssessment = await officer.PostAsJsonAsync($"/api/v1/claims/{id}/assess", new
        {
            assessmentNotes = "Should not be allowed while awaiting customer information.", recommendedAmount = 6_000m, submitForApproval = false
        });
        Assert.Equal(HttpStatusCode.Conflict, blockedAssessment.StatusCode);

        var response = await customer.PostAsJsonAsync($"/api/v1/claims/{id}/additional-information", new
        {
            message = "Repair quotation and photographs have been uploaded to the claim file."
        });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var customerResponded = (await response.Content.ReadFromJsonAsync<CustomerClaimDetailDto>(TestHelpers.Json))!;
        Assert.Equal("CUSTOMER_RESPONDS", customerResponded.Status);
        Assert.NotNull(customerResponded.CustomerRespondedAt);
        Assert.Contains("uploaded", customerResponded.CustomerResponseMessage);

        var resumed = await officer.PostAsJsonAsync($"/api/v1/claims/{id}/assess", new
        {
            assessmentNotes = "Reviewed uploaded quotation and photographs; assessment resumed.", recommendedAmount = 6_000m, submitForApproval = false
        });
        Assert.Equal(HttpStatusCode.OK, resumed.StatusCode);
        var resumedClaim = (await resumed.Content.ReadFromJsonAsync<ClaimDetailDto>(TestHelpers.Json))!;
        Assert.Equal("UNDER_ASSESSMENT", resumedClaim.Status);
        Assert.Contains(resumedClaim.Activities, a => a.Action == "Assessment resumed");
    }
}
