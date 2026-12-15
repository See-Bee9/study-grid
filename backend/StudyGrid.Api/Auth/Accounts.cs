using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using StudyGrid.Api.Data;

namespace StudyGrid.Api.Auth;

public class AuthOptions
{
    /// <summary>HMAC key for session tokens, at least 32 bytes (base64 or plain text). Required outside Development.</summary>
    public string SigningKey { get; set; } = "";
    /// <summary>Public site address, used to build invite links, e.g. https://jmsgameguides.net</summary>
    public string PublicUrl { get; set; } = "http://localhost:3000";
    public int SessionHours { get; set; } = 12;
    public int InviteDays { get; set; } = 7;

    public const string Issuer = "study-grid";

    public SymmetricSecurityKey Key()
    {
        var bytes = SigningKey.Length > 0 ? Encoding.UTF8.GetBytes(SigningKey) : [];
        if (bytes.Length < 32) throw new InvalidOperationException("Auth:SigningKey must be at least 32 characters.");
        return new SymmetricSecurityKey(bytes);
    }
}

public record LoginResult(string? Token, AppUser? User, string? Error);

/// <summary>Teacher and admin accounts: passwords, single-use invite links and session tokens.</summary>
public class Accounts(AppDb db, AuthOptions options, ILogger<Accounts> log)
{
    private static readonly PasswordHasher<AppUser> Hasher = new();
    public const int MaxFailures = 5;
    public static readonly TimeSpan LockFor = TimeSpan.FromMinutes(15);
    public const int MinPasswordLength = 10;

    // ---------- Sessions ----------

    public string IssueToken(AppUser u)
    {
        var handler = new JsonWebTokenHandler();
        return handler.CreateToken(new SecurityTokenDescriptor
        {
            Issuer = AuthOptions.Issuer,
            Audience = AuthOptions.Issuer,
            Expires = DateTime.UtcNow.AddHours(options.SessionHours),
            Subject = new ClaimsIdentity([
                new Claim("sub", u.Sub),
                new Claim("name", u.DisplayName),
                new Claim("role", u.Role.ToString().ToLowerInvariant()),
                new Claim("sv", u.SessionVersion.ToString()),
            ]),
            SigningCredentials = new SigningCredentials(options.Key(), SecurityAlgorithms.HmacSha256),
        });
    }

    /// <summary>
    /// A token that only opens the live-game connection and lasts two minutes. The host screen's script
    /// asks for one each time it connects, so the session token itself never leaves the httpOnly cookie.
    /// </summary>
    public string IssueHubToken(AppUser u)
    {
        var handler = new JsonWebTokenHandler();
        return handler.CreateToken(new SecurityTokenDescriptor
        {
            Issuer = AuthOptions.Issuer,
            Audience = AuthOptions.Issuer,
            Expires = DateTime.UtcNow + HubTokenLife,
            Subject = new ClaimsIdentity([
                new Claim("sub", u.Sub),
                new Claim("sv", u.SessionVersion.ToString()),
                new Claim("use", HubUse),
            ]),
            SigningCredentials = new SigningCredentials(options.Key(), SecurityAlgorithms.HmacSha256),
        });
    }

    public const string HubUse = "hub";
    public static readonly TimeSpan HubTokenLife = TimeSpan.FromMinutes(2);

    public async Task<LoginResult> LoginAsync(string? username, string? password)
    {
        var name = Normalize(username);
        var user = await db.Users.FirstOrDefaultAsync(u => u.Username == name);
        const string bad = "That username and password don't match.";
        if (user is null || user.Disabled)
        {
            // Same work and message whether or not the account exists.
            Hasher.VerifyHashedPassword(new AppUser { Username = "", DisplayName = "", PasswordHash = "" }, DummyHash, password ?? "");
            return new(null, null, bad);
        }
        var now = DateTime.UtcNow;
        if (user.LockedUntil > now)
            return new(null, null, "Too many wrong tries. Wait 15 minutes, or ask the site admin for a reset link.");

        var result = Hasher.VerifyHashedPassword(user, user.PasswordHash, password ?? "");
        if (result == PasswordVerificationResult.Failed)
        {
            user.FailedLogins++;
            if (user.FailedLogins >= MaxFailures)
            {
                user.LockedUntil = now + LockFor;
                user.FailedLogins = 0;
                log.LogWarning("Account {User} locked after repeated failed sign-ins", user.Username);
            }
            await db.SaveChangesAsync();
            return new(null, null, bad);
        }
        if (result == PasswordVerificationResult.SuccessRehashNeeded) user.PasswordHash = Hasher.HashPassword(user, password!);
        user.FailedLogins = 0;
        user.LockedUntil = null;
        user.LastSeenAt = now;
        await db.SaveChangesAsync();
        return new(IssueToken(user), user, null);
    }

