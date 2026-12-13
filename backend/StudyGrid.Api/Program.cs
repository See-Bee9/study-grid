using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.EntityFrameworkCore;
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

// ---------- Authentication ----------
var auth0Domain = config["Auth0:Domain"];
var devAuth = string.IsNullOrWhiteSpace(auth0Domain);
if (devAuth && !builder.Environment.IsDevelopment())
    throw new InvalidOperationException("Auth0:Domain and Auth0:Audience must be configured outside Development.");

if (devAuth)
{
    builder.Services.AddAuthentication(DevAuthHandler.SchemeName)
        .AddScheme<AuthenticationSchemeOptions, DevAuthHandler>(DevAuthHandler.SchemeName, null);
}
else
{
    builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
        .AddJwtBearer(o =>
        {
            o.Authority = $"https://{auth0Domain}/";
            o.Audience = config["Auth0:Audience"];
            o.MapInboundClaims = false;
            o.Events = new JwtBearerEvents
            {
                // SignalR sends the token on the query string for WebSockets.
                OnMessageReceived = ctx =>
                {
                    var token = ctx.Request.Query["access_token"];
                    if (!string.IsNullOrEmpty(token) && ctx.HttpContext.Request.Path.StartsWithSegments("/hubs"))
                        ctx.Token = token;
                    return Task.CompletedTask;
                },
            };
        });
}
builder.Services.AddAuthorization();

builder.Services.AddHttpClient();
builder.Services.AddScoped<UserService>();
builder.Services.AddScoped<RequireSchoolUserFilter>();
builder.Services.AddSingleton<RoomManager>();
builder.Services.AddHostedService<RoomCleanup>();
builder.Services.AddSignalR();

builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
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
    await Seed.RunAsync(db);
    var access = app.Configuration.GetSection("Access").Get<AccessOptions>() ?? new AccessOptions();
    if (access.AllowedDomains.Length == 0) throw new InvalidOperationException("Access:AllowedDomains must list at least one email domain.");
    await UserService.SeedTeachersAsync(db, access);
}

if (devAuth) app.Logger.LogWarning("Auth0 is not configured: using DEV authentication (Bearer dev:<email>). Development only.");

app.UseForwardedHeaders();
app.UseCors();
app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();

app.MapApi();
app.MapClientLog();
app.MapHub<GameHub>("/hubs/game");

app.Run();
