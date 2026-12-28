using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Decorex.Api.Domain.Entities;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace Decorex.Api.Shared.Security;

public static class AppRoles
{
    public const string Owner = "Owner";
    public const string Seller = "Seller";
    public const string Customer = "Customer";
}

public static class AppPolicies
{
    // Strict ADR-08 separation: ZERO inheritance from Owner to Seller!
    public const string OwnerOnly = "OwnerOnly";
    public const string SellerOnly = "SellerOnly";
    public const string CustomerOnly = "CustomerOnly";
    public const string OwnerOrSeller = "OwnerOrSeller";
    public const string SellerOrCustomer = "SellerOrCustomer";
    public const string AuthenticatedUser = "AuthenticatedUser";
}

public sealed class JwtOptions
{
    public const string SectionName = "Jwt";
    public string Issuer { get; set; } = "Decorex.Api";
    public string Audience { get; set; } = "Decorex.Frontend";
    public string SigningKey { get; set; } = string.Empty;
    public int ExpirationMinutes { get; set; } = 480;
}

public sealed class JwtTokenService
{
    private readonly JwtOptions _options;

    public JwtTokenService(IOptions<JwtOptions> options)
    {
        _options = options.Value;
    }

    public (string Token, DateTimeOffset ExpiresAtUtc) CreateToken(ApplicationUser user, IList<string> roles, Guid? sessionId = null)
    {
        var expiresAt = DateTimeOffset.UtcNow.AddMinutes(_options.ExpirationMinutes);
        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, user.Id),
            new(ClaimTypes.NameIdentifier, user.Id),
            new(JwtRegisteredClaimNames.Email, user.Email ?? string.Empty),
            new(ClaimTypes.Name, user.FullName),
            new("preferred_language", user.PreferredLanguage),
            new("security_stamp", user.SecurityStamp ?? string.Empty),
            new(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString("N"))
        };
        if (sessionId.HasValue)
        {
            claims.Add(new Claim("sid", sessionId.Value.ToString("N")));
        }

        foreach (var role in roles)
        {
            claims.Add(new Claim(ClaimTypes.Role, role));
        }

        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_options.SigningKey));
        var creds = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);

        var token = new JwtSecurityToken(
            issuer: _options.Issuer,
            audience: _options.Audience,
            claims: claims,
            expires: expiresAt.UtcDateTime,
            signingCredentials: creds);

        return (new JwtSecurityTokenHandler().WriteToken(token), expiresAt);
    }
}
