using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using Chubb.Claims.Api.Domain;
using Chubb.Claims.Api.Dtos;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Chubb.Claims.Tests;

[Collection("api")]
public sealed class Sprint3AuthorizationTests(ApiFixture fixture)
{
    [Fact]
    public async Task Given_AnotherCustomersClaim_When_CustomerAttemptsUploadDownloadOrResponse_Then_AccessIsDenied()
    {
        using var customer = await TestHelpers.CustomerClientAsync(fixture);
        using var otherCustomer = await TestHelpers.OtherCustomerClientAsync(fixture);
        var policy = await TestHelpers.ActivePolicyAsync(customer, "MOTOR");
        var claim = await TestHelpers.SubmitClaimAsync(customer, policy, 2_500m,
            "Ownership isolation scenario for claim detail, documents and customer responses.");

        var content = Encoding.UTF8.GetBytes("%PDF-1.4\nOwnership test document for Aisha.\n%%EOF");
        var uploadResponse = await TestSupport.UploadAsync(customer, claim.Id, "evidence.pdf", content, "application/pdf", "Police report");
        Assert.Equal(HttpStatusCode.Created, uploadResponse.StatusCode);
        var document = (await uploadResponse.Content.ReadFromJsonAsync<DocumentDto>(TestHelpers.Json))!;
        Assert.Equal("evidence.pdf", document.FileName);

        var detail = await otherCustomer.GetAsync($"/api/v1/claims/{claim.Id}");
        Assert.Equal(HttpStatusCode.NotFound, detail.StatusCode);

        var otherUpload = await TestSupport.UploadAsync(otherCustomer, claim.Id, "intrusion.pdf", content);
        Assert.Equal(HttpStatusCode.NotFound, otherUpload.StatusCode);

        var otherDownload = await otherCustomer.GetAsync($"/api/v1/claims/{claim.Id}/documents/{document.Id}/download");
        Assert.Equal(HttpStatusCode.NotFound, otherDownload.StatusCode);

        var otherResponse = await otherCustomer.PostAsJsonAsync($"/api/v1/claims/{claim.Id}/additional-information", new
        {
            message = "Another customer must not be able to respond on this claim."
        });
        Assert.Equal(HttpStatusCode.NotFound, otherResponse.StatusCode);

        var ownDownload = await customer.GetAsync($"/api/v1/claims/{claim.Id}/documents/{document.Id}/download");
        Assert.Equal(HttpStatusCode.OK, ownDownload.StatusCode);
        Assert.Equal(content, await ownDownload.Content.ReadAsByteArrayAsync());
    }

