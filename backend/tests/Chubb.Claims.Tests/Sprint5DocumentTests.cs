using System.Net;
using System.Net.Http.Json;
using System.Text;
using Chubb.Claims.Api.Data;
using Chubb.Claims.Api.Dtos;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Chubb.Claims.Tests;

[Collection("api")]
public sealed class Sprint5DocumentTests(ApiFixture fixture)
{
    private static byte[] Pdf(string text) => Encoding.UTF8.GetBytes($"%PDF-1.4\n{text}\n%%EOF");

    [Fact]
    public async Task Given_InvalidUploadInputs_When_DocumentIsUploaded_Then_ValidationAppliesAndDocumentTypeIsNormalised()
    {
        using var customer = await TestHelpers.CustomerClientAsync(fixture);
        using var officer = await TestHelpers.OfficerClientAsync(fixture);
        var policy = await TestHelpers.ActivePolicyAsync(customer, "MOTOR");
        var claim = await TestHelpers.SubmitClaimAsync(customer, policy, 2_000m,
            "Document validation scenario covering empty, disallowed, oversized and long file names.");

        var valid = await TestSupport.UploadAsync(customer, claim.Id, "estimate.pdf", Pdf("Estimate"), "application/pdf");
        Assert.Equal(HttpStatusCode.Created, valid.StatusCode);
        var validDoc = (await valid.Content.ReadFromJsonAsync<DocumentDto>(TestHelpers.Json))!;
        Assert.Equal("estimate.pdf", validDoc.FileName);
        Assert.Equal("Supporting document", validDoc.DocumentType);
        Assert.Equal("application/pdf", validDoc.ContentType);

        var upper = await TestSupport.UploadAsync(customer, claim.Id, "PHOTO.PDF", Pdf("Upper case extension"), "application/pdf");
        Assert.Equal(HttpStatusCode.Created, upper.StatusCode);

        var empty = await TestSupport.UploadAsync(customer, claim.Id, "empty.pdf", Array.Empty<byte>());
        Assert.Equal(HttpStatusCode.BadRequest, empty.StatusCode);
        Assert.Contains("non-empty file", await TestHelpers.ProblemDetailAsync(empty));

        var disallowed = await TestSupport.UploadAsync(customer, claim.Id, "payload.exe", Pdf("Executable extension"),
            "application/octet-stream");
        Assert.Equal(HttpStatusCode.BadRequest, disallowed.StatusCode);
        Assert.Contains("not allowed", await TestHelpers.ProblemDetailAsync(disallowed));

        var longName = await TestSupport.UploadAsync(customer, claim.Id, new string('a', 257) + ".pdf", Pdf("Long name"));
        Assert.Equal(HttpStatusCode.BadRequest, longName.StatusCode);
        Assert.Contains("valid file name", await TestHelpers.ProblemDetailAsync(longName));

        var oversize = await TestSupport.UploadAsync(customer, claim.Id, "huge.pdf", new byte[10 * 1024 * 1024 + 1]);
        Assert.Equal(HttpStatusCode.BadRequest, oversize.StatusCode);
        Assert.Contains("maximum allowed size", await TestHelpers.ProblemDetailAsync(oversize));

        var longType = await TestSupport.UploadAsync(customer, claim.Id, "typed.pdf", Pdf("Long document type"),
            "application/pdf", new string('d', 81));
        Assert.Equal(HttpStatusCode.Created, longType.StatusCode);
        var longTypeDoc = (await longType.Content.ReadFromJsonAsync<DocumentDto>(TestHelpers.Json))!;
        Assert.Equal(80, longTypeDoc.DocumentType.Length);

        var blankType = await TestSupport.UploadAsync(customer, claim.Id, "blank-type.pdf", Pdf("Blank document type"),
            "application/pdf", "   ");
        Assert.Equal(HttpStatusCode.Created, blankType.StatusCode);
        var blankTypeDoc = (await blankType.Content.ReadFromJsonAsync<DocumentDto>(TestHelpers.Json))!;
        Assert.Equal("Supporting document", blankTypeDoc.DocumentType);

        await TestSupport.PickupAsync(officer, claim.Id);
        var detail = await TestHelpers.GetStaffClaimAsync(officer, claim.Id);
        Assert.Equal(4, detail.Documents.Count);
        Assert.DoesNotContain(detail.Documents, d => d.FileName is "empty.pdf" or "payload.exe" or "huge.pdf");
    }

