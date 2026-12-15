using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using StudyGrid.Api.Auth;
using StudyGrid.Api.Data;

namespace StudyGrid.Api.Endpoints;

public record BoardSummary(int Id, string Title, string? Subject, string? OwnerName, bool IsShared, bool IsMine, int Categories, DateTime UpdatedAt);
public record BoardDto(int Id, string Title, string? Subject, string? OwnerName, bool IsShared, bool IsMine, BoardContent Content);
public record SaveBoardRequest(string Title, string? Subject, bool IsShared, BoardContent Content);
public record LoginRequest(string? Username, string? Password);
public record RedeemRequest(string? Username, string? DisplayName, string? Password);
public record CreateInviteRequest(string? Note, bool Admin);

public static class ApiEndpoints
{
    public static void MapApi(this WebApplication app)
    {
        var api = app.MapGroup("/api");

        api.MapGet("/health", () => Results.Ok(new { ok = true }));

        // ---- Sign-in (teachers and the site admin; students never sign in) ----
        var auth = api.MapGroup("/auth").RequireRateLimiting("sign-in");

        auth.MapPost("/login", async (LoginRequest req, Accounts accounts) =>
        {
            var r = await accounts.LoginAsync(req.Username, req.Password);
            return r.Token is null ? Results.Json(new { error = r.Error }, statusCode: 401) : Results.Ok(Session(r));
        });

        auth.MapGet("/invite/{token}", async (string token, Accounts accounts, AppDb db) =>
        {
            var invite = await accounts.FindOpenInviteAsync(token);
            if (invite is null) return Results.NotFound(new { error = "This link has expired or was already used. Ask the site admin for a new one." });
            var forUser = invite.ForUserId is int id ? await db.Users.FindAsync(id) : null;
            return Results.Ok(new
            {
                kind = forUser is null ? "create" : "reset",
                role = invite.Role.ToString().ToLowerInvariant(),
                username = forUser?.Username,
                displayName = forUser?.DisplayName,
                expiresAt = invite.ExpiresAt,
            });
        });

        auth.MapPost("/invite/{token}", async (string token, RedeemRequest req, Accounts accounts) =>
        {
            var r = await accounts.RedeemAsync(token, req.Username, req.DisplayName, req.Password);
            return r.Token is null ? Results.BadRequest(new { error = r.Error }) : Results.Ok(Session(r));
        });

        api.MapGet("/me", (HttpContext ctx) => Results.Ok(Me(ctx.AppUser())))
            .AddEndpointFilter(new RequireAccountFilter(Role.Teacher));

        // The host screen's live-game connection uses this instead of the session token.
        api.MapPost("/hub-token", (HttpContext ctx, Accounts accounts) =>
        {
            ctx.Response.Headers.CacheControl = "no-store";
            return Results.Ok(new { token = accounts.IssueHubToken(ctx.AppUser()) });
        }).AddEndpointFilter(new RequireAccountFilter(Role.Teacher));

        // ---- Boards: teachers only. Students never see boards; they join a live game with a code. ----
        var boards = api.MapGroup("/boards");
        var teacherOnly = new RequireAccountFilter(Role.Teacher);

        boards.MapGet("/", async (HttpContext ctx, AppDb db, Accounts accounts) =>
        {
            var me = await accounts.FromPrincipalAsync(ctx.User);
            var mine = me?.Sub ?? "";
            // Each teacher sees only their own boards.
            var list = await db.Boards.Where(b => b.OwnerSub == mine)
                .OrderBy(b => b.Id).ToListAsync(); // oldest first
            return list.Select(b => new BoardSummary(b.Id, b.Title, b.Subject, b.OwnerName, b.IsShared,
                b.OwnerSub == mine, b.GetContent().Categories.Count, b.UpdatedAt));
        }).AddEndpointFilter(teacherOnly);

        boards.MapGet("/{id:int}", async (int id, HttpContext ctx, AppDb db, Accounts accounts) =>
        {
            var me = await accounts.FromPrincipalAsync(ctx.User);
            var b = await db.Boards.FindAsync(id);
            if (b is null || !CanRead(b, me)) return Results.NotFound();
            return Results.Ok(ToDto(b, me));
        }).AddEndpointFilter(teacherOnly);

        boards.MapPost("/", async (SaveBoardRequest req, HttpContext ctx, AppDb db) =>
        {
            var me = ctx.AppUser();
            if (Validate(req) is { } err) return Results.BadRequest(new { error = err });
            var b = new Board { Title = req.Title.Trim(), OwnerSub = me.Sub, OwnerName = me.DisplayName };
            Apply(b, req);
            db.Boards.Add(b);
            await db.SaveChangesAsync();
            return Results.Ok(ToDto(b, me));
        }).AddEndpointFilter(teacherOnly);

        boards.MapPut("/{id:int}", async (int id, SaveBoardRequest req, HttpContext ctx, AppDb db) =>
        {
            var me = ctx.AppUser();
            var b = await db.Boards.FindAsync(id);
            if (b is null || !CanRead(b, me)) return Results.NotFound();
            if (!CanEdit(b, me)) return Results.Json(new { error = "Only the board's owner can change it." }, statusCode: 403);
            if (Validate(req) is { } err) return Results.BadRequest(new { error = err });
            Apply(b, req);
            await db.SaveChangesAsync();
            return Results.Ok(ToDto(b, me));
        }).AddEndpointFilter(teacherOnly);

        boards.MapDelete("/{id:int}", async (int id, HttpContext ctx, AppDb db) =>
        {
            var me = ctx.AppUser();
            var b = await db.Boards.FindAsync(id);
            if (b is null || !CanRead(b, me)) return Results.NotFound();
            if (!CanEdit(b, me)) return Results.Json(new { error = "Only the board's owner can delete it." }, statusCode: 403);
            db.Boards.Remove(b);
            await db.SaveChangesAsync();
            return Results.NoContent();
        }).AddEndpointFilter(teacherOnly);

        // ---- Admin: invite links and accounts ----
        var admin = api.MapGroup("/admin").AddEndpointFilter(new RequireAccountFilter(Role.Admin));

        admin.MapGet("/invites", async (AppDb db) =>
        {
            var now = DateTime.UtcNow;
            var list = await db.Invites.OrderByDescending(i => i.CreatedAt).Take(100).ToListAsync();
            var names = await db.Users.ToDictionaryAsync(u => u.Id, u => u.DisplayName);
            return list.Select(i => new
            {
                i.Id, i.Note, role = i.Role.ToString().ToLowerInvariant(),
                kind = i.ForUserId is null ? "create" : "reset",
                forName = i.ForUserId is int id && names.TryGetValue(id, out var n) ? n : null,
                i.CreatedAt, i.ExpiresAt, i.UsedAt,
                status = i.UsedAt is not null ? "used" : i.RevokedAt is not null ? "cancelled" : i.ExpiresAt <= now ? "expired" : "open",
            });
        });

        admin.MapPost("/invites", async (CreateInviteRequest req, HttpContext ctx, Accounts accounts) =>
        {
            var (invite, link) = await accounts.CreateInviteAsync(req.Admin ? Role.Admin : Role.Teacher, req.Note, ctx.AppUser().Username);
            return Results.Ok(new { invite.Id, link, invite.ExpiresAt });
        });

        admin.MapDelete("/invites/{id:int}", async (int id, AppDb db) =>
        {
            var i = await db.Invites.FindAsync(id);
            if (i is null) return Results.NotFound();
            i.RevokedAt ??= DateTime.UtcNow;
            await db.SaveChangesAsync();
            return Results.NoContent();
        });

        admin.MapGet("/users", async (AppDb db) =>
            (await db.Users.ToListAsync()).OrderBy(u => u.DisplayName).Select(u => new
            {
                u.Id, u.Username, u.DisplayName, role = u.Role.ToString().ToLowerInvariant(), u.Disabled,
                locked = u.LockedUntil > DateTime.UtcNow, u.CreatedAt, u.LastSeenAt,
            }));

        admin.MapPost("/users/{id:int}/reset", async (int id, HttpContext ctx, AppDb db, Accounts accounts) =>
        {
            var u = await db.Users.FindAsync(id);
            if (u is null || u.Disabled) return Results.NotFound();
            var (invite, link) = await accounts.CreateInviteAsync(u.Role, $"Password reset for {u.DisplayName}", ctx.AppUser().Username, u.Id);
            return Results.Ok(new { invite.Id, link, invite.ExpiresAt });
        });

        admin.MapPost("/users/{id:int}/disable", async (int id, HttpContext ctx, AppDb db) =>
        {
            var u = await db.Users.FindAsync(id);
            if (u is null) return Results.NotFound();
            if (u.Id == ctx.AppUser().Id) return Results.BadRequest(new { error = "You can't turn off your own account." });
            u.Disabled = true;
            u.SessionVersion++;
            await db.SaveChangesAsync();
            return Results.NoContent();
        });

        admin.MapPost("/users/{id:int}/enable", async (int id, AppDb db) =>
        {
            var u = await db.Users.FindAsync(id);
            if (u is null) return Results.NotFound();
            u.Disabled = false;
            u.LockedUntil = null;
            u.FailedLogins = 0;
            await db.SaveChangesAsync();
            return Results.NoContent();
        });
    }

