using System.ComponentModel;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using StudyGrid.Api.Auth;
using StudyGrid.Api.Data;
using StudyGrid.Api.Endpoints;
using StudyGrid.Api.Game;

namespace StudyGrid.Api.Mcp;

public record ClueInput(
    [property: Description("What students see, e.g. \"This planet is closest to the sun.\"")] string Prompt,
    [property: Description("The expected response, e.g. \"Mercury\".")] string Answer,
    [property: Description("Point value. Leave out to use 100, 200, 300... by position.")] int? Points = null);

public record CategoryInput(
    [property: Description("Category name shown at the top of the column.")] string Name,
    [property: Description("1 to 10 clues, easiest first.")] List<ClueInput> Clues);

/// <summary>
/// Tools for teachers using an AI assistant: build and edit boards, import questions, and run a live
/// class game. Live-game changes show up immediately on the teacher's host screen and students' laptops.
/// Category and clue numbers start at 1, matching what get_board and get_game show.
/// </summary>
[McpServerToolType]
public class TeacherTools(AppDb db, RoomManager rooms, GameBroadcaster game, IHttpContextAccessor http, AuthOptions options)
{
    private AppUser Me => http.HttpContext?.Items["AppUser"] as AppUser ?? throw new McpException("Not signed in.");

    // ---------- Account ----------

    [McpServerTool(Name = "whoami", ReadOnly = true, Title = "Who am I"), Description("The Eagle Quest teacher account these tools act as.")]
    public object WhoAmI() => new { username = Me.Username, name = Me.DisplayName, role = Me.Role.ToString().ToLowerInvariant(), site = options.BaseUrl() };

    // ---------- Boards ----------

    [McpServerTool(Name = "list_boards", ReadOnly = true, Title = "List boards"), Description("Lists your boards.")]
    public async Task<object> ListBoards()
    {
        var me = Me;
        var list = await db.Boards.Where(b => b.OwnerSub == me.Sub)
            .OrderByDescending(b => b.UpdatedAt).ToListAsync();
        return list.Select(b =>
        {
            var c = b.GetContent();
            return new
            {
                boardId = b.Id, title = b.Title, subject = b.Subject, owner = b.OwnerName,
                mine = b.OwnerSub == me.Sub, categories = c.Categories.Count, clues = c.Categories.Sum(x => x.Clues.Count), updatedAt = b.UpdatedAt,
            };
        });
    }

    [McpServerTool(Name = "get_board", ReadOnly = true, Title = "Get board"), Description("A board with every category, clue and answer.")]
    public async Task<object> GetBoard([Description("The board's id from list_boards.")] int boardId)
    {
        var b = await ReadableBoard(boardId);
        return BoardView(b);
    }

    [McpServerTool(Name = "export_board", ReadOnly = true, Title = "Export board"),
     Description("Exports a board as portable JSON for sharing with another teacher (boards aren't shared on the site). " +
                 "The title, subject and categories fields can be passed as-is to create_board on the other teacher's account, " +
                 "or the whole object saved as a .json file and loaded with the board editor's JSON import.")]
    public async Task<object> ExportBoard([Description("The board's id from list_boards.")] int boardId)
    {
        var b = await ReadableBoard(boardId);
        return new
        {
            format = "study-grid-board",
            version = 1,
            title = b.Title,
            subject = b.Subject,
            categories = b.GetContent().Categories.Select(c => new
            {
                name = c.Name,
                clues = c.Clues.Select(cl => new { points = cl.Points, prompt = cl.Prompt, answer = cl.Answer }),
            }),
        };
    }

