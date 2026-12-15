using System.Collections.Concurrent;

namespace StudyGrid.Api.Game;

/// <summary>
/// Slows down guessing of game codes. For ten minutes, and in memory only, it counts the right and
/// wrong codes each network address sends. A classroom shares one address and looks like many right
/// codes with a few typos, so it is never slowed. An address hunting for games looks like many wrong
/// codes and almost no right ones: that one is made to wait, and one line naming it goes to the
/// server log so the site owner can block or report it. Nothing is written about anyone else.
/// </summary>
public class CodeGuard(ILogger<CodeGuard> log)
{
    /// <summary>Wrong codes before the mix of right and wrong is looked at.</summary>
    public const int SuspectAfterMisses = 20;
    /// <summary>Past that, an address is slowed when it has more than this many wrong codes per right one.</summary>
    public const int MissesPerHit = 3;
    /// <summary>Hard stop however many right codes came with them (a guesser can repeat one known code).</summary>
    public const int MaxMissesPerAddress = 100;
    public const int MaxMissesPerConnection = 5;
    private static readonly TimeSpan Window = TimeSpan.FromMinutes(10);

    private sealed class Tally
    {
        public DateTime Start = DateTime.UtcNow;
        public int Misses, Hits;
        public bool Reported;
        public bool Expired => DateTime.UtcNow - Start >= Window;
        public bool Blocked => Misses >= MaxMissesPerAddress || (Misses >= SuspectAfterMisses && Misses > Hits * MissesPerHit);
    }

    private readonly ConcurrentDictionary<string, Tally> _tallies = new();

    public bool IsBlocked(string address)
    {
        if (!_tallies.TryGetValue(address, out var t)) return false;
        lock (t) return !t.Expired && t.Blocked;
    }

    public void RecordHit(string address) => Count(address, hit: true);

    public void RecordMiss(string address) => Count(address, hit: false);

    private void Count(string address, bool hit)
    {
        var t = _tallies.GetOrAdd(address, _ => new Tally());
        lock (t)
        {
            if (t.Expired) { t.Start = DateTime.UtcNow; t.Misses = t.Hits = 0; t.Reported = false; }
            if (hit) t.Hits++; else t.Misses++;
            if (t.Blocked && !t.Reported)
            {
                t.Reported = true;
                log.LogWarning("Game code guessing from {Address}: {Misses} wrong codes and {Hits} right ones within ten minutes. Slowed down until the ten minutes are up.",
                    address, t.Misses, t.Hits);
            }
        }
    }

    /// <summary>Forgets addresses whose ten minutes are up.</summary>
    public void Prune()
    {
        foreach (var (address, t) in _tallies)
        {
            bool expired;
            lock (t) expired = t.Expired;
            if (expired) _tallies.TryRemove(address, out _);
        }
    }
}
