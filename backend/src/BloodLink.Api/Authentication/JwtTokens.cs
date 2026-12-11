using System.Globalization;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using BloodLink.Domain.Identity;
using Microsoft.IdentityModel.Tokens;

namespace BloodLink.Api.Authentication;

internal sealed class JwtTokens
{
    internal const string Issuer = "BloodLink";
    internal const string Audience = "BloodLink.Api";
    internal static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(10);

    internal JwtTokens(string? configuredKey)
    {
        if (string.IsNullOrWhiteSpace(configuredKey))
            return;

        byte[] keyBytes;
        try
        {
            keyBytes = Convert.FromBase64String(configuredKey);
        }
        catch (FormatException)
        {
            throw new InvalidOperationException("Jwt:SigningKey must be a Base64-encoded key.");
        }

        if (keyBytes.Length < 32)
            throw new InvalidOperationException("Jwt:SigningKey must contain at least 32 random bytes.");

        SigningKey = new SymmetricSecurityKey(keyBytes);
    }

    internal SymmetricSecurityKey? SigningKey { get; }

    internal string Create(User user, DateTime now)
    {
        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, user.Id.ToString(CultureInfo.InvariantCulture)),
            new(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString("N"))
        };
        claims.AddRange(user.Roles.Select(role => new Claim("role", role.Role.Code)));
        var token = new JwtSecurityToken(Issuer, Audience, claims, now, now.Add(Lifetime),
            new SigningCredentials(SigningKey!, SecurityAlgorithms.HmacSha256));
        return new JwtSecurityTokenHandler().WriteToken(token);
    }
}
