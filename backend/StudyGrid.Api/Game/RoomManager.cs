using System.Collections.Concurrent;
using Microsoft.AspNetCore.SignalR;
using StudyGrid.Api.Data;
using StudyGrid.Api.Endpoints;

namespace StudyGrid.Api.Game;

public class RoomManager
{
    private readonly ConcurrentDictionary<string, Room> _rooms = new();

    public Room Create(string hostSub, string title, BoardContent board)
    {
        while (true)
        {
            var room = new Room { Code = ApiEndpoints.NewCode(CodeLength), HostSub = hostSub, BoardTitle = title, Board = board };
            room.CreateTeams();
            if (_rooms.TryAdd(room.Code, room)) return room;
        }
    }

    /// <summary>Six characters, shown to people as ABC-234. About a billion combinations.</summary>
    public const int CodeLength = 6;

    /// <summary>Accepts the code however it was typed: with or without the dash, spaces, or lower case.</summary>
    public Room? Get(string code) =>
        _rooms.TryGetValue(new string((code ?? "").Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant(), out var r) ? r : null;

    public IEnumerable<Room> All => _rooms.Values;

    public void Remove(string code) => _rooms.TryRemove(code, out _);
}

/// <summary>Drops rooms idle for more than 6 hours.</summary>
public class RoomCleanup(RoomManager rooms, CodeGuard guard) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            await Task.Delay(TimeSpan.FromMinutes(10), stoppingToken);
            foreach (var r in rooms.All.Where(r => DateTime.UtcNow - r.LastActivity > TimeSpan.FromHours(6)).ToList())
                rooms.Remove(r.Code);
            guard.Prune();
        }
    }
}

/// <summary>
/// Sends a game's queued student events, in order, then the full state to the host. Used by the hub and by
/// the MCP tools (which have no hub connection).
/// </summary>
public class GameBroadcaster(IHubContext<GameHub> hub)
{
    public async Task BroadcastAsync(Room room)
    {
        await room.SendGate.WaitAsync();
        try
        {
            await FlushAsync(room);
            object hostView;
            string? host;
            lock (room.Sync)
            {
                hostView = room.ToView();
                host = room.HostConnectionId;
            }
            if (host is not null) await hub.Clients.Client(host).SendAsync("state", hostView);
        }
        finally
        {
            room.SendGate.Release();
        }
    }

    public async Task EndAsync(Room room, RoomManager rooms)
    {
        await room.SendGate.WaitAsync();
        try
        {
            object view;
            string? host;
            lock (room.Sync)
            {
                room.SendFinal();
                view = room.ToView();
                host = room.HostConnectionId;
            }
            await FlushAsync(room);
            if (host is not null) await hub.Clients.Client(host).SendAsync("ended", view);
            rooms.Remove(room.Code);
        }
        finally
        {
            room.SendGate.Release();
        }
    }

    /// <summary>Call holding room.SendGate.</summary>
    private async Task FlushAsync(Room room)
    {
        while (true)
        {
            Room.Outgoing message;
            lock (room.Sync)
            {
                if (!room.TryDequeue(out message)) return;
            }
            if (message.Group is { } group)
            {
                await hub.Clients.Group(group).SendAsync(message.Method, message.Payload);
            }
            else if (message.Connections is { } connections)
            {
                await hub.Clients.Clients(connections).SendAsync(message.Method, message.Payload);
                if (message.LeaveGroup)
                    foreach (var c in connections) await hub.Groups.RemoveFromGroupAsync(c, Room.StudentGroup(room.Code));
            }
        }
    }
}