    [McpServerTool(Name = "create_board", Title = "Create board"), Description("Creates a new board with 1 to 8 categories of 1 to 10 clues each. To copy a board another teacher exported, pass its title, subject and categories unchanged. When building from a study guide or notes, use only the questions and answers in that material: never invent or add outside questions to fill the grid.")]
    public async Task<object> CreateBoard(
        [Description("Board title, e.g. \"Chapter 4: The Solar System\".")] string title,
        [Description("Categories with their clues.")] List<CategoryInput> categories,
        [Description("Subject, e.g. \"Science\". Optional.")] string? subject = null)
    {
        var me = Me;
        var content = ToContent(categories);
        Check(new SaveBoardRequest(title ?? "", subject, false, content));
        var b = new Board { Title = title!.Trim(), Subject = Blank(subject), IsShared = false, OwnerSub = me.Sub, OwnerName = me.DisplayName };
        b.SetContent(content);
        db.Boards.Add(b);
        await db.SaveChangesAsync();
        return new { created = true, board = BoardView(b), editUrl = $"{options.BaseUrl()}/boards/{b.Id}" };
    }

    [McpServerTool(Name = "update_board", Idempotent = true, Title = "Update board"),
     Description("Changes a board's title, subject or sharing. If categories are given, they replace ALL of the board's categories and clues.")]
    public async Task<object> UpdateBoard(
        int boardId,
        [Description("New title. Leave out to keep.")] string? title = null,
        [Description("New subject. Leave out to keep; empty string to clear.")] string? subject = null,
        [Description("Replaces every category and clue. Leave out to keep the current ones.")] List<CategoryInput>? categories = null)
    {
        var b = await EditableBoard(boardId);
        var content = categories is null ? b.GetContent() : ToContent(categories);
        var req = new SaveBoardRequest(title ?? b.Title, subject is null ? b.Subject : Blank(subject), false, content);
        await Save(b, req);
        return BoardView(b);
    }

    [McpServerTool(Name = "add_category", Title = "Add category"), Description("Adds one category (column) with its clues to the end of a board. Use only content from the teacher's material unless they ask for new questions.")]
    public async Task<object> AddCategory(int boardId, [Description("Category name.")] string name, [Description("1 to 10 clues, easiest first.")] List<ClueInput> clues)
    {
        var b = await EditableBoard(boardId);
        var content = b.GetContent();
        content.Categories.AddRange(ToContent([new CategoryInput(name, clues)]).Categories);
        await Save(b, new SaveBoardRequest(b.Title, b.Subject, b.IsShared, content));
        return BoardView(b);
    }

    [McpServerTool(Name = "edit_category", Idempotent = true, Title = "Edit category"),
     Description("Renames a category, or replaces its clues. Use get_board to see category numbers.")]
    public async Task<object> EditCategory(
        int boardId,
        [Description("Category number, starting at 1.")] int categoryNumber,
        [Description("New name. Leave out to keep.")] string? name = null,
        [Description("Replaces all clues in this category. Leave out to keep.")] List<ClueInput>? clues = null)
    {
        var b = await EditableBoard(boardId);
        var content = b.GetContent();
        var cat = CategoryAt(content, categoryNumber);
        if (name is not null) cat.Name = name.Trim();
        if (clues is not null) cat.Clues = ToContent([new CategoryInput(cat.Name, clues)]).Categories[0].Clues;
        await Save(b, new SaveBoardRequest(b.Title, b.Subject, b.IsShared, content));
        return BoardView(b);
    }

    [McpServerTool(Name = "edit_clue", Idempotent = true, Title = "Edit clue"), Description("Changes one clue's prompt, answer or points.")]
    public async Task<object> EditClue(
        int boardId,
        [Description("Category number, starting at 1.")] int categoryNumber,
        [Description("Clue number within the category, starting at 1 (top row).")] int clueNumber,
        string? prompt = null, string? answer = null, int? points = null)
    {
        var b = await EditableBoard(boardId);
        var content = b.GetContent();
        var cat = CategoryAt(content, categoryNumber);
        if (clueNumber < 1 || clueNumber > cat.Clues.Count) throw new McpException($"Category {categoryNumber} has clues 1 to {cat.Clues.Count}.");
        var clue = cat.Clues[clueNumber - 1];
        if (prompt is not null) clue.Prompt = prompt.Trim();
        if (answer is not null) clue.Answer = answer.Trim();
        if (points is not null) clue.Points = points.Value;
        await Save(b, new SaveBoardRequest(b.Title, b.Subject, b.IsShared, content));
        return new { boardId = b.Id, category = cat.Name, clueNumber, clue.Points, clue.Prompt, clue.Answer };
    }

