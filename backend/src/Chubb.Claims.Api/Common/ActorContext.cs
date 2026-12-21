using System.Security.Claims;
using Chubb.Claims.Api.Domain;

namespace Chubb.Claims.Api.Common;

public sealed record ActorContext(
    Guid UserId,
    UserRole Role,
    Guid? CustomerId,
    Guid? OfficerId,
    string FullName,
    string Email);

public static class ClaimsPrincipalExtensions
{
    public static ActorContext ToActor(this ClaimsPrincipal principal)
    {
        var userIdValue = principal.FindFirstValue(ClaimTypes.NameIdentifier)
                          ?? principal.FindFirstValue("sub")
                          ?? throw new ApiException(StatusCodes.Status401Unauthorized, "Authentication is required.");
        var roleValue = principal.FindFirstValue(ClaimTypes.Role)
                        ?? principal.FindFirstValue("role")
                        ?? throw new ApiException(StatusCodes.Status401Unauthorized, "Role claim is missing.");
        if (!Guid.TryParse(userIdValue, out var userId) || !Enum.TryParse<UserRole>(roleValue, true, out var role))
        {
            throw new ApiException(StatusCodes.Status401Unauthorized, "Invalid authentication token.");
        }

        return new ActorContext(
            userId,
            role,
            ParseNullableGuid(principal.FindFirstValue("customerId")),
            ParseNullableGuid(principal.FindFirstValue("officerId")),
            principal.FindFirstValue(ClaimTypes.Name) ?? principal.FindFirstValue("name") ?? "User",
            principal.FindFirstValue(ClaimTypes.Email) ?? principal.FindFirstValue("email") ?? string.Empty);
    }

    private static Guid? ParseNullableGuid(string? value) =>
        Guid.TryParse(value, out var parsed) ? parsed : null;
}
