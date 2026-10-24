using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using KayipEsya.Api.Models;
using Microsoft.IdentityModel.Tokens;

namespace KayipEsya.Api.Services;

public sealed class JwtTokenService(IConfiguration config)
{
    public string Create(AppUser user)
    {
        string secret = config["Jwt:Secret"]!;
        var creds = new SigningCredentials(
            new SymmetricSecurityKey(Encoding.UTF8.GetBytes(secret)),
            SecurityAlgorithms.HmacSha256);
        var claims = new[]
        {
            new Claim(JwtRegisteredClaimNames.Sub, user.Id.ToString()),
            new Claim(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString()),
            new Claim("type", "access")
        };
        DateTime now = DateTime.UtcNow;
        int minutes = Math.Clamp(config.GetValue<int?>("Jwt:AccessMinutes") ?? 60, 5, 1440);
        var jwt = new JwtSecurityToken(
            issuer: config["Jwt:Issuer"], audience: config["Jwt:Audience"], claims: claims,
            notBefore: now, expires: now.AddMinutes(minutes), signingCredentials: creds);
        return new JwtSecurityTokenHandler().WriteToken(jwt);
    }
}
