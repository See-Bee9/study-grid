using Microsoft.AspNetCore.SignalR;
using StudyGrid.Api.Data;

namespace StudyGrid.Api.Game;

public enum Phase { Board, Clue, Reveal }

/// <summary>One laptop in the game: a seat with its own buzzer and score, known only by a random nickname.</summary>
public class Player
{
    public required string Id { get; init; }
    /// <summary>Secret the player's browser keeps so it can rejoin after a refresh.</summary>
    public required string Key { get; init; }
    /// <summary>A nickname the site assigned ("Swift Otter"). Never typed by anyone.</summary>
    public required string Name { get; init; }
    public int Score { get; set; }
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
    /// <summary>False while the class is in the waiting room. The board unlocks when the host starts the game.</summary>
    public bool Started { get; private set; }
    public int? CurCat { get; set; }
    public int? CurClue { get; set; }
    public List<string> BuzzQueue { get; } = [];
    public HashSet<string> LockedOut { get; } = [];
    public string? AnsweredBy { get; set; }
    public DateTime LastActivity { get; set; } = DateTime.UtcNow;
    public object Sync { get; } = new();

    public Clue? Current => CurCat is int c && CurClue is int i ? Board.Categories[c].Clues[i] : null;

    public static string ClueKey(int cat, int clue) => $"{cat}:{clue}";

    /// <summary>Most laptops in one game.</summary>
    public const int MaxPlayers = 60;

    // ---------- What goes out to students ----------
    //
    // Students get small events, not the whole game: the host's screen (and the projector window it feeds)
    // is the only place with everyone's nicknames and scores, and with hidden answers. Every change appends
    // its messages here while holding Sync, and GameBroadcaster sends them in that order, then sends the host
    // the full state. Events for the whole class carry a sequence number; a student whose next event isn't
    // the one after the last it saw asks for a fresh snapshot (Resync).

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

    /// <summary>The buzz line as opaque player ids: enough for a laptop to find itself, no nicknames.</summary>
    private object BuzzView() => new { order = BuzzQueue.ToList(), lockedOut = LockedOut.ToList() };

    /// <summary>Everything one student's screen needs, and nothing more. Sent on join, rejoin, start and Resync.</summary>
    public object StudentView(Player me)
    {
        var cur = Current;
        return new
        {
            seq = Seq,
            code = Code,
            boardTitle = BoardTitle,
            started = Started,
            phase = Phase.ToString().ToLowerInvariant(),
            me = new { id = me.Id, name = me.Name, score = me.Score },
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

    /// <summary>Tells one laptop its new score.</summary>
    private void SendScore(Player p) => ToStudent(p, "score", new { score = p.Score });

    /// <summary>Game over: each laptop gets only its own place and score.</summary>
    public void SendFinal()
    {
        foreach (var p in Players)
            ToStudent(p, "over", new { place = Players.Count(o => o.Score > p.Score) + 1, score = p.Score, of = Players.Count });
    }

    // ---------- Host actions (call inside lock (Sync)); shared by the host page and the MCP tools ----------

    /// <summary>Ends the waiting room and unlocks the board.</summary>
    public void Start()
    {
        if (Started) return;
        Started = true;
        foreach (var p in Players) SendSnapshot(p);
    }

    /// <summary>Adds a laptop under a nickname the site picks. The key lets that browser rejoin.</summary>
    public Player AddPlayer(string key)
    {
        if (Players.Count >= MaxPlayers) throw new HubException("This game is full.");
        var p = new Player { Id = NewId(), Key = key, Name = Nicknames.Pick(n => Players.Any(x => x.Name == n)) };
        Players.Add(p);
        return p;
    }

    public void RemovePlayer(string playerId)
    {
        if (Players.FirstOrDefault(p => p.Id == playerId) is not { } gone) return;
        ToStudent(gone, "removed", new { }, leaveGroup: true);
        Players.Remove(gone);
        if (BuzzQueue.Remove(playerId)) ToClass("buzz", seq => new { seq, buzz = BuzzView() });
    }

    /// <summary>A laptop's buzz. Each laptop gets one place in line per clue, unless it's locked out.</summary>
    public bool Buzz(Player p)
    {
        if (Phase != Phase.Clue || LockedOut.Contains(p.Id) || BuzzQueue.Contains(p.Id)) return false;
        BuzzQueue.Add(p.Id);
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
        AnsweredBy = null;
        UsedClues.Add(ClueKey(cat, clue));
        var cur = Current!;
        ToClass("clue", seq => new { seq, clue = new { category = Board.Categories[cat].Name, points = cur.Points, prompt = cur.Prompt, answer = (string?)null } });
    }

    /// <summary>Marks a laptop's response correct (it gets the points and the answer is shown) or incorrect (it's out for this clue).</summary>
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
            SendScore(p);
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
        AnsweredBy = null;
    }

    public void AdjustScore(string playerId, int delta)
    {
        var p = Players.FirstOrDefault(x => x.Id == playerId) ?? throw new HubException("Unknown player.");
        p.Score += delta;
        SendScore(p);
    }

    public static string NewId() => Guid.NewGuid().ToString("N")[..12];

    /// <summary>What a student sees before joining: just the board name.</summary>
    public object Lobby() => new { code = Code, boardTitle = BoardTitle };

    /// <summary>
    /// The whole game, for the host's screen only. Call inside lock (Sync). Everything is copied here, not
    /// left as lazy queries or live lists: SignalR serializes the view after the lock is released, and a
    /// student joining at that moment used to change Players mid-write, which dropped the connection.
    /// </summary>
    public object ToView()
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
            players = Players.Select(p => new { id = p.Id, name = p.Name, score = p.Score, connected = p.ConnectionId != null }).ToList(),
            current = current is null ? null : new
            {
                cat = CurCat,
                clue = CurClue,
                category = Board.Categories[CurCat!.Value].Name,
                points = current.Points,
                prompt = current.Prompt,
                answer = current.Answer,
            },
            buzzQueue = BuzzQueue.ToList(),
            lockedOut = LockedOut.ToList(),
            answeredBy = AnsweredBy,
            remaining = Board.Categories.Sum(c => c.Clues.Count) - UsedClues.Count,
        };
    }
}