    [Fact]
    public async Task Given_UploadedDocument_When_Downloaded_Then_BytesContentTypeFileNameAndDispositionArePreserved()
    {
        using var customer = await TestHelpers.CustomerClientAsync(fixture);
        using var officer = await TestHelpers.OfficerClientAsync(fixture);
        using var manager = await TestHelpers.ManagerClientAsync(fixture);
        var policy = await TestHelpers.ActivePolicyAsync(customer, "MOTOR");
        var claim = await TestHelpers.SubmitClaimAsync(customer, policy, 3_000m,
            "Document round-trip scenario for bytes, content type, file name and download disposition.");
        var content = Pdf("Workshop repair estimate with itemised parts and labour.");

        var upload = await TestSupport.UploadAsync(customer, claim.Id, "repair estimate (final).pdf", content,
            "application/pdf", "Repair estimate");
        Assert.Equal(HttpStatusCode.Created, upload.StatusCode);
        var document = (await upload.Content.ReadFromJsonAsync<DocumentDto>(TestHelpers.Json))!;
        Assert.Equal("Repair estimate", document.DocumentType);
        Assert.Equal(content.Length, document.FileSize);

        var customerDownload = await customer.GetAsync($"/api/v1/claims/{claim.Id}/documents/{document.Id}/download");
        Assert.Equal(HttpStatusCode.OK, customerDownload.StatusCode);
        Assert.Equal("application/pdf", customerDownload.Content.Headers.ContentType?.MediaType);
        Assert.Equal("attachment", customerDownload.Content.Headers.ContentDisposition?.DispositionType);
        Assert.Equal(content, await customerDownload.Content.ReadAsByteArrayAsync());

        await TestSupport.PickupAsync(officer, claim.Id);
        var officerDownload = await officer.GetAsync($"/api/v1/claims/{claim.Id}/documents/{document.Id}/download");
        Assert.Equal(HttpStatusCode.OK, officerDownload.StatusCode);
        Assert.Equal(content, await officerDownload.Content.ReadAsByteArrayAsync());

        var managerDownload = await manager.GetAsync($"/api/v1/claims/{claim.Id}/documents/{document.Id}/download");
        Assert.Equal(HttpStatusCode.OK, managerDownload.StatusCode);
        Assert.Equal(content, await managerDownload.Content.ReadAsByteArrayAsync());
    }

    [Fact]
    public async Task Given_PathTraversalFileName_When_DocumentIsUploaded_Then_NameIsSanitisedAndStoredInsideClaimDirectory()
    {
        using var customer = await TestHelpers.CustomerClientAsync(fixture);
        var policy = await TestHelpers.ActivePolicyAsync(customer, "MOTOR");
        var claim = await TestHelpers.SubmitClaimAsync(customer, policy, 1_500m,
            "Path traversal file name scenario for document upload sanitisation.");
        var content = Pdf("Traversal attempt should be reduced to the base file name.");

        var upload = await TestSupport.UploadAsync(customer, claim.Id, "../../evil.pdf", content);
        Assert.Equal(HttpStatusCode.Created, upload.StatusCode);
        var document = (await upload.Content.ReadFromJsonAsync<DocumentDto>(TestHelpers.Json))!;
        Assert.Equal("evil.pdf", document.FileName);
        Assert.DoesNotContain("..", document.FileName);

        Assert.False(File.Exists(Path.Combine(fixture.StorageRoot, "..", "evil.pdf")));
        Assert.False(File.Exists(Path.Combine(fixture.StorageRoot, "..", "..", "evil.pdf")));

        using (var scope = fixture.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ClaimsDbContext>();
            var stored = await db.ClaimDocuments.AsNoTracking().SingleAsync(d => d.Id == document.Id);
            Assert.DoesNotContain("..", stored.StoredName);
            var storedPath = Path.Combine(fixture.StorageRoot, claim.Id.ToString("N"), stored.StoredName);
            Assert.True(File.Exists(storedPath));
            Assert.StartsWith(Path.GetFullPath(fixture.StorageRoot), Path.GetFullPath(storedPath));
        }

        var download = await customer.GetAsync($"/api/v1/claims/{claim.Id}/documents/{document.Id}/download");
        Assert.Equal(HttpStatusCode.OK, download.StatusCode);
        Assert.Equal(content, await download.Content.ReadAsByteArrayAsync());
    }

