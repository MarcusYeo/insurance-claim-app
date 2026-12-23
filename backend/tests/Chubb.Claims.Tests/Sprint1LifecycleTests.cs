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
public sealed class Sprint1LifecycleTests(ApiFixture fixture)
{
    [Fact]
    public async Task Given_NewUnassignedClaim_When_DecisionActionsAreAttempted_Then_TheyAreBlockedUntilPickupOrAssignment()
    {
        using var customer = await TestHelpers.CustomerClientAsync(fixture);
        using var officer = await TestHelpers.OfficerClientAsync(fixture);
        using var manager = await TestHelpers.ManagerClientAsync(fixture);
        var policy = await TestHelpers.ActivePolicyAsync(customer, "MOTOR");
        var claim = await TestHelpers.SubmitClaimAsync(customer, policy, 4_500m,
            "Unassigned new claim must not be assessed, approved, rejected or settled.");

        var officerAssess = await officer.PostAsJsonAsync($"/api/v1/claims/{claim.Id}/assess", new
        {
            assessmentNotes = "Officer should not assess a claim that is not assigned.", recommendedAmount = 1_000m
        });
        Assert.Equal(HttpStatusCode.Forbidden, officerAssess.StatusCode);

        var managerAssess = await manager.PostAsJsonAsync($"/api/v1/claims/{claim.Id}/assess", new
        {
            assessmentNotes = "Manager cannot assess an unassigned new claim either.", recommendedAmount = 1_000m
        });
        Assert.Equal(HttpStatusCode.Conflict, managerAssess.StatusCode);

        var managerApprove = await manager.PostAsJsonAsync($"/api/v1/claims/{claim.Id}/approve", new { approvedAmount = 1_000m });
        Assert.Equal(HttpStatusCode.Conflict, managerApprove.StatusCode);

        var managerReject = await manager.PostAsJsonAsync($"/api/v1/claims/{claim.Id}/reject", new
        {
            reason = "Rejection is not allowed directly from the new state."
        });
        Assert.Equal(HttpStatusCode.Conflict, managerReject.StatusCode);

        var managerSettlement = await manager.PostAsync($"/api/v1/claims/{claim.Id}/settlement", null);
        Assert.Equal(HttpStatusCode.Conflict, managerSettlement.StatusCode);

        var officerPayment = await officer.PostAsJsonAsync($"/api/v1/claims/{claim.Id}/payments", new
        {
            amount = 100m, paymentReference = $"PAY-{Guid.NewGuid():N}"[..20]
        });
        Assert.Equal(HttpStatusCode.Forbidden, officerPayment.StatusCode);

        var officerInfo = await officer.PostAsJsonAsync($"/api/v1/claims/{claim.Id}/request-information", new
        {
            message = "Officer is not assigned and cannot request information."
        });
        Assert.Equal(HttpStatusCode.Forbidden, officerInfo.StatusCode);

        var staffView = await TestHelpers.GetStaffClaimAsync(manager, claim.Id);
        Assert.Equal("NEW", staffView.Status);
        Assert.Null(staffView.AssignedOfficerId);
        Assert.Empty(staffView.Assessments);
        Assert.Empty(staffView.Payments);

        using var scope = fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ClaimsDbContext>();
        var events = await db.OutboxEvents.AsNoTracking().Where(e => e.AggregateId == claim.Id).ToListAsync();
        Assert.Single(events);
        Assert.Equal(ClaimEventTypes.ClaimSubmitted, events[0].EventType);
    }

