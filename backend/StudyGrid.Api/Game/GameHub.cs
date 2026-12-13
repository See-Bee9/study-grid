using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using StudyGrid.Api.Auth;
using StudyGrid.Api.Data;

namespace StudyGrid.Api.Game;

/// <summary>
/// Live classroom games. Everyone must be signed in with a verified school account.
/// Teachers host; students join with the room code. A student's name comes from their account.
/// </summary>
[Authorize]
public class GameHub(RoomManager rooms, UserService users, AppDb db) : Hub
{
    private const int MaxPlayers = 60;

    // ---------- Host ----------

    public async Task<object> CreateRoom(int boardId)
    {
        var me = await RequireHostUser();
        var board = await db.Boards.FindAsync(boardId);
        if (board is null || !(board.IsShared || board.OwnerSub == me.Sub || me.IsAdmin()))
            throw new HubException("Board not found.");
        var content = board.GetContent();
        if (content.Categories.Count == 0) throw new HubException("That board has no categories yet.");

        var room = rooms.Create(me.Sub, board.Title, content);
        room.HostConnectionId = Context.ConnectionId;
        await Groups.AddToGroupAsync(Context.ConnectionId, room.Code);
        await Broadcast(room);
        return new { code = room.Code };
    }

    /// <summary>Host reconnecting (page refresh) to a room they created.</summary>
    public async Task ResumeHost(string code)
    {
        var me = await RequireHostUser();
        var room = rooms.Get(code) ?? throw new HubException("That game has ended.");
        if (room.HostSub != me.Sub) throw new HubException("You are not the host of this game.");
        room.HostConnectionId = Context.ConnectionId;
        await Groups.AddToGroupAsync(Context.ConnectionId, room.Code);
        await Broadcast(room);
    }

    public Task AddTeam(string code, string name) => HostAction(code, room =>
    {
        name = Clean(name);
        if (room.Players.Count >= MaxPlayers) throw new HubException("Room is full.");
        room.Players.Add(new Player { Id = NewId(), Name = name, IsLocal = true });
    });

    public Task RemovePlayer(string code, string playerId) => HostAction(code, room =>
    {
        room.Players.RemoveAll(p => p.Id == playerId);
        room.BuzzQueue.Remove(playerId);
    });

    public Task OpenClue(string code, int cat, int clue) => HostAction(code, room =>
    {
        if (cat < 0 || cat >= room.Board.Categories.Count || clue < 0 || clue >= room.Board.Categories[cat].Clues.Count)
            throw new HubException("No such clue.");
        room.CurCat = cat;
        room.CurClue = clue;
        room.Phase = Phase.Clue;
        room.BuzzQueue.Clear();
        room.LockedOut.Clear();
        room.AnsweredBy = null;
        room.UsedClues.Add(Room.ClueKey(cat, clue));
    });

    /// <summary>Host marks a player's (or team's) response correct or incorrect.</summary>
    public Task Judge(string code, string playerId, bool correct) => HostAction(code, room =>
    {
        if (room.Phase != Phase.Clue || room.Current is null) return;
        var p = room.Players.FirstOrDefault(x => x.Id == playerId) ?? throw new HubException("Unknown player.");
        room.BuzzQueue.Remove(playerId);
        if (correct)
        {
            p.Score += room.Current.Points;
            room.AnsweredBy = p.Id;
            room.Phase = Phase.Reveal;
        }
        else
        {
            room.LockedOut.Add(playerId);
        }
    });

    public Task Reveal(string code) => HostAction(code, room =>
    {
        if (room.Current is not null) room.Phase = Phase.Reveal;
    });

    public Task BackToBoard(string code) => HostAction(code, room =>
    {
        room.Phase = Phase.Board;
        room.CurCat = room.CurClue = null;
        room.BuzzQueue.Clear();
        room.LockedOut.Clear();
        room.AnsweredBy = null;
    });

    public Task AdjustScore(string code, string playerId, int delta) => HostAction(code, room =>
    {
        var p = room.Players.FirstOrDefault(x => x.Id == playerId);
        if (p is not null) p.Score += delta;
    });

    public async Task EndGame(string code)
    {
        await HostAction(code, _ => { });
        var room = rooms.Get(code)!;
        await Clients.Group(room.Code).SendAsync("ended", room.ToView(false));
        rooms.Remove(room.Code);
    }

