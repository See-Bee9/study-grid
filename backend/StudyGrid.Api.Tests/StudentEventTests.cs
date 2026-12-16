using System.Text.Json;
using Microsoft.AspNetCore.SignalR.Client;
using Xunit;

[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace StudyGrid.Api.Tests;

/// <summary>
/// The live game end to end: a host and students on real SignalR connections to the real hub.
/// Students must get small, ordered events and nothing about other teams; the host gets the full game.
/// </summary>
public class StudentEventTests(GameServer server) : IClassFixture<GameServer>, IAsyncLifetime
{
    public Task InitializeAsync() => server.SeedAsync();
    public Task DisposeAsync() => Task.CompletedTask;

    private sealed record Game(Client Host, string Code, List<Client> Students) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            await Host.DisposeAsync();
            foreach (var s in Students) await s.DisposeAsync();
        }

        public Task Do(string method, params object?[] args) => Host.Conn.InvokeCoreAsync(method, [Code, .. args]);

        public static JsonElement Snap(Client s) => s.Log.Last(x => x.Method == "snap").Body;
    }

    /// <summary>A host and <paramref name="students"/> joined laptops; the game is started unless told not to be.</summary>
    private async Task<Game> NewGame(int students, bool start = true)
    {
        var host = await server.ConnectAsync(asHost: true);
        var code = (await host.Conn.InvokeAsync<JsonElement>("CreateRoom", server.BoardId)).GetProperty("code").GetString()!;
        var list = new List<Client>();
        for (var i = 0; i < students; i++)
        {
            var s = await server.ConnectAsync();
            await s.JoinAsync(code);
            list.Add(s);
        }
        var game = new Game(host, code, list);
        if (start)
        {
            await game.Do("StartGame");
            foreach (var s in list) await s.WaitForAsync("snap", b => b.GetProperty("started").GetBoolean());
        }
        return game;
    }

    private static long Seq(JsonElement e) => e.GetProperty("seq").GetInt64();

    /// <summary>The class-wide events a student got, in order, after its last snapshot.</summary>
    private static List<(string Method, JsonElement Body)> ClassEvents(Client s) =>
        s.Log.SkipWhile(x => x.Method != "snap").Where(x => x.Method is "clue" or "buzz" or "reveal" or "board").ToList();

    private static List<string?> Order(JsonElement buzzEvent) =>
        buzzEvent.GetProperty("buzz").GetProperty("order").EnumerateArray().Select(x => x.GetString()).ToList();

    [Fact]
    public async Task Students_get_each_step_of_a_clue_as_a_small_event_in_order()
    {
        await using var g = await NewGame(students: 4);
        var (a, b) = (g.Students[0], g.Students[1]);
        var start = Seq(Game.Snap(a));

        await g.Do("OpenClue", 0, 0);
        var clue = await a.WaitForAsync("clue");
        Assert.Equal("PROMPT-0-0", clue.GetProperty("clue").GetProperty("prompt").GetString());
        Assert.Equal(JsonValueKind.Null, clue.GetProperty("clue").GetProperty("answer").ValueKind);

        await a.Conn.InvokeAsync("Buzz", g.Code);
        await b.Conn.InvokeAsync("Buzz", g.Code);
        await a.Conn.InvokeAsync("Buzz", g.Code); // a second press changes nothing
        var line = await b.WaitForAsync("buzz", e => Order(e).Count == 2);
        Assert.Equal([a.PlayerId, b.PlayerId], Order(line));

        // Wrong answer: A is locked out and drops out of the line.
        await g.Do("Judge", a.PlayerId, false);
        var locked = await b.WaitForAsync("buzz", e => e.GetProperty("buzz").GetProperty("lockedOut").GetArrayLength() == 1);
        Assert.Equal(a.PlayerId, locked.GetProperty("buzz").GetProperty("lockedOut")[0].GetString());
        Assert.Equal([b.PlayerId], Order(locked));

        // A locked-out laptop can't buzz again.
        await a.Conn.InvokeAsync("Buzz", g.Code);

        // Right answer for B: B sees its new score, everyone sees the answer.
        await g.Do("Judge", b.PlayerId, true);
        var reveal = await a.WaitForAsync("reveal");
        Assert.Equal(GameServer.Answer(0, 0), reveal.GetProperty("answer").GetString());
        Assert.Equal(b.PlayerId, reveal.GetProperty("answeredBy").GetString());
        Assert.Equal(100, (await b.WaitForAsync("score")).GetProperty("score").GetInt32());

        await g.Do("BackToBoard");
        await a.WaitForAsync("board");
        await Client.Settle();

        // Every laptop saw the same class-wide events, numbered one after another with no gaps.
        foreach (var s in g.Students)
        {
            var events = ClassEvents(s);
            Assert.Equal(["clue", "buzz", "buzz", "buzz", "reveal", "board"], events.Select(e => e.Method));
            Assert.Equal(Enumerable.Range(1, events.Count).Select(i => start + i), events.Select(e => Seq(e.Body)));
        }
        // Only B's score changed, so only B heard about a score.
        Assert.Single(b.Log, x => x.Method == "score");
        foreach (var s in g.Students.Where(s => s != b)) Assert.DoesNotContain(s.Log, x => x.Method == "score");
    }

    [Fact]
    public async Task Students_never_receive_other_laptops_names_scores_or_hidden_answers()
    {
        await using var g = await NewGame(students: 6);
        foreach (var (cat, clue) in new[] { (0, 0), (1, 1), (2, 2) })
        {
            await g.Do("OpenClue", cat, clue);
            foreach (var s in g.Students) await s.WaitForAsync("clue", e => e.GetProperty("clue").GetProperty("prompt").GetString() == $"PROMPT-{cat}-{clue}");
            foreach (var s in g.Students) await s.Conn.InvokeAsync("Buzz", g.Code);
            await g.Do("Judge", g.Students[cat].PlayerId, true);
            await g.Do("AdjustScore", g.Students[cat + 3].PlayerId, 50);
            await g.Do("BackToBoard");
        }
        await g.Do("OpenClue", 0, 1); // left open: its answer must not reach students
        await Client.Settle();

        var host = g.Host.LastState();
        Assert.Equal(6, host.GetProperty("players").GetArrayLength()); // the host does get everyone
        Assert.Equal(GameServer.Answer(0, 1), host.GetProperty("current").GetProperty("answer").GetString());

        foreach (var s in g.Students)
        {
            var others = g.Students.Where(o => o != s).Select(o => o.Name!).ToList();
            var seenReveal = new HashSet<string>();
            foreach (var (method, body) in s.Log)
            {
                var json = body.GetRawText();
                Assert.DoesNotContain("\"players\"", json);
                foreach (var name in others) Assert.DoesNotContain(name, json);
                // A score only ever appears as this laptop's own: in its snapshot ("me"), a "score" or "over".
                foreach (var scored in Objects(body).Where(o => o.TryGetProperty("score", out _)))
                    Assert.True(method is "score" or "over" || (scored.TryGetProperty("id", out var id) && id.GetString() == s.PlayerId), $"{method} carried a score that isn't this laptop's: {json}");
                // An answer shows up only in (or after) the reveal for it.
                if (method == "reveal") seenReveal.Add(body.GetProperty("answer").GetString()!);
                for (var c = 0; c < GameServer.Categories; c++)
                    for (var i = 0; i < GameServer.CluesPerCategory; i++)
                        if (json.Contains(GameServer.Answer(c, i))) Assert.Contains(GameServer.Answer(c, i), seenReveal);
            }
            Assert.DoesNotContain(s.Log, x => x.Method is "state" or "ended"); // the host's messages never reach students
        }
    }

    private static IEnumerable<JsonElement> Objects(JsonElement e)
    {
        if (e.ValueKind == JsonValueKind.Object)
        {
            yield return e;
            foreach (var p in e.EnumerateObject()) foreach (var o in Objects(p.Value)) yield return o;
        }
        else if (e.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in e.EnumerateArray()) foreach (var o in Objects(item)) yield return o;
        }
    }

    [Fact]
    public async Task A_student_who_reconnects_gets_a_snapshot_of_where_the_game_is()
    {
        await using var g = await NewGame(students: 3);
        var s = g.Students[0];
        await g.Do("AdjustScore", s.PlayerId, 200);
        await g.Do("OpenClue", 1, 2);
        await s.Conn.InvokeAsync("Buzz", g.Code);
        await s.WaitForAsync("buzz");
        await s.Conn.StopAsync(); // Wi-Fi drops

        await g.Do("Judge", s.PlayerId, false); // things happen while it's gone
        await using var back = await server.ConnectAsync();
        await back.JoinAsync(g.Code, s.Key);
        var snap = await back.WaitForAsync("snap");

        Assert.Equal(s.PlayerId, back.PlayerId);
        Assert.Equal(s.Name, back.Name);
        Assert.Equal(200, snap.GetProperty("me").GetProperty("score").GetInt32());
        Assert.Equal("clue", snap.GetProperty("phase").GetString());
        Assert.Equal("PROMPT-1-2", snap.GetProperty("clue").GetProperty("prompt").GetString());
        Assert.Equal(JsonValueKind.Null, snap.GetProperty("clue").GetProperty("answer").ValueKind);
        Assert.Equal(s.PlayerId, snap.GetProperty("buzz").GetProperty("lockedOut")[0].GetString());
        var other = g.Students[1];
        await other.WaitForAsync("buzz", e => e.GetProperty("buzz").GetProperty("lockedOut").GetArrayLength() == 1);
        Assert.Equal(Seq(other.Log.Last(x => x.Method == "buzz").Body), Seq(snap)); // caught up exactly

        // And it carries on from there: the next event is the very next number.
        await g.Do("Reveal");
        var reveal = await back.WaitForAsync("reveal");
        Assert.Equal(Seq(snap) + 1, Seq(reveal));
    }

    [Fact]
    public async Task Resync_sends_a_fresh_snapshot()
    {
        await using var g = await NewGame(students: 2);
        var s = g.Students[0];
        await g.Do("OpenClue", 0, 2);
        await s.WaitForAsync("clue");
        var before = s.Log.Count;
        await s.Conn.InvokeAsync("Resync", g.Code);
        var snap = await s.WaitForAsync("snap", after: before);
        Assert.Equal(Seq(s.Log.Last(x => x.Method == "clue").Body), Seq(snap));
        Assert.Equal("PROMPT-0-2", snap.GetProperty("clue").GetProperty("prompt").GetString());
    }

    [Fact]
    public async Task A_removed_student_is_told_and_hears_nothing_more()
    {
        await using var g = await NewGame(students: 3);
        var gone = g.Students[0];
        await g.Do("RemovePlayer", gone.PlayerId);
        await gone.WaitForAsync("removed");
        var count = gone.Log.Count;
        await g.Do("OpenClue", 2, 0);
        await g.Students[1].WaitForAsync("clue");
        await Client.Settle();
        Assert.Equal(count, gone.Log.Count);
        await gone.Conn.InvokeAsync("Buzz", g.Code); // ignored
        await Client.Settle();
        Assert.Empty(g.Host.LastState().GetProperty("buzzQueue").EnumerateArray());
    }

    [Fact]
    public async Task Removing_a_laptop_that_buzzed_takes_it_out_of_the_line()
    {
        await using var g = await NewGame(students: 3);
        var (a, b) = (g.Students[0], g.Students[1]);
        await g.Do("OpenClue", 0, 0);
        await a.Conn.InvokeAsync("Buzz", g.Code);
        await b.Conn.InvokeAsync("Buzz", g.Code);
        await b.WaitForAsync("buzz", e => Order(e).Count == 2);
        var before = b.Log.Count;
        await g.Do("RemovePlayer", a.PlayerId);
        var line = await b.WaitForAsync("buzz", after: before);
        Assert.Equal([b.PlayerId], Order(line));
    }

    [Fact]
    public async Task At_the_end_each_student_gets_only_their_own_place_and_score()
    {
        await using var g = await NewGame(students: 4);
        await g.Do("AdjustScore", g.Students[0].PlayerId, 300);
        await g.Do("AdjustScore", g.Students[1].PlayerId, 100);
        await g.Host.Conn.InvokeAsync("EndGame", g.Code);
        await g.Host.WaitForAsync("ended");
        int[] places = [1, 2, 3, 3], scores = [300, 100, 0, 0];
        for (var i = 0; i < 4; i++)
        {
            var over = await g.Students[i].WaitForAsync("over");
            Assert.Equal(places[i], over.GetProperty("place").GetInt32());
            Assert.Equal(scores[i], over.GetProperty("score").GetInt32());
            Assert.Equal(4, over.GetProperty("of").GetInt32());
        }
    }

    [Fact]
    public async Task Waiting_room_then_start_and_late_joiners_play_too()
    {
        await using var g = await NewGame(students: 3, start: false);
        foreach (var s in g.Students) Assert.False((await s.WaitForAsync("snap")).GetProperty("started").GetBoolean());
        await Assert.ThrowsAnyAsync<Exception>(() => g.Do("OpenClue", 0, 0)); // board is locked until the start
        await g.Do("StartGame");
        foreach (var s in g.Students) await s.WaitForAsync("snap", b => b.GetProperty("started").GetBoolean());

        await using var late = await server.ConnectAsync();
        await late.JoinAsync(g.Code);
        Assert.True((await late.WaitForAsync("snap")).GetProperty("started").GetBoolean());
        await g.Do("OpenClue", 0, 0);
        await late.WaitForAsync("clue");
        await late.Conn.InvokeAsync("Buzz", g.Code);
        Assert.Equal([late.PlayerId], Order(await g.Students[0].WaitForAsync("buzz")));
    }

    [Fact]
    public async Task A_class_joining_and_buzzing_at_once_drops_nobody()
    {
        // The rush at the start of class. Before the fix in PR 16 this dropped connections now and then.
        var host = await server.ConnectAsync(asHost: true);
        var code = (await host.Conn.InvokeAsync<JsonElement>("CreateRoom", server.BoardId)).GetProperty("code").GetString()!;
        var students = await Task.WhenAll(Enumerable.Range(0, 40).Select(async _ =>
        {
            var s = await server.ConnectAsync();
            await s.JoinAsync(code);
            return s;
        }));
        await host.Conn.InvokeAsync("StartGame", code);
        for (var round = 0; round < 3; round++)
        {
            await host.Conn.InvokeAsync("OpenClue", code, round, 0);
            await Task.WhenAll(students.Select(s => s.Conn.InvokeAsync("Buzz", code)));
            await host.Conn.InvokeAsync("BackToBoard", code);
        }
        await Client.Settle();
        Assert.All(students, s => Assert.False(s.Closed, $"dropped: {s.ClosedWith?.Message}"));
        Assert.False(host.Closed);
        // Everyone ends up in step: the same last class-wide number, whatever order things arrived in.
        var last = students.Select(s => s.Log.Where(x => x.Body.ValueKind == JsonValueKind.Object && x.Body.TryGetProperty("seq", out _)).Max(x => Seq(x.Body))).Distinct().ToList();
        Assert.Single(last);
        // All 40 made it into the first clue's buzz line.
        Assert.Equal(40, host.Log.Where(x => x.Method == "state").Max(x => x.Body.GetProperty("buzzQueue").GetArrayLength()));
        await host.DisposeAsync();
        foreach (var s in students) await s.DisposeAsync();
    }
}