    [McpServerTool(Name = "remove_category", Destructive = true, Title = "Remove category"), Description("Removes one category and its clues from a board.")]
    public async Task<object> RemoveCategory(int boardId, [Description("Category number, starting at 1.")] int categoryNumber)
    {
        var b = await EditableBoard(boardId);
        var content = b.GetContent();
        CategoryAt(content, categoryNumber);
        content.Categories.RemoveAt(categoryNumber - 1);
        await Save(b, new SaveBoardRequest(b.Title, b.Subject, b.IsShared, content));
        return BoardView(b);
    }

    [McpServerTool(Name = "import_questions", Title = "Import questions"),
     Description("Imports questions from pasted spreadsheet rows (CSV or tab-separated, e.g. copied from Excel or Google Sheets). " +
                 "Columns: Category, Question, Answer, and optionally Points. A header row is skipped. " +
                 "Adds to an existing board (rows join categories with the same name) or, with no boardId, creates a new board. " +
                 "Rows should come from the teacher's own material; don't add questions that aren't in it.")]
    public async Task<object> ImportQuestions(
        [Description("The rows, one question per line.")] string rows,
        [Description("Board to add to. Leave out to create a new board.")] int? boardId = null,
        [Description("Title for a new board (required when boardId is left out).")] string? title = null,
        [Description("Replace the board's current categories instead of adding to them.")] bool replace = false,
        [Description("Subject for a new board. Optional.")] string? subject = null)
    {
        var parsed = ParseRows(rows);
        if (parsed.Count == 0) throw new McpException("No questions found. Use one line per question: Category, Question, Answer[, Points].");

        Board b;
        BoardContent content;
        if (boardId is int id)
        {
            b = await EditableBoard(id);
            content = replace ? new BoardContent() : b.GetContent();
        }
        else
        {
            if (string.IsNullOrWhiteSpace(title)) throw new McpException("Give a title for the new board, or a boardId to add to.");
            var me = Me;
            b = new Board { Title = title.Trim(), Subject = Blank(subject), OwnerSub = me.Sub, OwnerName = me.DisplayName };
            content = new BoardContent();
        }

        foreach (var (category, prompt, answer, points) in parsed)
        {
            var cat = content.Categories.FirstOrDefault(c => c.Name.Equals(category, StringComparison.OrdinalIgnoreCase));
            if (cat is null) content.Categories.Add(cat = new Category { Name = category });
            cat.Clues.Add(new Clue { Prompt = prompt, Answer = answer, Points = points ?? (cat.Clues.Count + 1) * 100 });
        }
        var req = new SaveBoardRequest(b.Title, b.Subject, b.IsShared, content);
        if (b.Id == 0)
        {
            Check(req);
            b.SetContent(content);
            db.Boards.Add(b);
            await db.SaveChangesAsync();
        }
        else
        {
            await Save(b, req);
        }
        return new { imported = parsed.Count, board = BoardView(b), editUrl = $"{options.BaseUrl()}/boards/{b.Id}" };
    }

    [McpServerTool(Name = "delete_board", Destructive = true, Title = "Delete board"), Description("Deletes a board you own. This can't be undone.")]
    public async Task<object> DeleteBoard(int boardId)
    {
        var b = await EditableBoard(boardId);
        db.Boards.Remove(b);
        await db.SaveChangesAsync();
        return new { deleted = boardId, title = b.Title };
    }

    // ---------- Live games ----------