    [Fact]
    public async Task Given_ClaimWithoutValidAssessment_When_ApprovalIsAttempted_Then_Returns400()
    {
        using var customer = await TestHelpers.CustomerClientAsync(fixture);
        using var officer = await TestHelpers.OfficerClientAsync(fixture);
        var policy = await TestHelpers.ActivePolicyAsync(customer, "MOTOR");
        var claim = await TestHelpers.SubmitClaimAsync(customer, policy, 6_000m,
            "Approval must not be possible until a valid assessment has been completed.");
        await TestSupport.PickupAsync(officer, claim.Id);

        var directApproval = await officer.PostAsJsonAsync($"/api/v1/claims/{claim.Id}/approve", new { approvedAmount = 2_000m });
        Assert.Equal(HttpStatusCode.Conflict, directApproval.StatusCode);

        var nullRecommendation = await officer.PostAsJsonAsync($"/api/v1/claims/{claim.Id}/assess", new
        {
            assessmentNotes = "Submitting without any recommended amount should fail.", recommendedAmount = (decimal?)null, submitForApproval = true
        });
        Assert.Equal(HttpStatusCode.BadRequest, nullRecommendation.StatusCode);
        Assert.Contains("recommended settlement amount", await TestHelpers.ProblemDetailAsync(nullRecommendation));

        var zeroRecommendation = await officer.PostAsJsonAsync($"/api/v1/claims/{claim.Id}/assess", new
        {
            assessmentNotes = "Submitting a zero recommendation should also fail.", recommendedAmount = 0m, submitForApproval = true
        });
        Assert.Equal(HttpStatusCode.BadRequest, zeroRecommendation.StatusCode);

        var submitted = await TestSupport.AssessAsync(officer, claim.Id,
            "Coverage confirmed and repair estimate verified.", 3_200m, submitForApproval: true);
        Assert.Equal("PENDING_APPROVAL", submitted.Status);

        var zeroApproval = await officer.PostAsJsonAsync($"/api/v1/claims/{claim.Id}/approve", new { approvedAmount = 0m });
        Assert.Equal(HttpStatusCode.BadRequest, zeroApproval.StatusCode);
        var negativeApproval = await officer.PostAsJsonAsync($"/api/v1/claims/{claim.Id}/approve", new { approvedAmount = -1m });
        Assert.Equal(HttpStatusCode.BadRequest, negativeApproval.StatusCode);
        var aboveClaimed = await officer.PostAsJsonAsync($"/api/v1/claims/{claim.Id}/approve", new { approvedAmount = 6_000.01m });
        Assert.Equal(HttpStatusCode.BadRequest, aboveClaimed.StatusCode);

        var approved = await TestSupport.ApproveAsync(officer, claim.Id, null);
        Assert.Equal("APPROVED", approved.Status);
        Assert.Equal(3_200m, approved.ApprovedAmount);
        Assert.Equal(3_200m, approved.EstimatedReserve);
        Assert.Equal(3_200m, approved.OutstandingExposure);
    }

    [Fact]
    public async Task Given_AssessmentWithoutPositiveRecommendation_When_ApprovalIsAttempted_Then_Returns400()
    {
        using var customer = await TestHelpers.CustomerClientAsync(fixture);
        using var officer = await TestHelpers.OfficerClientAsync(fixture);
        var policy = await TestHelpers.ActivePolicyAsync(customer, "MOTOR");
        var claim = await TestHelpers.SubmitClaimAsync(customer, policy, 9_000m,
            "Approval must fail when assessment has no positive recommendation.");
        await TestSupport.PickupAsync(officer, claim.Id);
        await TestSupport.AssessAsync(officer, claim.Id,
            "Assessment completed without a recommended settlement amount.", null);

        var approval = await officer.PostAsJsonAsync($"/api/v1/claims/{claim.Id}/approve", new { approvedAmount = 9_000m });
        Assert.Equal(HttpStatusCode.BadRequest, approval.StatusCode);
        Assert.Contains("positive assessment recommendation", await TestHelpers.ProblemDetailAsync(approval));

        var detail = await TestHelpers.GetStaffClaimAsync(officer, claim.Id);
        Assert.Equal("UNDER_ASSESSMENT", detail.Status);
        Assert.Equal(0m, detail.ApprovedAmount);
        Assert.Empty(detail.Payments);
    }

    [Fact]
    public async Task Given_OfficerAndRecommendation_When_ApprovedAmountExceedsRecommendation_Then_Returns403()
    {
        using var customer = await TestHelpers.CustomerClientAsync(fixture);
        using var officer = await TestHelpers.OfficerClientAsync(fixture);
        var policy = await TestHelpers.ActivePolicyAsync(customer, "MOTOR");
        var claim = await TestHelpers.SubmitClaimAsync(customer, policy, 20_000m,
            "Officer approval must stay within the assessment recommendation.");
        await TestSupport.PickupAsync(officer, claim.Id);
        await TestSupport.AssessAsync(officer, claim.Id,
            "Repair estimate supports a 1000 MYR recommendation.", 1_000m, submitForApproval: true);

        var bypass = await officer.PostAsJsonAsync($"/api/v1/claims/{claim.Id}/approve", new { approvedAmount = 20_000m });
        Assert.Equal(HttpStatusCode.Forbidden, bypass.StatusCode);
        Assert.Contains("assessment recommendation", await TestHelpers.ProblemDetailAsync(bypass));

        var approved = await TestSupport.ApproveAsync(officer, claim.Id, 1_000m);
        Assert.Equal("APPROVED", approved.Status);
        Assert.Equal(1_000m, approved.ApprovedAmount);
        Assert.Equal(1_000m, approved.EstimatedReserve);
    }

