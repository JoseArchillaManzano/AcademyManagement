using System.ComponentModel.DataAnnotations;
using Academy.Application.Academies;
using Academy.Domain.Teachers;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Academy.Infrastructure.Persistence;

public enum TeacherAccessStatus { None, PendingActivation, Active, Disabled }
public sealed record TeacherRow(Guid Id, string Name, string? Email, string? Phone, bool IsActive,
    string? AccountUserName, TeacherAccessStatus Access, uint Version);
public sealed class TeacherAccountException(string message) : ArgumentException(message);
public sealed record UnlinkedTeacherAccount(string UserId, string UserName, TeacherAccessStatus Access);
public sealed record TeacherRateRow(decimal Price, DateOnly From, DateOnly? To)
{
    public TeacherRateStatus StatusOn(DateOnly day) => From > day ? TeacherRateStatus.Scheduled
        : To <= day ? TeacherRateStatus.Ended : TeacherRateStatus.Current;
}
public enum TeacherRateStatus { Current, Scheduled, Ended }
public sealed record TeacherRateHistory(List<TeacherRateRow> Rates, DateOnly Today, string Currency);

public sealed partial class AcademyStore
{
    private const string ManageTeachers = "teachers.manage";

    public Task<List<TeacherRow>> TeachersAsync(string actor, Guid academy, string search, CancellationToken token) =>
        ReadTeachersAsync(actor, academy, null, search.Trim().ToLowerInvariant(), token);

    public Task<List<UnlinkedTeacherAccount>> UnlinkedTeacherAccountsAsync(string actor, Guid academy, CancellationToken token) =>
        WithTenantAccessAsync(actor, academy, AcademyRoles.ManageUsers, false, async (directory, db) =>
        {
            var linked = await db.Set<Teacher>().Where(t => t.UserId != null).Select(t => t.UserId!)
                .Distinct().ToListAsync(token);
            return await (from membership in directory.Memberships
                          join user in directory.Users on membership.UserId equals user.Id
                          where membership.AcademyId == academy && membership.Role == AcademyRoles.Teacher &&
                                !linked.Contains(membership.UserId)
                          orderby user.UserName
                          select new UnlinkedTeacherAccount(user.Id, user.UserName ?? "",
                              !membership.IsActive ? TeacherAccessStatus.Disabled :
                              user.PasswordHash != null ? TeacherAccessStatus.Active : TeacherAccessStatus.PendingActivation))
                .ToListAsync(token);
        }, token);

    public Task SaveTeacherAsync(string actor, Guid academy, Guid? id, uint version, string name, string email,
        string phone, bool active, string accountUserName, CancellationToken token) =>
        SaveTeacherCoreAsync(actor, academy, id, version, name, email, phone, active, accountUserName, null, token);

    public Task<Guid> CreateTeacherAsync(string actor, Guid academy, string name, string email, string phone,
        bool active, string accountUserName, TeacherRateRow? initialRate, CancellationToken token) =>
        SaveTeacherCoreAsync(actor, academy, null, 0, name, email, phone, active, accountUserName, initialRate, token);

    public async Task<TeacherRow> TeacherAsync(string actor, Guid academy, Guid id, CancellationToken token) =>
        (await ReadTeachersAsync(actor, academy, id, "", token)).SingleOrDefault()
            ?? throw new UnauthorizedAccessException();

    private Task<List<TeacherRow>> ReadTeachersAsync(string actor, Guid academy, Guid? id, string term, CancellationToken token) =>
        WithTenantAccessAsync(actor, academy, ManageTeachers, false, async (directory, db) =>
        {
            var teachers = await db.Set<Teacher>()
                .Where(t => id.HasValue ? t.Id == id : t.Name.ToLower().Contains(term))
                .OrderBy(t => t.Name).ThenBy(t => t.Id)
                .Select(t => new { t.Id, t.Name, t.Email, t.Phone, t.IsActive, t.UserId, Version = EF.Property<uint>(t, "Version") })
                .ToListAsync(token);
            var userIds = teachers.Select(t => t.UserId).OfType<string>().Distinct().ToArray();
            var accounts = await directory.Users.Where(u => userIds.Contains(u.Id))
                .Select(u => new
                {
                    u.Id, u.UserName, Activated = u.PasswordHash != null,
                    Assigned = directory.Memberships.Any(m => m.AcademyId == academy && m.UserId == u.Id
                        && m.Role == AcademyRoles.Teacher && m.IsActive)
                }).ToDictionaryAsync(u => u.Id, token);
            return teachers.Select(t =>
            {
                var account = t.UserId is { } userId ? accounts.GetValueOrDefault(userId) : null;
                var status = account is null ? TeacherAccessStatus.None : !account.Assigned ? TeacherAccessStatus.Disabled
                    : account.Activated ? TeacherAccessStatus.Active : TeacherAccessStatus.PendingActivation;
                return new TeacherRow(t.Id, t.Name, t.Email, t.Phone, t.IsActive, account?.UserName, status, t.Version);
            }).ToList();
        }, token);