    [McpServerTool(Name = "start_game", Title = "Start live game"),
     Description("Starts a live class game from a board and returns the code students enter at /join, plus a link to open the host screen.")]
    public async Task<object> StartGame(int boardId)
    {
        var me = Me;
        var b = await ReadableBoard(boardId);
        var content = b.GetContent();
        if (content.Categories.Count == 0) throw new McpException("That board has no categories yet.");
        var room = rooms.Create(me.Sub, b.Title, content);
        return new
        {
            code = room.Code,
            codeAsShown = $"{room.Code[..3]}-{room.Code[3..]}",
            joinAt = $"{options.BaseUrl()}/join",
            studentLink = $"{options.BaseUrl()}/play/{room.Code}",
            hostScreen = $"{options.BaseUrl()}/host/{b.Id}?code={room.Code}",
            note = "Open the host screen on the classroom display. Changes made here show up there and on students' laptops right away. Students are given random nicknames when they join; the site never asks for or holds their names.",
        };
    }

    [McpServerTool(Name = "list_games", ReadOnly = true, Title = "List my live games"), Description("Your live games that are still running.")]
    public object ListGames()
    {
        var me = Me;
        return rooms.All.Where(r => r.HostSub == me.Sub).Select(r =>
        {
            lock (r.Sync) return new { code = r.Code, board = r.BoardTitle, players = r.Players.Count, phase = r.Phase.ToString().ToLowerInvariant(), lastActivity = r.LastActivity };
        }).ToList();
    }

    [McpServerTool(Name = "get_game", ReadOnly = true, Title = "Get live game"),
     Description("The live game's board (which clues are used), players (by the random nickname the site gave them) and scores, the open clue with its answer, and who has buzzed in.")]
    public object GetGame([Description("The game code.")] string code)
    {
        var room = MyRoom(code);
        lock (room.Sync) return GameView(room);
    }

    [McpServerTool(Name = "begin_play", Idempotent = true, Title = "Start play"),
     Description("Closes the waiting room: deals the students who have joined onto the teams (Team 1 to n) at random and unlocks the board. Students who join later go onto the smallest team. Do this before open_clue.")]
    public Task<object> BeginPlay(string code,
        [Description("How many teams, 2 to 12. Leave out to keep the current number (3 unless the teacher changed it). For one laptop per team, use the number of students who have joined.")] int? teams = null) =>
        Act(code, r =>
        {
            if (teams is int n && !r.Started) r.SetTeamCount(n);
            r.Start();
        });

    [McpServerTool(Name = "remove_player", Destructive = true, Title = "Remove player"), Description("Removes a student from the game, by nickname or id. The teams always stay.")]
    public Task<object> RemovePlayer(string code, [Description("Player nickname or id from get_game.")] string player) =>
        Act(code, r => r.RemovePlayer(FindPlayer(r, player).Id));

    [McpServerTool(Name = "open_clue", Title = "Open clue"), Description("Shows a clue to the class and opens buzzing.")]
    public Task<object> OpenClue(string code, [Description("Category number, starting at 1.")] int categoryNumber, [Description("Clue number, starting at 1 (top row).")] int clueNumber) =>
        Act(code, r => r.OpenClue(categoryNumber - 1, clueNumber - 1));

    [McpServerTool(Name = "judge_response", Title = "Judge response"),
     Description("Marks a team's response correct (adds the clue's points to the team and reveals the answer) or incorrect (locks the team out of this clue so other teams can buzz).")]
    public Task<object> JudgeResponse(string code, [Description("Team name or id, or a student's nickname (counts for their team).")] string player, bool correct) =>
        Act(code, r => r.Judge(r.Side(FindPlayer(r, player)), correct));

    [McpServerTool(Name = "reveal_answer", Idempotent = true, Title = "Reveal answer"), Description("Shows the open clue's answer to everyone.")]
    public Task<object> RevealAnswer(string code) => Act(code, r => r.Reveal());

    [McpServerTool(Name = "back_to_board", Idempotent = true, Title = "Back to board"), Description("Closes the clue and returns everyone to the board.")]
    public Task<object> BackToBoard(string code) => Act(code, r => r.BackToBoard());