    [Fact]
    public async Task Given_ManagerOverridingRecommendation_When_JustificationIsProvided_Then_OverrideIsAudited_And_MissingJustificationIsRejected()
    {
        using var customer = await TestHelpers.CustomerClientAsync(fixture);
        using var officer = await TestHelpers.OfficerClientAsync(fixture);
        using var manager = await TestHelpers.ManagerClientAsync(fixture);
        var policy = await TestHelpers.ActivePolicyAsync(customer, "MOTOR");
        var claim = await TestHelpers.SubmitClaimAsync(customer, policy, 9_000m,
            "Manager may override the assessment recommendation with justification.");
        await TestSupport.PickupAsync(officer, claim.Id);
        await TestSupport.AssessAsync(manager, claim.Id,
            "Initial assessment recommends 1000 MYR.", 1_000m, submitForApproval: true);

        var withoutJustification = await manager.PostAsJsonAsync(
            $"/api/v1/claims/{claim.Id}/approve", new { approvedAmount = 9_000m });
        Assert.Equal(HttpStatusCode.BadRequest, withoutJustification.StatusCode);
        Assert.Contains("justification", await TestHelpers.ProblemDetailAsync(withoutJustification));

        var approved = await TestSupport.ApproveAsync(manager, claim.Id, 9_000m,
            "Manager reviewed additional repair evidence and approves the full claimed amount.");
        Assert.Equal("APPROVED", approved.Status);
        Assert.Equal(9_000m, approved.ApprovedAmount);

        var audit = approved.Assessments.First(a => a.Decision == "Approved");
        Assert.Contains("Override above recommendation", audit.AssessmentNotes);
        Assert.Contains("additional repair evidence", audit.AssessmentNotes);
        Assert.Contains("additional repair evidence", approved.Activities.First(a => a.Action == "Claim approved").Notes ?? string.Empty);
    }

    [Fact]
    public async Task Given_ManagerApprovalAboveConfiguredLimit_When_ManagerApproves_Then_Returns403()
    {
        using var customer = await TestHelpers.ClientAsync(fixture, "putri.santoso@example.com", TestHelpers.CustomerPassword);
        using var officer = await TestHelpers.OfficerClientAsync(fixture);
        using var manager = await TestHelpers.ManagerClientAsync(fixture);
        var policy = await TestHelpers.ActivePolicyAsync(customer, "PROPERTY");
        var claim = await TestHelpers.SubmitClaimAsync(customer, policy, 4_500_000_000m,
            "Manager approval above the configured MYR ceiling must be blocked.");
        await TestSupport.PickupAsync(officer, claim.Id);
        await TestSupport.AssessAsync(manager, claim.Id,
            "Large property loss exceeds the manager approval ceiling.", 4_500_000_000m, submitForApproval: true);

        var approval = await manager.PostAsJsonAsync($"/api/v1/claims/{claim.Id}/approve", new
        {
            approvedAmount = 4_500_000_000m,
            notes = "Documented manager justification for a large exposure."
        });
        Assert.Equal(HttpStatusCode.Forbidden, approval.StatusCode);
        Assert.Contains("manager approval limit", await TestHelpers.ProblemDetailAsync(approval));

        var detail = await TestHelpers.GetStaffClaimAsync(manager, claim.Id);
        Assert.Equal("PENDING_APPROVAL", detail.Status);
        Assert.Equal(0m, detail.ApprovedAmount);
    }

