using Chubb.Claims.Api.Common;
using Chubb.Claims.Api.Dtos;
using Chubb.Claims.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Chubb.Claims.Api.Controllers;

[ApiController]
[Authorize(Roles = "CUSTOMER")]
public sealed class CustomersController(ClaimService claimService) : ControllerBase
{
    [HttpGet("api/v1/customers/me")]
    [ProducesResponseType(typeof(CustomerProfileDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<CustomerProfileDto>> Me(CancellationToken ct) =>
        Ok(await claimService.GetCustomerProfileAsync(User.ToActor(), ct));

    [HttpGet("api/v1/customers/me/dashboard")]
    [ProducesResponseType(typeof(CustomerDashboardDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<CustomerDashboardDto>> Dashboard(CancellationToken ct) =>
        Ok(await claimService.GetCustomerDashboardAsync(User.ToActor(), ct));
}

[ApiController]
[Route("api/v1/policies")]
[Authorize(Roles = "CUSTOMER")]
public sealed class PoliciesController(ClaimService claimService) : ControllerBase
{
    [HttpGet("my")]
    [ProducesResponseType(typeof(List<PolicyDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<List<PolicyDto>>> MyPolicies([FromQuery] string? type, CancellationToken ct) =>
        Ok(await claimService.GetMyPoliciesAsync(User.ToActor(), type, ct));
}