    [Fact]
    public async Task Given_UnassignedQueueClaim_When_OfficerViewsOrOperates_Then_ViewIsAllowedButOperationsAreBlockedUntilAssignment()
    {
        using var customer = await TestHelpers.CustomerClientAsync(fixture);
        using var officer = await TestHelpers.OfficerClientAsync(fixture);
        using var manager = await TestHelpers.ManagerClientAsync(fixture);
        var policy = await TestHelpers.ActivePolicyAsync(customer, "MOTOR");
        var claim = await TestHelpers.SubmitClaimAsync(customer, policy, 3_000m,
            "Queue claim must be readable by officers but only operable after pickup or assignment.");

        var view = await officer.GetAsync($"/api/v1/claims/{claim.Id}");
        Assert.Equal(HttpStatusCode.OK, view.StatusCode);

        var queue = await officer.GetFromJsonAsync<Chubb.Claims.Api.Common.PagedResult<ClaimSummaryDto>>(
            $"/api/v1/claims/queue?search={claim.ClaimNumber}", TestHelpers.Json);
        Assert.Equal(1, queue!.TotalCount);
        Assert.Equal(claim.Id, queue.Items[0].Id);

        var assess = await officer.PostAsJsonAsync($"/api/v1/claims/{claim.Id}/assess", new
        {
            assessmentNotes = "Unassigned officer cannot assess a queue claim.", recommendedAmount = 1_000m
        });
        Assert.Equal(HttpStatusCode.Forbidden, assess.StatusCode);

        var reserve = await officer.PostAsJsonAsync($"/api/v1/claims/{claim.Id}/reserve", new
        {
            estimatedReserve = 1_000m, reason = "Unassigned officer cannot reserve a queue claim."
        });
        Assert.Equal(HttpStatusCode.Forbidden, reserve.StatusCode);

        var approve = await officer.PostAsJsonAsync($"/api/v1/claims/{claim.Id}/approve", new { approvedAmount = 1_000m });
        Assert.Equal(HttpStatusCode.Forbidden, approve.StatusCode);

        var reject = await officer.PostAsJsonAsync($"/api/v1/claims/{claim.Id}/reject", new
        {
            reason = "Unassigned officer cannot reject a queue claim."
        });
        Assert.Equal(HttpStatusCode.Forbidden, reject.StatusCode);

        var settlement = await officer.PostAsync($"/api/v1/claims/{claim.Id}/settlement", null);
        Assert.Equal(HttpStatusCode.Forbidden, settlement.StatusCode);

        var requestInfo = await officer.PostAsJsonAsync($"/api/v1/claims/{claim.Id}/request-information", new
        {
            message = "Unassigned officer cannot request information."
        });
        Assert.Equal(HttpStatusCode.Forbidden, requestInfo.StatusCode);

        var payment = await officer.PostAsJsonAsync($"/api/v1/claims/{claim.Id}/payments", new
        {
            amount = 100m, paymentReference = $"PAY-{Guid.NewGuid():N}"[..20]
        });
        Assert.Equal(HttpStatusCode.Forbidden, payment.StatusCode);

        var unchanged = await TestHelpers.GetStaffClaimAsync(manager, claim.Id);
        Assert.Equal("NEW", unchanged.Status);
        Assert.Null(unchanged.AssignedOfficerId);
        Assert.Empty(unchanged.Assessments);
        Assert.Empty(unchanged.ReserveHistory);
        Assert.Empty(unchanged.Payments);
    }

    [Fact]
    public async Task Given_ClaimAssignedToAnotherOfficer_When_OfficerViewsOrOperates_Then_Returns403()
    {
        using var customer = await TestHelpers.CustomerClientAsync(fixture);
        using var manager = await TestHelpers.ManagerClientAsync(fixture);
        using var daniel = await TestHelpers.OfficerClientAsync(fixture);
        using var priya = await TestHelpers.SecondOfficerClientAsync(fixture);
        var danielLogin = await TestHelpers.LoginAsync(fixture, TestHelpers.OfficerEmail, TestHelpers.OfficerPassword);
        var policy = await TestHelpers.ActivePolicyAsync(customer, "MOTOR");
        var claim = await TestHelpers.SubmitClaimAsync(customer, policy, 4_000m,
            "Another officer's assigned claim must be fully isolated from Priya.");
        await TestSupport.AssignAsync(manager, claim.Id, danielLogin.User.OfficerId!.Value);

        var docResponse = await TestSupport.UploadAsync(daniel, claim.Id, "daniel-note.pdf",
            Encoding.UTF8.GetBytes("%PDF-1.4\nDaniel's claim document.\n%%EOF"));
        Assert.Equal(HttpStatusCode.Created, docResponse.StatusCode);
        var document = (await docResponse.Content.ReadFromJsonAsync<DocumentDto>(TestHelpers.Json))!;

        Assert.Equal(HttpStatusCode.Forbidden, (await priya.GetAsync($"/api/v1/claims/{claim.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await priya.GetAsync($"/api/v1/claims/{claim.Id}/documents/{document.Id}/download")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await TestSupport.UploadAsync(priya, claim.Id, "priya.pdf",
            Encoding.UTF8.GetBytes("%PDF-1.4\nUnauthorised upload.\n%%EOF"))).StatusCode);

        var assess = await priya.PostAsJsonAsync($"/api/v1/claims/{claim.Id}/assess", new
        {
            assessmentNotes = "Priya must not assess Daniel's claim.", recommendedAmount = 1_000m
        });
        Assert.Equal(HttpStatusCode.Forbidden, assess.StatusCode);

        var reserve = await priya.PostAsJsonAsync($"/api/v1/claims/{claim.Id}/reserve", new
        {
            estimatedReserve = 1_000m, reason = "Priya must not reserve Daniel's claim."
        });
        Assert.Equal(HttpStatusCode.Forbidden, reserve.StatusCode);

        var approve = await priya.PostAsJsonAsync($"/api/v1/claims/{claim.Id}/approve", new { approvedAmount = 1_000m });
        Assert.Equal(HttpStatusCode.Forbidden, approve.StatusCode);

        var reject = await priya.PostAsJsonAsync($"/api/v1/claims/{claim.Id}/reject", new
        {
            reason = "Priya must not reject Daniel's claim."
        });
        Assert.Equal(HttpStatusCode.Forbidden, reject.StatusCode);

        var settlement = await priya.PostAsync($"/api/v1/claims/{claim.Id}/settlement", null);
        Assert.Equal(HttpStatusCode.Forbidden, settlement.StatusCode);

        var requestInfo = await priya.PostAsJsonAsync($"/api/v1/claims/{claim.Id}/request-information", new
        {
            message = "Priya must not request information on Daniel's claim."
        });
        Assert.Equal(HttpStatusCode.Forbidden, requestInfo.StatusCode);

        var payment = await priya.PostAsJsonAsync($"/api/v1/claims/{claim.Id}/payments", new
        {
            amount = 100m, paymentReference = $"PAY-{Guid.NewGuid():N}"[..20]
        });
        Assert.Equal(HttpStatusCode.Forbidden, payment.StatusCode);

        var unchanged = await TestHelpers.GetStaffClaimAsync(daniel, claim.Id);
        Assert.Equal("ASSIGNED", unchanged.Status);
        Assert.Equal("Daniel Lim", unchanged.AssignedOfficerName);
        Assert.Empty(unchanged.Assessments);
        Assert.Empty(unchanged.Payments);
    }

