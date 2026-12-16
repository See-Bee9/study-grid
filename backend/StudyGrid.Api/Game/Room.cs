using System.Security.Cryptography;
using Microsoft.AspNetCore.SignalR;
using StudyGrid.Api.Data;

namespace StudyGrid.Api.Game;

public enum Phase { Board, Clue, Reveal }

public class Player
{
    public required string Id { get; init; }
    /// <summary>Secret the player's browser keeps so it can rejoin after a refresh. Null for host-added teams.</summary>
    public string? Key { get; init; }
    /// <summary>A nickname the site assigned ("Swift Otter", "Team 2"). Never typed by anyone.</summary>
    public required string Name { get; init; }
    public int Score { get; set; }
    /// <summary>True for the game's teams (Team 1 to n), which students play for. Teams have no device of their own.</summary>
    public bool IsLocal { get; init; }
    /// <summary>The team a student's device plays for. Null for the teams themselves.</summary>
    public string? TeamId { get; set; }
    public string? ConnectionId { get; set; }
}

public class Room
{
    public required string Code { get; init; }
    public required string HostSub { get; init; }
    public string? HostConnectionId { get; set; }
    public required string BoardTitle { get; init; }
    public required BoardContent Board { get; init; }
    public List<Player> Players { get; } = [];
    public HashSet<string> UsedClues { get; } = [];
    public Phase Phase { get; set; } = Phase.Board;
    /// <summary>False while the class is in the waiting room. Teams are dealt when the host starts the game.</summary>
    public bool Started { get; private set; }
    public int? CurCat { get; set; }
    public int? CurClue { get; set; }
    public List<string> BuzzQueue { get; } = [];
    public HashSet<string> LockedOut { get; } = [];
    /// <summary>In team play: which student's buzz put each team in the queue (team id → student id).</summary>
    public Dictionary<string, string> BuzzedBy { get; } = [];
    public string? AnsweredBy { get; set; }
    public DateTime LastActivity { get; set; } = DateTime.UtcNow;
    public object Sync { get; } = new();

    public Clue? Current => CurCat is int c && CurClue is int i ? Board.Categories[c].Clues[i] : null;

    public static string ClueKey(int cat, int clue) => $"{cat}:{clue}";

    public const int MaxPlayers = 60;

    // ---------- What goes out to students ----------
    //
    // Students get small events, not the whole game: the host's screen (and the projector window it feeds)
    // is the only place with scores, nicknames of other teams, and hidden answers. Every change appends its
    // messages here while holding Sync, and GameBroadcaster sends them in that order, then sends the host the
    // full state. Events for the whole class carry a sequence number; a student whose next event isn't the
    // one after the last it saw asks for a fresh snapshot (Resync).

    /// <summary>One message for students: to the whole class (Group) or to particular connections.</summary>
    public sealed record Outgoing(string Method, object Payload, string? Group = null, IReadOnlyList<string>? Connections = null, bool LeaveGroup = false);

    private readonly Queue<Outgoing> _outbox = new();

    /// <summary>Number of the last class-wide event. Snapshots carry it so a student knows where it stands.</summary>
    public long Seq { get; private set; }

    /// <summary>Lets one sender at a time drain the outbox, so students get events in the order they happened.</summary>
    public SemaphoreSlim SendGate { get; } = new(1, 1);

    /// <summary>The SignalR group every student's connection in this game is in. The host isn't in it.</summary>
    public static string StudentGroup(string code) => $"{code}:students";

    /// <summary>Call inside lock (Sync).</summary>
    public bool TryDequeue(out Outgoing message) => _outbox.TryDequeue(out message!);

    private void ToClass(string method, Func<long, object> payload) =>
        _outbox.Enqueue(new Outgoing(method, payload(++Seq), Group: StudentGroup(Code)));

    private void ToStudent(Player p, string method, object payload, bool leaveGroup = false)
    {
        if (p.ConnectionId is { } c) _outbox.Enqueue(new Outgoing(method, payload, Connections: [c], LeaveGroup: leaveGroup));
    }

