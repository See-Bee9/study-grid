using System.Security.Cryptography;
using Microsoft.AspNetCore.SignalR;
using StudyGrid.Api.Auth;
using StudyGrid.Api.Data;

namespace StudyGrid.Api.Game;

/// <summary>
/// Live classroom games. Teachers (signed in) host; students join with the room code and a name,
/// picked from the teacher's class list when there is one. Students have no accounts.
/// </summary>
public class GameHub(RoomManager rooms, Accounts accounts, AppDb db, GameBroadcaster game) : Hub
{
    private const int MaxPlayers = Room.MaxPlayers;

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

    public Task AddTeam(string code, string name) => HostAction(code, room => room.AddTeam(name));

    /// <summary>Sets the class list students pick their names from. An empty list lets students type a name.</summary>
    public Task SetRoster(string code, string[] names) => HostAction(code, room => room.SetRoster(names));

    public Task RemovePlayer(string code, string playerId) => HostAction(code, room => room.RemovePlayer(playerId));

    public Task OpenClue(string code, int cat, int clue) => HostAction(code, room => room.OpenClue(cat, clue));

    /// <summary>Host marks a player's (or team's) response correct or incorrect.</summary>
    public Task Judge(string code, string playerId, bool correct) => HostAction(code, room =>
    {
        if (room.Phase == Phase.Clue) room.Judge(playerId, correct);
    });

    public Task Reveal(string code) => HostAction(code, room => room.Reveal());

    public Task BackToBoard(string code) => HostAction(code, room => room.BackToBoard());

    public Task AdjustScore(string code, string playerId, int delta) => HostAction(code, room =>
    {
        if (room.Players.Any(p => p.Id == playerId)) room.AdjustScore(playerId, delta);
    });

    public async Task EndGame(string code)
    {
        await HostAction(code, _ => { });
        await game.EndAsync(rooms.Get(code)!, rooms);
    }

    // ---------- Players (no sign-in needed) ----------

    /// <summary>Board name and the class list (with names already taken), shown before a student joins.</summary>
    public object PeekRoom(string code)
    {
        var room = rooms.Get(code) ?? throw new HubException("No game with that code. Check with your teacher.");
        lock (room.Sync) return room.Lobby();
    }

    /// <summary>
    /// Joins with a name, or rejoins after a refresh with the key the browser kept from its first join.
    /// </summary>
    public async Task<object> JoinRoom(string code, string? name, string? key)
    {
        var room = rooms.Get(code) ?? throw new HubException("No game with that code. Check with your teacher.");
        Player? p;
        lock (room.Sync)
        {
            p = string.IsNullOrEmpty(key) ? null : room.Players.FirstOrDefault(x => x.Key == key);
            if (p is null)
            {
                var wanted = CleanPlayerName(name);
                if (room.Roster is { } roster)
                {
                    wanted = roster.FirstOrDefault(n => n.Equals(wanted, StringComparison.OrdinalIgnoreCase))
                        ?? throw new HubException("Pick your name from the class list.");
                }
                if (room.Players.Any(x => x.Name.Equals(wanted, StringComparison.OrdinalIgnoreCase)))
                    throw new HubException(room.Roster is null
                        ? "Someone already has that name. Add your last initial."
                        : "That name is already taken. If it's you, ask your teacher to remove it so you can rejoin.");
                if (room.Players.Count >= MaxPlayers) throw new HubException("This game is full.");
                p = new Player { Id = NewId(), Key = NewKey(), Name = wanted };
                room.Players.Add(p);
            }
            p.ConnectionId = Context.ConnectionId;
            room.LastActivity = DateTime.UtcNow;
        }
        await Groups.AddToGroupAsync(Context.ConnectionId, room.Code);
        await Broadcast(room);
        return new { code = room.Code, playerId = p.Id, key = p.Key, name = p.Name };
    }

    public async Task Buzz(string code)
    {
        var room = rooms.Get(code) ?? throw new HubException("That game has ended.");
        lock (room.Sync)
        {
            var p = room.Players.FirstOrDefault(x => x.ConnectionId == Context.ConnectionId);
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

    private async Task<AppUser> RequireHostUser()
    {
        var me = await accounts.FromPrincipalAsync(Context.User!);
        if (me is null) throw new HubException("Sign in as a teacher to run a live game.");
        return me;
    }

    /// <summary>Letters, spaces and simple punctuation only, 1 to 24 characters.</summary>
    private static string CleanPlayerName(string? name)
    {
        name = string.Join(' ', (name ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries));
        if (name.Length == 0) throw new HubException("Enter your name.");
        if (name.Length > 24) throw new HubException("Use a shorter name (24 letters at most).");
        if (!name.All(c => char.IsLetter(c) || c is ' ' or '.' or '-' or '\''))
            throw new HubException("Use letters only in your name.");
        return name;
    }

    private static string NewKey() => Convert.ToHexString(RandomNumberGenerator.GetBytes(16));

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

    private Task Broadcast(Room room) => game.BroadcastAsync(room);

    private static string NewId() => Room.NewId();

}
