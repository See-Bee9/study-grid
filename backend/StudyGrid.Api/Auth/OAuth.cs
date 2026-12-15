using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using StudyGrid.Api.Data;

namespace StudyGrid.Api.Auth;

/// <summary>
/// Eagle Quest is its own OAuth 2.1 authorization server for the teacher MCP endpoint, as the MCP
/// authorization spec asks: protected resource metadata (RFC 9728), server metadata (RFC 8414),
/// dynamic client registration (RFC 7591), authorization code + PKCE S256, resource indicators
/// (RFC 8707) and rotating refresh tokens. Teachers sign in on the normal login page and approve
/// the app on /oauth/authorize (a Next.js page that calls /api/oauth/authorize below).
/// Teachers can also create personal access tokens for clients that take a pasted key.
/// </summary>
public static class OAuth
{
    public const string Scope = "studygrid";
    public const string PatPrefix = "sgp_";
    public static readonly TimeSpan AccessTokenLife = TimeSpan.FromHours(1);
    public static readonly TimeSpan RefreshTokenLife = TimeSpan.FromDays(30);
    public static readonly TimeSpan CodeLife = TimeSpan.FromMinutes(5);

    public static string BaseUrl(this AuthOptions o) => o.PublicUrl.TrimEnd('/');
    public static string McpUrl(this AuthOptions o) => o.BaseUrl() + "/mcp";
    public static string ResourceMetadataUrl(this AuthOptions o) => o.BaseUrl() + "/.well-known/oauth-protected-resource/mcp";

    public static string NewToken(int bytes = 32) =>
        Convert.ToBase64String(RandomNumberGenerator.GetBytes(bytes)).Replace('+', '-').Replace('/', '_').TrimEnd('=');

