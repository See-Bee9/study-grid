using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using StudyGrid.Api.Data;

namespace StudyGrid.Api.Auth;

public class AccessOptions
{
    /// <summary>Email domains whose verified accounts may use the site, e.g. "ortn.edu".</summary>
    public string[] AllowedDomains { get; set; } = [];
    /// <summary>Teachers seeded into the allow-list at startup (more can be added by an admin).</summary>
    public string[] TeacherEmails { get; set; } = [];
    /// <summary>Site admins. The only accounts allowed in from outside AllowedDomains.</summary>
    public string[] AdminEmails { get; set; } = [];

    public bool IsAdminEmail(string? email) =>
        email is not null && AdminEmails.Any(a => string.Equals(a.Trim(), email, StringComparison.OrdinalIgnoreCase));

    public bool IsAllowedDomain(string? email)
    {
        if (email is null) return false;
        var at = email.LastIndexOf('@');
        if (at < 0) return false;
        var domain = email[(at + 1)..];
        return AllowedDomains.Any(d => string.Equals(d.Trim().TrimStart('@'), domain, StringComparison.OrdinalIgnoreCase));
    }
}

public enum AccessResult { SignedOut, Allowed, NotVerified, WrongDomain }

public class UserService(AppDb db, IConfiguration config, IHttpClientFactory http, ILogger<UserService> log)
{
    private const string ClaimNamespace = "https://jmsgameguides.net/";

    public AccessOptions Access => config.GetSection("Access").Get<AccessOptions>() ?? new AccessOptions();

    public static string? GetSub(ClaimsPrincipal p) =>
        p.FindFirstValue("sub") ?? p.FindFirstValue(ClaimTypes.NameIdentifier);

    /// <summary>
    /// Loads (or creates) the user record for the signed-in principal and decides whether they may use the site.
    /// Access rule: a verified email in an allowed domain, or a named admin email.
    /// </summary>
    public async Task<(AppUser? user, AccessResult result)> ResolveAsync(ClaimsPrincipal principal, HttpContext? ctx = null, bool retry = true)
    {
        var sub = GetSub(principal);
        if (sub is null) return (null, AccessResult.SignedOut);

        var user = await db.Users.FirstOrDefaultAsync(u => u.Sub == sub);
        var isNew = user is null;
        user ??= new AppUser { Sub = sub };

        var email = Claim(principal, "email");
        var name = Claim(principal, "name");
        var verifiedRaw = Claim(principal, "email_verified");

        // Auth0 access tokens carry no email unless the post-login Action adds it; fall back to /userinfo.
        if (email is null && ctx is not null && (user.Email is null || isNew))
        {
            var info = await FetchUserInfoAsync(ctx);
            email = info.email;
            name ??= info.name;
            verifiedRaw ??= info.verified?.ToString();
        }

        if (email is not null) user.Email = email.Trim().ToLowerInvariant();
        if (name is not null) user.Name = name;
        if (verifiedRaw is not null) user.EmailVerified = string.Equals(verifiedRaw, "true", StringComparison.OrdinalIgnoreCase);
        user.LastSeenAt = DateTime.UtcNow;

        var access = Access;
        var isAdmin = access.IsAdminEmail(user.Email);
        var isTeacher = !isAdmin && user.Email is not null && await db.TeacherEmails.AnyAsync(t => t.Email == user.Email);
        user.Role = isAdmin ? Role.Admin : isTeacher ? Role.Teacher : Role.Student;

        var result = isAdmin ? AccessResult.Allowed
            : !access.IsAllowedDomain(user.Email) ? AccessResult.WrongDomain
            : !user.EmailVerified ? AccessResult.NotVerified
            : AccessResult.Allowed;

        // Only keep records for people who are allowed in.
        if (result == AccessResult.Allowed)
        {
            if (isNew) db.Users.Add(user);
            try
            {
                await db.SaveChangesAsync();
            }
            catch (DbUpdateException ex) when (isNew && retry)
            {
                // Two first requests from the same new person (e.g. the page loading twice at once)
                // both tried to create the record; the other one won. Use its record instead.
                log.LogInformation(ex, "User {Sub} was created by a concurrent request; reloading", sub);
                db.ChangeTracker.Clear();
                return await ResolveAsync(principal, ctx, retry: false);
            }
        }
        else if (!isNew)
        {
            await db.SaveChangesAsync();
        }
        return (user, result);
    }

    /// <summary>Adds the configured teacher emails to the allow-list (idempotent).</summary>
    public static async Task SeedTeachersAsync(AppDb db, AccessOptions access)
    {
        foreach (var raw in access.TeacherEmails)
        {
            var email = raw.Trim().ToLowerInvariant();
            if (email.Length == 0 || await db.TeacherEmails.AnyAsync(t => t.Email == email)) continue;
            db.TeacherEmails.Add(new TeacherEmail { Email = email, AddedBy = "config" });
        }
        await db.SaveChangesAsync();
    }

    private static string? Claim(ClaimsPrincipal p, string type) =>
        p.FindFirstValue(type) ?? p.FindFirstValue(ClaimNamespace + type)
        ?? (type == "email" ? p.FindFirstValue(ClaimTypes.Email) : null);

    private async Task<(string? email, string? name, bool? verified)> FetchUserInfoAsync(HttpContext ctx)
    {
        var domain = config["Auth0:Domain"];
        var header = ctx.Request.Headers.Authorization.ToString();
        var token = header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ? header[7..] : ctx.Request.Query["access_token"].ToString();
        if (string.IsNullOrEmpty(domain) || string.IsNullOrEmpty(token)) return (null, null, null);
        try
        {
            var client = http.CreateClient();
            using var req = new HttpRequestMessage(HttpMethod.Get, $"https://{domain}/userinfo");
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var res = await client.SendAsync(req);
            if (!res.IsSuccessStatusCode) return (null, null, null);
            using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
            var root = doc.RootElement;
            return (
                root.TryGetProperty("email", out var e) ? e.GetString() : null,
                root.TryGetProperty("name", out var n) ? n.GetString() : null,
                root.TryGetProperty("email_verified", out var v) && v.ValueKind is JsonValueKind.True or JsonValueKind.False ? v.GetBoolean() : null);
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "userinfo lookup failed");
            return (null, null, null);
        }
    }
}

/// <summary>Endpoint filter: requires a signed-in, verified school account (or a named admin).</summary>
public class RequireSchoolUserFilter(UserService users) : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var http = context.HttpContext;
        var (user, result) = await users.ResolveAsync(http.User, http);
        switch (result)
        {
            case AccessResult.SignedOut: return Results.Unauthorized();
            case AccessResult.WrongDomain: return Results.Json(new { error = "wrong_domain" }, statusCode: 403);
            case AccessResult.NotVerified: return Results.Json(new { error = "email_not_verified" }, statusCode: 403);
        }
        http.Items["AppUser"] = user;
        return await next(context);
    }
}

public class RequireRoleFilter(Role minimum) : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        if (context.HttpContext.Items["AppUser"] is not AppUser user || user.Role < minimum)
            return Results.Json(new { error = minimum == Role.Admin ? "admin_only" : "teacher_only" }, statusCode: 403);
        return await next(context);
    }
}

public static class HttpContextUserExtensions
{
    public static AppUser AppUser(this HttpContext ctx) => (AppUser)ctx.Items["AppUser"]!;
    public static bool IsTeacher(this AppUser u) => u.Role >= Role.Teacher;
    public static bool IsAdmin(this AppUser u) => u.Role == Role.Admin;
}
