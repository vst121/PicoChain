using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Microsoft.IdentityModel.Tokens;

namespace PicoChain.Tests;

internal static class TestAuthTokenFactory
{
    public const string SigningKey = "picochain-test-signing-key-not-for-production";
    public const string AgentGatewayToken = "picochain-test-agent-gateway-token-not-for-production";

    public static string Create(string userName, string role)
    {
        var credentials = new SigningCredentials(
            new SymmetricSecurityKey(Encoding.UTF8.GetBytes(SigningKey)),
            SecurityAlgorithms.HmacSha256);
        var token = new JwtSecurityToken(
            issuer: "picochain-local",
            audience: "picochain-api",
            claims:
            [
                new Claim(ClaimTypes.Name, userName),
                new Claim(ClaimTypes.Role, role)
            ],
            expires: DateTime.UtcNow.AddMinutes(30),
            signingCredentials: credentials);
        return new JwtSecurityTokenHandler().WriteToken(token);
    }
}
