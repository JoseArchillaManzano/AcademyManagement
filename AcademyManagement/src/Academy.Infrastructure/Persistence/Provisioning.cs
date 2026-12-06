using Academy.Application.Academies;
using Academy.Domain.Academies;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Academy.Infrastructure.Persistence;

public sealed class Provisioning(DirectoryDb directory, UserManager<ApplicationUser> users)
{
    public async Task BootstrapAsync(string slug, string name, string email, string password, CancellationToken token)
    {
        if (!System.Text.RegularExpressions.Regex.IsMatch(slug, "^[a-z0-9][a-z0-9-]{0,62}$"))
            throw new ArgumentException("Invalid academy slug.");
        await using var tx = await directory.Database.BeginTransactionAsync(token);
        await directory.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(483992101)", token);
        var existing = await directory.Organizations.SingleOrDefaultAsync(x => x.Slug == slug, token);
        var user = await users.FindByEmailAsync(email);
        if (existing != null)
        {
            if (user == null || !await directory.Memberships.AnyAsync(m => m.AcademyId == existing.Id &&
                m.UserId == user.Id && m.Role == AcademyRoles.Owner && m.IsActive, token))
                throw new InvalidOperationException("Bootstrap conflicts with existing academy.");
            return;
        }
        var org = new Organization { Id = Guid.NewGuid(), Slug = slug };
        var profile = new AcademyProfile(org.Id, name);
        if (user == null)
        {
            user = new ApplicationUser { UserName = email, Email = email, EmailConfirmed = true };
            EnsureSuccess(await users.CreateAsync(user, password));
        }
        directory.Organizations.Add(org);
        directory.Memberships.Add(new() { AcademyId = org.Id, UserId = user.Id, Role = AcademyRoles.Owner });
        await directory.SaveChangesAsync(token);
        await using var business = AcademyStore.ForTenant(directory, org.Id);
        await business.Database.UseTransactionAsync(tx.GetDbTransaction(), token);
        business.Profiles.Add(profile);
        business.Audit.Add(new() { AcademyId = org.Id, ProfileId = profile.Id, ActorId = "local-operator",
            SubjectId = user.Id, Action = "owner.provisioned" });
        await business.SaveChangesAsync(token);
        await tx.CommitAsync(token);
    }

    public async Task AddTeacherAsync(string actor, Guid academyId, string email, CancellationToken token)
    {
        await using var tx = await directory.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, token);
        if (!await directory.Memberships.AnyAsync(m => m.AcademyId == academyId && m.UserId == actor &&
            m.Role == AcademyRoles.Owner && m.IsActive && m.Organization.IsActive, token))
            throw new UnauthorizedAccessException();

        var (user, assigned) = await EnsureTeacherAsync(directory, users, academyId, email, token);
        if (!assigned) return;
        await using var business = AcademyStore.ForTenant(directory, academyId);
        await business.Database.UseTransactionAsync(tx.GetDbTransaction(), token);
        await AuditTeacherAssignmentAsync(business, actor, user.Id, token);
        await business.SaveChangesAsync(token);
        await tx.CommitAsync(token);
    }

    internal static async Task<(ApplicationUser User, bool Assigned)> EnsureTeacherAsync(
        DirectoryDb directory, UserManager<ApplicationUser> users, Guid academy, string email, CancellationToken token)
    {
        if (email.Length > 256 || !new System.ComponentModel.DataAnnotations.EmailAddressAttribute().IsValid(email))
            throw new TeacherAccountException("Introduce un correo de acceso válido.");

        var user = await users.FindByEmailAsync(email);
        if (user == null)
        {
            user = new ApplicationUser { UserName = email, Email = email };
            if (!(await users.CreateAsync(user)).Succeeded)
                throw new TeacherAccountException("No se pudo preparar la cuenta con este correo. Revisa la dirección e inténtalo de nuevo.");
        }
        var membership = await directory.Memberships.FindAsync([academy, user.Id, AcademyRoles.Teacher], token);
        if (membership?.IsActive == true) return (user, false);
        if (membership == null)
            directory.Memberships.Add(new() { AcademyId = academy, UserId = user.Id, Role = AcademyRoles.Teacher });
        else membership.IsActive = true;
        await directory.SaveChangesAsync(token);
        return (user, true);
    }

    internal static async Task AuditTeacherAssignmentAsync(BusinessDb business, string actor, string userId, CancellationToken token)
    {
        var profileId = await business.Profiles.Select(p => p.Id).SingleAsync(token);
        business.Audit.Add(new() { AcademyId = business.TenantId, ProfileId = profileId, ActorId = actor,
            SubjectId = userId, Action = "teacher.assigned" });
    }

    private static void EnsureSuccess(IdentityResult result)
    {
        if (!result.Succeeded)
            throw new ArgumentException(string.Join(", ", result.Errors.Select(e => e.Code)));
    }
}