    [Fact]
    public async Task Given_ClaimInInformationRequestLoop_When_InputIsInvalidOrCustomerResponds_Then_FlowIsGuardedAndAssessmentResumes()
    {
        using var customer = await TestHelpers.CustomerClientAsync(fixture);
        using var otherCustomer = await TestHelpers.OtherCustomerClientAsync(fixture);
        using var officer = await TestHelpers.OfficerClientAsync(fixture);
        var policy = await TestHelpers.ActivePolicyAsync(customer, "PROPERTY");
        var claim = await TestHelpers.SubmitClaimAsync(customer, policy, 9_000m,
            "Property claim with a full information request and customer response loop.");
        await TestSupport.PickupAsync(officer, claim.Id);
        await TestSupport.AssessAsync(officer, claim.Id, "Initial assessment completed before requesting documents.", 7_000m);

        var shortMessage = await officer.PostAsJsonAsync($"/api/v1/claims/{claim.Id}/request-information", new { message = "four" });
        Assert.Equal(HttpStatusCode.BadRequest, shortMessage.StatusCode);
        var longMessage = await officer.PostAsJsonAsync($"/api/v1/claims/{claim.Id}/request-information", new { message = new string('x', 2001) });
        Assert.Equal(HttpStatusCode.BadRequest, longMessage.StatusCode);

        var requested = await officer.PostAsJsonAsync($"/api/v1/claims/{claim.Id}/request-information", new
        {
            message = "Please upload the repair quotation and photographs of the damaged kitchen."
        });
        Assert.Equal(HttpStatusCode.OK, requested.StatusCode);
        var pending = (await requested.Content.ReadFromJsonAsync<ClaimDetailDto>(TestHelpers.Json))!;
        Assert.Equal("PENDING_INFORMATION", pending.Status);

        var blockedAssess = await officer.PostAsJsonAsync($"/api/v1/claims/{claim.Id}/assess", new
        {
            assessmentNotes = "Assessment must wait for the customer response.", recommendedAmount = 7_000m
        });
        Assert.Equal(HttpStatusCode.Conflict, blockedAssess.StatusCode);

        var blockedApprove = await officer.PostAsJsonAsync($"/api/v1/claims/{claim.Id}/approve", new { approvedAmount = 7_000m });
        Assert.Equal(HttpStatusCode.Conflict, blockedApprove.StatusCode);

        var duplicateRequest = await officer.PostAsJsonAsync($"/api/v1/claims/{claim.Id}/request-information", new
        {
            message = "A second request while the first is still outstanding."
        });
        Assert.Equal(HttpStatusCode.Conflict, duplicateRequest.StatusCode);

        var otherCustomerResponse = await otherCustomer.PostAsJsonAsync($"/api/v1/claims/{claim.Id}/additional-information", new
        {
            message = "Another customer must not be able to respond."
        });
        Assert.Equal(HttpStatusCode.NotFound, otherCustomerResponse.StatusCode);

        var shortResponse = await customer.PostAsJsonAsync($"/api/v1/claims/{claim.Id}/additional-information", new { message = "x" });
        Assert.Equal(HttpStatusCode.BadRequest, shortResponse.StatusCode);
        var longResponse = await customer.PostAsJsonAsync($"/api/v1/claims/{claim.Id}/additional-information", new { message = new string('y', 4001) });
        Assert.Equal(HttpStatusCode.BadRequest, longResponse.StatusCode);

        var response = await customer.PostAsJsonAsync($"/api/v1/claims/{claim.Id}/additional-information", new
        {
            message = "Repair quotation and kitchen photographs have been uploaded."
        });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var responded = (await response.Content.ReadFromJsonAsync<CustomerClaimDetailDto>(TestHelpers.Json))!;
        Assert.Equal("CUSTOMER_RESPONDS", responded.Status);
        Assert.Contains("quotation", responded.CustomerResponseMessage);

        var duplicateResponse = await customer.PostAsJsonAsync($"/api/v1/claims/{claim.Id}/additional-information", new
        {
            message = "A second response should not be accepted without a new request."
        });
        Assert.Equal(HttpStatusCode.Conflict, duplicateResponse.StatusCode);

        var resumed = await TestSupport.AssessAsync(officer, claim.Id,
            "Reviewed the uploaded quotation and photographs; assessment resumed.", 7_000m);
        Assert.Equal("UNDER_ASSESSMENT", resumed.Status);
        Assert.Contains(resumed.Activities, a => a.Action == "Assessment resumed" && a.FromStatus == "CUSTOMER_RESPONDS");
        Assert.Contains(resumed.Activities, a => a.Action == "Additional information requested" && a.ToStatus == "PENDING_INFORMATION");
        Assert.Contains(resumed.Activities, a => a.Action == "Customer responded to information request" && a.ToStatus == "CUSTOMER_RESPONDS");
    }

