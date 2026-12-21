using Chubb.Claims.Api.Common;
using Chubb.Claims.Api.Dtos;
using Chubb.Claims.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Chubb.Claims.Api.Controllers;

/// <summary>
/// Management-only endpoints. Every route requires the CLAIMS_MANAGER role; this is enforced here
/// and cannot be bypassed by hiding navigation in the Angular client.
/// </summary>
[ApiController]
[Route("api/v1/manager")]
[Authorize(Roles = "CLAIMS_MANAGER")]
public sealed class ManagerController(ManagerService managerService, ExposureReadService exposureReadService) : ControllerBase
{
    [HttpGet("dashboard")]
    [ProducesResponseType(typeof(ManagerDashboardDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<ManagerDashboardDto>> Dashboard(CancellationToken ct) =>
        Ok(await managerService.GetDashboardAsync(ct));

    [HttpGet("workload")]
    [ProducesResponseType(typeof(ManagerWorkloadDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<ManagerWorkloadDto>> Workload(CancellationToken ct) =>
        Ok(await managerService.GetWorkloadAsync(ct));

    [HttpGet("performance")]
    [ProducesResponseType(typeof(ManagerPerformanceDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<ManagerPerformanceDto>> Performance(
        [FromQuery] DateTimeOffset? from, [FromQuery] DateTimeOffset? to, CancellationToken ct) =>
        Ok(await managerService.GetPerformanceAsync(from, to, ct));

    [HttpGet("claims")]
    [ProducesResponseType(typeof(PagedResult<ClaimSummaryDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<PagedResult<ClaimSummaryDto>>> Claims(
        [FromQuery] string? status, [FromQuery] string? market, [FromQuery] string? claimType,
        [FromQuery] string? priority, [FromQuery] Guid? assignedOfficerId, [FromQuery] bool? unassigned,
        [FromQuery] bool? overdue, [FromQuery] string? search, [FromQuery] DateOnly? dateFrom,
        [FromQuery] DateOnly? dateTo, [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        CancellationToken ct = default) =>
        Ok(await managerService.GetClaimsAsync(status, market, claimType, priority, assignedOfficerId, unassigned,
            overdue, search, dateFrom, dateTo, page, pageSize, ct));

    [HttpGet("officers")]
    [ProducesResponseType(typeof(List<OfficerDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<List<OfficerDto>>> Officers(CancellationToken ct) =>
        Ok(await managerService.GetOfficersAsync(ct));

    [HttpGet("exposure")]
    [ProducesResponseType(typeof(ExposureResponseDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<ExposureResponseDto>> Exposure(CancellationToken ct) =>
        Ok(await exposureReadService.GetExposureAsync(ct));

    [HttpGet("exposure/history")]
    [ProducesResponseType(typeof(ExposureHistoryResponseDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<ExposureHistoryResponseDto>> ExposureHistory(
        [FromQuery] int days = 14, [FromQuery] string? eventType = null, [FromQuery] string? market = null,
        [FromQuery] Guid? claimId = null, [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        CancellationToken ct = default) =>
        Ok(await exposureReadService.GetHistoryAsync(days, eventType, market, claimId, page, pageSize, ct));
}
