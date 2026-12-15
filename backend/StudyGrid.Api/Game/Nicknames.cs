using System.Security.Cryptography;

namespace StudyGrid.Api.Game;

/// <summary>
/// Players never give a name. Each one is handed a random two-word nickname from these fixed lists,
/// so no real name is typed, stored, shown or passed to anything outside the room.
/// </summary>
public static class Nicknames
{
    // Both lists are picked so that no word, and no pairing, hands a middle schooler a joke at a
    // classmate's expense. Left out on purpose: words with a slang or crude meaning, words that sound
    // like a drug or a meme, anything that could be turned into a comment on body size, loudness or how someone acts, and
    // words that are also first names (a nickname must never look like a real name).
    private static readonly string[] Adjectives =
    [
        "Blue", "Bold", "Brave", "Bright", "Calm", "Cheerful", "Clever", "Cosmic", "Crimson", "Daring",
        "Golden", "Green", "Happy", "Lucky", "Lunar", "Mighty", "Nimble", "Noble", "Purple", "Radiant",
        "Rapid", "Royal", "Silver", "Solar", "Speedy", "Stellar", "Swift", "Turbo", "Vivid", "Wise",
    ];

    private static readonly string[] Animals =
    [
        "Badger", "Bear", "Bobcat", "Cardinal", "Coyote", "Dolphin", "Dragon", "Eagle", "Falcon", "Gecko",
        "Jaguar", "Koala", "Lemur", "Leopard", "Lion", "Lynx", "Mustang", "Narwhal", "Osprey", "Otter",
        "Owl", "Panda", "Panther", "Penguin", "Phoenix", "Shark", "Sparrow", "Tiger", "Wolf", "Zebra",
    ];

    /// <summary>A nickname no one in the room has yet (900 combinations; rooms hold 60 players).</summary>
    public static string Pick(Func<string, bool> taken)
    {
        for (var i = 0; i < 200; i++)
        {
            var name = $"{Adjectives[RandomNumberGenerator.GetInt32(Adjectives.Length)]} {Animals[RandomNumberGenerator.GetInt32(Animals.Length)]}";
            if (!taken(name)) return name;
        }
        return Adjectives.SelectMany(a => Animals.Select(n => $"{a} {n}")).First(n => !taken(n));
    }
}