    // ---------- Players (no sign-in needed) ----------

    /// <summary>Joins (or rejoins after a refresh) as the signed-in student.</summary>
    public async Task<object> JoinRoom(string code)
    {
        var me = await RequireSchoolUser();
        var room = rooms.Get(code) ?? throw new HubException("No game with that code. Check with your teacher.");
        Player p;
        lock (room.Sync)
        {
            p = room.Players.FirstOrDefault(x => x.Sub == me.Sub)!;
            if (p is null)
            {
                if (room.Players.Count >= MaxPlayers) throw new HubException("This game is full.");
                p = new Player { Id = NewId(), Sub = me.Sub, Name = DisplayName(me) };
                room.Players.Add(p);
            }
            p.ConnectionId = Context.ConnectionId;
            room.LastActivity = DateTime.UtcNow;
        }
        await Groups.AddToGroupAsync(Context.ConnectionId, room.Code);
        await Broadcast(room);
        return new { code = room.Code, playerId = p.Id };
    }

    public async Task Buzz(string code)
    {
        var room = rooms.Get(code) ?? throw new HubException("That game has ended.");
        var sub = UserService.GetSub(Context.User!);
        lock (room.Sync)
        {
            var p = room.Players.FirstOrDefault(x => x.Sub == sub && x.ConnectionId == Context.ConnectionId);
            if (p is null || room.Phase != Phase.Clue || room.LockedOut.Contains(p.Id) || room.BuzzQueue.Contains(p.Id)) return;
            room.BuzzQueue.Add(p.Id);
            room.LastActivity = DateTime.UtcNow;
        }
        await Broadcast(room);
    }

    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        foreach (var room in rooms.All)
        {
            var changed = false;
            lock (room.Sync)
            {
                foreach (var p in room.Players.Where(p => p.ConnectionId == Context.ConnectionId))
                {
                    p.ConnectionId = null;
                    changed = true;
                }
            }
            if (changed) await Broadcast(room);
        }
        await base.OnDisconnectedAsync(exception);
    }

    // ---------- Helpers ----------

    private async Task<AppUser> RequireSchoolUser()
    {
        var (me, result) = await users.ResolveAsync(Context.User!, Context.GetHttpContext());
        if (me is null || result != AccessResult.Allowed) throw new HubException("Sign in with your school account to play.");
        return me;
    }

    private async Task<AppUser> RequireHostUser()
    {
        var me = await RequireSchoolUser();
        if (!me.IsTeacher()) throw new HubException("Only teachers can run a live game.");
        return me;
    }

    /// <summary>First name plus last initial, from the school account. Students can't type their own name.</summary>
    private static string DisplayName(AppUser u)
    {
        var name = (u.Name ?? "").Trim();
        if (name.Length == 0 || name.Contains('@')) name = (u.Email ?? "Player").Split('@')[0];
        var parts = name.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var display = parts.Length > 1 ? $"{parts[0]} {char.ToUpperInvariant(parts[^1][0])}." : parts[0];
        return display.Length > 24 ? display[..24] : display;
    }

    private async Task HostAction(string code, Action<Room> action)
    {
        var room = rooms.Get(code) ?? throw new HubException("That game has ended.");
        if (room.HostConnectionId != Context.ConnectionId) throw new HubException("Only the host can do that.");
        lock (room.Sync)
        {
            action(room);
            room.LastActivity = DateTime.UtcNow;
        }
        await Broadcast(room);
    }

    private async Task Broadcast(Room room)
    {
        object playerView, hostView;
        lock (room.Sync)
        {
            playerView = room.ToView(false);
            hostView = room.ToView(true);
        }
        if (room.HostConnectionId is { } host)
        {
            await Clients.GroupExcept(room.Code, host).SendAsync("state", playerView);
            await Clients.Client(host).SendAsync("state", hostView);
        }
        else
        {
            await Clients.Group(room.Code).SendAsync("state", playerView);
        }
    }

    private static string NewId() => Guid.NewGuid().ToString("N")[..12];

    private static string Clean(string name)
    {
        name = (name ?? "").Trim();
        if (name.Length == 0) throw new HubException("Please enter a name.");
        return name.Length > 24 ? name[..24] : name;
    }
}
