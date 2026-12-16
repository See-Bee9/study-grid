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

        public string TeamOf(Client s) => Students.Contains(s) ? Snap(s).GetProperty("team").GetProperty("id").GetString()! : throw new ArgumentException();

        public static JsonElement Snap(Client s) => s.Log.Last(x => x.Method == "snap").Body;
    }

    /// <summary>A host, <paramref name="students"/> joined students, and (unless told not to) a started game with <paramref name="teams"/> teams.</summary>
    private async Task<Game> NewGame(int students, int teams = 2, bool start = true)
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
        if (teams != 3) await game.Do("SetTeamCount", teams);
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

    [Fact]
    public async Task Students_get_each_step_of_a_clue_as_a_small_event_in_order()
    {
        await using var g = await NewGame(students: 4, teams: 2);
        var (a, b) = (g.Students[0], g.Students.First(s => g.TeamOf(s) != g.TeamOf(g.Students[0])));
        var start = Seq(Game.Snap(a));

        await g.Do("OpenClue", 0, 0);
        var clue = await a.WaitForAsync("clue");
        Assert.Equal("PROMPT-0-0", clue.GetProperty("clue").GetProperty("prompt").GetString());
        Assert.Equal(JsonValueKind.Null, clue.GetProperty("clue").GetProperty("answer").ValueKind);

        await a.Conn.InvokeAsync("Buzz", g.Code);
        await b.Conn.InvokeAsync("Buzz", g.Code);
        var line = await b.WaitForAsync("buzz", e => e.GetProperty("buzz").GetProperty("order").GetArrayLength() == 2);
        var order = line.GetProperty("buzz").GetProperty("order").EnumerateArray().ToList();
        Assert.Equal(g.TeamOf(a), order[0].GetProperty("team").GetString());
        Assert.Equal(a.PlayerId, order[0].GetProperty("by").GetString());
        Assert.Equal(g.TeamOf(b), order[1].GetProperty("team").GetString());

        // Wrong answer: team A is locked out and drops out of the line.
        await g.Do("Judge", g.TeamOf(a), false);
        var locked = await b.WaitForAsync("buzz", e => e.GetProperty("buzz").GetProperty("lockedOut").GetArrayLength() == 1);
        Assert.Equal(g.TeamOf(a), locked.GetProperty("buzz").GetProperty("lockedOut")[0].GetString());

        // A locked-out team can't buzz again.
        var before = a.Log.Count;
        await a.Conn.InvokeAsync("Buzz", g.Code);

        // Right answer for team B: B's members see the new team score, everyone sees the answer.
        await g.Do("Judge", g.TeamOf(b), true);
        var reveal = await a.WaitForAsync("reveal");
        Assert.Equal(GameServer.Answer(0, 0), reveal.GetProperty("answer").GetString());
        Assert.Equal(g.TeamOf(b), reveal.GetProperty("answeredBy").GetString());
        var team = await b.WaitForAsync("team", t => t.GetProperty("score").GetInt32() == 100);
        Assert.Equal(g.TeamOf(b), team.GetProperty("id").GetString());

        await g.Do("BackToBoard");
        await a.WaitForAsync("board");
        await Client.Settle();
        Assert.DoesNotContain(a.Log.Skip(before), x => x.Method == "buzz" && x.Body.GetProperty("buzz").GetProperty("order").EnumerateArray().Count(o => o.GetProperty("team").GetString() == g.TeamOf(a)) > 0);

        // Every student saw the same class-wide events, numbered one after another with no gaps.
        foreach (var s in g.Students)
        {
            var events = ClassEvents(s);
            Assert.Equal(["clue", "buzz", "buzz", "buzz", "reveal", "board"], events.Select(e => e.Method));
            Assert.Equal(Enumerable.Range(1, events.Count).Select(i => start + i), events.Select(e => Seq(e.Body)));
        }
        // Team A's members never got a team update (their score didn't change).
        Assert.DoesNotContain(a.Log.SkipWhile(x => x.Method != "snap"), x => x.Method == "team");
    }

    [Fact]
    public async Task Students_never_receive_other_teams_or_hidden_answers()
    {
        await using var g = await NewGame(students: 6, teams: 3);
        foreach (var (cat, clue) in new[] { (0, 0), (1, 1), (2, 2) })
        {
            await g.Do("OpenClue", cat, clue);
            foreach (var s in g.Students) await s.WaitForAsync("clue", e => e.GetProperty("clue").GetProperty("prompt").GetString() == $"PROMPT-{cat}-{clue}");
            foreach (var s in g.Students) await s.Conn.InvokeAsync("Buzz", g.Code);
            await g.Do("Judge", g.TeamOf(g.Students[cat]), true);
            await g.Do("AdjustScore", g.TeamOf(g.Students[(cat + 1) % 6]), 50);
            await g.Do("BackToBoard");
        }
        await g.Do("OpenClue", 0, 1); // left open: its answer must not reach students
        await Client.Settle();

        var host = g.Host.LastState();
        var players = host.GetProperty("players").EnumerateArray().ToList();
        Assert.Equal(6 + 3, players.Count); // the host does get everyone
        Assert.Equal(GameServer.Answer(0, 1), host.GetProperty("current").GetProperty("answer").GetString());

        foreach (var s in g.Students)
        {
            var myTeam = g.TeamOf(s);
            var strangers = players.Where(p => !p.GetProperty("isLocal").GetBoolean() && p.GetProperty("teamId").GetString() != myTeam)
                .Select(p => p.GetProperty("name").GetString()!).ToList();
            var otherTeams = players.Where(p => p.GetProperty("isLocal").GetBoolean() && p.GetProperty("id").GetString() != myTeam)
                .Select(p => p.GetProperty("id").GetString()!).ToHashSet();
            var seenReveal = new HashSet<string>();
            foreach (var (method, body) in s.Log)
            {
                var json = body.GetRawText();
                Assert.DoesNotContain("\"players\"", json);
                foreach (var name in strangers) Assert.DoesNotContain(name, json);
                // A score only ever belongs to the student's own team.
                foreach (var scored in Objects(body).Where(o => o.TryGetProperty("score", out _)))
                    Assert.False(scored.TryGetProperty("id", out var id) && otherTeams.Contains(id.GetString()!), $"{method} carried another team's score: {json}");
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
        await using var g = await NewGame(students: 3, teams: 2);
        var s = g.Students[0];
        await g.Do("OpenClue", 1, 2);
        await s.Conn.InvokeAsync("Buzz", g.Code);
        await s.WaitForAsync("buzz");
        var team = g.TeamOf(s);
        await s.Conn.StopAsync(); // Wi-Fi drops

        await g.Do("Judge", team, false); // things happen while it's gone
        await using var back = await server.ConnectAsync();
        await back.JoinAsync(g.Code, s.Key);
        var snap = await back.WaitForAsync("snap");

        Assert.Equal(s.PlayerId, back.PlayerId);
        Assert.Equal(team, snap.GetProperty("team").GetProperty("id").GetString());
        Assert.Equal("clue", snap.GetProperty("phase").GetString());
        Assert.Equal("PROMPT-1-2", snap.GetProperty("clue").GetProperty("prompt").GetString());
        Assert.Equal(JsonValueKind.Null, snap.GetProperty("clue").GetProperty("answer").ValueKind);
        Assert.Equal(team, snap.GetProperty("buzz").GetProperty("lockedOut")[0].GetString());
        var other = g.Students[1];
        Assert.Equal(Seq(other.Log.Last(x => x.Method == "buzz").Body), Seq(snap)); // caught up exactly

        // And it carries on from there: the next event is the very next number.
        await g.Do("Reveal");
        var reveal = await back.WaitForAsync("reveal");
        Assert.Equal(Seq(snap) + 1, Seq(reveal));
    }

    [Fact]
    public async Task Resync_sends_a_fresh_snapshot()
    {
        await using var g = await NewGame(students: 2, teams: 2);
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
    public async Task Teammates_see_who_is_on_their_team_and_nobody_else()
    {
        await using var g = await NewGame(students: 4, teams: 2);
        foreach (var s in g.Students)
        {
            var members = Game.Snap(s).GetProperty("team").GetProperty("members").EnumerateArray().Select(m => m.GetString()).ToList();
            var expected = g.Students.Where(o => g.TeamOf(o) == g.TeamOf(s)).Select(o => o.Name).ToList();
            Assert.Equal(expected.Order(), members.Order());
        }

        // A late joiner goes onto a team, and only that team hears about it.
        await using var late = await server.ConnectAsync();
        await late.JoinAsync(g.Code);
        var snap = await late.WaitForAsync("snap");
        var lateTeam = snap.GetProperty("team").GetProperty("id").GetString();
        foreach (var s in g.Students.Where(s => g.TeamOf(s) == lateTeam))
            await s.WaitForAsync("team", t => t.GetProperty("members").EnumerateArray().Any(m => m.GetString() == late.Name));
        await Client.Settle();
        foreach (var s in g.Students.Where(s => g.TeamOf(s) != lateTeam))
            Assert.DoesNotContain(s.Log, x => x.Method == "team");
    }

    [Fact]
    public async Task A_removed_student_is_told_and_hears_nothing_more()
    {
        await using var g = await NewGame(students: 3, teams: 2);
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
    public async Task At_the_end_each_student_gets_only_their_own_teams_result()
    {
        await using var g = await NewGame(students: 4, teams: 2);
        var winner = g.TeamOf(g.Students[0]);
        await g.Do("AdjustScore", winner, 300);
        await g.Host.Conn.InvokeAsync("EndGame", g.Code);
        await g.Host.WaitForAsync("ended");
        foreach (var s in g.Students)
        {
            var over = await s.WaitForAsync("over");
            var mine = g.TeamOf(s) == winner;
            Assert.Equal(mine ? 1 : 2, over.GetProperty("place").GetInt32());
            Assert.Equal(mine ? 300 : 0, over.GetProperty("score").GetInt32());
        }
    }

    [Fact]
    public async Task Waiting_room_snapshots_have_no_team_and_the_start_deals_everyone_onto_one()
    {
        await using var g = await NewGame(students: 5, teams: 3, start: false);
        foreach (var s in g.Students)
        {
            var snap = await s.WaitForAsync("snap");
            Assert.False(snap.GetProperty("started").GetBoolean());
            Assert.Equal(JsonValueKind.Null, snap.GetProperty("team").ValueKind);
        }
        await g.Do("StartGame");
        var teams = new List<string>();
        foreach (var s in g.Students)
            teams.Add((await s.WaitForAsync("snap", b => b.GetProperty("started").GetBoolean())).GetProperty("team").GetProperty("id").GetString()!);
        Assert.Equal(3, teams.Distinct().Count());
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
        await host.Conn.InvokeAsync("SetTeamCount", code, 12);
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
        var last = students.Select(s => s.Log.Where(x => x.Method != "team" && x.Body.TryGetProperty("seq", out _)).Max(x => Seq(x.Body))).Distinct().ToList();
        Assert.Single(last);
        await host.DisposeAsync();
        foreach (var s in students) await s.DisposeAsync();
    }
}