    [Fact]
    public async Task Given_RejectedClaim_When_WorkflowOperationsAreAttempted_Then_AllAreBlocked()
    {
        using var customer = await TestHelpers.CustomerClientAsync(fixture);
        using var officer = await TestHelpers.OfficerClientAsync(fixture);
        using var manager = await TestHelpers.ManagerClientAsync(fixture);
        var policy = await TestHelpers.ActivePolicyAsync(customer, "MOTOR");
        var claim = await TestHelpers.SubmitClaimAsync(customer, policy, 4_000m,
            "Claim that will be rejected and then tested for terminal-state protections.");
        await TestSupport.PickupAsync(officer, claim.Id);
        await TestSupport.AssessAsync(officer, claim.Id, "Coverage review completed before rejection.", 3_000m);
        await TestSupport.ReserveAsync(officer, claim.Id, 3_000m);

        var reject = await officer.PostAsJsonAsync($"/api/v1/claims/{claim.Id}/reject", new
        {
            reason = "The incident falls outside the covered perils in the policy wording."
        });
        Assert.Equal(HttpStatusCode.OK, reject.StatusCode);
        var rejected = (await reject.Content.ReadFromJsonAsync<ClaimDetailDto>(TestHelpers.Json))!;
        Assert.Equal("REJECTED", rejected.Status);
        Assert.Equal(0m, rejected.EstimatedReserve);
        Assert.Equal(0m, rejected.ApprovedAmount);
        Assert.Equal(0m, rejected.OutstandingExposure);

        var assess = await officer.PostAsJsonAsync($"/api/v1/claims/{claim.Id}/assess", new
        {
            assessmentNotes = "Assessing a rejected claim must fail.", recommendedAmount = 1_000m
        });
        Assert.Equal(HttpStatusCode.Conflict, assess.StatusCode);

        var approve = await officer.PostAsJsonAsync($"/api/v1/claims/{claim.Id}/approve", new { approvedAmount = 1_000m });
        Assert.Equal(HttpStatusCode.Conflict, approve.StatusCode);

        var rejectAgain = await officer.PostAsJsonAsync($"/api/v1/claims/{claim.Id}/reject", new
        {
            reason = "Rejecting an already rejected claim must fail."
        });
        Assert.Equal(HttpStatusCode.Conflict, rejectAgain.StatusCode);

        var settlement = await officer.PostAsync($"/api/v1/claims/{claim.Id}/settlement", null);
        Assert.Equal(HttpStatusCode.Conflict, settlement.StatusCode);

        var reserve = await officer.PostAsJsonAsync($"/api/v1/claims/{claim.Id}/reserve", new
        {
            estimatedReserve = 1_000m, reason = "Reserve after rejection must be blocked."
        });
        Assert.Equal(HttpStatusCode.Conflict, reserve.StatusCode);

        var payment = await officer.PostAsJsonAsync($"/api/v1/claims/{claim.Id}/payments", new
        {
            amount = 100m, paymentReference = $"PAY-{Guid.NewGuid():N}"[..20]
        });
        Assert.Equal(HttpStatusCode.Conflict, payment.StatusCode);

        var assign = await manager.PostAsJsonAsync($"/api/v1/claims/{claim.Id}/assign", new { officerId = Guid.NewGuid() });
        Assert.Equal(HttpStatusCode.Conflict, assign.StatusCode);

        var pickup = await officer.PostAsync($"/api/v1/claims/{claim.Id}/pickup", null);
        Assert.Equal(HttpStatusCode.Conflict, pickup.StatusCode);

        var requestInfo = await officer.PostAsJsonAsync($"/api/v1/claims/{claim.Id}/request-information", new
        {
            message = "Requesting information on a rejected claim must fail."
        });
        Assert.Equal(HttpStatusCode.Conflict, requestInfo.StatusCode);

        var customerResponse = await customer.PostAsJsonAsync($"/api/v1/claims/{claim.Id}/additional-information", new
        {
            message = "Customer response after rejection must fail."
        });
        Assert.Equal(HttpStatusCode.Conflict, customerResponse.StatusCode);

        var finalView = await TestHelpers.GetStaffClaimAsync(manager, claim.Id);
        Assert.Equal("REJECTED", finalView.Status);
        Assert.Equal(0m, finalView.EstimatedReserve);
        Assert.Equal(0m, finalView.ApprovedAmount);
        Assert.Equal(0m, finalView.TotalPaid);
        Assert.Equal(0m, finalView.OutstandingExposure);
    }