    public static void MapOAuth(this WebApplication app)
    {
        // ---- Discovery ----
        IResult ProtectedResource(AuthOptions o) => Results.Json(new
        {
            resource = o.McpUrl(),
            authorization_servers = new[] { o.BaseUrl() },
            scopes_supported = new[] { Scope },
            bearer_methods_supported = new[] { "header" },
            resource_name = "Eagle Quest",
        });
        app.MapGet("/.well-known/oauth-protected-resource", ProtectedResource);
        app.MapGet("/.well-known/oauth-protected-resource/mcp", ProtectedResource);

        app.MapGet("/.well-known/oauth-authorization-server", (AuthOptions o) => Results.Json(new
        {
            issuer = o.BaseUrl(),
            authorization_endpoint = o.BaseUrl() + "/oauth/authorize",
            token_endpoint = o.BaseUrl() + "/oauth/token",
            registration_endpoint = o.BaseUrl() + "/oauth/register",
            response_types_supported = new[] { "code" },
            grant_types_supported = new[] { "authorization_code", "refresh_token" },
            code_challenge_methods_supported = new[] { "S256" },
            token_endpoint_auth_methods_supported = new[] { "none" },
            scopes_supported = new[] { Scope, "offline_access" },
            authorization_response_iss_parameter_supported = true,
            service_documentation = o.BaseUrl() + "/account",
        }));

        // ---- Dynamic client registration ----
        app.MapPost("/oauth/register", async (HttpContext ctx, AppDb db) =>
        {
            RegisterRequest? req;
            try { req = await ctx.Request.ReadFromJsonAsync<RegisterRequest>(); }
            catch (Exception) { req = null; }
            if (req is null) return RegError("invalid_client_metadata", "Send the client metadata as JSON.");

            var uris = (req.RedirectUris ?? []).Select(u => (u ?? "").Trim()).Distinct().ToList();
            if (uris.Count is 0 or > 5) return RegError("invalid_redirect_uri", "Give 1 to 5 redirect_uris.");
            foreach (var u in uris)
                if (!AllowedRedirect(u)) return RegError("invalid_redirect_uri", $"Redirect URI not allowed: {Short(u)}. Use https, or http on localhost.");
            if (req.GrantTypes is { Count: > 0 } g && !g.Contains("authorization_code"))
                return RegError("invalid_client_metadata", "Only the authorization_code grant is supported.");

            var name = (req.ClientName ?? "").Trim();
            if (name.Length == 0) name = "Unnamed app";
            if (name.Length > 80) name = name[..80];

            var client = new OAuthClient { ClientId = "sgc_" + NewToken(18), Name = name, RedirectUrisJson = JsonSerializer.Serialize(uris) };
            db.OAuthClients.Add(client);
            await db.SaveChangesAsync();
            return Results.Json(new
            {
                client_id = client.ClientId,
                client_id_issued_at = new DateTimeOffset(client.CreatedAt).ToUnixTimeSeconds(),
                client_name = client.Name,
                redirect_uris = uris,
                grant_types = new[] { "authorization_code", "refresh_token" },
                response_types = new[] { "code" },
                token_endpoint_auth_method = "none",
            }, statusCode: 201);
        }).RequireRateLimiting("oauth-register");

        // ---- Approve page support (called by the Next.js /oauth/authorize page through the BFF) ----
        var api = app.MapGroup("/api/oauth");

        // Checks the request before the approve page is shown. No sign-in needed.
        api.MapGet("/authorize", async ([AsParameters] AuthorizeParams p, AppDb db, AuthOptions o) =>
        {
            var (client, error, redirectError) = await Check(p, db, o);
            if (error is not null) return Results.BadRequest(new { error, redirect = redirectError });
            var uri = new Uri(p.redirect_uri!);
            return Results.Ok(new
            {
                clientName = client!.Name,
                redirectHost = uri.IsLoopback ? "this computer (localhost)" : uri.Host,
                loopback = uri.IsLoopback,
            });
        });

        // The teacher pressed Allow or Cancel. Returns where to send the browser.
        api.MapPost("/authorize", async (AuthorizeDecision d, HttpContext ctx, AppDb db, AuthOptions o) =>
        {
            var me = ctx.AppUser();
            var p = d.Params;
            var (client, error, redirectError) = await Check(p, db, o);
            if (error is not null) return Results.BadRequest(new { error, redirect = redirectError });
            if (!d.Approve) return Results.Ok(new { redirect = WithQuery(p.redirect_uri!, ("error", "access_denied"), ("state", p.state), ("iss", o.BaseUrl())) });

            var code = NewToken();
            db.OAuthCodes.Add(new OAuthCode
            {
                CodeHash = Accounts.Hash(code),
                ClientId = client!.ClientId,
                UserId = me.Id,
                RedirectUri = p.redirect_uri!,
                CodeChallenge = p.code_challenge!,
                Scope = p.scope,
                Resource = o.McpUrl(),
                ExpiresAt = DateTime.UtcNow + CodeLife,
            });
            await db.SaveChangesAsync();
            return Results.Ok(new { redirect = WithQuery(p.redirect_uri!, ("code", code), ("state", p.state), ("iss", o.BaseUrl())) });
        }).AddEndpointFilter(new RequireAccountFilter(Role.Teacher));

        // ---- Token endpoint ----
        app.MapPost("/oauth/token", async (HttpContext ctx, AppDb db, AuthOptions o, ILoggerFactory lf) =>
        {
            ctx.Response.Headers.CacheControl = "no-store";
            if (!ctx.Request.HasFormContentType) return TokenError("invalid_request", "Use application/x-www-form-urlencoded.");
            var f = await ctx.Request.ReadFormAsync();
            var clientId = f["client_id"].ToString();
            var now = DateTime.UtcNow;

            switch (f["grant_type"].ToString())
            {
                case "authorization_code":
                {
                    var code = f["code"].ToString();
                    if (code.Length is 0 or > 200) return TokenError("invalid_grant", "Missing code.");
                    var hash = Accounts.Hash(code);
                    var row = await db.OAuthCodes.FirstOrDefaultAsync(c => c.CodeHash == hash);
                    if (row is null || row.UsedAt is not null || row.ExpiresAt < now) return TokenError("invalid_grant", "The code is invalid, used or expired.");
                    row.UsedAt = now; // one use, even if the checks below fail
                    await db.SaveChangesAsync();
                    if (row.ClientId != clientId) return TokenError("invalid_grant", "The code was issued to another client.");
                    if (row.RedirectUri != f["redirect_uri"].ToString()) return TokenError("invalid_grant", "redirect_uri doesn't match.");
                    if (!ResourceOk(f["resource"].ToString(), o)) return TokenError("invalid_target", "Unknown resource.");
                    var verifier = f["code_verifier"].ToString();
                    if (verifier.Length is < 43 or > 128 || Pkce(verifier) != row.CodeChallenge) return TokenError("invalid_grant", "PKCE check failed.");

                    var user = await db.Users.FindAsync(row.UserId);
                    if (user is null || user.Disabled) return TokenError("invalid_grant", "That account is turned off.");
                    var grant = new OAuthGrant { ClientId = clientId, UserId = user.Id, Scope = row.Scope, Resource = row.Resource, SessionVersion = user.SessionVersion, LastUsedAt = now };
                    db.OAuthGrants.Add(grant);
                    await db.SaveChangesAsync();
                    return await Issue(grant, user, db, o);
                }
                case "refresh_token":
                {
                    var token = f["refresh_token"].ToString();
                    if (token.Length is 0 or > 200) return TokenError("invalid_grant", "Missing refresh_token.");
                    var hash = Accounts.Hash(token);
                    var row = await db.OAuthRefreshTokens.FirstOrDefaultAsync(r => r.TokenHash == hash);
                    if (row is null) return TokenError("invalid_grant", "Unknown refresh token.");
                    var grant = await db.OAuthGrants.FindAsync(row.GrantId);
                    if (grant is null || grant.RevokedAt is not null) return TokenError("invalid_grant", "This app was disconnected.");
                    if (row.UsedAt is not null)
                    {
                        // A refresh token was used twice: someone may have copied it. End this connection.
                        grant.RevokedAt = now;
                        await db.SaveChangesAsync();
                        lf.CreateLogger("OAuth").LogWarning("Refresh token reuse for grant {Grant}; grant revoked", grant.Id);
                        return TokenError("invalid_grant", "Refresh token already used.");
                    }
                    if (row.ExpiresAt < now) return TokenError("invalid_grant", "Refresh token expired.");
                    if (grant.ClientId != clientId) return TokenError("invalid_grant", "The token was issued to another client.");
                    var user = await db.Users.FindAsync(grant.UserId);
                    if (user is null || user.Disabled || user.SessionVersion != grant.SessionVersion) return TokenError("invalid_grant", "Sign in again.");
                    row.UsedAt = now;
                    grant.LastUsedAt = now;
                    await db.SaveChangesAsync();
                    return await Issue(grant, user, db, o);
                }
                default:
                    return TokenError("unsupported_grant_type", "Use authorization_code or refresh_token.");
            }
        }).RequireRateLimiting("oauth-token").DisableAntiforgery();
    }

