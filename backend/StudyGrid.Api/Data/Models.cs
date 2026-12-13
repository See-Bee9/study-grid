using System.Text.Json;

namespace StudyGrid.Api.Data;

public enum Role { Student, Teacher, Admin }

public class AppUser
{
    public int Id { get; set; }
    /// <summary>Auth0 subject (e.g. "auth0|abc123" or "google-oauth2|...").</summary>
    public required string Sub { get; set; }
    public string? Email { get; set; }
    public string? Name { get; set; }
    public bool EmailVerified { get; set; }
    public Role Role { get; set; } = Role.Student;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime LastSeenAt { get; set; } = DateTime.UtcNow;
}

/// <summary>Teacher allow-list entry. Teachers may create boards and run live games.</summary>
public class TeacherEmail
{
    public int Id { get; set; }
    public required string Email { get; set; }
    public string? AddedBy { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public class Board
{
    public int Id { get; set; }
    public required string Title { get; set; }
    public string? Subject { get; set; }
    public required string OwnerSub { get; set; }
    public string? OwnerName { get; set; }
    /// <summary>Shared with every user who has access.</summary>
    public bool IsShared { get; set; }
    public string ContentJson { get; set; } = "{\"categories\":[]}";
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public BoardContent GetContent() =>
        JsonSerializer.Deserialize<BoardContent>(ContentJson, Json) ?? new BoardContent();

    public void SetContent(BoardContent content) =>
        ContentJson = JsonSerializer.Serialize(content, Json);
}

public class BoardContent
{
    public List<Category> Categories { get; set; } = [];
}

public class Category
{
    public string Name { get; set; } = "";
    public List<Clue> Clues { get; set; } = [];
}

public class Clue
{
    public int Points { get; set; }
    /// <summary>What is shown to players.</summary>
    public string Prompt { get; set; } = "";
    /// <summary>The expected response.</summary>
    public string Answer { get; set; } = "";
}
