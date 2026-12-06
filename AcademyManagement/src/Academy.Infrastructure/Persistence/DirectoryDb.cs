using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace Academy.Infrastructure.Persistence;

public sealed class ApplicationUser : IdentityUser
{
    public string Name { get; set; } = "";
}

public sealed class Organization
{
    public Guid Id { get; set; }
    public required string Slug { get; set; }
    public bool IsActive { get; set; } = true;
    public string Currency { get; set; } = "EUR";
    public string TimeZone { get; set; } = "Europe/Madrid";
}

public sealed class Membership
{
    public Guid AcademyId { get; set; }
    public required string UserId { get; set; }
    public required string Role { get; set; }
    public bool IsActive { get; set; } = true;
    public Organization Organization { get; set; } = null!;
}

public sealed class DirectoryDb(DbContextOptions<DirectoryDb> options)
    : IdentityUserContext<ApplicationUser>(options)
{
    public DbSet<Organization> Organizations => Set<Organization>();
    public DbSet<Membership> Memberships => Set<Membership>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);
        builder.Entity<ApplicationUser>().HasIndex(x => x.NormalizedEmail).IsUnique();
        builder.Entity<Organization>().HasIndex(x => x.Slug).IsUnique();
        var membership = builder.Entity<Membership>();
        membership.HasKey(x => new { x.AcademyId, x.UserId, x.Role });
        membership.HasOne(x => x.Organization).WithMany().HasForeignKey(x => x.AcademyId).OnDelete(DeleteBehavior.Restrict);
        membership.HasOne<ApplicationUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
        membership.ToTable(t => t.HasCheckConstraint("CK_Membership_Role", "\"Role\" IN ('Owner','Teacher')"));
    }
}