    [Fact]
    public async Task Given_ClosedClaim_When_CustomerUploadsOrDownloads_Then_NewUploadsAreBlockedAndExistingDocumentsRemainDownloadable()
    {
        using var customer = await TestHelpers.CustomerClientAsync(fixture);
        using var officer = await TestHelpers.OfficerClientAsync(fixture);
        var policy = await TestHelpers.ActivePolicyAsync(customer, "MOTOR");
        var claim = await TestHelpers.SubmitClaimAsync(customer, policy, 2_000m,
            "Closed claim document scenario: uploads blocked for customers, existing documents still downloadable.");
        var content = Pdf("Settlement evidence uploaded before closure.");
        var upload = await TestSupport.UploadAsync(customer, claim.Id, "settlement-evidence.pdf", content);
        Assert.Equal(HttpStatusCode.Created, upload.StatusCode);
        var document = (await upload.Content.ReadFromJsonAsync<DocumentDto>(TestHelpers.Json))!;

        await TestSupport.PickupAsync(officer, claim.Id);
        await TestSupport.AssessAsync(officer, claim.Id, "Approved for full settlement in document closure scenario.", 2_000m, submitForApproval: true);
        await TestSupport.ApproveAsync(officer, claim.Id, 2_000m);
        var settled = await TestSupport.PayAsync(officer, claim.Id, 2_000m, $"PAY-{Guid.NewGuid():N}"[..20]);
        Assert.Equal("SETTLED", settled.Status);

        var lateUpload = await TestSupport.UploadAsync(customer, claim.Id, "late-receipt.pdf", Pdf("Late upload"));
        Assert.Equal(HttpStatusCode.Conflict, lateUpload.StatusCode);
        Assert.Contains("closed claim", await TestHelpers.ProblemDetailAsync(lateUpload));

        var download = await customer.GetAsync($"/api/v1/claims/{claim.Id}/documents/{document.Id}/download");
        Assert.Equal(HttpStatusCode.OK, download.StatusCode);
        Assert.Equal(content, await download.Content.ReadAsByteArrayAsync());
    }

    [Fact]
    public async Task Given_ClaimWithInformationRequest_When_CustomerRespondsAndUploads_Then_FlowIsVisibleInTimeline()
    {
        using var customer = await TestHelpers.CustomerClientAsync(fixture);
        using var officer = await TestHelpers.OfficerClientAsync(fixture);
        var policy = await TestHelpers.ActivePolicyAsync(customer, "PROPERTY");
        var claim = await TestHelpers.SubmitClaimAsync(customer, policy, 7_000m,
            "Customer experience scenario for information request visibility and response timeline.");
        await TestSupport.PickupAsync(officer, claim.Id);
        await TestSupport.AssessAsync(officer, claim.Id, "Initial property assessment complete; documents required.", 6_000m);

        var request = await officer.PostAsJsonAsync($"/api/v1/claims/{claim.Id}/request-information", new
        {
            message = "Please upload photographs of the damaged ceiling and a contractor quotation."
        });
        Assert.Equal(HttpStatusCode.OK, request.StatusCode);

        var pending = await customer.GetFromJsonAsync<CustomerClaimDetailDto>($"/api/v1/claims/{claim.Id}", TestHelpers.Json);
        Assert.Equal("PENDING_INFORMATION", pending!.Status);
        Assert.Contains("photographs", pending.InfoRequestMessage);
        Assert.NotNull(pending.InfoRequestedAt);
        Assert.Contains(pending.Activities, a => a.Action == "Additional information requested" && a.ToStatus == "PENDING_INFORMATION");

        var dashboard = await customer.GetFromJsonAsync<CustomerDashboardDto>("/api/v1/customers/me/dashboard", TestHelpers.Json);
        Assert.True(dashboard!.PendingInformationClaims >= 1);

        var responseDoc = await TestSupport.UploadAsync(customer, claim.Id, "ceiling-photos.pdf",
            Pdf("Photographs and quotation for the information request."), "application/pdf", "Requested information");
        Assert.Equal(HttpStatusCode.Created, responseDoc.StatusCode);

        var response = await customer.PostAsJsonAsync($"/api/v1/claims/{claim.Id}/additional-information", new
        {
            message = "Photographs and contractor quotation uploaded as requested."
        });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var responded = (await response.Content.ReadFromJsonAsync<CustomerClaimDetailDto>(TestHelpers.Json))!;
        Assert.Equal("CUSTOMER_RESPONDS", responded.Status);
        Assert.Contains("uploaded", responded.CustomerResponseMessage);
        Assert.NotNull(responded.CustomerRespondedAt);
        Assert.Contains(responded.Activities, a => a.Action == "Customer responded to information request" && a.ToStatus == "CUSTOMER_RESPONDS");
        Assert.Contains(responded.Documents, d => d.FileName == "ceiling-photos.pdf");

        var staffView = await TestHelpers.GetStaffClaimAsync(officer, claim.Id);
        Assert.Equal("CUSTOMER_RESPONDS", staffView.Status);
        Assert.Contains("uploaded", staffView.CustomerResponseMessage);
        Assert.Equal(1, staffView.Documents.Count(d => d.FileName == "ceiling-photos.pdf"));
    }