    [McpServerTool(Name = "adjust_score", Title = "Adjust score"), Description("Adds (or with a negative number, subtracts) points for a team.")]
    public Task<object> AdjustScore(string code, [Description("Player nickname or id.")] string player, int points) =>
        Act(code, r => r.AdjustScore(FindPlayer(r, player).Id, points));

    [McpServerTool(Name = "end_game", Destructive = true, Title = "End game"), Description("Ends the game and shows final scores to everyone.")]
    public async Task<object> EndGame(string code)
    {
        var room = MyRoom(code);
        object final;
        lock (room.Sync) final = room.Players.OrderByDescending(p => p.Score).Select(p => new { p.Name, p.Score }).ToList();
        await game.EndAsync(room, rooms);
        return new { ended = room.Code, finalScores = final };
    }

    // ---------- Helpers ----------

    private async Task<object> Act(string code, Action<Room> action)
    {
        var room = MyRoom(code);
        object view;
        lock (room.Sync)
        {
            try { action(room); }
            catch (HubException e) { throw new McpException(e.Message); }
            room.LastActivity = DateTime.UtcNow;
            view = GameView(room);
        }
        await game.BroadcastAsync(room);
        return view;
    }

    private Room MyRoom(string code)
    {
        var room = rooms.Get(code);
        if (room is null || room.HostSub != Me.Sub) throw new McpException($"No live game of yours with code {code}. Use list_games to see them.");
        return room;
    }

    private static Player FindPlayer(Room room, string player)
    {
        var key = (player ?? "").Trim();
        return room.Players.FirstOrDefault(p => p.Id == key)
            ?? room.Players.FirstOrDefault(p => p.Name.Equals(key, StringComparison.OrdinalIgnoreCase))
            ?? throw new McpException($"No player named \"{key}\". Players: {string.Join(", ", room.Players.Select(p => p.Name))}.");
    }

    /// <summary>Call inside lock (room.Sync). Copies everything (no lazy queries), since it is serialized after the lock.</summary>
    private static object GameView(Room r)
    {
        string Name(string id) => r.Players.FirstOrDefault(p => p.Id == id)?.Name ?? id;
        var cur = r.Current;
        return new
        {
            code = r.Code,
            board = r.BoardTitle,
            waitingRoom = !r.Started,
            phase = r.Phase switch { Phase.Board => "board (no clue open)", Phase.Clue => "clue open, students can buzz", _ => "answer revealed" },
            categories = r.Board.Categories.Select((c, ci) => new
            {
                number = ci + 1,
                name = c.Name,
                clues = c.Clues.Select((cl, i) => new { number = i + 1, points = cl.Points, used = r.UsedClues.Contains(Room.ClueKey(ci, i)) }).ToList(),
            }).ToList(),
            players = r.Players.OrderByDescending(p => p.Score).Select(p => new { id = p.Id, name = p.Name, score = p.Score, team = p.IsLocal, onTeam = p.TeamId is null ? null : r.Players.FirstOrDefault(t => t.Id == p.TeamId)?.Name, connected = p.IsLocal || p.ConnectionId != null }).ToList(),
            openClue = cur is null ? null : new
            {
                categoryNumber = r.CurCat + 1,
                clueNumber = r.CurClue + 1,
                category = r.Board.Categories[r.CurCat!.Value].Name,
                points = cur.Points,
                prompt = cur.Prompt,
                answer = cur.Answer,
            },
            buzzedIn = r.BuzzQueue.Select(id => r.BuzzedBy.TryGetValue(id, out var by) ? $"{Name(id)} ({Name(by)})" : Name(id)).ToList(),
            lockedOut = r.LockedOut.Select(Name).ToList(),
            answeredBy = r.AnsweredBy is { } a ? Name(a) : null,
            cluesLeft = r.Board.Categories.Sum(c => c.Clues.Count) - r.UsedClues.Count,
        };
    }

    private async Task<Board> ReadableBoard(int id)
    {
        var b = await db.Boards.FindAsync(id);
        if (b is null || !ApiEndpoints.CanRead(b, Me)) throw new McpException($"No board {id}. Use list_boards to see board ids.");
        return b;
    }

