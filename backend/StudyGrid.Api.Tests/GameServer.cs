using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using StudyGrid.Api.Auth;
using StudyGrid.Api.Data;

namespace StudyGrid.Api.Tests;

/// <summary>
/// The real API, in memory, with its own empty SQLite file. One teacher account and one board are made at
/// startup. Tests talk to it with the real SignalR client, the same way the browser does.
/// </summary>
public sealed class GameServer : WebApplicationFactory<Program>
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"eq-tests-{Guid.NewGuid():N}.db");
    public int BoardId { get; private set; }
    public const int Categories = 3, CluesPerCategory = 3;
    public static string Answer(int cat, int clue) => $"ANSWER-{cat}-{clue}";

    public GameServer()
    {
        Environment.SetEnvironmentVariable("Database__Path", _dbPath);
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.UseSetting("Database:Path", _dbPath);
    }

    private AppUser? _teacher;

    public async Task SeedAsync()
    {
        if (_teacher is not null) return;
        using var scope = Services.CreateScope();
        var accounts = scope.ServiceProvider.GetRequiredService<Accounts>();
        var db = scope.ServiceProvider.GetRequiredService<AppDb>();
        var (_, link) = await accounts.CreateInviteAsync(Role.Teacher, "tests", "tests");
        var redeemed = await accounts.RedeemAsync(link[(link.LastIndexOf('/') + 1)..], "teacher", "Test Teacher", "a-long-test-password");
        if (redeemed.Token is null) throw new InvalidOperationException(redeemed.Error);
        _teacher = db.Users.Single(u => u.Username == "teacher");

        var board = new Board { Title = "Test board", OwnerSub = _teacher.Sub };
        board.SetContent(new BoardContent
        {
            Categories = Enumerable.Range(0, Categories).Select(c => new Category
            {
                Name = $"Category {c}",
                Clues = Enumerable.Range(0, CluesPerCategory).Select(i => new Clue { Points = (i + 1) * 100, Prompt = $"PROMPT-{c}-{i}", Answer = Answer(c, i) }).ToList(),
            }).ToList(),
        });
        db.Boards.Add(board);
        await db.SaveChangesAsync();
        BoardId = board.Id;
    }

    public string HostToken()
    {
        using var scope = Services.CreateScope();
        return scope.ServiceProvider.GetRequiredService<Accounts>().IssueHubToken(_teacher!);
    }

    public async Task<Client> ConnectAsync(bool asHost = false)
    {
        var token = asHost ? HostToken() : null;
        var conn = new HubConnectionBuilder()
            .WithUrl(new Uri(Server.BaseAddress, "hubs/game"), o =>
            {
                o.HttpMessageHandlerFactory = _ => Server.CreateHandler();
                o.Transports = HttpTransportType.LongPolling; // the in-memory server; the protocol and hub are the same
                if (token is not null) o.AccessTokenProvider = () => Task.FromResult<string?>(token);
            })
            .Build();
        var client = new Client(conn);
        await conn.StartAsync();
        return client;
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        try { File.Delete(_dbPath); } catch { /* best effort */ }
    }
}

/// <summary>A connected browser: records every message it gets, raw, in order.</summary>
public sealed class Client : IAsyncDisposable
{
    public static readonly string[] Methods = ["state", "ended", "snap", "clue", "buzz", "reveal", "board", "score", "removed", "over"];

    public HubConnection Conn { get; }
    public ConcurrentQueue<(string Method, JsonElement Body)> Log { get; } = new();
    public Exception? ClosedWith { get; private set; }
    public bool Closed { get; private set; }
    private readonly SemaphoreSlim _arrived = new(0);

    public Client(HubConnection conn)
    {
        Conn = conn;
        foreach (var m in Methods)
        {
            var method = m;
            conn.On<JsonElement>(method, body => { Log.Enqueue((method, body.Clone())); _arrived.Release(); });
        }
        conn.Closed += e => { Closed = true; ClosedWith = e; return Task.CompletedTask; };
    }

    public string? Code { get; set; }
    public string? PlayerId { get; private set; }
    public string? Key { get; private set; }
    public string? Name { get; private set; }

    public async Task JoinAsync(string code, string? key = null)
    {
        var r = await Conn.InvokeAsync<JsonElement>("JoinRoom", code, key);
        Code = code;
        PlayerId = r.GetProperty("playerId").GetString();
        Key = r.GetProperty("key").GetString();
        Name = r.GetProperty("name").GetString();
    }

    /// <summary>Waits until a message matching the test arrives (or was already logged after <paramref name="after"/> messages).</summary>
    public async Task<JsonElement> WaitForAsync(string method, Func<JsonElement, bool>? match = null, int after = 0, int timeoutMs = 5000)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (true)
        {
            var hit = Log.Skip(after).Where(x => x.Method == method && (match?.Invoke(x.Body) ?? true)).Select(x => (JsonElement?)x.Body).FirstOrDefault();
            if (hit is { } found) return found;
            var left = deadline - DateTime.UtcNow;
            if (left <= TimeSpan.Zero) throw new TimeoutException($"No '{method}' message. Got: {string.Join(", ", Log.Select(x => x.Method))}");
            await _arrived.WaitAsync(left < TimeSpan.FromMilliseconds(100) ? left : TimeSpan.FromMilliseconds(100));
        }
    }

    /// <summary>Waits a moment so that anything in flight lands, for tests that check something did NOT arrive.</summary>
    public static Task Settle() => Task.Delay(300);

    public JsonElement LastState() => Log.Last(x => x.Method == "state").Body;

    public ValueTask DisposeAsync() => Conn.DisposeAsync();
}
