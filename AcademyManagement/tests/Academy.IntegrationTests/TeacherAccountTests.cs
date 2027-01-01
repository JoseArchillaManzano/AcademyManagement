using Academy.Application.Academies;
using Academy.Infrastructure.Persistence;
using Academy.Testing;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Academy.IntegrationTests;

public class TeacherAccountTests
{
    [Fact]
    public async Task UsernameOnlyAccountsCanBeActivatedAndRevokedWithoutChangingTheTeacher()
    {
        await using var container = new PostgresFixture();
        await container.StartAsync();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDbContextFactory<DirectoryDb>(o => o.UseNpgsql(container.ConnectionString));
        services.AddIdentityCore<ApplicationUser>(o => o.User.RequireUniqueEmail = false).AddEntityFrameworkStores<DirectoryDb>();
        services.AddScoped<Provisioning>();
        await using var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        var directory = scope.ServiceProvider.GetRequiredService<DirectoryDb>();
        await directory.Database.MigrateAsync();
        await using (var schema = AcademyStore.ForTenant(directory, Guid.Empty))
            await schema.Database.MigrateAsync();
        var provision = scope.ServiceProvider.GetRequiredService<Provisioning>();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var password = Guid.NewGuid().ToString("N") + "aA!";
        await provision.BootstrapAsync("a", "Academia A", "a@example.invalid", password, default);
        await provision.BootstrapAsync("b", "Academia B", "b@example.invalid", password, default);
        var a = await directory.Organizations.SingleAsync(o => o.Slug == "a");
        var b = await directory.Organizations.SingleAsync(o => o.Slug == "b");
        var ownerA = (await users.FindByNameAsync("a@example.invalid"))!;
        var ownerB = (await users.FindByNameAsync("b@example.invalid"))!;
        var store = new AcademyStore(provider.GetRequiredService<IDbContextFactory<DirectoryDb>>(),
            provider.GetRequiredService<IServiceScopeFactory>());

        var teacherId = await store.CreateTeacherAsync(ownerA.Id, a.Id, "Profesora de prueba",
            "contacto@example.invalid", "676767676", true, "maria.garcia",
            new TeacherRateRow(12m, new DateOnly(2026, 9, 1), null), default);
        var pending = await store.TeacherAsync(ownerA.Id, a.Id, teacherId, default);
        Assert.Equal("maria.garcia", pending.AccountUserName);
        Assert.Equal(TeacherAccessStatus.PendingActivation, pending.Access);
        var maria = (await users.FindByNameAsync("MARIA.GARCIA"))!;
        Assert.Null(maria.Email);
        Assert.Null(maria.NormalizedEmail);
        // More than one identity without an email must coexist with the unique email index.
        await provision.AddTeacherAsync(ownerA.Id, a.Id, "ana.garcia", default);
        var ana = (await users.FindByNameAsync("ana.garcia"))!;
        Assert.Null(ana.Email);
        Assert.Equal(2, await directory.Users.CountAsync(u => u.Email == null));
        Assert.Equal(TeacherAccessStatus.PendingActivation,
            Assert.Single(await store.UnlinkedTeacherAccountsAsync(ownerA.Id, a.Id, default)).Access);

        await Assert.ThrowsAsync<TeacherAccountException>(() =>
            store.CreateTeacherAsync(ownerA.Id, a.Id, "Duplicada", "", "", true, "MARIA.GARCIA", null, default));
        await Assert.ThrowsAsync<TeacherAccountException>(() =>
            store.CreateTeacherAsync(ownerB.Id, b.Id, "Colisión ajena", "", "", true, "maria.garcia", null, default));
        await Assert.ThrowsAsync<TeacherAccountException>(() =>
            store.CreateTeacherAsync(ownerA.Id, a.Id, "Inválida", "", "", true, "nombre con espacios", null, default));
        Assert.Empty(await store.TeachersAsync(ownerB.Id, b.Id, "", default));
        Assert.True((await users.AddPasswordAsync(maria, password)).Succeeded);
        Assert.True(await users.CheckPasswordAsync(maria, password));
        var active = await store.TeacherAsync(ownerA.Id, a.Id, teacherId, default);
        Assert.Equal(TeacherAccessStatus.Active, active.Access);
        Assert.True(await store.IsAllowedAsync(maria.Id, a.Id, AcademyRoles.ReadTeaching, default));
        Assert.False(await store.IsAllowedAsync(maria.Id, a.Id, AcademyRoles.ManageUsers, default));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            store.RemoveTeacherAccessAsync(maria.Id, a.Id, teacherId, active.Version, default));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            store.RemoveTeacherAccessAsync(ownerB.Id, a.Id, teacherId, active.Version, default));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            store.RemoveTeacherAccessAsync(ownerB.Id, b.Id, teacherId, active.Version, default));
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() =>
            store.RemoveUnlinkedTeacherAccessAsync(ownerA.Id, a.Id, maria.Id, default));

        var ticket = new AccountSignIn { Id = Guid.NewGuid(), UserId = maria.Id, ExpiresAt = DateTimeOffset.UtcNow.AddHours(1) };
        directory.AccountSignIns.Add(ticket);
        await directory.SaveChangesAsync();
        Assert.True(await store.RemoveTeacherAccessAsync(ownerA.Id, a.Id, teacherId, active.Version, default));
        var removed = await store.TeacherAsync(ownerA.Id, a.Id, teacherId, default);
        Assert.Equal(TeacherAccessStatus.None, removed.Access);
        Assert.Null(removed.AccountUserName);
        Assert.Equal(active.Name, removed.Name);
        Assert.Equal(active.Email, removed.Email);
        Assert.Equal(active.Phone, removed.Phone);
        Assert.Equal(active.IsActive, removed.IsActive);
        Assert.Equal(12m, Assert.Single(await store.TeacherRatesAsync(ownerA.Id, a.Id, teacherId, default)).Price);
        Assert.False(await store.IsAllowedAsync(maria.Id, a.Id, null, default));
        Assert.False(await directory.AccountSignIns.AnyAsync(t => t.Id == ticket.Id));
        Assert.True(await directory.Users.AnyAsync(u => u.Id == maria.Id));
        Assert.False((await directory.Memberships.AsNoTracking().SingleAsync(m => m.AcademyId == a.Id &&
            m.UserId == maria.Id && m.Role == AcademyRoles.Teacher)).IsActive);
        Assert.Equal(TeacherAccessStatus.Disabled, Assert.Single(
            await store.UnlinkedTeacherAccountsAsync(ownerA.Id, a.Id, default), x => x.UserId == maria.Id).Access);
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() =>
            store.RemoveTeacherAccessAsync(ownerA.Id, a.Id, teacherId, active.Version, default));
        Assert.False(await store.RemoveTeacherAccessAsync(ownerA.Id, a.Id, teacherId, removed.Version, default));
        await Assert.ThrowsAsync<TeacherAccountException>(() =>
            store.LinkTeacherAccessAsync(ownerA.Id, a.Id, teacherId, removed.Version, "MARIA.GARCIA", default));
        await Assert.ThrowsAsync<TeacherAccountException>(() =>
            provision.AddTeacherAsync(ownerA.Id, a.Id, "maria.garcia", default));

        // Reuse a still-active unlinked account in the same academy, but never a retired login.
        await store.LinkTeacherAccessAsync(ownerA.Id, a.Id, teacherId, removed.Version, "ana.garcia", default);
        var relinked = await store.TeacherAsync(ownerA.Id, a.Id, teacherId, default);
        Assert.Equal("ana.garcia", relinked.AccountUserName);
        Assert.Equal(TeacherAccessStatus.PendingActivation, relinked.Access);
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() =>
            store.RemoveTeacherAccessAsync(ownerA.Id, a.Id, teacherId, removed.Version, default));
        // Two concurrent removals with the same preview can only commit once.
        async Task<bool> Remove()
        {
            try { return await store.RemoveTeacherAccessAsync(ownerA.Id, a.Id, teacherId, relinked.Version, default); }
            catch (DbUpdateConcurrencyException) { return false; }
        }
        Assert.Single(await Task.WhenAll(Remove(), Remove()), value => value);
        Assert.Equal(TeacherAccessStatus.None, (await store.TeacherAsync(ownerA.Id, a.Id, teacherId, default)).Access);
        Assert.False(await store.IsAllowedAsync(ana.Id, a.Id, null, default));

        await provision.AddTeacherAsync(ownerA.Id, a.Id, "sin.ficha", default);
        var orphan = Assert.Single(await store.UnlinkedTeacherAccountsAsync(ownerA.Id, a.Id, default), x => x.UserName == "sin.ficha");
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            store.RemoveUnlinkedTeacherAccessAsync(ownerB.Id, b.Id, orphan.UserId, default));
        Assert.True(await store.RemoveUnlinkedTeacherAccessAsync(ownerA.Id, a.Id, orphan.UserId, default));
        Assert.False(await store.RemoveUnlinkedTeacherAccessAsync(ownerA.Id, a.Id, orphan.UserId, default));
        Assert.False(await store.IsAllowedAsync(orphan.UserId, a.Id, null, default));

        // A mistaken unactivated email can be detached without deleting the teacher.
        var trialId = await store.CreateTeacherAsync(ownerA.Id, a.Id, "Profesor de prueba", "", "", true,
            "prueba@example.invalid", null, default);
        var trial = await store.TeacherAsync(ownerA.Id, a.Id, trialId, default);
        Assert.Equal(TeacherAccessStatus.PendingActivation, trial.Access);
        Assert.True(await store.RemoveTeacherAccessAsync(ownerA.Id, a.Id, trialId, trial.Version, default));
        Assert.Equal(TeacherAccessStatus.None, (await store.TeacherAsync(ownerA.Id, a.Id, trialId, default)).Access);
        Assert.True(await directory.Users.AnyAsync(x => x.Email == "prueba@example.invalid"));

        // Legacy email login and its other active academy/role survive local teacher revocation.
        var sharedId = await store.CreateTeacherAsync(ownerA.Id, a.Id, "Docente compartido", "", "", true,
            "b@example.invalid", null, default);
        var shared = await store.TeacherAsync(ownerA.Id, a.Id, sharedId, default);
        Assert.Equal("b@example.invalid", shared.AccountUserName);
        Assert.Equal(TeacherAccessStatus.Active, shared.Access);
        var sharedTicket = new AccountSignIn { Id = Guid.NewGuid(), UserId = ownerB.Id, ExpiresAt = DateTimeOffset.UtcNow.AddHours(1) };
        directory.AccountSignIns.Add(sharedTicket);
        await directory.SaveChangesAsync();
        Assert.True(await store.RemoveTeacherAccessAsync(ownerA.Id, a.Id, sharedId, shared.Version, default));
        Assert.False(await store.IsAllowedAsync(ownerB.Id, a.Id, AcademyRoles.ReadTeaching, default));
        Assert.True(await store.IsAllowedAsync(ownerB.Id, b.Id, AcademyRoles.ManageUsers, default));
        Assert.True(await directory.AccountSignIns.AnyAsync(x => x.Id == sharedTicket.Id));
        Assert.True(await users.CheckPasswordAsync(ownerB, password));
        await using var business = AcademyStore.ForTenant(directory, a.Id);
        Assert.Equal(2, await business.Audit.CountAsync(x => x.Action == "teacher.account_unlinked" && x.SubjectId == teacherId.ToString()));
        Assert.Single(await business.Audit.Where(x => x.Action == "teacher.access_revoked" && x.SubjectId == maria.Id).ToListAsync());
        Assert.Single(await business.Audit.Where(x => x.Action == "teacher.access_revoked" && x.SubjectId == ana.Id).ToListAsync());
        Assert.Single(await business.Audit.Where(x => x.Action == "teacher.access_revoked" && x.SubjectId == orphan.UserId).ToListAsync());
    }
}