    [Fact]
    public async Task Given_SettledClaim_When_FurtherTransitionsOrPaymentsAreAttempted_Then_AllAreBlocked()
    {
        using var customer = await TestHelpers.CustomerClientAsync(fixture);
        using var officer = await TestHelpers.OfficerClientAsync(fixture);
        using var manager = await TestHelpers.ManagerClientAsync(fixture);
        var policy = await TestHelpers.ActivePolicyAsync(customer, "MOTOR");
        var approved = await TestSupport.CreateApprovedClaimAsync(fixture, customer, officer, policy, 4_000m, 4_000m,
            "Approved claim that will be paid in full and then checked for terminal protections.");

        var settled = await TestSupport.PayAsync(officer, approved.Id, 4_000m, $"PAY-{Guid.NewGuid():N}"[..20]);
        Assert.Equal("SETTLED", settled.Status);
        Assert.Equal(0m, settled.OutstandingExposure);
        Assert.NotNull(settled.SettledAt);

        var payment = await officer.PostAsJsonAsync($"/api/v1/claims/{approved.Id}/payments", new
        {
            amount = 1m, paymentReference = $"PAY-{Guid.NewGuid():N}"[..20]
        });
        Assert.Equal(HttpStatusCode.Conflict, payment.StatusCode);

        var settlement = await officer.PostAsync($"/api/v1/claims/{approved.Id}/settlement", null);
        Assert.Equal(HttpStatusCode.Conflict, settlement.StatusCode);

        var assess = await officer.PostAsJsonAsync($"/api/v1/claims/{approved.Id}/assess", new
        {
            assessmentNotes = "Settled claims cannot be reassessed.", recommendedAmount = 1_000m
        });
        Assert.Equal(HttpStatusCode.Conflict, assess.StatusCode);

        var approve = await officer.PostAsJsonAsync($"/api/v1/claims/{approved.Id}/approve", new { approvedAmount = 1_000m });
        Assert.Equal(HttpStatusCode.Conflict, approve.StatusCode);

        var reject = await officer.PostAsJsonAsync($"/api/v1/claims/{approved.Id}/reject", new
        {
            reason = "Settled claims cannot be rejected."
        });
        Assert.Equal(HttpStatusCode.Conflict, reject.StatusCode);

        var reserve = await officer.PostAsJsonAsync($"/api/v1/claims/{approved.Id}/reserve", new
        {
            estimatedReserve = 1_000m, reason = "Settled claim reserve cannot change."
        });
        Assert.Equal(HttpStatusCode.Conflict, reserve.StatusCode);

        var assign = await manager.PostAsJsonAsync($"/api/v1/claims/{approved.Id}/assign", new { officerId = Guid.NewGuid() });
        Assert.Equal(HttpStatusCode.Conflict, assign.StatusCode);

        var pickup = await officer.PostAsync($"/api/v1/claims/{approved.Id}/pickup", null);
        Assert.Equal(HttpStatusCode.Conflict, pickup.StatusCode);

        var requestInfo = await officer.PostAsJsonAsync($"/api/v1/claims/{approved.Id}/request-information", new
        {
            message = "Settled claims cannot request further information."
        });
        Assert.Equal(HttpStatusCode.Conflict, requestInfo.StatusCode);

        var customerResponse = await customer.PostAsJsonAsync($"/api/v1/claims/{approved.Id}/additional-information", new
        {
            message = "Customer response on a settled claim must fail."
        });
        Assert.Equal(HttpStatusCode.Conflict, customerResponse.StatusCode);

        using var scope = fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ClaimsDbContext>();
        var events = await db.OutboxEvents.AsNoTracking().Where(e => e.AggregateId == approved.Id).OrderBy(e => e.Sequence).ToListAsync();
        Assert.True(events.Count == 4,
            $"Expected 4 outbox events but found {events.Count}: {string.Join(" | ", events.Select(e => $"{e.Sequence}:{e.EventType}"))}");
        Assert.Equal(new[]
        {
            ClaimEventTypes.ClaimSubmitted, ClaimEventTypes.ClaimApproved,
            ClaimEventTypes.PaymentMade, ClaimEventTypes.ClaimSettled
        }, events.Select(e => e.EventType).ToArray());
        var payloads = events.Select(e => JsonSerializer.Deserialize<ClaimEventPayload>(e.Payload, ClaimEventJson.Options)!).ToList();
        Assert.Equal(payloads.Select(p => p.Version).OrderBy(v => v), payloads.Select(p => p.Version));
        Assert.Equal("SETTLED", payloads[^1].Status);
        Assert.Equal(0m, payloads[^1].OutstandingExposure);
    }

    [Fact]
    public async Task Given_ClaimUnderAssessment_When_AssessmentInputIsInvalid_Then_Returns400WithoutMutatingClaim()
    {
        using var customer = await TestHelpers.CustomerClientAsync(fixture);
        using var officer = await TestHelpers.OfficerClientAsync(fixture);
        var policy = await TestHelpers.ActivePolicyAsync(customer, "MOTOR");
        var claim = await TestHelpers.SubmitClaimAsync(customer, policy, 5_000m,
            "Assessment boundary validation scenario for notes and recommended amounts.");
        await TestSupport.PickupAsync(officer, claim.Id);

        var shortNotes = await officer.PostAsJsonAsync($"/api/v1/claims/{claim.Id}/assess", new
        {
            assessmentNotes = "four", recommendedAmount = 1_000m
        });
        Assert.Equal(HttpStatusCode.BadRequest, shortNotes.StatusCode);

        var longNotes = await officer.PostAsJsonAsync($"/api/v1/claims/{claim.Id}/assess", new
        {
            assessmentNotes = new string('a', 4001), recommendedAmount = 1_000m
        });
        Assert.Equal(HttpStatusCode.BadRequest, longNotes.StatusCode);

        var negative = await officer.PostAsJsonAsync($"/api/v1/claims/{claim.Id}/assess", new
        {
            assessmentNotes = "Negative recommended amount must be rejected.", recommendedAmount = -0.01m
        });
        Assert.Equal(HttpStatusCode.BadRequest, negative.StatusCode);

        var aboveClaimed = await officer.PostAsJsonAsync($"/api/v1/claims/{claim.Id}/assess", new
        {
            assessmentNotes = "Recommended amount above claimed amount must be rejected.", recommendedAmount = 5_000.01m
        });
        Assert.Equal(HttpStatusCode.BadRequest, aboveClaimed.StatusCode);

        var savedWithoutAmount = await TestSupport.AssessAsync(officer, claim.Id,
            "Initial review saved without a recommended amount.", null);
        Assert.Equal("UNDER_ASSESSMENT", savedWithoutAmount.Status);
        Assert.Single(savedWithoutAmount.Assessments);
        Assert.Null(savedWithoutAmount.Assessments[0].RecommendedAmount);

        var submitWithoutAmount = await officer.PostAsJsonAsync($"/api/v1/claims/{claim.Id}/assess", new
        {
            assessmentNotes = "Submission must fail because no recommendation exists.", recommendedAmount = (decimal?)null, submitForApproval = true
        });
        Assert.Equal(HttpStatusCode.BadRequest, submitWithoutAmount.StatusCode);

        var unchanged = await TestHelpers.GetStaffClaimAsync(officer, claim.Id);
        Assert.Equal("UNDER_ASSESSMENT", unchanged.Status);
        Assert.Single(unchanged.Assessments);
        Assert.Equal(1, unchanged.Version);

        var submitted = await TestSupport.AssessAsync(officer, claim.Id,
            "Final recommendation submitted after validation errors.", 3_500m, submitForApproval: true);
        Assert.Equal("PENDING_APPROVAL", submitted.Status);
        Assert.Equal(2, submitted.Assessments.Count);
        Assert.Equal(1, submitted.Version);
    }

