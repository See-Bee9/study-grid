using System.Security.Cryptography;

namespace StudyGrid.Api.Game;

/// <summary>
/// Players never give a name. Each one is handed a random two-word nickname from these fixed lists,
/// so no real name is typed, stored, shown or passed to anything outside the room.
/// </summary>
public static class Nicknames
{
    private static readonly string[] Adjectives =
    [
        "Amber", "Blue", "Bold", "Brave", "Bright", "Calm", "Clever", "Cosmic", "Crimson", "Daring",
        "Eager", "Fancy", "Gentle", "Golden", "Green", "Happy", "Jolly", "Lucky", "Mighty", "Nimble",
        "Purple", "Quick", "Quiet", "Royal", "Silver", "Snowy", "Speedy", "Sunny", "Swift", "Wise",
    ];

    private static readonly string[] Animals =
    [
        "Badger", "Bear", "Beaver", "Bison", "Cardinal", "Cheetah", "Dolphin", "Eagle", "Falcon", "Fox",
        "Gecko", "Hawk", "Heron", "Jaguar", "Koala", "Lion", "Lynx", "Moose", "Otter", "Owl",
        "Panda", "Panther", "Penguin", "Puffin", "Raven", "Robin", "Tiger", "Turtle", "Walrus", "Wolf",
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