    [Fact]
    public async Task Given_Customer_When_CallingStaffWorkflowOrManagerEndpoints_Then_Returns403()
    {
        using var customer = await TestHelpers.CustomerClientAsync(fixture);
        var policy = await TestHelpers.ActivePolicyAsync(customer, "MOTOR");
        var claim = await TestHelpers.SubmitClaimAsync(customer, policy, 1_000m,
            "Customer role boundary scenario across all staff and manager endpoints.");

        var getPaths = new[]
        {
            "/api/v1/claims/queue",
            "/api/v1/claims/assigned",
            "/api/v1/claims/officer/dashboard",
            "/api/v1/manager/dashboard",
            "/api/v1/manager/workload",
            "/api/v1/manager/performance",
            "/api/v1/manager/claims",
            "/api/v1/manager/officers",
            "/api/v1/manager/exposure",
            "/api/v1/manager/exposure/history"
        };
        foreach (var path in getPaths)
        {
            var response = await customer.GetAsync(path);
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
            Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        }

        var postPaths = new[]
        {
            $"/api/v1/claims/{claim.Id}/pickup",
            $"/api/v1/claims/{claim.Id}/assign",
            $"/api/v1/claims/{claim.Id}/assess",
            $"/api/v1/claims/{claim.Id}/request-information",
            $"/api/v1/claims/{claim.Id}/reserve",
            $"/api/v1/claims/{claim.Id}/approve",
            $"/api/v1/claims/{claim.Id}/reject",
            $"/api/v1/claims/{claim.Id}/settlement",
            $"/api/v1/claims/{claim.Id}/payments"
        };
        foreach (var path in postPaths)
        {
            var response = await customer.PostAsync(path, new StringContent("{}", Encoding.UTF8, "application/json"));
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
            Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        }
    }

