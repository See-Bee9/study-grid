using Microsoft.EntityFrameworkCore;

namespace StudyGrid.Api.Data;

public static class Seed
{
    /// <summary>
    /// Early versions added a made-up sample board. Boards should only hold what a teacher put in them
    /// (usually their own study guide), so the sample is removed and nothing is seeded.
    /// </summary>
    public static async Task RunAsync(AppDb db)
    {
        var samples = await db.Boards.Where(b => b.OwnerSub == "system").ToListAsync();
        if (samples.Count == 0) return;
        db.Boards.RemoveRange(samples);
        await db.SaveChangesAsync();
    }
}
