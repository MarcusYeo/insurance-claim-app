using Chubb.Claims.Api.Common;
using Chubb.Claims.Api.Dtos;
using Chubb.Claims.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Chubb.Claims.Api.Controllers;

[ApiController]
[Route("api/v1/claims")]
[Authorize]
public sealed class ClaimsController(ClaimService claimService) : ControllerBase
{
    [HttpGet("my")]
    [Authorize(Roles = "CUSTOMER")]
    [ProducesResponseType(typeof(PagedResult<CustomerClaimSummaryDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<PagedResult<CustomerClaimSummaryDto>>> MyClaims(
        [FromQuery] string? status, [FromQuery] int page = 1, [FromQuery] int pageSize = 20, CancellationToken ct = default) =>
        Ok(await claimService.GetMyClaimsAsync(User.ToActor(), status, page, pageSize, ct));

    [HttpPost]
    [Authorize(Roles = "CUSTOMER")]
    [ProducesResponseType(typeof(CustomerClaimDetailDto), StatusCodes.Status201Created)]
    public async Task<ActionResult<CustomerClaimDetailDto>> SubmitClaim([FromBody] SubmitClaimRequest request, CancellationToken ct)
    {
        var claim = await claimService.SubmitClaimAsync(User.ToActor(), request, ct);
        return CreatedAtAction(nameof(GetClaim), new { id = claim.Id }, claim);
    }

    [HttpGet("queue")]
    [Authorize(Roles = "CLAIMS_OFFICER,CLAIMS_MANAGER")]
    [ProducesResponseType(typeof(PagedResult<ClaimSummaryDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<PagedResult<ClaimSummaryDto>>> Queue(
        [FromQuery] string? claimType, [FromQuery] string? market, [FromQuery] string? priority,
        [FromQuery] string? search, [FromQuery] DateOnly? dateFrom, [FromQuery] DateOnly? dateTo,
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20, CancellationToken ct = default) =>
        Ok(await claimService.GetQueueAsync(User.ToActor(), claimType, market, priority, search, dateFrom, dateTo, page, pageSize, ct));

    [HttpGet("assigned")]
    [Authorize(Roles = "CLAIMS_OFFICER")]
    [ProducesResponseType(typeof(PagedResult<ClaimSummaryDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<PagedResult<ClaimSummaryDto>>> Assigned(
        [FromQuery] string? status, [FromQuery] string? claimType, [FromQuery] string? market,
        [FromQuery] string? priority, [FromQuery] string? search, [FromQuery] bool? overdue,
        [FromQuery] DateOnly? dateFrom, [FromQuery] DateOnly? dateTo,
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20, CancellationToken ct = default) =>
        Ok(await claimService.GetAssignedAsync(User.ToActor(), status, claimType, market, priority, search, overdue, dateFrom, dateTo, page, pageSize, ct));

    [HttpGet("officer/dashboard")]
    [Authorize(Roles = "CLAIMS_OFFICER")]
    [ProducesResponseType(typeof(OfficerDashboardDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<OfficerDashboardDto>> OfficerDashboard(CancellationToken ct) =>
        Ok(await claimService.GetOfficerDashboardAsync(User.ToActor(), ct));

    [HttpGet("{id:guid}")]
    [Authorize(Roles = "CUSTOMER,CLAIMS_OFFICER,CLAIMS_MANAGER")]
    [ProducesResponseType(typeof(ClaimDetailDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(CustomerClaimDetailDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetClaim(Guid id, CancellationToken ct) =>
        Ok(await claimService.GetClaimAsync(User.ToActor(), id, ct));

    [HttpPost("{id:guid}/documents")]
    [Authorize(Roles = "CUSTOMER,CLAIMS_OFFICER,CLAIMS_MANAGER")]
    [Consumes("multipart/form-data")]
    [ProducesResponseType(typeof(DocumentDto), StatusCodes.Status201Created)]
    public async Task<ActionResult<DocumentDto>> UploadDocument(Guid id, [FromForm] UploadDocumentRequest request, CancellationToken ct)
    {
        var document = await claimService.UploadDocumentAsync(User.ToActor(), id, request.File, request.DocumentType, ct);
        return StatusCode(StatusCodes.Status201Created, document);
    }

    [HttpGet("{id:guid}/documents/{documentId:guid}/download")]
    [Authorize(Roles = "CUSTOMER,CLAIMS_OFFICER,CLAIMS_MANAGER")]
    public async Task<IActionResult> DownloadDocument(Guid id, Guid documentId, CancellationToken ct)
    {
        var (stream, contentType, fileName) = await claimService.DownloadDocumentAsync(User.ToActor(), id, documentId, ct);
        return File(stream, contentType, fileName);
    }

    [HttpPost("{id:guid}/additional-information")]
    [Authorize(Roles = "CUSTOMER")]
    [ProducesResponseType(typeof(CustomerClaimDetailDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<CustomerClaimDetailDto>> AdditionalInformation(
        Guid id, [FromBody] AdditionalInformationRequest request, CancellationToken ct) =>
        Ok(await claimService.RespondToInformationAsync(User.ToActor(), id, request, ct));

    [HttpPost("{id:guid}/pickup")]
    [Authorize(Roles = "CLAIMS_OFFICER")]
    [ProducesResponseType(typeof(ClaimDetailDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<ClaimDetailDto>> Pickup(Guid id, CancellationToken ct) =>
        Ok(await claimService.PickupClaimAsync(User.ToActor(), id, ct));

    [HttpPost("{id:guid}/assign")]
    [Authorize(Roles = "CLAIMS_MANAGER")]
    [ProducesResponseType(typeof(ClaimDetailDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<ClaimDetailDto>> Assign(Guid id, [FromBody] AssignClaimRequest request, CancellationToken ct) =>
        Ok(await claimService.AssignClaimAsync(User.ToActor(), id, request, ct));

    [HttpPost("{id:guid}/assess")]
    [Authorize(Roles = "CLAIMS_OFFICER,CLAIMS_MANAGER")]
    [ProducesResponseType(typeof(ClaimDetailDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<ClaimDetailDto>> Assess(Guid id, [FromBody] AssessClaimRequest request, CancellationToken ct) =>
        Ok(await claimService.AssessClaimAsync(User.ToActor(), id, request, ct));

    [HttpPost("{id:guid}/request-information")]
    [Authorize(Roles = "CLAIMS_OFFICER")]
    [ProducesResponseType(typeof(ClaimDetailDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<ClaimDetailDto>> RequestInformation(
        Guid id, [FromBody] RequestInformationRequest request, CancellationToken ct) =>
        Ok(await claimService.RequestInformationAsync(User.ToActor(), id, request, ct));

    [HttpPost("{id:guid}/reserve")]
    [Authorize(Roles = "CLAIMS_OFFICER,CLAIMS_MANAGER")]
    [ProducesResponseType(typeof(ClaimDetailDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<ClaimDetailDto>> UpdateReserve(Guid id, [FromBody] UpdateReserveRequest request, CancellationToken ct) =>
        Ok(await claimService.UpdateReserveAsync(User.ToActor(), id, request, ct));

    [HttpPost("{id:guid}/approve")]
    [Authorize(Roles = "CLAIMS_OFFICER,CLAIMS_MANAGER")]
    [ProducesResponseType(typeof(ClaimDetailDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<ClaimDetailDto>> Approve(Guid id, [FromBody] ApproveClaimRequest request, CancellationToken ct) =>
        Ok(await claimService.ApproveClaimAsync(User.ToActor(), id, request, ct));

    [HttpPost("{id:guid}/reject")]
    [Authorize(Roles = "CLAIMS_OFFICER,CLAIMS_MANAGER")]
    [ProducesResponseType(typeof(ClaimDetailDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<ClaimDetailDto>> Reject(Guid id, [FromBody] RejectClaimRequest request, CancellationToken ct) =>
        Ok(await claimService.RejectClaimAsync(User.ToActor(), id, request, ct));

    [HttpPost("{id:guid}/settlement")]
    [Authorize(Roles = "CLAIMS_OFFICER,CLAIMS_MANAGER")]
    [ProducesResponseType(typeof(ClaimDetailDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<ClaimDetailDto>> BeginSettlement(Guid id, CancellationToken ct) =>
        Ok(await claimService.BeginSettlementAsync(User.ToActor(), id, ct));

    [HttpPost("{id:guid}/payments")]
    [Authorize(Roles = "CLAIMS_OFFICER")]
    [ProducesResponseType(typeof(ClaimDetailDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<ClaimDetailDto>> RecordPayment(Guid id, [FromBody] RecordPaymentRequest request, CancellationToken ct) =>
        Ok(await claimService.RecordPaymentAsync(User.ToActor(), id, request, ct));
}