    // ---------- Validating access to /mcp ----------

    /// <summary>The teacher behind an MCP bearer token (OAuth access token or personal access token), or null.</summary>
    public static async Task<AppUser?> ValidateMcpTokenAsync(string token, AppDb db, AuthOptions o)
    {
        var now = DateTime.UtcNow;
        if (token.StartsWith(PatPrefix, StringComparison.Ordinal))
        {
            if (token.Length > 200) return null;
            var hash = Accounts.Hash(token);
            var pat = await db.PersonalAccessTokens.FirstOrDefaultAsync(t => t.TokenHash == hash);
            if (pat is null || pat.RevokedAt is not null || pat.ExpiresAt < now) return null;
            var u = await db.Users.FindAsync(pat.UserId);
            if (u is null || u.Disabled || u.SessionVersion != pat.SessionVersion) return null;
            if (pat.LastUsedAt is null || now - pat.LastUsedAt > TimeSpan.FromMinutes(5))
            {
                pat.LastUsedAt = now;
                await db.SaveChangesAsync();
            }
            return u;
        }

        var result = await new JsonWebTokenHandler().ValidateTokenAsync(token, new TokenValidationParameters
        {
            ValidIssuer = o.BaseUrl(),
            ValidAudience = o.McpUrl(),
            IssuerSigningKey = o.Key(),
            ClockSkew = TimeSpan.FromMinutes(1),
        });
        if (!result.IsValid) return null;
        var sub = result.Claims.TryGetValue("sub", out var s) ? s as string : null;
        var gid = result.Claims.TryGetValue("gid", out var g) ? Convert.ToInt32(g) : 0;
        var grant = await db.OAuthGrants.FindAsync(gid);
        if (grant is null || grant.RevokedAt is not null) return null;
        var user = await db.Users.FindAsync(grant.UserId);
        if (user is null || user.Sub != sub || user.Disabled || user.SessionVersion != grant.SessionVersion) return null;
        return user;
    }

