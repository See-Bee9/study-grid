using System.Text.Json;

namespace StudyGrid.Api.Data;

public enum Role { Teacher, Admin }

/// <summary>A teacher or site admin. Students have no accounts.</summary>
public class AppUser
{
    public int Id { get; set; }
    /// <summary>Stable id used as the board owner and in session tokens.</summary>
    public string Sub { get; set; } = "u_" + Guid.NewGuid().ToString("N");
    /// <summary>Sign-in name, stored lowercase.</summary>
    public required string Username { get; set; }
    public required string DisplayName { get; set; }
    public required string PasswordHash { get; set; }
    public Role Role { get; set; } = Role.Teacher;
    public bool Disabled { get; set; }
    /// <summary>Bumped on password reset or disable, which ends every existing session.</summary>
    public int SessionVersion { get; set; }
    public int FailedLogins { get; set; }
    public DateTime? LockedUntil { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? LastSeenAt { get; set; }
}

/// <summary>
/// A single-use link the site admin sends to a teacher by hand. Either creates a new account
/// or (when ForUserId is set) lets an existing account choose a new password.
/// Only a hash of the token is stored.
/// </summary>
public class Invite
{
    public int Id { get; set; }
    public required string TokenHash { get; set; }
    public Role Role { get; set; } = Role.Teacher;
    /// <summary>Who it's for, as the admin wrote it (e.g. "Mrs. Smith"). Shown on the admin page only.</summary>
    public string? Note { get; set; }
    public int? ForUserId { get; set; }
    public string? CreatedBy { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime ExpiresAt { get; set; }
    public DateTime? UsedAt { get; set; }
    public DateTime? RevokedAt { get; set; }

    public bool IsOpen(DateTime now) => UsedAt is null && RevokedAt is null && ExpiresAt > now;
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

// ---------- Connecting AI assistants (MCP): OAuth clients, sign-in approvals and personal access tokens ----------

/// <summary>An app that registered itself (OAuth dynamic client registration), e.g. Claude. Public clients only: no secret.</summary>
public class OAuthClient
{
    public int Id { get; set; }
    public required string ClientId { get; set; }
    /// <summary>The name the app gave itself. Not verified, so the approve page also shows where it sends you back.</summary>
    public required string Name { get; set; }
    /// <summary>JSON array of allowed redirect URIs.</summary>
    public required string RedirectUrisJson { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public List<string> RedirectUris() => JsonSerializer.Deserialize<List<string>>(RedirectUrisJson) ?? [];
}

/// <summary>A one-time authorization code, valid for a few minutes. Only a hash is stored.</summary>
public class OAuthCode
{
    public int Id { get; set; }
    public required string CodeHash { get; set; }
    public required string ClientId { get; set; }
    public int UserId { get; set; }
    public required string RedirectUri { get; set; }
    public required string CodeChallenge { get; set; }
    public string? Scope { get; set; }
    public required string Resource { get; set; }
    public DateTime ExpiresAt { get; set; }
    public DateTime? UsedAt { get; set; }
}

/// <summary>A teacher's approval of one app. Disconnecting it (or a password reset) ends the app's access.</summary>
public class OAuthGrant
{
    public int Id { get; set; }
    public required string ClientId { get; set; }
    public int UserId { get; set; }
    public string? Scope { get; set; }
    public required string Resource { get; set; }
    /// <summary>The user's SessionVersion when approved; a password reset bumps it and ends the grant.</summary>
    public int SessionVersion { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? LastUsedAt { get; set; }
    public DateTime? RevokedAt { get; set; }
}

/// <summary>Refresh tokens rotate: each one works once. Reusing an old one ends the whole grant.</summary>
public class OAuthRefreshToken
{
    public int Id { get; set; }
    public required string TokenHash { get; set; }
    public int GrantId { get; set; }
    public DateTime ExpiresAt { get; set; }
    public DateTime? UsedAt { get; set; }
}

/// <summary>A token a teacher creates on their account page, for MCP clients that take a pasted key. Only a hash is stored.</summary>
public class PersonalAccessToken
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public required string Name { get; set; }
    public required string TokenHash { get; set; }
    /// <summary>First characters, so the teacher can tell tokens apart.</summary>
    public required string Prefix { get; set; }
    public int SessionVersion { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? ExpiresAt { get; set; }
    public DateTime? LastUsedAt { get; set; }
    public DateTime? RevokedAt { get; set; }
}
