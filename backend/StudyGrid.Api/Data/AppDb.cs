using Microsoft.EntityFrameworkCore;

namespace StudyGrid.Api.Data;

public class AppDb(DbContextOptions<AppDb> options) : DbContext(options)
{
    public DbSet<AppUser> Users => Set<AppUser>();
    public DbSet<Invite> Invites => Set<Invite>();
    public DbSet<Board> Boards => Set<Board>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<AppUser>().HasIndex(u => u.Sub).IsUnique();
        b.Entity<AppUser>().HasIndex(u => u.Username).IsUnique();
        b.Entity<AppUser>().Property(u => u.Role).HasConversion<string>();
        b.Entity<Invite>().HasIndex(i => i.TokenHash).IsUnique();
        b.Entity<Invite>().Property(i => i.Role).HasConversion<string>();
        b.Entity<Board>().HasIndex(x => x.OwnerSub);
    }
}