    /// <summary>Middleware for /mcp: requires a valid bearer token, otherwise answers 401 pointing at the resource metadata.</summary>
    public static IApplicationBuilder UseMcpAuth(this IApplicationBuilder app) => app.UseWhen(
        ctx => ctx.Request.Path.StartsWithSegments("/mcp"),
        branch => branch.Use(async (ctx, next) =>
        {
            var o = ctx.RequestServices.GetRequiredService<AuthOptions>();
            var header = ctx.Request.Headers.Authorization.ToString();
            var token = header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ? header[7..].Trim() : "";
            AppUser? user = null;
            if (token.Length > 0)
                user = await ValidateMcpTokenAsync(token, ctx.RequestServices.GetRequiredService<AppDb>(), o);
            if (user is null)
            {
                var err = token.Length > 0 ? ", error=\"invalid_token\"" : "";
                ctx.Response.StatusCode = StatusCodes.Status401Unauthorized;
                ctx.Response.Headers.WWWAuthenticate = $"Bearer resource_metadata=\"{o.ResourceMetadataUrl()}\", scope=\"{Scope}\"{err}";
                return;
            }
            ctx.Items["AppUser"] = user;
            ctx.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", user.Sub), new Claim("name", user.DisplayName)], "mcp"));
            await next();
        }));

    // ---------- Helpers ----------

