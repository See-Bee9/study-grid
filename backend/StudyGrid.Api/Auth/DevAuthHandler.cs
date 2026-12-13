using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace StudyGrid.Api.Auth;

/// <summary>
/// Local-development-only authentication. Accepts "Authorization: Bearer dev:someone@example.com"
/// (or ?access_token=dev:someone@example.com for SignalR). Never enabled when Auth0 is configured.
/// </summary>
public class DevAuthHandler(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "Dev";

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        string? token = null;
        var header = Request.Headers.Authorization.ToString();
        if (header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)) token = header[7..].Trim();
        token ??= Request.Query["access_token"].ToString();

        if (string.IsNullOrEmpty(token) || !token.StartsWith("dev:")) return Task.FromResult(AuthenticateResult.NoResult());

        var email = token[4..];
        var claims = new[]
        {
            new Claim("sub", "dev|" + email),
            new Claim(ClaimTypes.NameIdentifier, "dev|" + email),
            new Claim("email", email),
            new Claim("email_verified", "true"),
            new Claim("name", email.Split('@')[0]),
        };
        var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, SchemeName));
        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal, SchemeName)));
    }
}
