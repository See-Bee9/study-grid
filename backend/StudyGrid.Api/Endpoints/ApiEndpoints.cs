using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using StudyGrid.Api.Auth;
using StudyGrid.Api.Data;

namespace StudyGrid.Api.Endpoints;

public record RedeemRequest(string Code);
public record BoardSummary(int Id, string Title, string? Subject, string? OwnerName, bool IsShared, bool IsMine, int Categories, DateTime UpdatedAt);
public record BoardDto(int Id, string Title, string? Subject, string? OwnerName, bool IsShared, bool IsMine, BoardContent Content);
public record SaveBoardRequest(string Title, string? Subject, bool IsShared, BoardContent Content);
public record CreateInviteRequest(string? Code, string? Note, int MaxUses, int? ExpiresInDays);
public record SetAccessRequest(bool HasAccess);

public static class ApiEndpoints
{
    public static void MapApi(this WebApplication app)
    {
        var api = app.MapGroup("/api");

        api.MapGet("/health", () => Results.Ok(new { ok = true }));

        // ---- Current user & invite redemption (signed in, access not required) ----
        api.MapGet("/me", async (HttpContext ctx, UserService users) =>
        {
            var u = await users.GetOrCreateAsync(ctx.User, ctx);
            return u is null ? Results.Unauthorized() : Results.Ok(new { u.Email, u.Name, u.HasAccess, u.IsAdmin });
        }).RequireAuthorization();

        api.MapPost("/me/redeem", async (RedeemRequest req, HttpContext ctx, UserService users, AppDb db) =>
        {
            var u = await users.GetOrCreateAsync(ctx.User, ctx);
            if (u is null) return Results.Unauthorized();
            if (u.HasAccess) return Results.Ok(new { u.HasAccess });

            var code = (req.Code ?? "").Trim().ToUpperInvariant();
            var invite = await db.InviteCodes.FirstOrDefaultAsync(i => i.Code == code);
            if (invite is null || !invite.IsUsable(DateTime.UtcNow))
                return Results.Json(new { error = "That invite code isn't valid or has expired." }, statusCode: 400);

            invite.Uses++;
            u.HasAccess = true;
            u.InviteCodeUsed = invite.Code;
            await db.SaveChangesAsync();
            return Results.Ok(new { u.HasAccess });
        }).RequireAuthorization().RequireRateLimiting("redeem");

        // ---- Boards (access required) ----
        var boards = api.MapGroup("/boards").RequireAuthorization().AddEndpointFilter<RequireAccessFilter>();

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
            if (b is null || !(b.IsShared || b.OwnerSub == me.Sub || me.IsAdmin)) return Results.NotFound();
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
        });

        boards.MapPut("/{id:int}", async (int id, SaveBoardRequest req, HttpContext ctx, AppDb db) =>
        {
            var me = ctx.AppUser();
            var b = await db.Boards.FindAsync(id);
            if (b is null) return Results.NotFound();
            if (b.OwnerSub != me.Sub && !me.IsAdmin) return Results.Forbid();
            if (Validate(req) is { } err) return Results.BadRequest(new { error = err });
            Apply(b, req);
            await db.SaveChangesAsync();
            return Results.Ok(ToDto(b, me));
        });

        boards.MapDelete("/{id:int}", async (int id, HttpContext ctx, AppDb db) =>
        {
            var me = ctx.AppUser();
            var b = await db.Boards.FindAsync(id);
            if (b is null) return Results.NotFound();
            if (b.OwnerSub != me.Sub && !me.IsAdmin) return Results.Forbid();
            db.Boards.Remove(b);
            await db.SaveChangesAsync();
            return Results.NoContent();
        });

        // ---- Admin ----
        var admin = api.MapGroup("/admin").RequireAuthorization()
            .AddEndpointFilter<RequireAccessFilter>().AddEndpointFilter<RequireAdminFilter>();

        admin.MapGet("/invites", async (AppDb db) =>
            await db.InviteCodes.OrderByDescending(i => i.CreatedAt).ToListAsync());

        admin.MapPost("/invites", async (CreateInviteRequest req, HttpContext ctx, AppDb db) =>
        {
            var code = string.IsNullOrWhiteSpace(req.Code) ? NewCode(8) : req.Code.Trim().ToUpperInvariant();
            if (await db.InviteCodes.AnyAsync(i => i.Code == code)) return Results.BadRequest(new { error = "That code already exists." });
            var invite = new InviteCode
            {
                Code = code,
                Note = req.Note,
                MaxUses = Math.Max(0, req.MaxUses),
                ExpiresAt = req.ExpiresInDays is > 0 ? DateTime.UtcNow.AddDays(req.ExpiresInDays.Value) : null,
                CreatedBy = ctx.AppUser().Email,
            };
            db.InviteCodes.Add(invite);
            await db.SaveChangesAsync();
            return Results.Ok(invite);
        });

        admin.MapPost("/invites/{id:int}/deactivate", async (int id, AppDb db) =>
        {
            var i = await db.InviteCodes.FindAsync(id);
            if (i is null) return Results.NotFound();
            i.Active = false;
            await db.SaveChangesAsync();
            return Results.Ok(i);
        });

        admin.MapGet("/users", async (AppDb db) =>
            await db.Users.OrderByDescending(u => u.LastSeenAt)
                .Select(u => new { u.Id, u.Email, u.Name, u.HasAccess, u.IsAdmin, u.InviteCodeUsed, u.CreatedAt, u.LastSeenAt })
                .ToListAsync());

        admin.MapPost("/users/{id:int}/access", async (int id, SetAccessRequest req, AppDb db) =>
        {
            var u = await db.Users.FindAsync(id);
            if (u is null) return Results.NotFound();
            if (u.IsAdmin) return Results.BadRequest(new { error = "Admins always have access." });
            u.HasAccess = req.HasAccess;
            await db.SaveChangesAsync();
            return Results.Ok(new { u.Id, u.HasAccess });
        });
    }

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