    /// <summary>A team as its own members see it: name, color slot, score and who's on it. Nothing about other teams.</summary>
    private object TeamView(Player team)
    {
        var teams = Teams.ToList();
        return new
        {
            id = team.Id,
            name = team.Name,
            index = teams.IndexOf(team),
            score = team.Score,
            members = Players.Where(p => p.TeamId == team.Id).Select(p => p.Name).ToList(),
        };
    }

    private object BuzzView() => new
    {
        order = BuzzQueue.Select(side => new { team = side, by = BuzzedBy.GetValueOrDefault(side) }).ToList(),
        lockedOut = LockedOut.ToList(),
    };

    /// <summary>Everything one student's screen needs, and nothing more. Sent on join, rejoin, start and Resync.</summary>
    public object StudentView(Player me)
    {
        var team = me.TeamId is { } t ? Players.FirstOrDefault(p => p.Id == t) : null;
        var cur = Current;
        return new
        {
            seq = Seq,
            code = Code,
            boardTitle = BoardTitle,
            started = Started,
            phase = Phase.ToString().ToLowerInvariant(),
            me = new { id = me.Id, name = me.Name },
            team = team is null ? null : TeamView(team),
            clue = cur is null || Phase == Phase.Board ? null : new
            {
                category = Board.Categories[CurCat!.Value].Name,
                points = cur.Points,
                prompt = cur.Prompt,
                answer = Phase == Phase.Reveal ? cur.Answer : null,
            },
            buzz = BuzzView(),
            answeredBy = Phase == Phase.Reveal ? AnsweredBy : null,
        };
    }

    /// <summary>Sends a student their snapshot (after they join or rejoin, or ask with Resync).</summary>
    public void SendSnapshot(Player p) => ToStudent(p, "snap", StudentView(p));

    /// <summary>Tells a team's members its new score or line-up.</summary>
    public void SendTeam(string teamId)
    {
        if (Players.FirstOrDefault(p => p.Id == teamId && p.IsLocal) is not { } team) return;
        var view = TeamView(team);
        foreach (var m in Players.Where(p => p.TeamId == teamId)) ToStudent(m, "team", view);
    }

    /// <summary>Game over: each student gets only their own team's place and score.</summary>
    public void SendFinal()
    {
        var ranked = Teams.OrderByDescending(t => t.Score).ToList();
        foreach (var s in Players.Where(p => !p.IsLocal))
        {
            var team = ranked.FirstOrDefault(t => t.Id == s.TeamId);
            ToStudent(s, "over", team is null
                ? new { team = (string?)null, place = 0, score = 0 }
                : new { team = (string?)team.Name, place = ranked.FindIndex(t => t.Score == team.Score) + 1, score = team.Score });
        }
    }

    // ---------- Host actions (call inside lock (Sync)); shared by the host page and the MCP tools ----------

    /// <summary>Teams a new game starts with. The host can change it in the waiting room.</summary>
    public const int DefaultTeams = 3;
    public const int MinTeams = 2;
    /// <summary>Most teams a game can have (e.g. one laptop per team in a big class).</summary>
    public const int MaxTeams = 12;

    public IEnumerable<Player> Teams => Players.Where(p => p.IsLocal);

    /// <summary>Called once when the room is made.</summary>
    public void CreateTeams() => SetTeamCount(DefaultTeams);

    /// <summary>
    /// Sets how many teams the game has ("Team 1" to "Team n"). Only in the waiting room, before anyone is
    /// on a team or has points, so adding or dropping teams at the end loses nothing.
    /// </summary>
    public void SetTeamCount(int count)
    {
        if (Started) throw new HubException("Teams are set once the game has started.");
        if (count < MinTeams || count > MaxTeams) throw new HubException($"Pick between {MinTeams} and {MaxTeams} teams.");
        var teams = Teams.ToList();
        for (var n = teams.Count + 1; n <= count; n++) Players.Add(new Player { Id = NewId(), Name = $"Team {n}", IsLocal = true });
        foreach (var extra in teams.Skip(count)) Players.Remove(extra);
        _deal.Clear();
    }

