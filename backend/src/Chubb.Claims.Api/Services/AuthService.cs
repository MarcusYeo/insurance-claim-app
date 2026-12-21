using Chubb.Claims.Api.Auth;
using Chubb.Claims.Api.Common;
using Chubb.Claims.Api.Data;
using Chubb.Claims.Api.Domain;
using Chubb.Claims.Api.Dtos;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Chubb.Claims.Api.Services;

public sealed class AuthService(
    ClaimsDbContext db,
    JwtTokenService tokenService,
    IPasswordHasher<User> passwordHasher)
{
    public async Task<LoginResponse> LoginAsync(LoginRequest request, CancellationToken ct)
    {
        var email = (request.Email ?? string.Empty).Trim().ToLowerInvariant();
        var password = request.Password ?? string.Empty;
        if (email.Length == 0 || password.Length == 0)
        {
            throw new ApiException(StatusCodes.Status400BadRequest, "Email and password are required.");
        }

        var user = await db.Users
            .Include(u => u.Customer)
            .Include(u => u.Officer)
            .FirstOrDefaultAsync(u => u.Email.ToLower() == email, ct);

        if (user is null || !user.IsActive)
        {
            throw new ApiException(StatusCodes.Status401Unauthorized, "Invalid email or password.", "Invalid credentials");
        }

        var verification = passwordHasher.VerifyHashedPassword(user, user.PasswordHash, password);
        if (verification == PasswordVerificationResult.Failed)
        {
            throw new ApiException(StatusCodes.Status401Unauthorized, "Invalid email or password.", "Invalid credentials");
        }

        if (verification == PasswordVerificationResult.SuccessRehashNeeded)
        {
            user.PasswordHash = passwordHasher.HashPassword(user, password);
            await db.SaveChangesAsync(ct);
        }

        var market = user.Customer?.Market ?? user.Officer?.Market;
        var (token, expiresAt) = tokenService.CreateToken(user, user.Customer?.Id, user.Officer?.Id, market);

        return new LoginResponse
        {
            AccessToken = token,
            TokenType = "Bearer",
            ExpiresAt = expiresAt,
            User = ToAuthUser(user)
        };
    }

    public async Task<AuthUserDto> GetMeAsync(ActorContext actor, CancellationToken ct)
    {
        var user = await db.Users.AsNoTracking()
                       .Include(u => u.Customer)
                       .Include(u => u.Officer)
                       .FirstOrDefaultAsync(u => u.Id == actor.UserId && u.IsActive, ct)
                   ?? throw new ApiException(StatusCodes.Status401Unauthorized, "User account is no longer active.");

        return ToAuthUser(user);
    }

    private static AuthUserDto ToAuthUser(User user) => new()
    {
        Id = user.Id,
        Email = user.Email,
        FullName = user.FullName,
        Role = user.Role.ToString(),
        CustomerId = user.Customer?.Id,
        OfficerId = user.Officer?.Id,
        Market = user.Customer?.Market ?? user.Officer?.Market
    };
}
