using Microsoft.EntityFrameworkCore;

namespace StudyGrid.Api.Data;

public class AppDb(DbContextOptions<AppDb> options) : DbContext(options)
{
    public DbSet<AppUser> Users => Set<AppUser>();
    public DbSet<Invite> Invites => Set<Invite>();
    public DbSet<Board> Boards => Set<Board>();
    public DbSet<OAuthClient> OAuthClients => Set<OAuthClient>();
    public DbSet<OAuthCode> OAuthCodes => Set<OAuthCode>();
    public DbSet<OAuthGrant> OAuthGrants => Set<OAuthGrant>();
    public DbSet<OAuthRefreshToken> OAuthRefreshTokens => Set<OAuthRefreshToken>();
    public DbSet<PersonalAccessToken> PersonalAccessTokens => Set<PersonalAccessToken>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<AppUser>().HasIndex(u => u.Sub).IsUnique();
        b.Entity<AppUser>().HasIndex(u => u.Username).IsUnique();
        b.Entity<AppUser>().Property(u => u.Role).HasConversion<string>();
        b.Entity<Invite>().HasIndex(i => i.TokenHash).IsUnique();
        b.Entity<Invite>().Property(i => i.Role).HasConversion<string>();
        b.Entity<Board>().HasIndex(x => x.OwnerSub);
        b.Entity<OAuthClient>().HasIndex(x => x.ClientId).IsUnique();
        b.Entity<OAuthCode>().HasIndex(x => x.CodeHash).IsUnique();
        b.Entity<OAuthGrant>().HasIndex(x => x.UserId);
        b.Entity<OAuthRefreshToken>().HasIndex(x => x.TokenHash).IsUnique();
        b.Entity<PersonalAccessToken>().HasIndex(x => x.TokenHash).IsUnique();
        b.Entity<PersonalAccessToken>().HasIndex(x => x.UserId);
    }

    /// <summary>
    /// EnsureCreated does nothing to a database that already exists, so tables added in a later version
    /// (like the MCP ones) are created here from the model's own create script.
    /// </summary>
    public async Task AddMissingTablesAsync()
    {
        var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var conn = Database.GetDbConnection();
        await Database.OpenConnectionAsync();
        try
        {
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "SELECT name FROM sqlite_master WHERE type = 'table'";
                using var r = await cmd.ExecuteReaderAsync();
                while (await r.ReadAsync()) existing.Add(r.GetString(0));
            }
            var script = Database.GenerateCreateScript();
            foreach (var stmt in script.Split(";", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var m = System.Text.RegularExpressions.Regex.Match(stmt, "^CREATE (?:UNIQUE )?(?:TABLE|INDEX \\S+ ON) \"([^\"]+)\"");
                if (!m.Success || existing.Contains(m.Groups[1].Value)) continue;
                using var cmd = conn.CreateCommand();
                cmd.CommandText = stmt;
                await cmd.ExecuteNonQueryAsync();
            }
        }
        finally
        {
            await Database.CloseConnectionAsync();
        }
    }
}
