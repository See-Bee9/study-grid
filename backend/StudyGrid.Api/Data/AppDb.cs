using Microsoft.EntityFrameworkCore;

namespace StudyGrid.Api.Data;

public class AppDb(DbContextOptions<AppDb> options) : DbContext(options)
{
    public DbSet<AppUser> Users => Set<AppUser>();
    public DbSet<TeacherEmail> TeacherEmails => Set<TeacherEmail>();
    public DbSet<Board> Boards => Set<Board>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<AppUser>().HasIndex(u => u.Sub).IsUnique();
        b.Entity<TeacherEmail>().HasIndex(t => t.Email).IsUnique();
        b.Entity<AppUser>().Property(u => u.Role).HasConversion<string>();
        b.Entity<Board>().HasIndex(x => x.OwnerSub);
    }
}