    [Fact]
    public async Task Given_Manager_When_ViewingAndRunningWorkflowActions_Then_Allowed_But_PaymentRecordingIsForbidden()
    {
        using var customer = await TestHelpers.CustomerClientAsync(fixture);
        using var manager = await TestHelpers.ManagerClientAsync(fixture);
        using var officer = await TestHelpers.OfficerClientAsync(fixture);
        var policy = await TestHelpers.ActivePolicyAsync(customer, "MOTOR");

        var seeded = await manager.GetFromJsonAsync<Chubb.Claims.Api.Common.PagedResult<ClaimSummaryDto>>(
            "/api/v1/manager/claims?search=CLM-2026-0006&pageSize=10", TestHelpers.Json);
        var otherOfficersClaim = Assert.Single(seeded!.Items, c => c.ClaimNumber == "CLM-2026-0006");
        var managerView = await manager.GetAsync($"/api/v1/claims/{otherOfficersClaim.Id}");
        Assert.Equal(HttpStatusCode.OK, managerView.StatusCode);

        var claim = await TestHelpers.SubmitClaimAsync(customer, policy, 3_000m,
            "Manager workflow authority scenario from assessment through settlement.");
        await TestSupport.AssignAsync(manager, claim.Id, (await TestHelpers.LoginAsync(fixture, TestHelpers.OfficerEmail, TestHelpers.OfficerPassword)).User.OfficerId!.Value);

        var assessed = await manager.PostAsJsonAsync($"/api/v1/claims/{claim.Id}/assess", new
        {
            assessmentNotes = "Manager assessment completed for authority verification.", recommendedAmount = 2_500m, submitForApproval = false
        });
        Assert.Equal(HttpStatusCode.OK, assessed.StatusCode);

        var reserved = await manager.PostAsJsonAsync($"/api/v1/claims/{claim.Id}/reserve", new
        {
            estimatedReserve = 2_500m, reason = "Manager reserve update within claim amount."
        });
        Assert.Equal(HttpStatusCode.OK, reserved.StatusCode);

        var approved = await manager.PostAsJsonAsync($"/api/v1/claims/{claim.Id}/approve", new
        {
            approvedAmount = 2_500m, notes = "Manager approved claim."
        });
        Assert.Equal(HttpStatusCode.OK, approved.StatusCode);

        var settlement = await manager.PostAsync($"/api/v1/claims/{claim.Id}/settlement", null);
        Assert.Equal(HttpStatusCode.OK, settlement.StatusCode);

        var payment = await manager.PostAsJsonAsync($"/api/v1/claims/{claim.Id}/payments", new
        {
            amount = 1_000m, paymentReference = $"PAY-{Guid.NewGuid():N}"[..20]
        });
        Assert.Equal(HttpStatusCode.Forbidden, payment.StatusCode);

        var officerPayment = await officer.PostAsJsonAsync($"/api/v1/claims/{claim.Id}/payments", new
        {
            amount = 1_000m, paymentReference = $"PAY-{Guid.NewGuid():N}"[..20]
        });
        Assert.Equal(HttpStatusCode.OK, officerPayment.StatusCode);
    }

