using StudyGrid.Api.Auth;

namespace StudyGrid.Api.Endpoints;

public record ClientLogEntry(string? Level, string? Message, string? Stack, string? Url, string? Time);
public record ClientLogBatch(List<ClientLogEntry>? Entries, string? UserAgent);

/// <summary>
/// Receives browser-side errors so they land in the same server log as API errors.
/// Open to signed-out callers (errors on the login page matter too), so it is rate-limited
/// per IP and every field is size-capped.
/// </summary>
public static class ClientLogEndpoints
{
    private const int MaxEntries = 20;
    private const int MaxField = 2000;

    public static void MapClientLog(this WebApplication app)
    {
        app.MapPost("/api/client-log", (ClientLogBatch batch, HttpContext ctx, ILoggerFactory loggers) =>
        {
            var log = loggers.CreateLogger("ClientLog");
            var who = ctx.User.FindFirst("sub")?.Value ?? "signed-out";
            var ua = Cap(batch.UserAgent, 200);
            foreach (var e in (batch.Entries ?? []).Take(MaxEntries))
            {
                var level = (e.Level ?? "error").ToLowerInvariant() switch
                {
                    "warn" or "warning" => LogLevel.Warning,
                    "info" => LogLevel.Information,
                    _ => LogLevel.Error,
                };
                log.Log(level, "Browser {Level} on {Url} for {User} at {ClientTime}: {Message}{Stack} [{UserAgent}]",
                    level, Cap(e.Url, 300), who, Cap(e.Time, 40), Cap(e.Message, MaxField),
                    string.IsNullOrEmpty(e.Stack) ? "" : "\n" + Cap(e.Stack, MaxField), ua);
            }
            return Results.NoContent();
        }).RequireRateLimiting("client-log");
    }

    private static string Cap(string? s, int max) =>
        string.IsNullOrEmpty(s) ? "" : s.Length <= max ? s.ReplaceLineEndings("\n") : s[..max] + "…";
}
