using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using AquaErp.Domain.Entities.Security;
using Microsoft.IdentityModel.Tokens;

namespace AquaErp.Infrastructure.Security;

public sealed class JwtOptions
{
    public const string SectionName = "Jwt";

    public string Issuer { get; set; } = "AquaErp";
    public string Audience { get; set; } = "AquaErpClient";
    public string SigningKey { get; set; } = string.Empty;
    public int AccessTokenMinutes { get; set; } = 60;
    public int RefreshTokenDays { get; set; } = 7;
}

public interface ITokenService
{
    (string Token, DateTime ExpiresOn) CreateAccessToken(User user);
    string CreateRefreshToken();
}

/// <summary>
/// Issues short lived access tokens carrying just enough identity to authorise a request.
/// Privileges are deliberately not in the token: an admin revoking a page must take effect on
/// the next request, not when the token happens to expire.
/// </summary>
public sealed class TokenService(JwtOptions options) : ITokenService
{
    public (string Token, DateTime ExpiresOn) CreateAccessToken(User user)
    {
        var expiresOn = DateTime.UtcNow.AddMinutes(options.AccessTokenMinutes);

        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString()),
            new(AquaClaims.UserId, user.Id.ToString()),
            new(AquaClaims.UserCode, user.UserCode),
            new(AquaClaims.UserGroupId, user.UserGroupId.ToString()),
            new(AquaClaims.IsAdministrator, (user.UserGroup?.IsAdministrator ?? false).ToString()),
            new(ClaimTypes.Name, user.Username),
            new(ClaimTypes.GivenName, user.FullName)
        };

        if (!string.IsNullOrWhiteSpace(user.Email))
        {
            claims.Add(new Claim(ClaimTypes.Email, user.Email));
        }

        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(options.SigningKey));
        var token = new JwtSecurityToken(
            issuer: options.Issuer,
            audience: options.Audience,
            claims: claims,
            notBefore: DateTime.UtcNow,
            expires: expiresOn,
            signingCredentials: new SigningCredentials(key, SecurityAlgorithms.HmacSha256));

        return (new JwtSecurityTokenHandler().WriteToken(token), expiresOn);
    }

    public string CreateRefreshToken()
    {
        var bytes = RandomNumberGenerator.GetBytes(64);
        return Convert.ToBase64String(bytes);
    }
}