    // Team order for the next few joiners: a fresh shuffle of all teams each time it runs out. Joiners take
    // the first team in it that is among the smallest, so teams stay within one student of each other, and
    // students who join one after another land on different teams in an order nobody can predict.
    private readonly List<string> _deal = [];

    private string NextTeam()
    {
        var counts = Teams.ToDictionary(t => t.Id, t => Players.Count(p => p.TeamId == t.Id));
        var fewest = counts.Values.Min();
        for (var attempt = 0; attempt < 2; attempt++)
        {
            if (_deal.Count == 0) _deal.AddRange(counts.Keys.OrderBy(_ => RandomNumberGenerator.GetInt32(int.MaxValue)));
            var pick = _deal.FirstOrDefault(id => counts.GetValueOrDefault(id, int.MaxValue) == fewest);
            if (pick is not null) { _deal.Remove(pick); return pick; }
            _deal.Clear(); // the smallest team already had its turn in this shuffle: start a new one
        }
        return counts.First(kv => kv.Value == fewest).Key;
    }

    /// <summary>Who answers for this player: their team (students), or the team itself.</summary>
    public string Side(Player p) => p.TeamId ?? p.Id;

    /// <summary>
    /// Ends the waiting room: shuffles everyone who has joined and deals them round-robin onto the teams,
    /// so the order students joined in decides nothing.
    /// </summary>
    public void Start()
    {
        if (Started) return;
        var teams = Teams.ToList();
        var students = Players.Where(p => !p.IsLocal).OrderBy(_ => RandomNumberGenerator.GetInt32(int.MaxValue)).ToList();
        for (var i = 0; i < students.Count; i++) students[i].TeamId = teams[i % teams.Count].Id;
        Started = true;
        foreach (var s in students) SendSnapshot(s);
    }

    /// <summary>
    /// Adds a student's device under a nickname the site picks. In the waiting room they have no team yet;
    /// after the start, a late joiner goes onto the smallest team. The key lets that browser rejoin.
    /// </summary>
    public Player AddPlayer(string key)
    {
        if (Players.Count(p => !p.IsLocal) >= MaxPlayers) throw new HubException("This game is full.");
        var p = new Player { Id = NewId(), Key = key, Name = Nicknames.Pick(n => Players.Any(x => x.Name == n)), TeamId = Started ? NextTeam() : null };
        Players.Add(p);
        return p;
    }

    /// <summary>Removes a student. The teams stay.</summary>
    public void RemovePlayer(string playerId)
    {
        if (Players.Any(p => p.Id == playerId && p.IsLocal)) throw new HubException("Teams can't be removed.");
        if (Players.FirstOrDefault(p => p.Id == playerId) is not { } gone) return;
        ToStudent(gone, "removed", new { }, leaveGroup: true);
        Players.Remove(gone);
        foreach (var kv in BuzzedBy.Where(kv => kv.Value == playerId).ToList()) BuzzedBy.Remove(kv.Key);
        if (gone.TeamId is { } t) SendTeam(t);
    }

    /// <summary>A student's buzz. In team play the first buzz from anyone on a team queues the team.</summary>
    public bool Buzz(Player p)
    {
        if (Phase != Phase.Clue) return false;
        var side = Side(p);
        if (LockedOut.Contains(side) || BuzzQueue.Contains(side)) return false;
        BuzzQueue.Add(side);
        if (side != p.Id) BuzzedBy[side] = p.Id;
        ToClass("buzz", seq => new { seq, buzz = BuzzView() });
        return true;
    }