    private async Task<Board> EditableBoard(int id)
    {
        var b = await ReadableBoard(id);
        if (!ApiEndpoints.CanEdit(b, Me)) throw new McpException($"\"{b.Title}\" belongs to {b.OwnerName}. Only its owner can change it.");
        return b;
    }

    private async Task Save(Board b, SaveBoardRequest req)
    {
        Check(req);
        b.Title = req.Title.Trim();
        b.Subject = req.Subject;
        b.IsShared = false; // sharing removed
        b.SetContent(req.Content);
        b.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
    }

    private static void Check(SaveBoardRequest req)
    {
        if (ApiEndpoints.Validate(req) is { } err) throw new McpException(err);
    }

    private static Category CategoryAt(BoardContent content, int number)
    {
        if (number < 1 || number > content.Categories.Count) throw new McpException($"The board has categories 1 to {content.Categories.Count}.");
        return content.Categories[number - 1];
    }

    private static BoardContent ToContent(List<CategoryInput>? categories) => new()
    {
        Categories = (categories ?? []).Select(c => new Category
        {
            Name = (c.Name ?? "").Trim(),
            Clues = (c.Clues ?? []).Select((cl, i) => new Clue
            {
                Prompt = (cl.Prompt ?? "").Trim(),
                Answer = (cl.Answer ?? "").Trim(),
                Points = cl.Points ?? (i + 1) * 100,
            }).ToList(),
        }).ToList(),
    };

    private object BoardView(Board b) => new
    {
        boardId = b.Id,
        title = b.Title,
        subject = b.Subject,
        owner = b.OwnerName,
        categories = b.GetContent().Categories.Select((c, ci) => new
        {
            number = ci + 1,
            name = c.Name,
            clues = c.Clues.Select((cl, i) => new { number = i + 1, points = cl.Points, prompt = cl.Prompt, answer = cl.Answer }),
        }),
    };

    private static string? Blank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    /// <summary>Category, Question, Answer[, Points] per line; CSV (with quotes) or tab-separated. Skips a header row.</summary>
    public static List<(string category, string prompt, string answer, int? points)> ParseRows(string text)
    {
        var lines = (text ?? "").Replace("\r\n", "\n").Split('\n').Where(l => l.Trim().Length > 0).ToList();
        if (lines.Count > 400) throw new McpException("Import at most 400 rows at a time.");
        var tab = lines.Any(l => l.Contains('\t'));
        var result = new List<(string, string, string, int?)>();
        for (var i = 0; i < lines.Count; i++)
        {
            var cells = tab ? lines[i].Split('\t').Select(c => c.Trim()).ToList() : SplitCsv(lines[i]);
            if (i == 0 && cells.Count >= 3 && cells[0].Equals("category", StringComparison.OrdinalIgnoreCase)) continue;
            if (cells.Count < 3) throw new McpException($"Line {i + 1} needs at least Category, Question and Answer.");
            int? points = cells.Count > 3 && int.TryParse(cells[3].Replace("$", ""), out var p) ? p : null;
            if (cells[0].Length == 0 || cells[1].Length == 0) throw new McpException($"Line {i + 1} is missing its category or question.");
            result.Add((cells[0], cells[1], cells[2], points));
        }
        return result;
    }

    private static List<string> SplitCsv(string line)
    {
        var cells = new List<string>();
        var cur = new System.Text.StringBuilder();
        var quoted = false;
        for (var i = 0; i < line.Length; i++)
        {
            var ch = line[i];
            if (quoted)
            {
                if (ch == '"' && i + 1 < line.Length && line[i + 1] == '"') { cur.Append('"'); i++; }
                else if (ch == '"') quoted = false;
                else cur.Append(ch);
            }
            else if (ch == '"') quoted = true;
            else if (ch == ',') { cells.Add(cur.ToString().Trim()); cur.Clear(); }
            else cur.Append(ch);
        }
        cells.Add(cur.ToString().Trim());
        return cells;
    }
}
