using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using Academy.Application.Academies;
using Microsoft.EntityFrameworkCore;

namespace Academy.Infrastructure.Persistence;

public sealed partial class AcademyStore(IDbContextFactory<DirectoryDb> directoryFactory, IServiceScopeFactory scopes, TimeProvider? timeProvider = null) : IAcademyAccess
{
    private TimeProvider Clock => timeProvider ?? TimeProvider.System;

    public static BusinessDb ForTenant(DirectoryDb directory, Guid academyId, TimeProvider? clock = null) =>
        new(new DbContextOptionsBuilder<BusinessDb>().UseNpgsql(directory.Database.GetDbConnection()).Options, academyId) { Clock = clock ?? TimeProvider.System };

    private static IQueryable<Membership> Active(DirectoryDb db, string userId) =>
        db.Memberships.Where(m => m.UserId == userId && m.IsActive && m.Organization.IsActive);

    public async Task<List<AcademyOption>> ListAsync(string userId, CancellationToken token)
    {
        await using var db = await directoryFactory.CreateDbContextAsync(token);
        return await Active(db, userId).Select(m => new { m.AcademyId, m.Organization.Slug })
            .Distinct().OrderBy(x => x.Slug).Select(x => new AcademyOption(x.AcademyId, x.Slug)).ToListAsync(token);
    }

    public async Task<bool> IsAllowedAsync(string userId, Guid academyId, string? permission, CancellationToken token)
    {
        await using var db = await directoryFactory.CreateDbContextAsync(token);
        return await HasAccess(db, userId, academyId, permission, token);
    }

    private static async Task<bool> HasAccess(DirectoryDb db, string user, Guid id, string? permission, CancellationToken token)
    {
        var roles = await Active(db, user).Where(m => m.AcademyId == id).Select(m => m.Role).ToListAsync(token);
        return permission == null ? roles.Count > 0 : roles.Any(role => AcademyRoles.Grants(role, permission));
    }

    public async Task<ProfileView> ReadAsync(string userId, Guid academyId, CancellationToken token)
    {
        await using var directory = await directoryFactory.CreateDbContextAsync(token);
        await using var transaction = await directory.Database.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead, token);
        if (!await HasAccess(directory, userId, academyId, null, token)) throw new UnauthorizedAccessException();
        await using var db = ForTenant(directory, academyId, Clock);
        await db.Database.UseTransactionAsync(transaction.GetDbTransaction(), token);
        var profile = await db.Profiles.AsNoTracking().SingleAsync(token);
        var canManage = await HasAccess(directory, userId, academyId, AcademyRoles.Manage, token);
        var canTeach = await HasAccess(directory, userId, academyId, AcademyRoles.ReadTeaching, token);
        var canReadOwnSettlements = canTeach && profile.AllowTeacherOwnSettlement && await LinkedTeacher(db, userId, token) is not null;
        return new(profile.Id, profile.Name, profile.Version, canManage, canTeach, canReadOwnSettlements);
    }

    public async Task RenameAsync(string userId, Guid academyId, Guid profileId, Guid version, string name, CancellationToken token)
    {
        await using var directory = await directoryFactory.CreateDbContextAsync(token);
        await using var transaction = await directory.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, token);
        if (!await HasAccess(directory, userId, academyId, AcademyRoles.Manage, token)) throw new UnauthorizedAccessException();
        await using var db = ForTenant(directory, academyId, Clock);
        await db.Database.UseTransactionAsync(transaction.GetDbTransaction(), token);
        var profile = await db.Profiles.SingleOrDefaultAsync(p => p.Id == profileId, token) ?? throw new UnauthorizedAccessException();
        db.Entry(profile).Property(x => x.Version).OriginalValue = version;
        profile.Rename(name);
        db.Audit.Add(new() { AcademyId = academyId, ProfileId = profile.Id, ActorId = userId, Action = "academy.renamed" });
        await db.SaveChangesAsync(token);
        await transaction.CommitAsync(token);
    }
}