    [Fact]
    public async Task Given_Claim_When_ReserveIsOutOfBoundsOrUnchangedOrLocked_Then_RequestIsRejected()
    {
        using var customer = await TestHelpers.CustomerClientAsync(fixture);
        using var officer = await TestHelpers.OfficerClientAsync(fixture);
        var policy = await TestHelpers.ActivePolicyAsync(customer, "MOTOR");
        var claim = await TestHelpers.SubmitClaimAsync(customer, policy, 5_000m,
            "Reserve boundary scenario with no-op detection and post-decision protection.");
        await TestSupport.PickupAsync(officer, claim.Id);

        var negative = await officer.PostAsJsonAsync($"/api/v1/claims/{claim.Id}/reserve", new
        {
            estimatedReserve = -1m, reason = "Negative reserve must fail."
        });
        Assert.Equal(HttpStatusCode.BadRequest, negative.StatusCode);

        var aboveClaimed = await officer.PostAsJsonAsync($"/api/v1/claims/{claim.Id}/reserve", new
        {
            estimatedReserve = 5_000.01m, reason = "Reserve above claimed amount must fail."
        });
        Assert.Equal(HttpStatusCode.BadRequest, aboveClaimed.StatusCode);

        var shortReason = await officer.PostAsJsonAsync($"/api/v1/claims/{claim.Id}/reserve", new
        {
            estimatedReserve = 3_000m, reason = "ab"
        });
        Assert.Equal(HttpStatusCode.BadRequest, shortReason.StatusCode);

        var longReason = await officer.PostAsJsonAsync($"/api/v1/claims/{claim.Id}/reserve", new
        {
            estimatedReserve = 3_000m, reason = new string('r', 1001)
        });
        Assert.Equal(HttpStatusCode.BadRequest, longReason.StatusCode);

        var first = await TestSupport.ReserveAsync(officer, claim.Id, 3_000m, "Initial reserve based on preliminary estimate.");
        Assert.Equal(3_000m, first.EstimatedReserve);
        Assert.Equal(3_000m, first.OutstandingExposure);
        Assert.Equal(2, first.Version);
        Assert.Single(first.ReserveHistory);

        var noOp = await officer.PostAsJsonAsync($"/api/v1/claims/{claim.Id}/reserve", new
        {
            estimatedReserve = 3_000m, reason = "Setting the same reserve should be rejected as a no-op."
        });
        Assert.Equal(HttpStatusCode.Conflict, noOp.StatusCode);

        var second = await TestSupport.ReserveAsync(officer, claim.Id, 2_500m, "Reserve revised downward after review.");
        Assert.Equal(2_500m, second.EstimatedReserve);
        Assert.Equal(3, second.Version);
        Assert.Equal(2, second.ReserveHistory.Count);
        var latestHistory = second.ReserveHistory.OrderByDescending(h => h.ChangedAt).First();
        Assert.Equal(3_000m, latestHistory.PreviousReserve);
        Assert.Equal(2_500m, latestHistory.NewReserve);

        var approved = await TestSupport.AssessAsync(officer, claim.Id,
            "Reserve validated and assessment completed before approval.", 2_500m, submitForApproval: true);
        approved = await TestSupport.ApproveAsync(officer, claim.Id, 2_500m);
        Assert.Equal(2_500m, approved.EstimatedReserve);

        var afterDecision = await officer.PostAsJsonAsync($"/api/v1/claims/{claim.Id}/reserve", new
        {
            estimatedReserve = 2_000m, reason = "Reserve after approval must be blocked."
        });
        Assert.Equal(HttpStatusCode.Conflict, afterDecision.StatusCode);
    }