    [Fact]
    public async Task Given_CustomerClaimViews_When_Serialized_Then_ReserveExposureAndReserveHistoryAreAbsent()
    {
        using var customer = await TestHelpers.CustomerClientAsync(fixture);
        using var officer = await TestHelpers.OfficerClientAsync(fixture);
        var policy = await TestHelpers.ActivePolicyAsync(customer, "MOTOR");
        var claim = await TestHelpers.SubmitClaimAsync(customer, policy, 6_000m,
            "Customer visibility scenario with an internal reserve posted on the claim.");
        await TestSupport.PickupAsync(officer, claim.Id);
        await TestSupport.AssessAsync(officer, claim.Id, "Assessment completed with an internal reserve recommendation.", 5_000m);
        await TestSupport.ReserveAsync(officer, claim.Id, 5_000m, "Internal reserve posted for customer visibility check.");

        var payloads = new[]
        {
            await customer.GetStringAsync($"/api/v1/claims/{claim.Id}"),
            await customer.GetStringAsync("/api/v1/claims/my?pageSize=100"),
            await customer.GetStringAsync("/api/v1/customers/me"),
            await customer.GetStringAsync("/api/v1/customers/me/dashboard"),
            await customer.GetStringAsync("/api/v1/policies/my")
        };

        foreach (var json in payloads)
        {
            Assert.DoesNotContain("estimatedReserve", json, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("outstandingExposure", json, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("reserveHistory", json, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("approvedByUserId", json, StringComparison.OrdinalIgnoreCase);
        }

        var staffView = await TestHelpers.GetStaffClaimAsync(officer, claim.Id);
        Assert.Equal(5_000m, staffView.EstimatedReserve);
        Assert.Equal(5_000m, staffView.OutstandingExposure);
    }

    [Fact]
    public async Task Given_DocumentMetadataWithoutFile_When_Downloaded_Then_Returns404()
    {
        using var customer = await TestHelpers.CustomerClientAsync(fixture);
        var policy = await TestHelpers.ActivePolicyAsync(customer, "MOTOR");
        var claim = await TestHelpers.SubmitClaimAsync(customer, policy, 1_000m,
            "Missing document content scenario for download error handling.");
        var upload = await TestSupport.UploadAsync(customer, claim.Id, "stored.pdf", Pdf("Stored document content."));
        Assert.Equal(HttpStatusCode.Created, upload.StatusCode);
        var document = (await upload.Content.ReadFromJsonAsync<DocumentDto>(TestHelpers.Json))!;

        string storedName;
        using (var scope = fixture.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ClaimsDbContext>();
            storedName = (await db.ClaimDocuments.AsNoTracking().SingleAsync(d => d.Id == document.Id)).StoredName;
        }

        var storedPath = Path.Combine(fixture.StorageRoot, claim.Id.ToString("N"), storedName);
        Assert.True(File.Exists(storedPath));
        File.Delete(storedPath);

        var download = await customer.GetAsync($"/api/v1/claims/{claim.Id}/documents/{document.Id}/download");
        Assert.Equal(HttpStatusCode.NotFound, download.StatusCode);
        Assert.Contains("no longer available", await TestHelpers.ProblemDetailAsync(download));
    }
}
