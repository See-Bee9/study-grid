using Microsoft.EntityFrameworkCore;

namespace StudyGrid.Api.Data;

public class AppDb(DbContextOptions<AppDb> options) : DbContext(options)
{
    public DbSet<AppUser> Users => Set<AppUser>();
    public DbSet<InviteCode> InviteCodes => Set<InviteCode>();
    public DbSet<Board> Boards => Set<Board>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<AppUser>().HasIndex(u => u.Sub).IsUnique();
        b.Entity<InviteCode>().HasIndex(i => i.Code).IsUnique();
        b.Entity<Board>().HasIndex(x => x.OwnerSub);
    }
}