    [Fact]
    public async Task Given_ForeignCurrencyClaim_When_OfficerApprovesNearLimit_Then_DelegatedAuthorityIsEnforcedInMyr()
    {
        using var customer = await TestHelpers.CustomerClientAsync(fixture);
        using var james = await TestSupport.CustomerClientAsync(fixture, TestSupport.JamesEmail);
        using var manager = await TestHelpers.ManagerClientAsync(fixture);
        var priyaLogin = await TestHelpers.LoginAsync(fixture, TestHelpers.SecondOfficerEmail, TestHelpers.OfficerPassword);
        using var priya = TestHelpers.ClientWithToken(fixture, priyaLogin.AccessToken);
        var priyaId = priyaLogin.User.OfficerId!.Value;

        var officers = await manager.GetFromJsonAsync<List<OfficerDto>>("/api/v1/manager/officers", TestHelpers.Json);
        Assert.Equal(25_000m, officers!.Single(o => o.Id == priyaId).ApprovalLimitMyr);

        // Exact MYR limit is allowed.
        var aishaPolicy = await TestHelpers.ActivePolicyAsync(customer, "MOTOR");
        var exactMyr = await TestHelpers.SubmitClaimAsync(customer, aishaPolicy, 25_000m,
            "Claim exactly at Priya's MYR delegated authority boundary.");
        await TestSupport.AssignAsync(manager, exactMyr.Id, priyaId);
        await TestSupport.AssessAsync(priya, exactMyr.Id, "Exact-limit assessment submitted for approval.", 25_000m, submitForApproval: true);
        var exactApproved = await TestSupport.ApproveAsync(priya, exactMyr.Id, 25_000m);
        Assert.Equal("APPROVED", exactApproved.Status);
        Assert.Equal(25_000m, exactApproved.ApprovedAmount);

        // One cent above the MYR limit is forbidden for Priya.
        var overMyr = await TestHelpers.SubmitClaimAsync(customer, aishaPolicy, 25_000.01m,
            "Claim one cent above Priya's MYR delegated authority boundary.");
        await TestSupport.AssignAsync(manager, overMyr.Id, priyaId);
        await TestSupport.AssessAsync(priya, overMyr.Id, "Over-limit assessment submitted for approval.", 25_000.01m, submitForApproval: true);
        var overResponse = await priya.PostAsJsonAsync($"/api/v1/claims/{overMyr.Id}/approve", new { approvedAmount = 25_000.01m });
        Assert.Equal(HttpStatusCode.Forbidden, overResponse.StatusCode);
        Assert.Contains("exceeds your delegated authority", await TestHelpers.ProblemDetailAsync(overResponse));
        Assert.Equal("PENDING_APPROVAL", (await TestHelpers.GetStaffClaimAsync(manager, overMyr.Id)).Status);

        // 7,765.00 SGD converts to exactly 25,000.00 MYR at the configured rate and is allowed.
        var jamesPolicy = await TestHelpers.ActivePolicyAsync(james, "MOTOR");
        var exactFx = await TestHelpers.SubmitClaimAsync(james, jamesPolicy, 7_765m,
            "SGD claim converting to exactly Priya's 25,000 MYR authority boundary.");
        await TestSupport.AssignAsync(manager, exactFx.Id, priyaId);
        await TestSupport.AssessAsync(priya, exactFx.Id, "SGD exact-limit assessment submitted for approval.", 7_765m, submitForApproval: true);
        var exactFxApproved = await TestSupport.ApproveAsync(priya, exactFx.Id, 7_765m);
        Assert.Equal("APPROVED", exactFxApproved.Status);
        Assert.Equal(25_000m, exactFxApproved.ApprovedAmountMyr);

        // 7,765.01 SGD converts to 25,000.03 MYR and exceeds Priya's authority.
        var overFx = await TestHelpers.SubmitClaimAsync(james, jamesPolicy, 7_765.01m,
            "SGD claim converting above Priya's 25,000 MYR authority boundary.");
        await TestSupport.AssignAsync(manager, overFx.Id, priyaId);
        await TestSupport.AssessAsync(priya, overFx.Id, "SGD over-limit assessment submitted for approval.", 7_765.01m, submitForApproval: true);
        var overFxResponse = await priya.PostAsJsonAsync($"/api/v1/claims/{overFx.Id}/approve", new { approvedAmount = 7_765.01m });
        Assert.Equal(HttpStatusCode.Forbidden, overFxResponse.StatusCode);
        Assert.Contains("exceeds your delegated authority", await TestHelpers.ProblemDetailAsync(overFxResponse));
        Assert.Equal("PENDING_APPROVAL", (await TestHelpers.GetStaffClaimAsync(manager, overFx.Id)).Status);

        // A manager can approve the escalated foreign-currency claim.
        var managerApproval = await TestSupport.ApproveAsync(manager, overFx.Id, 7_765.01m,
            "Manager approval after delegated-authority escalation.");
        Assert.Equal("APPROVED", managerApproval.Status);
        Assert.Equal(25_000.03m, managerApproval.ApprovedAmountMyr);
    }

    [Fact]
    public async Task Given_InactiveOfficer_When_LoggingInOrBeingAssignedOrListed_Then_AllAreBlocked()
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var email = $"inactive.officer.{suffix}@chubb.com";
        Guid userId;
        Guid officerId;

        using (var scope = fixture.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<Chubb.Claims.Api.Data.ClaimsDbContext>();
            var hasher = scope.ServiceProvider.GetRequiredService<IPasswordHasher<User>>();
            var user = new User
            {
                Id = Guid.NewGuid(),
                Email = email,
                FullName = "Inactive Test Officer",
                Role = UserRole.CLAIMS_OFFICER,
                IsActive = false,
                CreatedAt = DateTimeOffset.UtcNow
            };
            user.PasswordHash = hasher.HashPassword(user, TestHelpers.OfficerPassword);
            var officer = new ClaimsOfficer
            {
                Id = Guid.NewGuid(),
                UserId = user.Id,
                User = user,
                FullName = user.FullName,
                Email = email,
                Market = "APAC",
                ApprovalLimitMyr = 10_000m,
                IsActive = false,
                CreatedAt = DateTimeOffset.UtcNow
            };
            db.Users.Add(user);
            db.Officers.Add(officer);
            await db.SaveChangesAsync();
            userId = user.Id;
            officerId = officer.Id;
        }

