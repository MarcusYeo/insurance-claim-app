using System.Net;
using System.Net.Http.Json;
using Chubb.Claims.Api.Common;
using Chubb.Claims.Api.Data;
using Chubb.Claims.Api.Dtos;
using Chubb.Contracts;
using Chubb.Exposure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Chubb.Claims.Tests;

[Collection("api")]
public sealed class Sprint2FinancialTests(ApiFixture fixture)
{
    [Fact]
    public async Task Given_ClaimPendingApproval_When_Approved_Then_ReserveAlignsAndLocksAfterDecisionAndPayment()
    {
        using var customer = await TestHelpers.CustomerClientAsync(fixture);
        using var officer = await TestHelpers.OfficerClientAsync(fixture);
        var policy = await TestHelpers.ActivePolicyAsync(customer, "MOTOR");
        var claim = await TestHelpers.SubmitClaimAsync(customer, policy, 5_000m,
            "Reserve alignment and post-decision lock scenario.");
        await TestSupport.PickupAsync(officer, claim.Id);
        await TestSupport.AssessAsync(officer, claim.Id, "Initial assessment completed before reserve posting.", 4_000m);
        await TestSupport.ReserveAsync(officer, claim.Id, 5_000m, "Provisional reserve at the full claimed amount.");

        var approved = await TestSupport.ApproveAsync(officer, claim.Id, 4_000m);
        Assert.Equal("APPROVED", approved.Status);
        Assert.Equal(4_000m, approved.ApprovedAmount);
        Assert.Equal(4_000m, approved.EstimatedReserve);
        Assert.Equal(4_000m, approved.OutstandingExposure);
        Assert.Equal(3, approved.Version);
        Assert.Single(approved.ReserveHistory);

        var reserveAfterApproval = await officer.PostAsJsonAsync($"/api/v1/claims/{claim.Id}/reserve", new
        {
            estimatedReserve = 3_500m, reason = "Reserve must be locked once the claim is approved."
        });
        Assert.Equal(HttpStatusCode.Conflict, reserveAfterApproval.StatusCode);

        var paid = await TestSupport.PayAsync(officer, claim.Id, 1_500m, $"PAY-{Guid.NewGuid():N}"[..20]);
        Assert.Equal("PAID", paid.Status);
        Assert.Equal(1_500m, paid.TotalPaid);
        Assert.Equal(2_500m, paid.OutstandingExposure);
        Assert.Equal(4, paid.Version);

        var reserveAfterPayment = await officer.PostAsJsonAsync($"/api/v1/claims/{claim.Id}/reserve", new
        {
            estimatedReserve = 2_500m, reason = "Reserve must remain locked after payments begin."
        });
        Assert.Equal(HttpStatusCode.Conflict, reserveAfterPayment.StatusCode);

        var finalView = await TestHelpers.GetStaffClaimAsync(officer, claim.Id);
        Assert.Equal(4_000m, finalView.EstimatedReserve);
        Assert.Single(finalView.ReserveHistory);
    }

    [Fact]
    public async Task Given_LatestRecommendation_When_ApprovalOmitsAmountOrManagerOverrides_Then_DefaultsAndBoundsApply()
    {
        using var customer = await TestHelpers.CustomerClientAsync(fixture);
        using var officer = await TestHelpers.OfficerClientAsync(fixture);
        using var manager = await TestHelpers.ManagerClientAsync(fixture);
        var policy = await TestHelpers.ActivePolicyAsync(customer, "MOTOR");

        var claim = await TestHelpers.SubmitClaimAsync(customer, policy, 8_000m,
            "Approval default recommendation scenario with two assessment revisions.");
        await TestSupport.PickupAsync(officer, claim.Id);
        await TestSupport.AssessAsync(officer, claim.Id, "First assessment recommendation recorded.", 5_000m);
        await TestSupport.AssessAsync(officer, claim.Id, "Second assessment recommendation supersedes the first.", 6_000m);
        await TestSupport.ReserveAsync(officer, claim.Id, 7_000m, "Reserve set pending final approval amount.");

        var defaulted = await TestSupport.ApproveAsync(officer, claim.Id, null);
        Assert.Equal(6_000m, defaulted.ApprovedAmount);
        Assert.Equal(6_000m, defaulted.EstimatedReserve);
        Assert.Equal(6_000m, defaulted.OutstandingExposure);

        var overrideClaim = await TestHelpers.SubmitClaimAsync(customer, policy, 8_000m,
            "Manager override approval scenario within the claimed amount.");
        await TestSupport.PickupAsync(officer, overrideClaim.Id);
        await TestSupport.AssessAsync(officer, overrideClaim.Id, "Officer recommendation recorded for override review.", 4_000m, submitForApproval: true);
        var overridden = await TestSupport.ApproveAsync(manager, overrideClaim.Id, 4_500m,
            "Manager approved a higher amount after reviewing the workshop quote.");
        Assert.Equal(4_500m, overridden.ApprovedAmount);
        Assert.Equal(4_500m, overridden.EstimatedReserve);
        Assert.NotNull(overridden.ApprovedByUserId);

        var aboveClaimed = await manager.PostAsJsonAsync($"/api/v1/claims/{overrideClaim.Id}/approve", new { approvedAmount = 8_000.01m });
        Assert.Equal(HttpStatusCode.Conflict, aboveClaimed.StatusCode);
    }