    private static object Me(AppUser u) => new { u.Username, name = u.DisplayName, role = u.Role.ToString().ToLowerInvariant() };

    private static object Session(LoginResult r) => new { token = r.Token, user = Me(r.User!) };

    // Boards belong to their teacher (sharing was removed 2026-12-15); the site admin can open any board for support.
    public static bool CanRead(Board b, AppUser? me) => me is not null && (b.OwnerSub == me.Sub || me.IsAdmin());
    public static bool CanEdit(Board b, AppUser me) => b.OwnerSub == me.Sub || me.IsAdmin();

    private static BoardDto ToDto(Board b, AppUser? me) =>
        new(b.Id, b.Title, b.Subject, b.OwnerName, b.IsShared, me is not null && b.OwnerSub == me.Sub, b.GetContent());

    private static void Apply(Board b, SaveBoardRequest req)
    {
        b.Title = req.Title.Trim();
        b.Subject = req.Subject?.Trim();
        b.IsShared = false; // sharing removed
        b.SetContent(req.Content);
        b.UpdatedAt = DateTime.UtcNow;
    }

    public static string? Validate(SaveBoardRequest req)
    {
        if (string.IsNullOrWhiteSpace(req.Title)) return "Give the board a title.";
        if (req.Content.Categories.Count is < 1 or > 8) return "A board needs between 1 and 8 categories.";
        if (req.Content.Categories.Any(c => string.IsNullOrWhiteSpace(c.Name))) return "Every category needs a name.";
        if (req.Content.Categories.Any(c => c.Clues.Count is < 1 or > 10)) return "Each category needs 1 to 10 clues.";
        if (req.Title.Trim().Length > 100) return "Keep the title under 100 characters.";
        if (req.Content.Categories.Any(c => c.Name.Length > 60)) return "Keep category names under 60 characters.";
        var clues = req.Content.Categories.SelectMany(c => c.Clues).ToList();
        if (clues.Any(c => (c.Prompt ?? "").Length > 600 || (c.Answer ?? "").Length > 300)) return "Keep clues under 600 characters and answers under 300.";
        if (clues.Any(c => c.Points is < 0 or > 10000)) return "Points go from 0 to 10000.";
        return null;
    }

    public static string NewCode(int length)
    {
        const string alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789"; // no 0/O/1/I
        return string.Create(length, alphabet, (span, a) =>
        {
            for (var i = 0; i < span.Length; i++) span[i] = a[RandomNumberGenerator.GetInt32(a.Length)];
        });
    }
}