        try
        {
            using var loginClient = fixture.Factory.CreateClient();
            var loginResponse = await loginClient.PostAsJsonAsync("/api/v1/auth/login", new
            {
                email, password = TestHelpers.OfficerPassword
            });
            Assert.Equal(HttpStatusCode.Unauthorized, loginResponse.StatusCode);

            using var customer = await TestHelpers.CustomerClientAsync(fixture);
            using var manager = await TestHelpers.ManagerClientAsync(fixture);
            var policy = await TestHelpers.ActivePolicyAsync(customer, "MOTOR");
            var claim = await TestHelpers.SubmitClaimAsync(customer, policy, 1_500m,
                "Claim used to verify that inactive officers cannot be assigned work.");

            var assign = await manager.PostAsJsonAsync($"/api/v1/claims/{claim.Id}/assign", new
            {
                officerId, notes = "Assigning to an inactive officer must fail."
            });
            Assert.Equal(HttpStatusCode.BadRequest, assign.StatusCode);
            Assert.Contains("does not exist or is inactive", await TestHelpers.ProblemDetailAsync(assign));

            var officers = await manager.GetFromJsonAsync<List<OfficerDto>>("/api/v1/manager/officers", TestHelpers.Json);
            Assert.DoesNotContain(officers!, o => o.Id == officerId || o.Email == email);

            var unchanged = await TestHelpers.GetStaffClaimAsync(manager, claim.Id);
            Assert.Equal("NEW", unchanged.Status);
            Assert.Null(unchanged.AssignedOfficerId);
        }
        finally
        {
            using var scope = fixture.Factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<Chubb.Claims.Api.Data.ClaimsDbContext>();
            var officer = await db.Officers.FirstOrDefaultAsync(o => o.Id == officerId);
            if (officer is not null)
            {
                db.Officers.Remove(officer);
                await db.SaveChangesAsync();
            }

            var user = await db.Users.FirstOrDefaultAsync(u => u.Id == userId);
            if (user is not null)
            {
                db.Users.Remove(user);
                await db.SaveChangesAsync();
            }
        }
    }

    [Fact]
    public async Task Given_OfficerQueues_When_ListsAreFiltered_Then_OwnershipAndStatusFiltersAreRespected()
    {
        using var customer = await TestHelpers.CustomerClientAsync(fixture);
        using var daniel = await TestHelpers.OfficerClientAsync(fixture);
        using var priya = await TestHelpers.SecondOfficerClientAsync(fixture);
        using var manager = await TestHelpers.ManagerClientAsync(fixture);
        var priyaLogin = await TestHelpers.LoginAsync(fixture, TestHelpers.SecondOfficerEmail, TestHelpers.OfficerPassword);
        var policy = await TestHelpers.ActivePolicyAsync(customer, "MOTOR");
        var claim = await TestHelpers.SubmitClaimAsync(customer, policy, 2_200m,
            "Ownership filter scenario for officer queue and assigned claim lists.");

        var inQueue = await daniel.GetFromJsonAsync<Chubb.Claims.Api.Common.PagedResult<ClaimSummaryDto>>(
            $"/api/v1/claims/queue?search={claim.ClaimNumber}", TestHelpers.Json);
        Assert.Equal(1, inQueue!.TotalCount);

        await TestSupport.AssignAsync(manager, claim.Id, priyaLogin.User.OfficerId!.Value);

        var queueAfterAssign = await daniel.GetFromJsonAsync<Chubb.Claims.Api.Common.PagedResult<ClaimSummaryDto>>(
            $"/api/v1/claims/queue?search={claim.ClaimNumber}", TestHelpers.Json);
        Assert.Equal(0, queueAfterAssign!.TotalCount);

        var danielAssigned = await daniel.GetFromJsonAsync<Chubb.Claims.Api.Common.PagedResult<ClaimSummaryDto>>(
            $"/api/v1/claims/assigned?search={claim.ClaimNumber}", TestHelpers.Json);
        Assert.Equal(0, danielAssigned!.TotalCount);

        var priyaAssigned = await priya.GetFromJsonAsync<Chubb.Claims.Api.Common.PagedResult<ClaimSummaryDto>>(
            $"/api/v1/claims/assigned?search={claim.ClaimNumber}", TestHelpers.Json);
        Assert.Equal(1, priyaAssigned!.TotalCount);
        Assert.Equal(claim.Id, priyaAssigned.Items[0].Id);
        Assert.Equal("Priya Nair", priyaAssigned.Items[0].AssignedOfficerName);

        var allQueue = await daniel.GetFromJsonAsync<Chubb.Claims.Api.Common.PagedResult<ClaimSummaryDto>>(
            "/api/v1/claims/queue?pageSize=100", TestHelpers.Json);
        Assert.All(allQueue!.Items, item =>
        {
            Assert.Equal("NEW", item.Status);
            Assert.Null(item.AssignedOfficerId);
        });

        var allDaniel = await daniel.GetFromJsonAsync<Chubb.Claims.Api.Common.PagedResult<ClaimSummaryDto>>(
            "/api/v1/claims/assigned?pageSize=100", TestHelpers.Json);
        Assert.All(allDaniel!.Items, item => Assert.Equal("Daniel Lim", item.AssignedOfficerName));
    }

    [Fact]
    public async Task Given_AuthenticatedCustomer_When_ProfilePoliciesAndClaimsAreRead_Then_DataIsScopedToThatCustomer()
    {
        var aishaLogin = await TestHelpers.LoginAsync(fixture, TestHelpers.CustomerEmail, TestHelpers.CustomerPassword);
        using var customer = TestHelpers.ClientWithToken(fixture, aishaLogin.AccessToken);
        using var otherCustomer = await TestHelpers.OtherCustomerClientAsync(fixture);
        using var officer = await TestHelpers.OfficerClientAsync(fixture);

        var profile = await customer.GetFromJsonAsync<CustomerProfileDto>("/api/v1/customers/me", TestHelpers.Json);
        Assert.NotNull(profile);
        Assert.Equal(aishaLogin.User.CustomerId, profile!.Id);
        Assert.Equal(TestHelpers.CustomerEmail, profile.Email);

        var policies = await TestHelpers.PoliciesAsync(customer);
        var otherPolicies = await TestHelpers.PoliciesAsync(otherCustomer);
        Assert.NotEmpty(policies);
        Assert.All(policies, p => Assert.StartsWith("MY-", p.PolicyNumber));
        Assert.All(otherPolicies, p => Assert.StartsWith("VN-", p.PolicyNumber));
        Assert.DoesNotContain(policies, p => otherPolicies.Any(op => op.Id == p.Id));

        var myClaims = await customer.GetFromJsonAsync<Chubb.Claims.Api.Common.PagedResult<CustomerClaimSummaryDto>>(
            "/api/v1/claims/my?pageSize=100", TestHelpers.Json);
        Assert.NotEmpty(myClaims!.Items);
        Assert.All(myClaims.Items, c => Assert.Contains(policies, p => p.Id == c.PolicyId));

        var invalidPolicyType = await customer.GetAsync("/api/v1/policies/my?type=BOGUS");
        Assert.Equal(HttpStatusCode.BadRequest, invalidPolicyType.StatusCode);

        Assert.Equal(HttpStatusCode.Forbidden, (await officer.GetAsync("/api/v1/customers/me")).StatusCode);
        var otherProfileResponse = await otherCustomer.GetAsync("/api/v1/customers/me");
        Assert.Equal(HttpStatusCode.OK, otherProfileResponse.StatusCode);
        var otherProfile = await otherProfileResponse.Content.ReadFromJsonAsync<CustomerProfileDto>(TestHelpers.Json);
        Assert.NotNull(otherProfile);
        Assert.NotEqual(profile.Id, otherProfile!.Id);
    }

    [Fact]
    public async Task Given_MissingMalformedOrWrongSchemeJwt_When_ApiIsCalled_Then_Returns401ProblemDetails()
    {
        using var client = fixture.Factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/claims/my")).StatusCode);

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Basic", "not-a-jwt");
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/claims/my")).StatusCode);

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "not-a-jwt");
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/claims/my")).StatusCode);

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", string.Empty);
        var empty = await client.GetAsync("/api/v1/claims/my");
        Assert.Equal(HttpStatusCode.Unauthorized, empty.StatusCode);
        Assert.Equal("application/problem+json", empty.Content.Headers.ContentType?.MediaType);
    }
}
