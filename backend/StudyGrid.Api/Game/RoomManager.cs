using System.Collections.Concurrent;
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
            var room = new Room { Code = ApiEndpoints.NewCode(5), HostSub = hostSub, BoardTitle = title, Board = board };
            if (_rooms.TryAdd(room.Code, room)) return room;
        }
    }

    public Room? Get(string code) => _rooms.TryGetValue((code ?? "").Trim().ToUpperInvariant(), out var r) ? r : null;

    public IEnumerable<Room> All => _rooms.Values;

    public void Remove(string code) => _rooms.TryRemove(code, out _);
}

/// <summary>Drops rooms idle for more than 6 hours.</summary>
public class RoomCleanup(RoomManager rooms) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            await Task.Delay(TimeSpan.FromMinutes(10), stoppingToken);
            foreach (var r in rooms.All.Where(r => DateTime.UtcNow - r.LastActivity > TimeSpan.FromHours(6)).ToList())
                rooms.Remove(r.Code);
        }
    }
}
