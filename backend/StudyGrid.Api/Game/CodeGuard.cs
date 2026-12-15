using System.Collections.Concurrent;

namespace StudyGrid.Api.Game;

/// <summary>
/// Slows down guessing of game codes. Wrong codes are counted per network address for ten minutes,
/// in memory only. A whole class shares the school's address, so the limit leaves plenty of room for typos.
/// </summary>
public class CodeGuard
{
    public const int MaxMissesPerAddress = 100;
    public const int MaxMissesPerConnection = 5;
    private static readonly TimeSpan Window = TimeSpan.FromMinutes(10);

    private readonly ConcurrentDictionary<string, (DateTime Start, int Count)> _misses = new();

    public bool IsBlocked(string address) =>
        _misses.TryGetValue(address, out var m) && DateTime.UtcNow - m.Start < Window && m.Count >= MaxMissesPerAddress;

    public void RecordMiss(string address) =>
        _misses.AddOrUpdate(address, _ => (DateTime.UtcNow, 1),
            (_, m) => DateTime.UtcNow - m.Start < Window ? (m.Start, m.Count + 1) : (DateTime.UtcNow, 1));

    /// <summary>Forgets addresses whose ten minutes are up.</summary>
    public void Prune()
    {
        foreach (var (address, m) in _misses)
            if (DateTime.UtcNow - m.Start >= Window) _misses.TryRemove(address, out _);
    }
}
