using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using StudyGrid.Api.Auth;
using StudyGrid.Api.Data;

namespace StudyGrid.Api.Endpoints;

public record BoardSummary(int Id, string Title, string? Subject, string? OwnerName, bool IsShared, bool IsMine, int Categories, DateTime UpdatedAt);
public record BoardDto(int Id, string Title, string? Subject, string? OwnerName, bool IsShared, bool IsMine, BoardContent Content);
public record SaveBoardRequest(string Title, string? Subject, bool IsShared, BoardContent Content);
public record AddTeacherRequest(string Email);

public static class ApiEndpoints
{
    public static void MapApi(this WebApplication app)
    {
        var api = app.MapGroup("/api");

        api.MapGet("/health", () => Results.Ok(new { ok = true }));

        // ---- Current user: always answers for a signed-in person so the UI can explain a refusal ----
        api.MapGet("/me", async (HttpContext ctx, UserService users) =>
        {
            var (u, result) = await users.ResolveAsync(ctx.User, ctx);
            if (u is null) return Results.Unauthorized();
            return Results.Ok(new
            {
                u.Email,
                u.Name,
                role = u.Role.ToString().ToLowerInvariant(),
                access = result switch
                {
                    AccessResult.Allowed => "allowed",
                    AccessResult.NotVerified => "email_not_verified",
                    _ => "wrong_domain",
                },
                allowedDomains = users.Access.AllowedDomains,
            });
        }).RequireAuthorization();

        // ---- Boards: every school user can read shared boards; teachers create and edit ----
        var boards = api.MapGroup("/boards").RequireAuthorization().AddEndpointFilter<RequireSchoolUserFilter>();
        var teacherOnly = new RequireRoleFilter(Role.Teacher);

        boards.MapGet("/", async (HttpContext ctx, AppDb db) =>
        {
            var me = ctx.AppUser();
            var list = await db.Boards.Where(b => b.IsShared || b.OwnerSub == me.Sub)
                .OrderByDescending(b => b.UpdatedAt).ToListAsync();
            return list.Select(b => new BoardSummary(b.Id, b.Title, b.Subject, b.OwnerName, b.IsShared,
                b.OwnerSub == me.Sub, b.GetContent().Categories.Count, b.UpdatedAt));
        });

        boards.MapGet("/{id:int}", async (int id, HttpContext ctx, AppDb db) =>
        {
            var me = ctx.AppUser();
            var b = await db.Boards.FindAsync(id);
            if (b is null || !CanRead(b, me)) return Results.NotFound();
            return Results.Ok(ToDto(b, me));
        });

        boards.MapPost("/", async (SaveBoardRequest req, HttpContext ctx, AppDb db) =>
        {
            var me = ctx.AppUser();
            if (Validate(req) is { } err) return Results.BadRequest(new { error = err });
            var b = new Board { Title = req.Title.Trim(), OwnerSub = me.Sub, OwnerName = me.Name ?? me.Email };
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

        // ---- Admin: teacher allow-list and user list ----
        var admin = api.MapGroup("/admin").RequireAuthorization()
            .AddEndpointFilter<RequireSchoolUserFilter>().AddEndpointFilter(new RequireRoleFilter(Role.Admin));

        admin.MapGet("/teachers", async (AppDb db) =>
            await db.TeacherEmails.OrderBy(t => t.Email).ToListAsync());

        admin.MapPost("/teachers", async (AddTeacherRequest req, HttpContext ctx, AppDb db, UserService users) =>
        {
            var email = (req.Email ?? "").Trim().ToLowerInvariant();
            if (!users.Access.IsAllowedDomain(email))
                return Results.BadRequest(new { error = $"Teachers need an address ending in @{string.Join(" or @", users.Access.AllowedDomains)}." });
            if (await db.TeacherEmails.AnyAsync(t => t.Email == email)) return Results.BadRequest(new { error = "That teacher is already on the list." });
            var t = new TeacherEmail { Email = email, AddedBy = ctx.AppUser().Email };
            db.TeacherEmails.Add(t);
            await db.SaveChangesAsync();
            return Results.Ok(t);
        });

        admin.MapDelete("/teachers/{id:int}", async (int id, AppDb db) =>
        {
            var t = await db.TeacherEmails.FindAsync(id);
            if (t is null) return Results.NotFound();
            db.TeacherEmails.Remove(t);
            await db.SaveChangesAsync();
            return Results.NoContent();
        });

        admin.MapGet("/users", async (AppDb db) =>
            (await db.Users.ToListAsync())
                .OrderByDescending(u => u.LastSeenAt)
                .Select(u => new { u.Id, u.Email, u.Name, role = u.Role.ToString().ToLowerInvariant(), u.CreatedAt, u.LastSeenAt }));
    }

    private static bool CanRead(Board b, AppUser me) => b.IsShared || b.OwnerSub == me.Sub || me.IsAdmin();
    private static bool CanEdit(Board b, AppUser me) => b.OwnerSub == me.Sub || me.IsAdmin();

    private static BoardDto ToDto(Board b, AppUser me) =>
        new(b.Id, b.Title, b.Subject, b.OwnerName, b.IsShared, b.OwnerSub == me.Sub, b.GetContent());

    private static void Apply(Board b, SaveBoardRequest req)
    {
        b.Title = req.Title.Trim();
        b.Subject = req.Subject?.Trim();
        b.IsShared = req.IsShared;
        b.SetContent(req.Content);
        b.UpdatedAt = DateTime.UtcNow;
    }

    private static string? Validate(SaveBoardRequest req)
    {
        if (string.IsNullOrWhiteSpace(req.Title)) return "Give the board a title.";
        if (req.Content.Categories.Count is < 1 or > 8) return "A board needs between 1 and 8 categories.";
        if (req.Content.Categories.Any(c => string.IsNullOrWhiteSpace(c.Name))) return "Every category needs a name.";
        if (req.Content.Categories.Any(c => c.Clues.Count is < 1 or > 10)) return "Each category needs 1 to 10 clues.";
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
