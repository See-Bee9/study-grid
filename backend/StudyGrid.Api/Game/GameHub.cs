using System.Security.Cryptography;
using Microsoft.AspNetCore.SignalR;
using StudyGrid.Api.Auth;
using StudyGrid.Api.Data;

namespace StudyGrid.Api.Game;

/// <summary>
/// Live classroom games. Teachers (signed in) host; students join with the room code alone and are
/// handed a random nickname. Students have no accounts and never give a name.
/// </summary>
public class GameHub(RoomManager rooms, Accounts accounts, AppDb db, GameBroadcaster game, CodeGuard guard) : Hub
{
    // ---------- Host ----------

    public async Task<object> CreateRoom(int boardId)
    {
        var me = await RequireHostUser();
        var board = await db.Boards.FindAsync(boardId);
        if (board is null || !Endpoints.ApiEndpoints.CanRead(board, me))
            throw new HubException("Board not found.");
        var content = board.GetContent();
        if (content.Categories.Count == 0) throw new HubException("That board has no categories yet.");

        var room = rooms.Create(me.Sub, board.Title, content);
        room.HostConnectionId = Context.ConnectionId;
        Context.Items[HostedKey] = true;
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
        Context.Items[HostedKey] = true;
        await Broadcast(room);
    }

    /// <summary>In the waiting room: how many teams the students will be dealt onto.</summary>
    public Task SetTeamCount(string code, int count) => HostAction(code, room => room.SetTeamCount(count));

    /// <summary>Closes the waiting room and deals the students onto the teams.</summary>
    public Task StartGame(string code) => HostAction(code, room => room.Start());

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

    /// <summary>The board name, shown before a student joins.</summary>
    public object PeekRoom(string code)
    {
        var room = FindRoomByCode(code);
        lock (room.Sync) return room.Lobby();
    }

    /// <summary>
    /// Joins under a nickname the site picks, or rejoins after a refresh with the key the browser kept
    /// from its first join.
    /// </summary>
    public async Task<object> JoinRoom(string code, string? key)
    {
        // A browser that is already in the game gets back in even while its address is being slowed down.
        var room = FindRejoin(code, key) ?? FindRoomByCode(code);
        Player? p;
        lock (room.Sync)
        {
            p = string.IsNullOrEmpty(key) ? null : room.Players.FirstOrDefault(x => x.Key == key);
            // One player per connection: asking again gets the same player back, not a second one.
            p ??= room.Players.FirstOrDefault(x => x.ConnectionId == Context.ConnectionId);
            var isNew = p is null;
            p ??= room.AddPlayer(NewKey());
            p.ConnectionId = Context.ConnectionId;
            room.LastActivity = DateTime.UtcNow;
            room.SendSnapshot(p);
            if (isNew && p.TeamId is { } team) room.SendTeam(team); // a late joiner shows up on their teammates' screens
        }
        // Join the class group before anything else goes out, so no class-wide event slips past this student.
        await Groups.AddToGroupAsync(Context.ConnectionId, Room.StudentGroup(room.Code));
        await Broadcast(room);
        return new { code = room.Code, playerId = p.Id, key = p.Key, name = p.Name };
    }

    public async Task Buzz(string code)
    {
        // Silent for a wrong code, exactly as for a real game the caller isn't in, so this can't be used
        // to hunt for live games around the wrong-code limit.
        if (rooms.Get(code) is not { } room) return;
        lock (room.Sync)
        {
            var p = room.Players.FirstOrDefault(x => x.ConnectionId == Context.ConnectionId);
            if (p is null || !room.Buzz(p)) return;
            room.LastActivity = DateTime.UtcNow;
        }
        await Broadcast(room);
    }

    /// <summary>A student who missed an event (its sequence number skipped) asks for a fresh snapshot.</summary>
    public async Task Resync(string code)
    {
        if (rooms.Get(code) is not { } room) return;
        lock (room.Sync)
        {
            if (room.Players.FirstOrDefault(x => x.ConnectionId == Context.ConnectionId) is not { } p) return;
            room.SendSnapshot(p);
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

    /// <summary>Set on a connection once it has created or resumed a game as its signed-in host.</summary>
    private const string HostedKey = "hosted";

    private async Task<AppUser> RequireHostUser()
    {
        var me = await accounts.FromPrincipalAsync(Context.User!, forHub: true);
        if (me is null) throw new HubException("Sign in as a teacher to run a live game.");
        return me;
    }

    private Room? FindRejoin(string code, string? key)
    {
        if (string.IsNullOrEmpty(key) || rooms.Get(code) is not { } room) return null;
        lock (room.Sync) return room.Players.Any(x => x.Key == key) ? room : null;
    }

    /// <summary>
    /// Looks a game up by the code a student typed. Right and wrong codes are counted so a script can't
    /// hunt for live games: a connection is dropped after a few misses, and an address that sends mostly
    /// wrong codes waits (see CodeGuard).
    /// </summary>
    private Room FindRoomByCode(string code)
    {
        var address = Context.GetHttpContext()?.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        if (guard.IsBlocked(address)) throw new HubException("Too many wrong codes. Wait a few minutes, then try again.");
        if (rooms.Get(code) is { } room)
        {
            guard.RecordHit(address);
            return room;
        }

        guard.RecordMiss(address);
        var misses = Context.Items.TryGetValue("misses", out var m) ? (int)m! + 1 : 1;
        Context.Items["misses"] = misses;
        if (misses >= CodeGuard.MaxMissesPerConnection) Context.Abort();
        throw new HubException("No game with that code. Check with your teacher.");
    }

    private static string NewKey() => Convert.ToHexString(RandomNumberGenerator.GetBytes(16));

    private async Task HostAction(string code, Action<Room> action)
    {
        // A connection that has never hosted gets the same answer whether or not the code is a live game,
        // so host actions can't be used to hunt for games around the wrong-code limit.
        if (!Context.Items.ContainsKey(HostedKey)) throw new HubException("Only the host can do that.");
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

}
