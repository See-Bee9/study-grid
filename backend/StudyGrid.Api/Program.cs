using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using StudyGrid.Api.Auth;
using StudyGrid.Api.Data;
using StudyGrid.Api.Endpoints;
using StudyGrid.Api.Game;

var builder = WebApplication.CreateBuilder(args);
var config = builder.Configuration;

// ---------- Database (SQLite file; mount a volume for it in production) ----------
var dbPath = config["Database:Path"] ?? "studygrid.db";
var dbDir = Path.GetDirectoryName(Path.GetFullPath(dbPath));
if (dbDir is not null) Directory.CreateDirectory(dbDir);
builder.Services.AddDbContext<AppDb>(o => o.UseSqlite($"Data Source={dbPath}"));

// ---------- Authentication: our own teacher accounts, session tokens signed with Auth:SigningKey ----------
var authOptions = config.GetSection("Auth").Get<AuthOptions>() ?? new AuthOptions();
if (string.IsNullOrWhiteSpace(authOptions.SigningKey))
{
    if (!builder.Environment.IsDevelopment())
        throw new InvalidOperationException("Auth:SigningKey must be set (at least 32 characters) outside Development.");
    authOptions.SigningKey = "development-only-signing-key-change-me-0123456789";
}
builder.Services.AddSingleton(authOptions);

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(o =>
    {
        o.MapInboundClaims = false;
        o.TokenValidationParameters = new TokenValidationParameters
        {
            ValidIssuer = AuthOptions.Issuer,
            ValidAudience = AuthOptions.Issuer,
            IssuerSigningKey = authOptions.Key(),
            ClockSkew = TimeSpan.FromMinutes(1),
            NameClaimType = "name",
            RoleClaimType = "role",
        };
        o.Events = new JwtBearerEvents
        {
            // SignalR sends the token on the query string for WebSockets. Only the two-minute hub token is
            // taken from there (see OnTokenValidated): a session token never belongs in an address.
            OnMessageReceived = ctx =>
            {
                // /mcp has its own tokens (see OAuth.UseMcpAuth).
                if (ctx.HttpContext.Request.Path.StartsWithSegments("/mcp")) { ctx.NoResult(); return Task.CompletedTask; }
                var token = ctx.Request.Query["access_token"];
                if (!string.IsNullOrEmpty(token) && ctx.HttpContext.Request.Path.StartsWithSegments("/hubs"))
                {
                    ctx.Token = token;
                    ctx.HttpContext.Items["TokenFromQuery"] = true;
                }
                return Task.CompletedTask;
            },
            OnTokenValidated = ctx =>
            {
                if (ctx.HttpContext.Items.ContainsKey("TokenFromQuery") && ctx.Principal?.FindFirst("use")?.Value != Accounts.HubUse)
                    ctx.Fail("Only a live-game token may be sent in the address.");
                return Task.CompletedTask;
            },
        };
    });
builder.Services.AddAuthorization();

builder.Services.AddScoped<Accounts>();
builder.Services.AddSingleton<RoomManager>();
builder.Services.AddSingleton<CodeGuard>();
builder.Services.AddSingleton<GameBroadcaster>();
builder.Services.AddHostedService<RoomCleanup>();
builder.Services.AddSignalR();

// ---------- Teacher MCP server (for AI assistants like Claude); its sign-in is in Auth/OAuth.cs ----------
builder.Services.AddHttpContextAccessor();
builder.Services.AddMcpServer(o =>
    {
        o.ServerInfo = new() { Name = "study-grid", Title = "Eagle Quest", Version = "1.0.0" };
        o.ServerInstructions = "Eagle Quest is a classroom review game. Each game is one board: there is no second round, final round, wager or bonus set, " +
            "so put all of the material on the one board. These tools act as the signed-in teacher: build and edit boards " +
            "(categories of clues with answers and point values), import questions from spreadsheet rows, and run a live class game " +
            "(start it, open clues, judge responses, keep score). Category and clue numbers start at 1.\n\n" +
            "Boards are study material for a real test. When the teacher gives you a study guide, notes, a worksheet or a question list, " +
            "use ONLY the questions, facts and answers in that material. Do not invent questions, add outside facts, or pad categories " +
            "to reach 5 by 5: a board can have 1 to 8 categories of 1 to 10 clues, so make it the size the material supports. You may " +
            "group the material into categories, shorten wording and order clues easiest first, but keep each answer as the material " +
            "states it. If something is missing or unclear, ask the teacher instead of filling the gap. Only write new questions " +
            "when the teacher asks you to.\n\n" +
            "Live-game changes appear instantly on the classroom screen and students' laptops, so avoid revealing answers unless the teacher asks.";
    })
    .WithHttpTransport(o => o.Stateless = true)
    .WithTools<StudyGrid.Api.Mcp.TeacherTools>();

builder.Services.AddRateLimiter(o =>
{
    // Sign-in and invite pages: slows down password guessing (accounts also lock after 5 wrong tries).
    o.AddPolicy("sign-in", ctx => RateLimitPartition.GetFixedWindowLimiter(
        ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 20, Window = TimeSpan.FromMinutes(1) }));
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    // AI apps registering themselves for the MCP sign-in.
    o.AddPolicy("oauth-register", ctx => RateLimitPartition.GetFixedWindowLimiter(
        ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 10, Window = TimeSpan.FromMinutes(1) }));
    o.AddPolicy("oauth-token", ctx => RateLimitPartition.GetFixedWindowLimiter(
        ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 60, Window = TimeSpan.FromMinutes(1) }));
    // Browser error reports. A whole class shares the school's public IP, so the per-IP limit is generous.
    o.AddPolicy("client-log", ctx => RateLimitPartition.GetFixedWindowLimiter(
        ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown", // real client IP: UseForwardedHeaders runs first
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 120, Window = TimeSpan.FromMinutes(1) }));
});

var corsOrigins = (config["Cors:Origins"] ?? "http://localhost:3000").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
builder.Services.AddCors(o => o.AddDefaultPolicy(p => p.WithOrigins(corsOrigins).AllowAnyHeader().AllowAnyMethod().AllowCredentials()));

builder.Services.Configure<ForwardedHeadersOptions>(o =>
{
    o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    o.KnownIPNetworks.Clear();
    o.KnownProxies.Clear();
});

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDb>();
    await db.Database.EnsureCreatedAsync();
    await db.AddMissingTablesAsync();
    await Seed.RunAsync(db);

    // `StudyGrid.Api create-admin-invite`: prints a one-time link for the first site admin, then exits.
    if (args.Contains("create-admin-invite"))
    {
        var link = await scope.ServiceProvider.GetRequiredService<Accounts>().BootstrapAdminInviteAsync();
        Console.WriteLine(link is null
            ? "A site admin already exists. Create more invites from the admin page."
            : $"Open this link to create the site admin account (valid {authOptions.InviteDays} days, single use):\n{link}");
        return;
    }
}

app.UseForwardedHeaders();
app.UseCors();
app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();
app.UseMcpAuth();

app.MapApi();
app.MapAccount();
app.MapOAuth();
app.MapMcp("/mcp");
app.MapClientLog();
app.MapHub<GameHub>("/hubs/game");

app.Run();
