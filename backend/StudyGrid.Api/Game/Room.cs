using StudyGrid.Api.Data;

namespace StudyGrid.Api.Game;

public enum Phase { Board, Clue, Reveal }

public class Player
{
    public required string Id { get; init; }
    /// <summary>Secret the player's browser keeps so it can rejoin after a refresh. Null for host-added teams.</summary>
    public string? Key { get; init; }
    public required string Name { get; set; }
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
    /// <summary>The class list the teacher pasted in. When set, students pick their name from it.</summary>
    public List<string>? Roster { get; set; }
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

    /// <summary>What a student sees before joining: the board name and which class-list names are still free.</summary>
    public object Lobby() => new
    {
        code = Code,
        boardTitle = BoardTitle,
        roster = Roster?.Select(n => new { name = n, taken = Players.Any(p => p.Name.Equals(n, StringComparison.OrdinalIgnoreCase)) }),
    };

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
            roster = forHost ? Roster : null,
            buzzQueue = BuzzQueue,
            lockedOut = LockedOut,
            answeredBy = AnsweredBy,
            remaining = Board.Categories.Sum(c => c.Clues.Count) - UsedClues.Count,
        };
    }
}