    [Fact]
    public async Task Given_SubCentAmounts_When_MonetaryInputsAreSubmitted_Then_TheyAreRejectedInsteadOfRounded()
    {
        using var customer = await TestHelpers.CustomerClientAsync(fixture);
        using var officer = await TestHelpers.OfficerClientAsync(fixture);
        var policy = await TestHelpers.ActivePolicyAsync(customer, "MOTOR");

        var badSubmission = await customer.PostAsJsonAsync("/api/v1/claims", new
        {
            policyId = policy.Id,
            claimType = "MOTOR",
            incidentDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-1)).ToString("yyyy-MM-dd"),
            description = "Submission with a sub-cent claimed amount must be rejected.",
            claimedAmount = 1_000.001m
        });
        Assert.Equal(HttpStatusCode.BadRequest, badSubmission.StatusCode);
        Assert.Contains("two decimal places", await TestHelpers.ProblemDetailAsync(badSubmission));

        var claim = await TestHelpers.SubmitClaimAsync(customer, policy, 3_000m,
            "Claim used to verify sub-cent validation on reserve, assessment, approval and payment.");
        await TestSupport.PickupAsync(officer, claim.Id);
        await TestSupport.AssessAsync(officer, claim.Id, "Initial assessment with a valid recommended amount.", 2_000m);

        var badReserve = await officer.PostAsJsonAsync($"/api/v1/claims/{claim.Id}/reserve", new
        {
            estimatedReserve = 2_000.001m, reason = "Sub-cent reserve must be rejected."
        });
        Assert.Equal(HttpStatusCode.BadRequest, badReserve.StatusCode);
        Assert.Contains("two decimal places", await TestHelpers.ProblemDetailAsync(badReserve));

        await TestSupport.ReserveAsync(officer, claim.Id, 2_000m, "Valid two-decimal reserve.");

        var badAssessment = await officer.PostAsJsonAsync($"/api/v1/claims/{claim.Id}/assess", new
        {
            assessmentNotes = "Sub-cent recommended amount must be rejected.", recommendedAmount = 2_000.001m
        });
        Assert.Equal(HttpStatusCode.BadRequest, badAssessment.StatusCode);
        Assert.Contains("two decimal places", await TestHelpers.ProblemDetailAsync(badAssessment));

        var badApproval = await officer.PostAsJsonAsync($"/api/v1/claims/{claim.Id}/approve", new { approvedAmount = 2_000.001m });
        Assert.Equal(HttpStatusCode.BadRequest, badApproval.StatusCode);
        Assert.Contains("two decimal places", await TestHelpers.ProblemDetailAsync(badApproval));

        var approved = await TestSupport.ApproveAsync(officer, claim.Id, 2_000m);
        Assert.Equal("APPROVED", approved.Status);

        var badZeroRoundingPayment = await officer.PostAsJsonAsync($"/api/v1/claims/{claim.Id}/payments", new
        {
            amount = 0.001m, paymentReference = $"PAY-{Guid.NewGuid():N}"[..20]
        });
        Assert.Equal(HttpStatusCode.BadRequest, badZeroRoundingPayment.StatusCode);
        Assert.Contains("two decimal places", await TestHelpers.ProblemDetailAsync(badZeroRoundingPayment));

        var badPayment = await officer.PostAsJsonAsync($"/api/v1/claims/{claim.Id}/payments", new
        {
            amount = 100.001m, paymentReference = $"PAY-{Guid.NewGuid():N}"[..20]
        });
        Assert.Equal(HttpStatusCode.BadRequest, badPayment.StatusCode);

        var beforeValidPayment = await TestHelpers.GetStaffClaimAsync(officer, claim.Id);
        Assert.Empty(beforeValidPayment.Payments);
        Assert.Equal(0m, beforeValidPayment.TotalPaid);

        var validPayment = await TestSupport.PayAsync(officer, claim.Id, 100m, $"PAY-{Guid.NewGuid():N}"[..20]);
        Assert.Equal(100m, validPayment.TotalPaid);
        Assert.Single(validPayment.Payments);
        Assert.Equal(100m, validPayment.Payments[0].Amount);
    }

    [Fact]
    public async Task Given_ClaimPayments_When_BoundariesOrDuplicateReferencesAreUsed_Then_ValidationIsEnforcedGlobally()
    {
        using var customer = await TestHelpers.CustomerClientAsync(fixture);
        using var officer = await TestHelpers.OfficerClientAsync(fixture);
        var policy = await TestHelpers.ActivePolicyAsync(customer, "MOTOR");
        var first = await TestSupport.CreateApprovedClaimAsync(fixture, customer, officer, policy, 3_000m, 3_000m,
            "First approved claim for payment validation and reference uniqueness.");
        var second = await TestSupport.CreateApprovedClaimAsync(fixture, customer, officer, policy, 2_000m, 2_000m,
            "Second approved claim for cross-claim payment reference uniqueness.");

        var zero = await officer.PostAsJsonAsync($"/api/v1/claims/{first.Id}/payments", new
        {
            amount = 0m, paymentReference = $"PAY-{Guid.NewGuid():N}"[..20]
        });
        Assert.Equal(HttpStatusCode.BadRequest, zero.StatusCode);

        var negative = await officer.PostAsJsonAsync($"/api/v1/claims/{first.Id}/payments", new
        {
            amount = -10m, paymentReference = $"PAY-{Guid.NewGuid():N}"[..20]
        });
        Assert.Equal(HttpStatusCode.BadRequest, negative.StatusCode);

        var over = await officer.PostAsJsonAsync($"/api/v1/claims/{first.Id}/payments", new
        {
            amount = 3_000.01m, paymentReference = $"PAY-{Guid.NewGuid():N}"[..20]
        });
        Assert.Equal(HttpStatusCode.BadRequest, over.StatusCode);
        Assert.Contains("remaining approved balance", await TestHelpers.ProblemDetailAsync(over));

        var shortRef = await officer.PostAsJsonAsync($"/api/v1/claims/{first.Id}/payments", new
        {
            amount = 100m, paymentReference = "x"
        });
        Assert.Equal(HttpStatusCode.BadRequest, shortRef.StatusCode);

        var longRef = await officer.PostAsJsonAsync($"/api/v1/claims/{first.Id}/payments", new
        {
            amount = 100m, paymentReference = new string('r', 81)
        });
        Assert.Equal(HttpStatusCode.BadRequest, longRef.StatusCode);

        var longMethod = await officer.PostAsJsonAsync($"/api/v1/claims/{first.Id}/payments", new
        {
            amount = 100m, paymentReference = $"PAY-{Guid.NewGuid():N}"[..20], paymentMethod = new string('m', 61)
        });
        Assert.Equal(HttpStatusCode.BadRequest, longMethod.StatusCode);

        var longNotes = await officer.PostAsJsonAsync($"/api/v1/claims/{first.Id}/payments", new
        {
            amount = 100m, paymentReference = $"PAY-{Guid.NewGuid():N}"[..20], notes = new string('n', 1001)
        });
        Assert.Equal(HttpStatusCode.BadRequest, longNotes.StatusCode);

        var untouched = await TestHelpers.GetStaffClaimAsync(officer, first.Id);
        Assert.Empty(untouched.Payments);
        Assert.Equal("APPROVED", untouched.Status);

        var sharedReference = $"PAY-{Guid.NewGuid():N}"[..20];
        var firstPayment = await TestSupport.PayAsync(officer, first.Id, 1_000m, sharedReference);
        Assert.Equal("PAID", firstPayment.Status);
        Assert.Equal(1_000m, firstPayment.TotalPaid);
        Assert.Equal(2_000m, firstPayment.OutstandingExposure);

        var duplicateOnSameClaim = await officer.PostAsJsonAsync($"/api/v1/claims/{first.Id}/payments", new
        {
            amount = 100m, paymentReference = sharedReference
        });
        Assert.Equal(HttpStatusCode.Conflict, duplicateOnSameClaim.StatusCode);

        var duplicateOnOtherClaim = await officer.PostAsJsonAsync($"/api/v1/claims/{second.Id}/payments", new
        {
            amount = 500m, paymentReference = sharedReference
        });
        Assert.Equal(HttpStatusCode.Conflict, duplicateOnOtherClaim.StatusCode);

        var secondReference = $"PAY-{Guid.NewGuid():N}"[..20];
        var secondPaymentResponse = await officer.PostAsJsonAsync($"/api/v1/claims/{second.Id}/payments", new
        {
            amount = 500m, paymentReference = secondReference, paymentMethod = (string?)null, notes = (string?)null
        });
        Assert.Equal(HttpStatusCode.OK, secondPaymentResponse.StatusCode);
        var secondPayment = (await secondPaymentResponse.Content.ReadFromJsonAsync<ClaimDetailDto>(TestHelpers.Json))!;
        Assert.Equal("Bank transfer", secondPayment.Payments.Single().PaymentMethod);

        var settleFirst = await TestSupport.PayAsync(officer, first.Id, 2_000m, $"PAY-{Guid.NewGuid():N}"[..20]);
        Assert.Equal("SETTLED", settleFirst.Status);
        Assert.Equal(0m, settleFirst.OutstandingExposure);
        Assert.Equal(3_000m, settleFirst.TotalPaid);
    }

    [Fact]
    public async Task Given_ForeignCurrencyClaim_When_ProjectedAndAggregated_Then_ExposureReconcilesAcrossDtoProjectionAndDashboard()
    {
        using var james = await TestSupport.CustomerClientAsync(fixture, TestSupport.JamesEmail);
        using var officer = await TestHelpers.OfficerClientAsync(fixture);
        using var manager = await TestHelpers.ManagerClientAsync(fixture);

        var dashboardBefore = await manager.GetFromJsonAsync<ManagerDashboardDto>("/api/v1/manager/dashboard", TestHelpers.Json);
        var exposureBefore = await manager.GetFromJsonAsync<ExposureResponseDto>("/api/v1/manager/exposure", TestHelpers.Json);
        var sgDashboardBefore = dashboardBefore!.ClaimsByMarket.SingleOrDefault(m => m.Market == "SG")?.ExposureMyr ?? 0m;
        var sgProjectionBefore = exposureBefore!.ByMarket.SingleOrDefault(m => m.Market == "SG")?.OutstandingExposureMyr ?? 0m;

        var policy = await TestHelpers.ActivePolicyAsync(james, "MOTOR");
        var claim = await TestHelpers.SubmitClaimAsync(james, policy, 2_000m,
            "SGD claim used to verify FX rounding reconciliation across claim, projection and dashboard.");
        await TestSupport.PickupAsync(officer, claim.Id);
        await TestSupport.AssessAsync(officer, claim.Id, "SGD claim assessed and recommended at 1,000 SGD.", 1_000m);
        await TestSupport.ReserveAsync(officer, claim.Id, 1_000m, "Reserve set at 1,000 SGD pending approval.");
        await TestSupport.ApproveAsync(officer, claim.Id, 1_000m);
        var paid = await TestSupport.PayAsync(officer, claim.Id, 333.33m, $"PAY-{Guid.NewGuid():N}"[..20]);

        // Local values: reserve 1,000.00, paid 333.33, outstanding 666.67 SGD.
        // MYR: reserve 3,219.58, paid 1,073.18, outstanding 2,146.39 (direct conversion).
        Assert.Equal(1_000m, paid.EstimatedReserve);
        Assert.Equal(333.33m, paid.TotalPaid);
        Assert.Equal(666.67m, paid.OutstandingExposure);
        Assert.Equal(3_219.58m, paid.EstimatedReserveMyr);
        Assert.Equal(1_073.18m, paid.TotalPaidMyr);
        Assert.Equal(2_146.39m, paid.OutstandingExposureMyr);

        var managerRow = await TestSupport.FindClaimAsync(manager, claim.ClaimNumber);
        Assert.NotNull(managerRow);
        Assert.Equal(2_146.39m, managerRow!.OutstandingExposureMyr);
        Assert.Equal(3_219.58m, managerRow.EstimatedReserveMyr);
        Assert.Equal(1_073.18m, managerRow.TotalPaidMyr);

        await TestSupport.ProjectClaimEventsAsync(fixture, claim.Id);

        await using var exposureDb = TestSupport.CreateExposureDb(fixture);
        var projected = await exposureDb.Exposures.AsNoTracking().SingleAsync(e => e.ClaimId == claim.Id);
        Assert.Equal(666.67m, projected.OutstandingExposure);
        Assert.Equal(2_146.39m, projected.OutstandingExposureMyr);
        Assert.Equal(1_073.18m, projected.TotalPaidMyr);

        var dashboardAfter = await manager.GetFromJsonAsync<ManagerDashboardDto>("/api/v1/manager/dashboard", TestHelpers.Json);
        var exposureAfter = await manager.GetFromJsonAsync<ExposureResponseDto>("/api/v1/manager/exposure", TestHelpers.Json);
        var sgDashboardAfter = dashboardAfter!.ClaimsByMarket.SingleOrDefault(m => m.Market == "SG")?.ExposureMyr ?? 0m;
        var sgProjectionAfter = exposureAfter!.ByMarket.SingleOrDefault(m => m.Market == "SG")?.OutstandingExposureMyr ?? 0m;

        Assert.Equal(2_146.39m, sgDashboardAfter - sgDashboardBefore);
        Assert.Equal(2_146.39m, sgProjectionAfter - sgProjectionBefore);
    }

    [Fact]
    public async Task Given_FullyPaidClaim_When_Projected_Then_ProjectionMatchesFinancialsAndExposureIsCleared()
    {
        using var customer = await TestHelpers.CustomerClientAsync(fixture);
        using var officer = await TestHelpers.OfficerClientAsync(fixture);
        using var manager = await TestHelpers.ManagerClientAsync(fixture);
        var policy = await TestHelpers.ActivePolicyAsync(customer, "MOTOR");
        var approved = await TestSupport.CreateApprovedClaimAsync(fixture, customer, officer, policy, 5_000m, 5_000m,
            "Full settlement projection reconciliation scenario.");
        await TestSupport.PayAsync(officer, approved.Id, 2_000m, $"PAY-{Guid.NewGuid():N}"[..20]);
        var settled = await TestSupport.PayAsync(officer, approved.Id, 3_000m, $"PAY-{Guid.NewGuid():N}"[..20]);
        Assert.Equal("SETTLED", settled.Status);
        Assert.Equal(5_000m, settled.TotalPaid);
        Assert.Equal(0m, settled.OutstandingExposure);

        var payloads = await TestSupport.ProjectClaimEventsAsync(fixture, approved.Id);
        Assert.Equal(new[]
        {
            ClaimEventTypes.ClaimSubmitted, ClaimEventTypes.ClaimApproved,
            ClaimEventTypes.PaymentMade, ClaimEventTypes.PaymentMade, ClaimEventTypes.ClaimSettled
        }, payloads.Select(p => p.EventType).ToArray());
        Assert.Equal(new[] { 1, 2, 3, 4, 5 }, payloads.Select(p => p.Version).ToArray());

        await using var exposureDb = TestSupport.CreateExposureDb(fixture);
        var projected = await exposureDb.Exposures.AsNoTracking().SingleAsync(e => e.ClaimId == approved.Id);
        Assert.Equal("SETTLED", projected.Status);
        Assert.Equal(5, projected.Version);
        Assert.Equal(5_000m, projected.ClaimedAmount);
        Assert.Equal(5_000m, projected.EstimatedReserve);
        Assert.Equal(5_000m, projected.ApprovedAmount);
        Assert.Equal(5_000m, projected.TotalPaid);
        Assert.Equal(0m, projected.OutstandingExposure);
        Assert.Equal(0m, projected.OutstandingExposureMyr);

        var history = await exposureDb.ExposureHistory.AsNoTracking()
            .Where(h => h.ClaimId == approved.Id).OrderBy(h => h.Version).ToListAsync();
        Assert.Equal(5, history.Count);
        Assert.Equal(new[] { 1, 2, 3, 4, 5 }, history.Select(h => h.Version).ToArray());
        Assert.Equal(new[]
        {
            ClaimEventTypes.ClaimSubmitted, ClaimEventTypes.ClaimApproved,
            ClaimEventTypes.PaymentMade, ClaimEventTypes.PaymentMade, ClaimEventTypes.ClaimSettled
        }, history.Select(h => h.EventType).ToArray());

        var exposure = await manager.GetFromJsonAsync<ExposureResponseDto>("/api/v1/manager/exposure", TestHelpers.Json);
        var row = exposure!.ByClaim.Single(c => c.ClaimId == approved.Id);
        Assert.Equal("SETTLED", row.Status);
        Assert.Equal(5, row.Version);
        Assert.Equal(0m, row.OutstandingExposure);
        Assert.Equal(0m, row.OutstandingExposureMyr);
        Assert.Equal(5_000m, row.TotalPaid);
    }

    [Fact]
    public async Task Given_ProjectedClaims_When_ExposureSummaryIsBuilt_Then_AllDimensionsReconcile()
    {
        await TestSupport.SyncAllPendingProjectionAsync(fixture);
        using var manager = await TestHelpers.ManagerClientAsync(fixture);
        var exposure = await manager.GetFromJsonAsync<ExposureResponseDto>("/api/v1/manager/exposure", TestHelpers.Json);
        Assert.NotNull(exposure);
        var summary = exposure!.Summary;

        Assert.Equal(summary.ClaimCount, exposure.ByMarket.Sum(x => x.ClaimCount));
        Assert.Equal(summary.ClaimCount, exposure.ByClaimType.Sum(x => x.ClaimCount));
        Assert.Equal(summary.ClaimCount, exposure.ByStatus.Sum(x => x.ClaimCount));
        if (summary.ClaimCount <= 500)
        {
            Assert.Equal(summary.ClaimCount, exposure.ByClaim.Count);
            Assert.Equal(summary.ClaimedMyr, exposure.ByClaim.Sum(x => x.ClaimedAmountMyr));
            Assert.Equal(summary.EstimatedReserveMyr, exposure.ByClaim.Sum(x => x.EstimatedReserveMyr));
            Assert.Equal(summary.ApprovedMyr, exposure.ByClaim.Sum(x => x.ApprovedAmountMyr));
            Assert.Equal(summary.TotalPaidMyr, exposure.ByClaim.Sum(x => x.TotalPaidMyr));
            Assert.Equal(summary.OutstandingExposureMyr, exposure.ByClaim.Sum(x => x.OutstandingExposureMyr));
        }

        Assert.Equal(summary.ClaimedMyr, exposure.ByMarket.Sum(x => x.ClaimedMyr));
        Assert.Equal(summary.EstimatedReserveMyr, exposure.ByMarket.Sum(x => x.EstimatedReserveMyr));
        Assert.Equal(summary.ApprovedMyr, exposure.ByMarket.Sum(x => x.ApprovedMyr));
        Assert.Equal(summary.TotalPaidMyr, exposure.ByMarket.Sum(x => x.TotalPaidMyr));
        Assert.Equal(summary.OutstandingExposureMyr, exposure.ByMarket.Sum(x => x.OutstandingExposureMyr));

        Assert.Equal(summary.ClaimedMyr, exposure.ByClaimType.Sum(x => x.ClaimedMyr));
        Assert.Equal(summary.EstimatedReserveMyr, exposure.ByClaimType.Sum(x => x.EstimatedReserveMyr));
        Assert.Equal(summary.ApprovedMyr, exposure.ByClaimType.Sum(x => x.ApprovedMyr));
        Assert.Equal(summary.TotalPaidMyr, exposure.ByClaimType.Sum(x => x.TotalPaidMyr));
        Assert.Equal(summary.OutstandingExposureMyr, exposure.ByClaimType.Sum(x => x.OutstandingExposureMyr));

        Assert.Equal(summary.OutstandingExposureMyr, exposure.ByStatus.Sum(x => x.OutstandingExposureMyr));
        Assert.Equal(summary.OpenClaimCount, exposure.ByClaim.Count(c => c.Status is not ("REJECTED" or "SETTLED")));
        Assert.All(exposure.ByClaim, row =>
        {
            Assert.True(row.OutstandingExposure >= 0);
            Assert.Equal(Math.Max(0m, row.EstimatedReserve - row.TotalPaid), row.OutstandingExposure);
            Assert.True(row.TotalPaid <= row.EstimatedReserve);
        });
    }

    [Fact]
    public async Task Given_PolicyWithExcess_When_ClaimIsSettled_Then_ExcessIsExposedButNotAutomaticallyDeducted()
    {
        using var customer = await TestHelpers.CustomerClientAsync(fixture);
        using var officer = await TestHelpers.OfficerClientAsync(fixture);
        var policy = await TestHelpers.ActivePolicyAsync(customer, "MOTOR");
        Assert.Equal(1_000m, policy.Excess);

        var approved = await TestSupport.CreateApprovedClaimAsync(fixture, customer, officer, policy, 5_000m, 5_000m,
            "Current behaviour check: policy excess is stored but not deducted from approved amount or payment.");
        var settled = await TestSupport.PayAsync(officer, approved.Id, 5_000m, $"PAY-{Guid.NewGuid():N}"[..20]);

        Assert.Equal(5_000m, settled.ApprovedAmount);
        Assert.Equal(5_000m, settled.TotalPaid);
        Assert.Equal(0m, settled.OutstandingExposure);
        Assert.Equal("SETTLED", settled.Status);
    }

    [Fact]
    public async Task Given_SeededAndActiveClaims_When_FinancialsAreEvaluated_Then_ExposureStaysNonNegativeAndNoClaimIsOverpaid()
    {
        using var manager = await TestHelpers.ManagerClientAsync(fixture);
        var all = new List<ClaimSummaryDto>();
        for (var page = 1; page <= 10; page++)
        {
            var result = await manager.GetFromJsonAsync<PagedResult<ClaimSummaryDto>>(
                $"/api/v1/manager/claims?page={page}&pageSize=100", TestHelpers.Json);
            if (result is null || result.Items.Count == 0) break;
            all.AddRange(result.Items);
            if (page >= result.TotalPages) break;
        }

        Assert.NotEmpty(all);
        Assert.All(all, claim =>
        {
            Assert.True(claim.OutstandingExposure >= 0);
            Assert.True(claim.TotalPaid <= claim.EstimatedReserve);
            Assert.True(claim.TotalPaid <= claim.ApprovedAmount || claim.Status is "NEW" or "ASSIGNED" or "UNDER_ASSESSMENT" or "PENDING_INFORMATION" or "CUSTOMER_RESPONDS" or "ASSESSED" or "PENDING_APPROVAL" or "REJECTED");
            if (claim.Status is "REJECTED" or "SETTLED")
            {
                Assert.Equal(0m, claim.OutstandingExposure);
            }

            if (claim.Status == "REJECTED")
            {
                Assert.Equal(0m, claim.EstimatedReserve);
                Assert.Equal(0m, claim.ApprovedAmount);
                Assert.Equal(0m, claim.TotalPaid);
            }
        });

        await using var exposureDb = TestSupport.CreateExposureDb(fixture);
        var projected = await exposureDb.Exposures.AsNoTracking().ToListAsync();
        Assert.NotEmpty(projected);
        Assert.All(projected, row =>
        {
            Assert.True(row.OutstandingExposure >= 0);
            Assert.True(row.TotalPaid <= row.EstimatedReserve);
            Assert.Equal(Math.Max(0m, row.EstimatedReserve - row.TotalPaid), row.OutstandingExposure);
        });
    }
}
