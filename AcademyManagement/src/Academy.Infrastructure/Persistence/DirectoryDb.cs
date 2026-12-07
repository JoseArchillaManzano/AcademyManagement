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

public sealed class AccountSignIn
{
    public Guid Id { get; set; }
    public required string UserId { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
}

public sealed class OwnerMfaReset
{
    public Guid Id { get; set; }
    public Guid AcademyId { get; set; }
    public required string UserId { get; set; }
    public required string Operator { get; set; }
    public required string VerificationReference { get; set; }
    public required string Reason { get; set; }
    public DateTimeOffset OccurredAt { get; set; }
}

public sealed class DirectoryDb(DbContextOptions<DirectoryDb> options)
    : IdentityUserContext<ApplicationUser>(options)
{
    public DbSet<Organization> Organizations => Set<Organization>();
    public DbSet<Membership> Memberships => Set<Membership>();
    public DbSet<AccountSignIn> AccountSignIns => Set<AccountSignIn>();
    public DbSet<OwnerMfaReset> OwnerMfaResets => Set<OwnerMfaReset>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);
        builder.Entity<ApplicationUser>().HasIndex(x => x.NormalizedEmail).IsUnique();
        builder.Entity<Organization>().HasIndex(x => x.Slug).IsUnique();
        var signIn = builder.Entity<AccountSignIn>();
        signIn.HasOne<ApplicationUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        signIn.HasIndex(x => new { x.UserId, x.ExpiresAt });

        var reset = builder.Entity<OwnerMfaReset>();
        reset.HasOne<Organization>().WithMany().HasForeignKey(x => x.AcademyId).OnDelete(DeleteBehavior.Restrict);
        reset.HasOne<ApplicationUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
        reset.Property(x => x.Operator).HasMaxLength(200);
        reset.Property(x => x.VerificationReference).HasMaxLength(200);
        reset.Property(x => x.Reason).HasMaxLength(500);

        var membership = builder.Entity<Membership>();
        membership.HasKey(x => new { x.AcademyId, x.UserId, x.Role });
        membership.HasOne(x => x.Organization).WithMany().HasForeignKey(x => x.AcademyId).OnDelete(DeleteBehavior.Restrict);
        membership.HasOne<ApplicationUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
        membership.ToTable(t => t.HasCheckConstraint("CK_Membership_Role", "\"Role\" IN ('Owner','Teacher')"));
    }
}
