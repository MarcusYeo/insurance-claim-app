using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Chubb.Claims.Api.Domain;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using SecurityClaim = System.Security.Claims.Claim;

namespace Chubb.Claims.Api.Auth;

public sealed class JwtTokenService(IOptions<JwtOptions> options, TimeProvider timeProvider)
{
    private readonly JwtOptions _options = options.Value;

    public (string Token, DateTimeOffset ExpiresAt) CreateToken(User user, Guid? customerId, Guid? officerId, string? market)
    {
        var now = timeProvider.GetUtcNow();
        var expires = now.AddMinutes(_options.ExpiryMinutes);
        var claims = new List<SecurityClaim>
        {
            new(JwtRegisteredClaimNames.Sub, user.Id.ToString()),
            new(JwtRegisteredClaimNames.Email, user.Email),
            new(ClaimTypes.NameIdentifier, user.Id.ToString()),
            new(ClaimTypes.Name, user.FullName),
            new(ClaimTypes.Email, user.Email),
            new(ClaimTypes.Role, user.Role.ToString()),
            new("role", user.Role.ToString())
        };

        if (customerId.HasValue)
        {
            claims.Add(new SecurityClaim("customerId", customerId.Value.ToString()));
        }

        if (officerId.HasValue)
        {
            claims.Add(new SecurityClaim("officerId", officerId.Value.ToString()));
        }

        if (!string.IsNullOrWhiteSpace(market))
        {
            claims.Add(new SecurityClaim("market", market));
        }

        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_options.SigningKey));
        var credentials = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);
        var token = new JwtSecurityToken(
            issuer: _options.Issuer,
            audience: _options.Audience,
            claims: claims,
            notBefore: now.UtcDateTime,
            expires: expires.UtcDateTime,
            signingCredentials: credentials);

        return (new JwtSecurityTokenHandler().WriteToken(token), expires);
    }
}