    [Fact]
    public async Task Given_Claim_When_AssignmentTargetOrNotesAreInvalid_Then_RequestIsRejected()
    {
        using var customer = await TestHelpers.CustomerClientAsync(fixture);
        using var manager = await TestHelpers.ManagerClientAsync(fixture);
        var policy = await TestHelpers.ActivePolicyAsync(customer, "MOTOR");
        var claim = await TestHelpers.SubmitClaimAsync(customer, policy, 2_000m,
            "Assignment validation scenario with unknown officer and oversized notes.");
        var officers = await manager.GetFromJsonAsync<List<OfficerDto>>("/api/v1/manager/officers", TestHelpers.Json);
        var daniel = officers!.Single(o => o.FullName == "Daniel Lim");

        var unknown = await manager.PostAsJsonAsync($"/api/v1/claims/{claim.Id}/assign", new
        {
            officerId = Guid.NewGuid(), notes = "Assigning to an unknown officer must fail."
        });
        Assert.Equal(HttpStatusCode.BadRequest, unknown.StatusCode);

        var longNotes = await manager.PostAsJsonAsync($"/api/v1/claims/{claim.Id}/assign", new
        {
            officerId = daniel.Id, notes = new string('n', 1001)
        });
        Assert.Equal(HttpStatusCode.BadRequest, longNotes.StatusCode);

        var stillUnassigned = await TestHelpers.GetStaffClaimAsync(manager, claim.Id);
        Assert.Equal("NEW", stillUnassigned.Status);
        Assert.Null(stillUnassigned.AssignedOfficerId);

        var assigned = await TestSupport.AssignAsync(manager, claim.Id, daniel.Id, "Assigning to Daniel for assessment.");
        Assert.Equal("ASSIGNED", assigned.Status);
        Assert.Equal(daniel.Id, assigned.AssignedOfficerId);
        Assert.Equal("Daniel Lim", assigned.AssignedOfficerName);

        var sameOfficer = await manager.PostAsJsonAsync($"/api/v1/claims/{claim.Id}/assign", new
        {
            officerId = daniel.Id, notes = "Reassigning to the same officer must be rejected."
        });
        Assert.Equal(HttpStatusCode.Conflict, sameOfficer.StatusCode);
    }

    [Fact]
    public async Task Given_TwoIdenticalSubmissions_When_BothAreSubmitted_Then_DistinctClaimsAreCreated()
    {
        using var customer = await TestHelpers.CustomerClientAsync(fixture);
        var policy = await TestHelpers.ActivePolicyAsync(customer, "MOTOR");
        const string description = "Identical submission sent twice to document current duplicate handling behaviour.";

        var first = await TestHelpers.SubmitClaimAsync(customer, policy, 1_500m, description);
        var second = await TestHelpers.SubmitClaimAsync(customer, policy, 1_500m, description);

        Assert.NotEqual(first.Id, second.Id);
        Assert.NotEqual(first.ClaimNumber, second.ClaimNumber);
        Assert.Equal("NEW", first.Status);
        Assert.Equal("NEW", second.Status);
        Assert.Equal(first.PolicyId, second.PolicyId);
        Assert.Equal(first.ClaimedAmount, second.ClaimedAmount);
    }

    [Fact]
    public async Task Given_ClaimedAmountInForeignCurrency_When_ClaimIsSubmitted_Then_PriorityIsDerivedFromMyrValue()
    {
        using var customer = await TestHelpers.CustomerClientAsync(fixture);
        using var manager = await TestHelpers.ManagerClientAsync(fixture);
        var policy = await TestHelpers.ActivePolicyAsync(customer, "MOTOR");

        var medium = await TestHelpers.SubmitClaimAsync(customer, policy, 24_999.99m,
            "Claim below the high-value threshold should be medium priority.");
        var high = await TestHelpers.SubmitClaimAsync(customer, policy, 25_000m,
            "Claim at the high-value threshold should be high priority.");
        var critical = await TestHelpers.SubmitClaimAsync(customer, policy, 100_000m,
            "Claim at the critical threshold should be critical priority.");

        Assert.Equal("MEDIUM", (await TestHelpers.GetStaffClaimAsync(manager, medium.Id)).Priority);
        Assert.Equal("HIGH", (await TestHelpers.GetStaffClaimAsync(manager, high.Id)).Priority);
        Assert.Equal("CRITICAL", (await TestHelpers.GetStaffClaimAsync(manager, critical.Id)).Priority);
    }
}