    /// <summary>The signed-in account behind a validated token, or null if it was disabled or its sessions were ended.</summary>
    /// <param name="forHub">True only for the live-game connection, the one place a hub token is accepted.</param>
    public async Task<AppUser?> FromPrincipalAsync(ClaimsPrincipal p, bool forHub = false)
    {
        var sub = p.FindFirstValue("sub");
        if (sub is null) return null;
        if (!forHub && p.FindFirstValue("use") is not null) return null; // a hub token is no use anywhere else
        var user = await db.Users.FirstOrDefaultAsync(u => u.Sub == sub);
        if (user is null || user.Disabled || p.FindFirstValue("sv") != user.SessionVersion.ToString()) return null;
        return user;
    }

    // ---------- Invites ----------

    public async Task<(Invite invite, string link)> CreateInviteAsync(Role role, string? note, string? createdBy, int? forUserId = null)
    {
        var token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(24)).Replace('+', '-').Replace('/', '_').TrimEnd('=');
        var invite = new Invite
        {
            TokenHash = Hash(token),
            Role = role,
            Note = Trim(note, 80),
            ForUserId = forUserId,
            CreatedBy = createdBy,
            ExpiresAt = DateTime.UtcNow.AddDays(options.InviteDays),
        };
        db.Invites.Add(invite);
        await db.SaveChangesAsync();
        return (invite, $"{options.PublicUrl.TrimEnd('/')}/invite/{token}");
    }

    public async Task<Invite?> FindOpenInviteAsync(string? token)
    {
        if (string.IsNullOrWhiteSpace(token) || token.Length > 100) return null;
        var hash = Hash(token);
        var invite = await db.Invites.FirstOrDefaultAsync(i => i.TokenHash == hash);
        return invite is not null && invite.IsOpen(DateTime.UtcNow) ? invite : null;
    }

    /// <summary>Uses an invite: creates the account (or sets a new password for a reset link) and signs in.</summary>
    public async Task<LoginResult> RedeemAsync(string token, string? username, string? displayName, string? password)
    {
        var invite = await FindOpenInviteAsync(token);
        if (invite is null) return new(null, null, "This link has expired or was already used. Ask the site admin for a new one.");
        if ((password ?? "").Length < MinPasswordLength) return new(null, null, $"Use a password of at least {MinPasswordLength} characters.");

        AppUser? user;
        if (invite.ForUserId is int id)
        {
            user = await db.Users.FindAsync(id);
            if (user is null || user.Disabled) return new(null, null, "That account no longer exists.");
            user.SessionVersion++; // sign out everywhere else
        }
        else
        {
            var name = Normalize(username);
            if (!ValidUsername(name)) return new(null, null, "Usernames are 3 to 40 letters, numbers, dots, dashes, underscores or @.");
            var display = Trim(displayName, 40);
            if (display is null) return new(null, null, "Enter the name students will see, like \"Mrs. Smith\".");
            if (await db.Users.AnyAsync(u => u.Username == name)) return new(null, null, "That username is taken. Try another.");
            user = new AppUser { Username = name, DisplayName = display, PasswordHash = "", Role = invite.Role };
            db.Users.Add(user);
        }
        user.PasswordHash = Hasher.HashPassword(user, password!);
        user.FailedLogins = 0;
        user.LockedUntil = null;
        user.LastSeenAt = DateTime.UtcNow;
        invite.UsedAt = DateTime.UtcNow;
        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateException)
        {
            return new(null, null, "That username is taken. Try another.");
        }
        return new(IssueToken(user), user, null);
    }

    /// <summary>Creates a one-time admin invite when no admin exists yet. Run from the server's command line.</summary>
    public async Task<string?> BootstrapAdminInviteAsync()
    {
        if (await db.Users.AnyAsync(u => u.Role == Role.Admin && !u.Disabled)) return null;
        var (_, link) = await CreateInviteAsync(Role.Admin, "First site admin", "server");
        return link;
    }

    // ---------- Helpers ----------

    public static string Normalize(string? username) => (username ?? "").Trim().ToLowerInvariant();

    public static bool ValidUsername(string name) =>
        name.Length is >= 3 and <= 40 && name.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_' or '@');

    private static string? Trim(string? s, int max)
    {
        s = (s ?? "").Trim();
        if (s.Length == 0) return null;
        return s.Length > max ? s[..max] : s;
    }

    public static string Hash(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    private static readonly string DummyHash = Hasher.HashPassword(new AppUser { Username = "", DisplayName = "", PasswordHash = "" }, "not-a-real-password");
}

/// <summary>Endpoint filter: requires a signed-in teacher or admin (optionally admin only).</summary>
public class RequireAccountFilter(Role minimum) : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var http = context.HttpContext;
        var accounts = http.RequestServices.GetRequiredService<Accounts>();
        var user = await accounts.FromPrincipalAsync(http.User);
        if (user is null) return Results.Unauthorized();
        if (user.Role < minimum) return Results.Json(new { error = "admin_only" }, statusCode: 403);
        http.Items["AppUser"] = user;
        return await next(context);
    }
}

public static class HttpContextUserExtensions
{
    public static AppUser AppUser(this HttpContext ctx) => (AppUser)ctx.Items["AppUser"]!;
    public static bool IsAdmin(this AppUser u) => u.Role == Role.Admin;
}