    private async Task<Guid> SaveTeacherCoreAsync(string actor, Guid academy, Guid? id, uint version, string name,
        string email, string phone, bool active, string accountUserName, TeacherRateRow? initialRate, CancellationToken token)
    {
        name = name.Trim();
        email = email.Trim();
        phone = phone.Trim();
        accountUserName = accountUserName.Trim();
        if (name.Length is < 1 or > 160 || !Academy.Domain.ContactPhone.IsValid(phone) ||
            email.Length > 256 || (email.Length > 0 && !new EmailAddressAttribute().IsValid(email)))
            throw new ArgumentException("Invalid teacher details.");

        await using var identityScope = scopes.CreateAsyncScope();
        var directory = identityScope.ServiceProvider.GetRequiredService<DirectoryDb>();
        await using var tx = await directory.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, token);
        if (!await HasAccess(directory, actor, academy, ManageTeachers, token)) throw new UnauthorizedAccessException();
        await using var db = ForTenant(directory, academy, Clock);
        await db.Database.UseTransactionAsync(tx.GetDbTransaction(), token);

        Teacher teacher;
        if (id is Guid teacherId)
        {
            teacher = await db.Set<Teacher>().SingleOrDefaultAsync(t => t.Id == teacherId, token)
                ?? throw new UnauthorizedAccessException();
            if (db.Entry(teacher).Property<uint>("Version").CurrentValue != version)
                throw new DbUpdateConcurrencyException();
        }
        else
        {
            teacher = new Teacher { AcademyId = academy, Name = name };
            db.Add(teacher);
        }

