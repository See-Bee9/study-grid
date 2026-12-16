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
        Players.RemoveAll(p => p.Id == playerId);
        foreach (var kv in BuzzedBy.Where(kv => kv.Value == playerId).ToList()) BuzzedBy.Remove(kv.Key);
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
        }
        else
        {
            LockedOut.Add(playerId);
        }
    }

    public void Reveal()
    {
        if (Current is not null) Phase = Phase.Reveal;
    }

    public void BackToBoard()
    {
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
    }

    public static string NewId() => Guid.NewGuid().ToString("N")[..12];

    /// <summary>What a student sees before joining: just the board name.</summary>
    public object Lobby() => new { code = Code, boardTitle = BoardTitle };

    /// <summary>
    /// A snapshot of the game for the clients. Call inside lock (Sync). Everything is copied here, not left
    /// as lazy queries or live lists: SignalR serializes the view after the lock is released, and a student
    /// joining at that moment used to change Players mid-write, which dropped the connection being sent to.
    /// </summary>
    public object ToView(bool forHost)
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
