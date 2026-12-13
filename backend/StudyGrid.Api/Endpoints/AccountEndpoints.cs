using Microsoft.EntityFrameworkCore;
using StudyGrid.Api.Auth;
using StudyGrid.Api.Data;

namespace StudyGrid.Api.Endpoints;

public record CreateTokenRequest(string? Name, int? Days);

/// <summary>A teacher's own account page: personal access tokens and connected AI apps.</summary>
public static class AccountEndpoints
{
    public static void MapAccount(this WebApplication app)
    {
        var account = app.MapGroup("/api/account").AddEndpointFilter(new RequireAccountFilter(Role.Teacher));

        account.MapGet("/", async (HttpContext ctx, AppDb db, AuthOptions o) =>
        {
            var me = ctx.AppUser();
            var tokens = await db.PersonalAccessTokens.Where(t => t.UserId == me.Id && t.RevokedAt == null)
                .OrderByDescending(t => t.CreatedAt).ToListAsync();
            var grants = await db.OAuthGrants.Where(g => g.UserId == me.Id && g.RevokedAt == null && g.SessionVersion == me.SessionVersion)
                .OrderByDescending(g => g.CreatedAt).ToListAsync();
            var clientIds = grants.Select(g => g.ClientId).Distinct().ToList();
            var names = await db.OAuthClients.Where(c => clientIds.Contains(c.ClientId)).ToDictionaryAsync(c => c.ClientId, c => c.Name);
            var now = DateTime.UtcNow;
            return Results.Ok(new
            {
                mcpUrl = o.McpUrl(),
                tokens = tokens.Select(t => new
                {
                    t.Id, t.Name, t.Prefix, t.CreatedAt, t.ExpiresAt, t.LastUsedAt,
                    expired = t.ExpiresAt < now || t.SessionVersion != me.SessionVersion,
                }),
                apps = grants.Select(g => new { g.Id, name = names.GetValueOrDefault(g.ClientId, "Unknown app"), g.CreatedAt, g.LastUsedAt }),
            });
        });

        account.MapPost("/tokens", async (CreateTokenRequest req, HttpContext ctx, AppDb db) =>
        {
            var me = ctx.AppUser();
            var name = (req.Name ?? "").Trim();
            if (name.Length == 0) return Results.BadRequest(new { error = "Give the token a name, like \"Claude Code on my laptop\"." });
            if (name.Length > 60) name = name[..60];
            if (req.Days is < 1 or > 365) return Results.BadRequest(new { error = "Tokens last 1 to 365 days, or leave it blank for no end date." });
            if (await db.PersonalAccessTokens.CountAsync(t => t.UserId == me.Id && t.RevokedAt == null) >= 20)
                return Results.BadRequest(new { error = "You have 20 tokens. Delete one you don't use first." });

            var token = OAuth.PatPrefix + OAuth.NewToken();
            var pat = new PersonalAccessToken
            {
                UserId = me.Id,
                Name = name,
                TokenHash = Accounts.Hash(token),
                Prefix = token[..(OAuth.PatPrefix.Length + 6)],
                SessionVersion = me.SessionVersion,
                ExpiresAt = req.Days is int d ? DateTime.UtcNow.AddDays(d) : null,
            };
            db.PersonalAccessTokens.Add(pat);
            await db.SaveChangesAsync();
            // The only time the full token is shown.
            return Results.Ok(new { pat.Id, pat.Name, token, pat.ExpiresAt });
        });

        account.MapDelete("/tokens/{id:int}", async (int id, HttpContext ctx, AppDb db) =>
        {
            var me = ctx.AppUser();
            var t = await db.PersonalAccessTokens.FirstOrDefaultAsync(x => x.Id == id && x.UserId == me.Id);
            if (t is null) return Results.NotFound();
            t.RevokedAt ??= DateTime.UtcNow;
            await db.SaveChangesAsync();
            return Results.NoContent();
        });

        account.MapDelete("/apps/{id:int}", async (int id, HttpContext ctx, AppDb db) =>
        {
            var me = ctx.AppUser();
            var g = await db.OAuthGrants.FirstOrDefaultAsync(x => x.Id == id && x.UserId == me.Id);
            if (g is null) return Results.NotFound();
            g.RevokedAt ??= DateTime.UtcNow;
            await db.SaveChangesAsync();
            return Results.NoContent();
        });
    }
}