        if (accountUserName.Length > 0)
        {
            if (!await HasAccess(directory, actor, academy, AcademyRoles.ManageUsers, token))
                throw new UnauthorizedAccessException();

            var users = identityScope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            await LinkTeacherAccountAsync(directory, db, users, actor, teacher, accountUserName, token);
        }
        teacher.Name = name;
        teacher.Email = email.Length == 0 ? null : email;
        teacher.Phone = phone.Length == 0 ? null : phone;
        teacher.IsActive = active;
        if (!db.ChangeTracker.HasChanges()) return teacher.Id;
        await AuditTeacherAsync(db, actor, teacher.Id, id == null ? "teacher.created" : "teacher.updated", token);
        if (initialRate is { } rate)
        {
            ValidateTeacherRate(rate.Price, rate.From, rate.To);
            TrackTeacherRate(db, teacher.Id, rate.Price, rate.From, rate.To);
            await AuditTeacherAsync(db, actor, teacher.Id, "teacher.rate_added", token);
        }
        await db.SaveChangesAsync(token);
        await tx.CommitAsync(token);
        return teacher.Id;
    }

    public async Task LinkTeacherAccessAsync(string actor, Guid academy, Guid teacherId, uint version,
        string userName, CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(userName)) throw new TeacherAccountException("Introduce el nombre de usuario.");
        await using var identityScope = scopes.CreateAsyncScope();
        var directory = identityScope.ServiceProvider.GetRequiredService<DirectoryDb>();
        var users = identityScope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        await using var tx = await directory.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, token);
        if (!await HasAccess(directory, actor, academy, AcademyRoles.ManageUsers, token))
            throw new UnauthorizedAccessException();
        await using var db = ForTenant(directory, academy, Clock);
        await db.Database.UseTransactionAsync(tx.GetDbTransaction(), token);
        var teacher = await db.Set<Teacher>().SingleOrDefaultAsync(t => t.Id == teacherId, token)
            ?? throw new UnauthorizedAccessException();
        if (db.Entry(teacher).Property<uint>("Version").CurrentValue != version)
            throw new DbUpdateConcurrencyException();
        if (teacher.UserId is not null)
            throw new TeacherAccountException("Esta ficha ya tiene una cuenta. Retira el acceso anterior antes de asignar otro.");
        await LinkTeacherAccountAsync(directory, db, users, actor, teacher, userName.Trim(), token);
        await db.SaveChangesAsync(token);
        await tx.CommitAsync(token);
    }

    private static async Task LinkTeacherAccountAsync(DirectoryDb directory, BusinessDb db,
        UserManager<ApplicationUser> users, string actor, Teacher teacher, string userName, CancellationToken token)
    {
        if (teacher.UserId is { } linkedUserId &&
            !string.Equals((await users.FindByIdAsync(linkedUserId))?.UserName, userName, StringComparison.OrdinalIgnoreCase))
            throw new TeacherAccountException("Esta ficha ya tiene otra cuenta de acceso vinculada.");

        var (user, assigned) = await Provisioning.EnsureTeacherAsync(directory, users, db.TenantId, userName, token);
        if (await db.Set<Teacher>().AnyAsync(t => t.UserId == user.Id && t.Id != teacher.Id, token))
            throw new TeacherAccountException("Este usuario ya está vinculado a otra ficha de la academia.");

        if (teacher.UserId != user.Id)
        {
            teacher.UserId = user.Id;
            await AuditTeacherAsync(db, actor, teacher.Id, "teacher.account_linked", token);
        }
        if (assigned) await Provisioning.AuditTeacherAssignmentAsync(db, actor, user.Id, token);
    }

    public Task<bool> RemoveTeacherAccessAsync(string actor, Guid academy, Guid teacherId, uint version,
        CancellationToken token) =>
        WithTenantAccessAsync(actor, academy, AcademyRoles.ManageUsers, true, async (directory, db) =>
        {
            var teacher = await db.Set<Teacher>().SingleOrDefaultAsync(t => t.Id == teacherId, token)
                ?? throw new UnauthorizedAccessException();
            if (db.Entry(teacher).Property<uint>("Version").CurrentValue != version)
                throw new DbUpdateConcurrencyException();
            if (teacher.UserId is not { } userId) return false;

            await RevokeTeacherMembershipAsync(directory, db, actor, userId, token);
            teacher.UserId = null;
            await AuditTeacherAsync(db, actor, teacher.Id, "teacher.account_unlinked", token);
            await db.SaveChangesAsync(token);
            return true;
        }, token);

    public Task<bool> RemoveUnlinkedTeacherAccessAsync(string actor, Guid academy, string userId, CancellationToken token) =>
        WithTenantAccessAsync(actor, academy, AcademyRoles.ManageUsers, true, async (directory, db) =>
        {
            // The account could have been linked between opening the dialog and confirming.
            if (await db.Set<Teacher>().AnyAsync(t => t.UserId == userId, token))
                throw new DbUpdateConcurrencyException();
            var changed = await RevokeTeacherMembershipAsync(directory, db, actor, userId, token);
            if (changed) await db.SaveChangesAsync(token);
            return changed;
        }, token);

    private static async Task<bool> RevokeTeacherMembershipAsync(DirectoryDb directory, BusinessDb business,
        string actor, string userId, CancellationToken token)
    {
        var membership = await directory.Memberships.SingleOrDefaultAsync(m => m.AcademyId == business.TenantId &&
            m.UserId == userId && m.Role == AcademyRoles.Teacher, token);
        if (membership is null) throw new UnauthorizedAccessException();
        if (!membership.IsActive) return false;

        membership.IsActive = false;
        await directory.SaveChangesAsync(token);
        // Keep other active roles/academies and global credentials intact. Revoke existing tickets
        // only if this was the person's last active membership.
        if (!await directory.Memberships.AnyAsync(m => m.UserId == userId && m.IsActive && m.Organization.IsActive, token))
            await directory.AccountSignIns.Where(s => s.UserId == userId).ExecuteDeleteAsync(token);

        var profile = await business.Profiles.Select(p => p.Id).SingleAsync(token);
        business.Audit.Add(new() { AcademyId = business.TenantId, ProfileId = profile, ActorId = actor,
            SubjectId = userId, Action = "teacher.access_revoked" });
        return true;
    }

    public Task<List<TeacherRateRow>> TeacherRatesAsync(string actor, Guid academy, Guid teacherId, CancellationToken token) =>
        WithTenantAccessAsync(actor, academy, ManageTeachers, false, async db =>
        {
            if (!await db.Set<Teacher>().AnyAsync(t => t.Id == teacherId, token)) throw new UnauthorizedAccessException();
            return await ReadTeacherRatesAsync(db, teacherId, token);
        }, token);

    public Task<TeacherRateHistory> TeacherRateHistoryAsync(string actor, Guid academy, Guid teacherId, CancellationToken token) =>
        WithTenantAccessAsync(actor, academy, ManageTeachers, false, async db =>
        {
            if (!await db.Set<Teacher>().AnyAsync(t => t.Id == teacherId, token)) throw new UnauthorizedAccessException();
            var rates = await ReadTeacherRatesAsync(db, teacherId, token);
            return new TeacherRateHistory(rates, DateOnly.FromDateTime(await AcademyLocalTimeAsync(db, token)),
                await BillingCurrencyAsync(db, token));
        }, token);

    private static Task<List<TeacherRateRow>> ReadTeacherRatesAsync(BusinessDb db, Guid teacherId, CancellationToken token) =>
        db.Set<TeacherRate>().Where(r => r.TeacherId == teacherId).OrderByDescending(r => r.ValidFrom)
            .Select(r => new TeacherRateRow(r.PricePerHour, r.ValidFrom, r.ValidTo)).ToListAsync(token);

    public Task<bool> AddTeacherRateAsync(string actor, Guid academy, Guid teacherId, decimal price,
        DateOnly from, DateOnly? to, CancellationToken token) =>
        WithTenantAccessAsync(actor, academy, ManageTeachers, true, async db =>
        {
            ValidateTeacherRate(price, from, to);
            if (!await db.Set<Teacher>().AnyAsync(t => t.Id == teacherId, token)) throw new UnauthorizedAccessException();

            var overlaps = await db.Set<TeacherRate>().Where(r => r.TeacherId == teacherId &&
                (r.ValidTo == null || r.ValidTo > from) && (to == null || r.ValidFrom < to)).ToListAsync(token);
            if (overlaps.Count == 1 && overlaps[0].ValidFrom == from && overlaps[0].ValidTo == to &&
                overlaps[0].PricePerHour == price) return false;
            if (overlaps.Count == 1 && overlaps[0].ValidTo == null && overlaps[0].ValidFrom < from)
                overlaps[0].ValidTo = from;
            else if (overlaps.Count > 0)
                throw new ArgumentException("Overlapping teacher rate.");

            TrackTeacherRate(db, teacherId, price, from, to);
            await AuditTeacherAsync(db, actor, teacherId, "teacher.rate_added", token);
            await db.SaveChangesAsync(token);
            return true;
        }, token);

    private static void ValidateTeacherRate(decimal price, DateOnly from, DateOnly? to)
    {
        if (price < 0 || price > 99999999.9999m || decimal.Round(price, 4) != price || to <= from)
            throw new ArgumentException("Invalid teacher rate.");
    }

    private static void TrackTeacherRate(BusinessDb db, Guid teacherId, decimal price, DateOnly from, DateOnly? to) =>
        db.Add(new TeacherRate
        {
            AcademyId = db.TenantId, TeacherId = teacherId, PricePerHour = price, ValidFrom = from, ValidTo = to
        });

    private static async Task AuditTeacherAsync(BusinessDb db, string actor, Guid id, string action, CancellationToken token)
    {
        var profile = await db.Profiles.Select(p => p.Id).SingleAsync(token);
        db.Audit.Add(new()
        {
            AcademyId = db.TenantId, ProfileId = profile, ActorId = actor, SubjectId = id.ToString(), Action = action
        });
    }
}
