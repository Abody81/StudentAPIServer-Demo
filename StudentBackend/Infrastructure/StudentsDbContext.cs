using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using StudentBackend.Entities;

namespace StudentBackend.Infrastructure;

public class StudentsDbContext : IdentityDbContext<AppUser, AppRole, Guid>
{
    public StudentsDbContext(DbContextOptions<StudentsDbContext> options)
        : base(options) { }

    public DbSet<Student> Students => Set<Student>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        ConfigureIdentityTables(modelBuilder);
        ConfigureStudent(modelBuilder);
    }

    private static void ConfigureStudent(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Student>(student =>
        {
            student.HasKey(s => s.StudentId);
            student.Property(s => s.StudentId).ValueGeneratedNever();

            student.HasOne<AppUser>()
                .WithOne(u => u.Student)
                .HasForeignKey<Student>(s => s.StudentId);
        });
    }

    private static void ConfigureIdentityTables(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<AppUser>().ToTable("asp_net_users");
        modelBuilder.Entity<AppRole>().ToTable("asp_net_roles");
        modelBuilder.Entity<IdentityUserRole<Guid>>().ToTable("asp_net_user_roles");
        modelBuilder.Entity<IdentityUserClaim<Guid>>().ToTable("asp_net_user_claims");
        modelBuilder.Entity<IdentityUserLogin<Guid>>().ToTable("asp_net_user_logins");
        modelBuilder.Entity<IdentityUserToken<Guid>>().ToTable("asp_net_user_tokens");
        modelBuilder.Entity<IdentityRoleClaim<Guid>>().ToTable("asp_net_role_claims");
    }
    
}
