using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace PicoChain.Api.Authentication;

public sealed class AgentGatewayAuthenticationHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    IConfiguration configuration)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string HeaderName = "X-PicoChain-Agent-Token";

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var suppliedToken = Request.Headers[HeaderName].ToString();
        if (string.IsNullOrWhiteSpace(suppliedToken))
        {
            return Task.FromResult(AuthenticateResult.NoResult());
        }

        var configuredToken = configuration["AgentGateway:Token"];
        if (string.IsNullOrWhiteSpace(configuredToken))
        {
            return Task.FromResult(AuthenticateResult.Fail("Agent gateway authentication is not configured."));
        }

        var suppliedHash = SHA256.HashData(Encoding.UTF8.GetBytes(suppliedToken));
        var configuredHash = SHA256.HashData(Encoding.UTF8.GetBytes(configuredToken));
        if (!CryptographicOperations.FixedTimeEquals(suppliedHash, configuredHash))
        {
            return Task.FromResult(AuthenticateResult.Fail("Invalid agent gateway credentials."));
        }

        var claims = new[]
        {
            new Claim(ClaimTypes.Name, "picochain-ai-service"),
            new Claim(ClaimTypes.Role, "AgentService")
        };
        var identity = new ClaimsIdentity(claims, Scheme.Name);
        var principal = new ClaimsPrincipal(identity);
        var ticket = new AuthenticationTicket(principal, Scheme.Name);
        return Task.FromResult(AuthenticateResult.Success(ticket));
    }
}