    public void OpenClue(int cat, int clue)
    {
        if (!Started) throw new HubException("Start the game first.");
        if (cat < 0 || cat >= Board.Categories.Count || clue < 0 || clue >= Board.Categories[cat].Clues.Count)
            throw new HubException("No such clue.");
        CurCat = cat;
        CurClue = clue;
        Phase = Phase.Clue;
        BuzzQueue.Clear();
        LockedOut.Clear();
        BuzzedBy.Clear();
        AnsweredBy = null;
        UsedClues.Add(ClueKey(cat, clue));
        var cur = Current!;
        ToClass("clue", seq => new { seq, clue = new { category = Board.Categories[cat].Name, points = cur.Points, prompt = cur.Prompt, answer = (string?)null } });
    }

    /// <summary>Marks a player's (or team's) response correct or incorrect.</summary>
    public void Judge(string playerId, bool correct)
    {
        if (Phase != Phase.Clue || Current is null) throw new HubException("No clue is open.");
        var p = Players.FirstOrDefault(x => x.Id == playerId) ?? throw new HubException("Unknown player.");
        BuzzQueue.Remove(playerId);
        if (correct)
        {
            p.Score += Current.Points;
            AnsweredBy = p.Id;
            Phase = Phase.Reveal;
            if (p.IsLocal) SendTeam(p.Id);
            SendReveal();
        }
        else
        {
            LockedOut.Add(playerId);
            ToClass("buzz", seq => new { seq, buzz = BuzzView() });
        }
    }

    public void Reveal()
    {
        if (Current is null || Phase == Phase.Reveal) return;
        Phase = Phase.Reveal;
        SendReveal();
    }

    private void SendReveal()
    {
        var answer = Current!.Answer;
        var by = AnsweredBy;
        ToClass("reveal", seq => new { seq, answer, answeredBy = by });
    }

    public void BackToBoard()
    {
        if (Phase != Phase.Board) ToClass("board", seq => new { seq });
        Phase = Phase.Board;
        CurCat = CurClue = null;
        BuzzQueue.Clear();
        LockedOut.Clear();
        BuzzedBy.Clear();
        AnsweredBy = null;
    }

    public void AdjustScore(string playerId, int delta)
    {
        var p = Players.FirstOrDefault(x => x.Id == playerId) ?? throw new HubException("Unknown player.");
        p.Score += delta;
        if (p.IsLocal) SendTeam(p.Id);
    }

    public static string NewId() => Guid.NewGuid().ToString("N")[..12];

    /// <summary>What a student sees before joining: just the board name.</summary>
    public object Lobby() => new { code = Code, boardTitle = BoardTitle };

    /// <summary>
    /// A snapshot of the game for the clients. Call inside lock (Sync). Everything is copied here, not left
    /// as lazy queries or live lists: SignalR serializes the view after the lock is released, and a student
    /// joining at that moment used to change Players mid-write, which dropped the connection being sent to.
    /// </summary>
    public object ToView(bool forHost = true)
    {
        var current = Current;
        return new
        {
            code = Code,
            boardTitle = BoardTitle,
            phase = Phase.ToString().ToLowerInvariant(),
            started = Started,
            categories = Board.Categories.Select((c, ci) => new
            {
                name = c.Name,
                clues = c.Clues.Select((cl, i) => new { points = cl.Points, used = UsedClues.Contains(ClueKey(ci, i)) }).ToList(),
            }).ToList(),
            players = Players.Select(p => new { id = p.Id, name = p.Name, score = p.Score, isLocal = p.IsLocal, teamId = p.TeamId, connected = p.IsLocal || p.ConnectionId != null }).ToList(),
            current = current is null ? null : new
            {
                cat = CurCat,
                clue = CurClue,
                category = Board.Categories[CurCat!.Value].Name,
                points = current.Points,
                prompt = current.Prompt,
                answer = forHost || Phase == Phase.Reveal ? current.Answer : null,
            },
            buzzQueue = BuzzQueue.ToList(),
            buzzedBy = new Dictionary<string, string>(BuzzedBy),
            lockedOut = LockedOut.ToList(),
            answeredBy = AnsweredBy,
            remaining = Board.Categories.Sum(c => c.Clues.Count) - UsedClues.Count,
        };
    }
}
