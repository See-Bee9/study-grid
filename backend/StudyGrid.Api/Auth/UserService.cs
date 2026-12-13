using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using StudyGrid.Api.Data;

namespace StudyGrid.Api.Auth;

public class AccessOptions
{
    /// <summary>Emails that are automatically admins (and always have access).</summary>
    public string[] AdminEmails { get; set; } = [];
}

public class UserService(AppDb db, IConfiguration config, IHttpClientFactory http, ILogger<UserService> log)
{
    public static string? GetSub(ClaimsPrincipal p) =>
        p.FindFirstValue("sub") ?? p.FindFirstValue(ClaimTypes.NameIdentifier);

    /// <summary>Loads (or creates) the user record for the signed-in principal.</summary>
    public async Task<AppUser?> GetOrCreateAsync(ClaimsPrincipal principal, HttpContext? ctx = null)
    {
        var sub = GetSub(principal);
        if (sub is null) return null;

        var user = await db.Users.FirstOrDefaultAsync(u => u.Sub == sub);
        var isNew = user is null;
        user ??= new AppUser { Sub = sub };

        var email = principal.FindFirstValue("email") ?? principal.FindFirstValue(ClaimTypes.Email)
                    ?? principal.Claims.FirstOrDefault(c => c.Type.EndsWith("/email"))?.Value;
        var name = principal.FindFirstValue("name") ?? principal.Claims.FirstOrDefault(c => c.Type.EndsWith("/name"))?.Value;

        // Auth0 access tokens usually carry no email; look it up once from /userinfo.
        if (email is null && user.Email is null && ctx is not null)
        {
            (email, name) = await FetchUserInfoAsync(ctx, name);
        }

        if (email is not null) user.Email = email;
        if (name is not null) user.Name = name;
        user.LastSeenAt = DateTime.UtcNow;

        var admins = config.GetSection("Access").Get<AccessOptions>()?.AdminEmails ?? [];
        if (user.Email is not null && admins.Any(a => string.Equals(a.Trim(), user.Email, StringComparison.OrdinalIgnoreCase)))
        {
            user.IsAdmin = true;
            user.HasAccess = true;
        }

        if (isNew) db.Users.Add(user);
        await db.SaveChangesAsync();
        return user;
    }

    private async Task<(string? email, string? name)> FetchUserInfoAsync(HttpContext ctx, string? name)
    {
        var domain = config["Auth0:Domain"];
        var header = ctx.Request.Headers.Authorization.ToString();
        var token = header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ? header[7..] : ctx.Request.Query["access_token"].ToString();
        if (string.IsNullOrEmpty(domain) || string.IsNullOrEmpty(token)) return (null, name);
        try
        {
            var client = http.CreateClient();
            using var req = new HttpRequestMessage(HttpMethod.Get, $"https://{domain}/userinfo");
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var res = await client.SendAsync(req);
            if (!res.IsSuccessStatusCode) return (null, name);
            using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
            var root = doc.RootElement;
            var email = root.TryGetProperty("email", out var e) ? e.GetString() : null;
            if (root.TryGetProperty("name", out var n)) name = n.GetString();
            return (email, name);
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "userinfo lookup failed");
            return (null, name);
        }
    }
}

/// <summary>Endpoint filter: requires a signed-in user who has redeemed an invite or been approved.</summary>
public class RequireAccessFilter(UserService users) : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var http = context.HttpContext;
        var user = await users.GetOrCreateAsync(http.User, http);
        if (user is null) return Results.Unauthorized();
        if (!user.HasAccess) return Results.Json(new { error = "no_access" }, statusCode: 403);
        http.Items["AppUser"] = user;
        return await next(context);
    }
}

public class RequireAdminFilter : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        if (context.HttpContext.Items["AppUser"] is not AppUser { IsAdmin: true })
            return Results.Json(new { error = "admin_only" }, statusCode: 403);
        return await next(context);
    }
}

public static class HttpContextUserExtensions
{
    public static AppUser AppUser(this HttpContext ctx) => (AppUser)ctx.Items["AppUser"]!;
}