    private static async Task<IResult> Issue(OAuthGrant grant, AppUser user, AppDb db, AuthOptions o)
    {
        var access = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = o.BaseUrl(),
            Audience = grant.Resource,
            Expires = DateTime.UtcNow + AccessTokenLife,
            Subject = new ClaimsIdentity([
                new Claim("sub", user.Sub),
                new Claim("gid", grant.Id.ToString(), ClaimValueTypes.Integer),
                new Claim("client_id", grant.ClientId),
                new Claim("scope", Scope),
            ]),
            SigningCredentials = new SigningCredentials(o.Key(), SecurityAlgorithms.HmacSha256),
        });
        var refresh = NewToken();
        db.OAuthRefreshTokens.Add(new OAuthRefreshToken { TokenHash = Accounts.Hash(refresh), GrantId = grant.Id, ExpiresAt = DateTime.UtcNow + RefreshTokenLife });
        await db.SaveChangesAsync();
        return Results.Json(new
        {
            access_token = access,
            token_type = "Bearer",
            expires_in = (int)AccessTokenLife.TotalSeconds,
            refresh_token = refresh,
            scope = Scope,
        });
    }

    private static async Task<(OAuthClient? client, string? error, string? redirect)> Check(AuthorizeParams p, AppDb db, AuthOptions o)
    {
        // Problems with the client or redirect URI are shown on the page, never redirected (RFC 6749 4.1.2.1).
        var client = string.IsNullOrEmpty(p.client_id) ? null : await db.OAuthClients.FirstOrDefaultAsync(c => c.ClientId == p.client_id);
        if (client is null) return (null, "This app isn't registered with Eagle Quest. Try connecting again from the app.", null);
        if (string.IsNullOrEmpty(p.redirect_uri) || !RedirectMatches(client.RedirectUris(), p.redirect_uri))
            return (null, "This app asked to send you somewhere it didn't register. Nothing was shared.", null);

        string Bounce(string err, string desc) => WithQuery(p.redirect_uri, ("error", err), ("error_description", desc), ("state", p.state), ("iss", o.BaseUrl()));
        if (p.response_type != "code") return (null, "Unsupported request.", Bounce("unsupported_response_type", "Only code is supported."));
        if (string.IsNullOrEmpty(p.code_challenge) || p.code_challenge_method != "S256" || p.code_challenge.Length is < 43 or > 128)
            return (null, "This app didn't use the required security check (PKCE).", Bounce("invalid_request", "PKCE with S256 is required."));
        if (!ResourceOk(p.resource, o)) return (null, "This app asked for something other than Eagle Quest.", Bounce("invalid_target", "Unknown resource."));
        return (client, null, null);
    }

    private static bool ResourceOk(string? resource, AuthOptions o) =>
        string.IsNullOrEmpty(resource) || resource.TrimEnd('/') == o.McpUrl() || resource.TrimEnd('/') == o.BaseUrl();

    public static bool AllowedRedirect(string uri)
    {
        if (uri.Length > 500 || !Uri.TryCreate(uri, UriKind.Absolute, out var u) || u.Fragment.Length > 0) return false;
        return u.Scheme == "https" || (u.Scheme == "http" && u.IsLoopback);
    }

    /// <summary>Exact match, except loopback redirects may use any port (RFC 8252 7.3), which local MCP clients need.</summary>
    private static bool RedirectMatches(List<string> registered, string requested)
    {
        if (registered.Contains(requested)) return true;
        if (!Uri.TryCreate(requested, UriKind.Absolute, out var req) || req.Scheme != "http" || !req.IsLoopback) return false;
        return registered.Any(r => Uri.TryCreate(r, UriKind.Absolute, out var reg) && reg.Scheme == "http" && reg.IsLoopback
            && reg.Host == req.Host && reg.AbsolutePath == req.AbsolutePath && reg.Query == req.Query);
    }

    private static string Pkce(string verifier) =>
        Convert.ToBase64String(SHA256.HashData(Encoding.ASCII.GetBytes(verifier))).Replace('+', '-').Replace('/', '_').TrimEnd('=');

    private static string WithQuery(string uri, params (string key, string? value)[] pairs)
    {
        var sb = new StringBuilder(uri);
        var sep = uri.Contains('?') ? '&' : '?';
        foreach (var (k, v) in pairs)
        {
            if (v is null) continue;
            sb.Append(sep).Append(k).Append('=').Append(Uri.EscapeDataString(v));
            sep = '&';
        }
        return sb.ToString();
    }

    private static string Short(string s) => s.Length > 60 ? s[..60] + "…" : s;

    private static IResult RegError(string error, string desc) => Results.Json(new { error, error_description = desc }, statusCode: 400);
    private static IResult TokenError(string error, string desc) => Results.Json(new { error, error_description = desc }, statusCode: 400);
}

public record RegisterRequest(
    [property: JsonPropertyName("client_name")] string? ClientName,
    [property: JsonPropertyName("redirect_uris")] List<string?>? RedirectUris,
    [property: JsonPropertyName("grant_types")] List<string>? GrantTypes);

#pragma warning disable IDE1006 // OAuth parameter names
public record AuthorizeParams(string? response_type, string? client_id, string? redirect_uri, string? code_challenge,
    string? code_challenge_method, string? state, string? scope, string? resource);
#pragma warning restore IDE1006

public record AuthorizeDecision(AuthorizeParams Params, bool Approve);
