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
    /// <summary>Teams added by the host that have no device of their own.</summary>
    public bool IsLocal { get; init; }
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
    public int? CurCat { get; set; }
    public int? CurClue { get; set; }
    public List<string> BuzzQueue { get; } = [];
    public HashSet<string> LockedOut { get; } = [];
    public string? AnsweredBy { get; set; }
    public DateTime LastActivity { get; set; } = DateTime.UtcNow;
    public object Sync { get; } = new();

    public Clue? Current => CurCat is int c && CurClue is int i ? Board.Categories[c].Clues[i] : null;

    public static string ClueKey(int cat, int clue) => $"{cat}:{clue}";

    public const int MaxPlayers = 60;

    // ---------- Host actions (call inside lock (Sync)); shared by the host page and the MCP tools ----------

    /// <summary>Adds a team with no device of its own, named "Team 1", "Team 2" and so on.</summary>
    public Player AddTeam()
    {
        if (Players.Count >= MaxPlayers) throw new HubException("Room is full.");
        var n = 1;
        while (Players.Any(x => x.Name == $"Team {n}")) n++;
        var p = new Player { Id = NewId(), Name = $"Team {n}", IsLocal = true };
        Players.Add(p);
        return p;
    }

    /// <summary>Adds a student's device under a nickname the site picks. The key lets that browser rejoin.</summary>
    public Player AddPlayer(string key)
    {
        if (Players.Count >= MaxPlayers) throw new HubException("This game is full.");
        var p = new Player { Id = NewId(), Key = key, Name = Nicknames.Pick(n => Players.Any(x => x.Name == n)) };
        Players.Add(p);
        return p;
    }

    public void RemovePlayer(string playerId)
    {
        Players.RemoveAll(p => p.Id == playerId);
        BuzzQueue.Remove(playerId);
    }

    public void OpenClue(int cat, int clue)
    {
        if (cat < 0 || cat >= Board.Categories.Count || clue < 0 || clue >= Board.Categories[cat].Clues.Count)
            throw new HubException("No such clue.");
        CurCat = cat;
        CurClue = clue;
        Phase = Phase.Clue;
        BuzzQueue.Clear();
        LockedOut.Clear();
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

    public object ToView(bool forHost)
    {
        var current = Current;
        return new
        {
            code = Code,
            boardTitle = BoardTitle,
            phase = Phase.ToString().ToLowerInvariant(),
            categories = Board.Categories.Select((c, ci) => new
            {
                name = c.Name,
                clues = c.Clues.Select((cl, i) => new { points = cl.Points, used = UsedClues.Contains(ClueKey(ci, i)) }),
            }),
            players = Players.Select(p => new { id = p.Id, name = p.Name, score = p.Score, isLocal = p.IsLocal, connected = p.IsLocal || p.ConnectionId != null }),
            current = current is null ? null : new
            {
                cat = CurCat,
                clue = CurClue,
                category = Board.Categories[CurCat!.Value].Name,
                points = current.Points,
                prompt = current.Prompt,
                answer = forHost || Phase == Phase.Reveal ? current.Answer : null,
            },
            buzzQueue = BuzzQueue,
            lockedOut = LockedOut,
            answeredBy = AnsweredBy,
            remaining = Board.Categories.Sum(c => c.Clues.Count) - UsedClues.Count,
        };
    }
}
