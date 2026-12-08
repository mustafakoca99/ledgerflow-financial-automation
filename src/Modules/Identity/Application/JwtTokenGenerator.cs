using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using LedgerFlow.Modules.Identity.Domain;
using Microsoft.IdentityModel.Tokens;

namespace LedgerFlow.Modules.Identity.Application;

public sealed class JwtSettings
{
    public const string SectionName = "Jwt";
    public string Issuer { get; set; } = "LedgerFlow.Api";
    public string Audience { get; set; } = "LedgerFlow.Client";
    public string SecretKey { get; set; } = "LedgerFlow_SuperSecret_FinancialOps_SigningKey_2026_Min32Chars!";
    public int ExpirationMinutes { get; set; } = 480;
}

public interface IJwtTokenGenerator
{
    (string Token, DateTime ExpiresAtUtc) GenerateToken(AppUser user, Company company);
}

public sealed class JwtTokenGenerator(JwtSettings settings) : IJwtTokenGenerator
{
    public (string Token, DateTime ExpiresAtUtc) GenerateToken(AppUser user, Company company)
    {
        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(settings.SecretKey));
        var credentials = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);
        var expiresAt = DateTime.UtcNow.AddMinutes(settings.ExpirationMinutes);

        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, user.Id.ToString()),
            new(ClaimTypes.NameIdentifier, user.Id.ToString()),
            new(JwtRegisteredClaimNames.Email, user.Email),
            new(ClaimTypes.Email, user.Email),
            new(ClaimTypes.Name, user.FullName),
            new("company_id", company.Id.ToString()),
            new("company_name", company.Name),
            new(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString())
        };

        foreach (var role in user.GetRoles())
        {
            claims.Add(new Claim(ClaimTypes.Role, role));
        }

        var token = new JwtSecurityToken(
            issuer: settings.Issuer,
            audience: settings.Audience,
            claims: claims,
            notBefore: DateTime.UtcNow,
            expires: expiresAt,
            signingCredentials: credentials);

        return (new JwtSecurityTokenHandler().WriteToken(token), expiresAt);
    }
}
