using Academy.Application.Academies;
using Academy.Domain.Academies;
using Academy.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Academy.Testing;
using Xunit;

namespace Academy.IntegrationTests;

public class TenantTests
{
    [Fact]
    public async Task DatabaseEnforcesTenantBoundariesAndCurrentMembership()
    {
        await using var container = new PostgresFixture();
        await container.StartAsync();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDbContextFactory<DirectoryDb>(o => o.UseNpgsql(container.ConnectionString));
        services.AddIdentityCore<ApplicationUser>().AddEntityFrameworkStores<DirectoryDb>();
        services.AddScoped<Provisioning>();
        await using var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<DirectoryDb>();
        await db.Database.MigrateAsync();
        await using var schema = AcademyStore.ForTenant(db, Guid.Empty);
        await schema.Database.MigrateAsync();

        var provision = scope.ServiceProvider.GetRequiredService<Provisioning>();
        var password = Guid.NewGuid().ToString("N") + "aA!";
        await provision.BootstrapAsync("a", "Centro A", "a@example.invalid", password, default);
        await provision.BootstrapAsync("a", "Centro A", "a@example.invalid", password, default);
        await provision.BootstrapAsync("b", "Centro B", "b@example.invalid", password, default);
        var a = await db.Organizations.SingleAsync(o => o.Slug == "a");
        var b = await db.Organizations.SingleAsync(o => o.Slug == "b");
        var ownerA = (await db.Memberships.SingleAsync(m => m.AcademyId == a.Id)).UserId;
        var ownerB = (await db.Memberships.SingleAsync(m => m.AcademyId == b.Id)).UserId;
        var access = new AcademyStore(provider.GetRequiredService<IDbContextFactory<DirectoryDb>>(), provider.GetRequiredService<IServiceScopeFactory>());
        await access.RegisterStudentAsync(ownerA, a.Id, "Ana", "Ejemplo", new DateOnly(2026, 9, 1), "Tutor sintético", default);
        var student = Assert.Single(await access.StudentsAsync(ownerA, a.Id, "EJEMPLO", default));
        Assert.Equal("Tutor sintético", Assert.Single(student.Guardians));
        var start = student.JoinedOn;
        var year = await access.AddAcademicYearAsync(ownerA, a.Id, "2026/27", start, start.AddYears(1), default);
        var next = await access.AddAcademicYearAsync(ownerA, a.Id, "2027/28", start.AddYears(1), start.AddYears(2), default);
        var school = Academy.Domain.Academic.LevelCategory.School;
        var level = await access.AddEducationLevelAsync(ownerA, a.Id, "Nivel 1", school, default);
        var higher = await access.AddEducationLevelAsync(ownerA, a.Id, "Nivel 2", school, default);
        var foreign = await access.AddEducationLevelAsync(ownerB, b.Id, "Otro", school, default);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            access.SetAcademicLevelAsync(ownerA, a.Id, student.Id, year, foreign, null, default));
        Assert.True(await access.SetAcademicLevelAsync(ownerA, a.Id, student.Id, year, level, null, default));
        Assert.True(await access.SetAcademicLevelAsync(ownerA, a.Id, student.Id, next, higher, null, default));
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() =>
            access.SetAcademicLevelAsync(ownerA, a.Id, student.Id, next, level, null, default));
        Assert.True(await access.SetAcademicLevelAsync(ownerA, a.Id, student.Id, next, level, higher, default));
        var academicCatalog = await access.AcademicCatalogAsync(ownerA, a.Id, default);
        Assert.Equal(2, academicCatalog.Years.Count);
        Assert.Contains(academicCatalog.Levels, item => item.Id == level);
        Assert.DoesNotContain(academicCatalog.Levels, item => item.Id == foreign);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => access.AcademicCatalogAsync(ownerB, a.Id, default));
        var history = await access.AcademicHistoryAsync(ownerA, a.Id, student.Id, default);
        Assert.Collection(history.Records,
            item => { Assert.Equal(next, item.YearId); Assert.Equal(level, item.LevelId); },
            item => { Assert.Equal(year, item.YearId); Assert.Equal(level, item.LevelId); });
        var profile = await access.StudentAsync(ownerA, a.Id, student.Id, default);
        Assert.Equal(student.Id, profile.Id);
        Assert.Equal(student.Version, profile.Version);
        Assert.Equal("Tutor sintético", Assert.Single(profile.Guardians));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => access.StudentAsync(ownerB, a.Id, student.Id, default));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => access.StudentAsync(ownerB, b.Id, student.Id, default));

        await access.RenameStudentAsync(ownerA, a.Id, student.Id, student.Version, "Ana María", "Ejemplo", default);
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() =>
            access.EndStudentAsync(ownerA, a.Id, student.Id, student.Version, student.JoinedOn, default));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            access.RenameStudentAsync(ownerB, b.Id, student.Id, student.Version, "Otro", "Nombre", default));
        var renamed = Assert.Single(await access.StudentsAsync(ownerA, a.Id, "maría", default));
        var left = renamed.JoinedOn.AddMonths(1);
        await access.EndStudentAsync(ownerA, a.Id, renamed.Id, renamed.Version, left, default);
        var ended = Assert.Single(await access.StudentsAsync(ownerA, a.Id, "maría", default));
        Assert.Equal(left, ended.LeftOn);
        Assert.Equal("Tutor sintético", Assert.Single(ended.Guardians));
        await access.RegisterStudentAsync(ownerA, a.Id, "Luis", "Ejemplo", student.JoinedOn, "", default);
        await access.RegisterStudentAsync(ownerB, b.Id, "Eva", "Ejemplo", student.JoinedOn, "Tutor de B", default);
        var sibling = Assert.Single(await access.StudentsAsync(ownerA, a.Id, "Luis", default));
        var option = Assert.Single(await access.AvailableGuardiansAsync(ownerA, a.Id, sibling.Id, default));
        Assert.Equal("Tutor sintético", option.Name);
        Assert.Equal("Ana María Ejemplo", Assert.Single(option.Students));
        var other = Assert.Single(await access.StudentsAsync(ownerB, b.Id, "", default));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            access.LinkGuardianAsync(ownerB, b.Id, other.Id, option.Id, default));
        await Task.WhenAll(
            access.LinkGuardianAsync(ownerA, a.Id, sibling.Id, option.Id, default),
            access.LinkGuardianAsync(ownerA, a.Id, sibling.Id, option.Id, default));
        var linked = Assert.Single(await access.StudentsAsync(ownerA, a.Id, "Luis", default));
        Assert.Equal("Tutor sintético", Assert.Single(linked.Guardians));
        var contacts = await access.StudentContactsAsync(ownerA, a.Id, linked.Id, default);
        var shared = Assert.Single(contacts.Guardians);
        await Assert.ThrowsAsync<ArgumentException>(() => access.UpdateGuardianContactAsync(ownerA, a.Id, linked.Id,
            shared.Id, shared.Version, shared.Name, "tutor@example.invalid", "gfgfd", default));
        await Assert.ThrowsAsync<ArgumentException>(() => access.UpdateStudentContactAsync(ownerA, a.Id, linked.Id,
            contacts.Student.Version, "alumno@example.invalid", "abc123456789", default));
        Assert.Equal(shared.Phone, Assert.Single((await access.StudentContactsAsync(ownerA, a.Id, linked.Id, default)).Guardians).Phone);
        await access.UpdateGuardianContactAsync(ownerA, a.Id, linked.Id, shared.Id, shared.Version, shared.Name,
            "tutor@example.invalid", "000000000", default);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            access.UpdateGuardianContactAsync(ownerB, b.Id, other.Id, shared.Id, shared.Version, shared.Name, "", "", default));
        Assert.Equal("tutor@example.invalid", Assert.Single((await access.StudentContactsAsync(ownerA, a.Id, student.Id, default)).Guardians).Email);
        await access.UpdateStudentContactAsync(ownerA, a.Id, linked.Id, contacts.Student.Version, "alumno@example.invalid", "", default);
        Assert.Equal("alumno@example.invalid", (await access.StudentContactsAsync(ownerA, a.Id, linked.Id, default)).Student.Email);
        Assert.Empty(await access.AvailableGuardiansAsync(ownerA, a.Id, sibling.Id, default));
        Assert.Empty(await access.StudentsAsync(ownerB, b.Id, "Ana María", default));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => access.RegisterStudentAsync(ownerA, b.Id,
            "Ana", "Ejemplo", new DateOnly(2026, 9, 1), "", default));
        await Assert.ThrowsAsync<ArgumentException>(() => access.SaveTeacherAsync(ownerA, a.Id, null, 0,
            "Profesor teléfono inválido", "docente@example.invalid", "gfgfd", true, "", default));
        await access.SaveTeacherAsync(ownerA, a.Id, null, 0, "Profesor sintético", "docente@example.invalid",
            "", true, "", default);
        var teacher = Assert.Single(await access.TeachersAsync(ownerA, a.Id, "sintético", default));
        Assert.Equal(TeacherAccessStatus.None, teacher.Access);
        Assert.Empty(await access.TeachersAsync(ownerB, b.Id, "", default));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            access.TeacherRatesAsync(ownerB, b.Id, teacher.Id, default));
        await Assert.ThrowsAsync<TeacherAccountException>(() =>
            access.SaveTeacherAsync(ownerA, a.Id, teacher.Id, teacher.Version, teacher.Name, "", "",
                true, "correo invalido", default));
        var effective = new DateOnly(2026, 9, 1);
        await Assert.ThrowsAsync<ArgumentException>(() =>
            access.CreateTeacherAsync(ownerA, a.Id, "Alta inválida", "", "", true, "alta-invalida@example.invalid",
                new TeacherRateRow(-1m, effective, null), default));
        Assert.Empty(await access.TeachersAsync(ownerA, a.Id, "Alta inválida", default));
        Assert.False(await db.Users.AnyAsync(u => u.Email == "alta-invalida@example.invalid"));

        var linkedTeacher = await access.CreateTeacherAsync(ownerA, a.Id, "Cuenta de otra academia", "", "",
            true, "b@example.invalid", null, default);
        Assert.Equal(TeacherAccessStatus.Active, (await access.TeacherAsync(ownerA, a.Id, linkedTeacher, default)).Access);
        Assert.True(await db.Memberships.AnyAsync(m => m.AcademyId == a.Id && m.UserId == ownerB
            && m.Role == AcademyRoles.Teacher && m.IsActive));
        Assert.Equal(1, await db.Users.CountAsync(u => u.Email == "b@example.invalid"));
        await Assert.ThrowsAsync<TeacherAccountException>(() =>
            access.CreateTeacherAsync(ownerA, a.Id, "Ficha duplicada", "", "", true, "b@example.invalid", null, default));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            access.TeacherAsync(ownerB, b.Id, teacher.Id, default));
        Assert.True(await access.AddTeacherRateAsync(ownerA, a.Id, teacher.Id, 10.25m, effective, null, default));
        Assert.True(await access.AddTeacherRateAsync(ownerA, a.Id, teacher.Id, 11m, effective.AddMonths(1), null, default));
        Assert.False(await access.AddTeacherRateAsync(ownerA, a.Id, teacher.Id, 11m, effective.AddMonths(1), null, default));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            access.AddTeacherRateAsync(ownerA, a.Id, teacher.Id, 7m, effective.AddDays(1), effective.AddMonths(1), default));
        var rates = await access.TeacherRatesAsync(ownerA, a.Id, teacher.Id, default);
        Assert.Equal(2, rates.Count);
        Assert.Equal(10.25m, rates[1].Price);
        Assert.Equal(effective.AddMonths(1), rates[1].To);
        var rateHistory = await access.TeacherRateHistoryAsync(ownerA, a.Id, teacher.Id, default);
        Assert.Equal(rates, rateHistory.Rates);
        Assert.Equal(TeacherRateStatus.Scheduled, rates[1].StatusOn(effective.AddDays(-1)));
        Assert.Equal(TeacherRateStatus.Current, rates[1].StatusOn(effective));
        Assert.Equal(TeacherRateStatus.Current, rates[1].StatusOn(effective.AddMonths(1).AddDays(-1)));
        Assert.Equal(TeacherRateStatus.Ended, rates[1].StatusOn(effective.AddMonths(1)));
        Assert.Equal(TeacherRateStatus.Scheduled, rates[0].StatusOn(effective));
        Assert.Equal(TeacherRateStatus.Current, rates[0].StatusOn(effective.AddMonths(1)));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            access.TeacherRateHistoryAsync(ownerB, b.Id, teacher.Id, default));
        await access.AddSubjectAsync(ownerA, a.Id, "Matemáticas", default);
        await Assert.ThrowsAsync<DbUpdateException>(() =>
            access.AddSubjectAsync(ownerA, a.Id, " matemáticas ", default));
        var service = await access.AddServiceAsync(ownerA, a.Id, "Servicio sintético", "", default);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            access.AddServiceRateAsync(ownerB, b.Id, service, 12m, effective, null, default));
        Assert.Empty(await access.ServiceRatesAsync(ownerA, a.Id, service, default));
        Assert.True(await access.AddServiceRateAsync(ownerA, a.Id, service, 12m, effective, null, default));
        Assert.True(await access.AddServiceRateAsync(ownerA, a.Id, service, 13m, effective.AddMonths(1), null, default));
        await Assert.ThrowsAsync<CatalogRateException>(() =>
            access.AddServiceRateAsync(ownerA, a.Id, service, 1m, effective.AddDays(1), effective.AddMonths(1), default));
        var serviceRates = await access.ServiceRatesAsync(ownerA, a.Id, service, default);
        Assert.Equal(2, serviceRates.Count);
        Assert.Equal(12m, serviceRates[1].Price);
        Assert.Equal(effective.AddMonths(1), serviceRates[1].To);
        var rateService = await access.AddServiceAsync(ownerA, a.Id, "Tarifas aisladas", "", default);
        await access.AddServiceRateAsync(ownerA, a.Id, rateService, 4.5m, effective, null, default);
        var originalRate = Assert.Single(await access.ServiceRatesAsync(ownerA, a.Id, rateService, default));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => access.ArchiveServiceRateAsync(ownerB, b.Id,
            rateService, originalRate.Id, originalRate.Version, default));
        Assert.True(await access.UpdateServiceRateAsync(ownerA, a.Id, rateService,
            originalRate.Id, originalRate.Version, 5m, effective, null, default));
        var revisions = await access.ServiceRatesAsync(ownerA, a.Id, rateService, default);
        Assert.Equal(4.5m, Assert.Single(revisions, r => r.Archived).Price);
        var correctedRate = Assert.Single(revisions, r => !r.Archived);
        Assert.Equal(5m, correctedRate.Price);
        await access.ArchiveServiceRateAsync(ownerA, a.Id, rateService, correctedRate.Id, correctedRate.Version, default);
        Assert.All(await access.ServiceRatesAsync(ownerA, a.Id, rateService, default), r => Assert.True(r.Archived));
        Assert.True(await access.AddServiceRateAsync(ownerA, a.Id, rateService, 6m, effective, null, default));
        Assert.Empty((await access.CatalogAsync(ownerB, b.Id, default)).Services);
        var entries = await access.CatalogAsync(ownerA, a.Id, default);
        var subjectEntry = Assert.Single(entries.Subjects);
        var serviceEntry = Assert.Single(entries.Services, item => item.Id == service);
        var levelEntry = Assert.Single(entries.Levels, x => x.Id == level);
        var science = await access.AddSubjectAsync(ownerA, a.Id, "Ciencias", default);
        await access.AddGroupAsync(ownerA, a.Id, "Grupo mixto", service, [subjectEntry.Id, science], [level, higher], default);
        await access.AddClassroomAsync(ownerA, a.Id, "Aula de prueba", 12, default);
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            access.AddClassroomAsync(ownerA, a.Id, "Aula no válida", 0, default));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            access.AddGroupAsync(ownerA, a.Id, "Grupo ajeno", service, [], [foreign], default));
        var groups = await access.GroupsAsync(ownerA, a.Id, default);
        Assert.Equal(new[] { "Ciencias", "Matemáticas" }, Assert.Single(groups.Groups).Subjects);
        Assert.Equal(new[] { "Nivel 1", "Nivel 2" }, Assert.Single(groups.Groups).Levels);
        Assert.Equal(12, Assert.Single(groups.Rooms).Capacity);
        var roomId = Assert.Single(groups.Rooms).Id;
        var groupId = Assert.Single(groups.Groups).Id;
        var monday = new DateOnly(2026, 9, 7);
        var slot = new ScheduleInput(groupId, teacher.Id, roomId, DayOfWeek.Monday,
            new TimeOnly(16, 0), new TimeOnly(17, 0), 12, monday, monday.AddDays(28));
        await access.AddScheduleAsync(ownerA, a.Id, slot, default);
        await Assert.ThrowsAsync<ArgumentException>(() =>
            access.AddScheduleAsync(ownerA, a.Id, slot with { Capacity = 13 }, default));
        var lecturerConflict = await Assert.ThrowsAsync<ScheduleConflictException>(() =>
            access.AddScheduleAsync(ownerA, a.Id, slot with { RoomId = null, Start = new TimeOnly(16, 30) }, default));
        Assert.True(lecturerConflict.TeacherConflict);
        await access.SaveTeacherAsync(ownerA, a.Id, null, 0, "Segunda docente", "", "", true, "", default);
        var secondTeacher = Assert.Single(await access.TeachersAsync(ownerA, a.Id, "Segunda", default));
        var roomConflict = await Assert.ThrowsAsync<ScheduleConflictException>(() =>
            access.AddScheduleAsync(ownerA, a.Id, slot with { TeacherId = secondTeacher.Id }, default));
        Assert.False(roomConflict.TeacherConflict);
        await Assert.ThrowsAsync<ArgumentException>(() => access.AddScheduleAsync(ownerB, b.Id, slot, default));
        await access.AddScheduleAsync(ownerA, a.Id, slot with { Start = slot.End, End = new TimeOnly(18, 0) }, default);
        await access.AddScheduleAsync(ownerA, a.Id, slot with { From = monday.AddDays(28), To = null }, default);
        Assert.Equal(3, (await access.SchedulesAsync(ownerA, a.Id, default)).Schedules.Count);
        Assert.Empty((await access.SchedulesAsync(ownerB, b.Id, default)).Schedules);
        var future = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(14);
        var originalDraft = slot with { Day = DayOfWeek.Tuesday, From = future, To = null };
        var originalId = await access.AddScheduleAsync(ownerA, a.Id, originalDraft, default);
        var original = Assert.Single((await access.SchedulesAsync(ownerA, a.Id, default)).Schedules, x => x.Id == originalId);
        var replacement = originalDraft with { From = future.AddDays(14), Start = new TimeOnly(18, 0), End = new TimeOnly(19, 0) };
        await access.AddScheduleAsync(ownerA, a.Id, replacement with { TeacherId = secondTeacher.Id }, default);
        await Assert.ThrowsAsync<ScheduleConflictException>(() =>
            access.ChangeScheduleAsync(ownerA, a.Id, originalId, original.Version, replacement, default));
        Assert.Null(Assert.Single((await access.SchedulesAsync(ownerA, a.Id, default)).Schedules, x => x.Id == originalId).To);
        var replacementId = await access.ChangeScheduleAsync(ownerA, a.Id, originalId, original.Version,
            replacement with { RoomId = null }, default);
        var revised = (await access.SchedulesAsync(ownerA, a.Id, default)).Schedules;
        var retainedSlot = Assert.Single(revised, x => x.Id == originalId);
        Assert.Equal(originalDraft.Start, retainedSlot.Start);
        Assert.Equal(replacement.From, retainedSlot.To);
        Assert.Equal(replacement.Start, Assert.Single(revised, x => x.Id == replacementId).Start);
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() =>
            access.ChangeScheduleAsync(ownerA, a.Id, originalId, original.Version, replacement, default));
        var groupRow = Assert.Single(groups.Groups);
        var roomRow = Assert.Single(groups.Rooms);
        await Assert.ThrowsAsync<ClassroomCapacityException>(() =>
            access.UpdateClassroomAsync(ownerA, a.Id, roomId, roomRow.Version, roomRow.Name, 11, true, default));
        Assert.True(await access.UpdateClassroomAsync(ownerA, a.Id, roomId, roomRow.Version, "Aula ampliada", 14, true, default));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            access.UpdateClassroomAsync(ownerB, b.Id, roomId, roomRow.Version, "Aula ajena", 14, true, default));
        Assert.True(await access.UpdateGroupAsync(ownerA, a.Id, groupId, groupRow.Version, groupRow.Name, service,
            [science], [level, higher], true, default));
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() =>
            access.UpdateGroupAsync(ownerA, a.Id, groupId, groupRow.Version, "Edición antigua", service,
                [science], [level, higher], true, default));
        var retainedGroup = Assert.Single((await access.GroupsAsync(ownerA, a.Id, default)).Groups);
        Assert.Equal("Ciencias", Assert.Single(retainedGroup.Subjects));
        Assert.All((await access.SchedulesAsync(ownerA, a.Id, default)).Schedules,
            entry => Assert.Equal(entry.Id == replacementId ? null : "Aula ampliada", entry.Room));
        var otherGroupId = await access.AddGroupAsync(ownerA, a.Id, "Otro grupo", service, [], [], default);
        var competing = await access.AddScheduleAsync(ownerA, a.Id,
            slot with { GroupId = otherGroupId, TeacherId = secondTeacher.Id, RoomId = null, Capacity = 1 }, default);
        var bookedSlot = Assert.Single((await access.SchedulesAsync(ownerA, a.Id, default)).Schedules,
            x => x.GroupId == groupId && x.Day == DayOfWeek.Monday && x.From == monday && x.Start == slot.Start);
        await access.RegisterEnrollmentAsync(ownerA, a.Id, linked.Id, groupId, monday, monday.AddDays(28), [bookedSlot.Id], default);
        await Assert.ThrowsAsync<EnrollmentValidationException>(() =>
            access.RegisterEnrollmentAsync(ownerA, a.Id, linked.Id, groupId, monday, monday.AddDays(28), [bookedSlot.Id], default));
        await Assert.ThrowsAsync<EnrollmentValidationException>(() =>
            access.RegisterEnrollmentAsync(ownerA, a.Id, linked.Id, otherGroupId, monday, monday.AddDays(28), [competing], default));
        await Assert.ThrowsAsync<EnrollmentValidationException>(() =>
            access.RegisterEnrollmentAsync(ownerB, b.Id, linked.Id, groupId, monday, monday.AddDays(28), [bookedSlot.Id], default));

        var limited = await access.AddScheduleAsync(ownerA, a.Id,
            slot with { GroupId = otherGroupId, Day = DayOfWeek.Wednesday, RoomId = null, Capacity = 1, From = future, To = null }, default);
        await access.RegisterStudentAsync(ownerA, a.Id, "Ada", "Ejemplo", monday, "", default);
        await access.RegisterStudentAsync(ownerA, a.Id, "Bruno", "Ejemplo", monday, "", default);
        var ada = Assert.Single(await access.StudentsAsync(ownerA, a.Id, "Ada", default));
        var bruno = Assert.Single(await access.StudentsAsync(ownerA, a.Id, "Bruno", default));
        async Task<bool> Book(Guid studentId)
        {
            try
            {
                await access.RegisterEnrollmentAsync(ownerA, a.Id, studentId, otherGroupId, future, null, [limited], default);
                return true;
            }
            catch (Exception ex) when (ex is EnrollmentValidationException ||
                ex is Npgsql.PostgresException { SqlState: "40001" } ||
                ex.InnerException is Npgsql.PostgresException { SqlState: "40001" })
            {
                return false;
            }
        }
        Assert.Single(await Task.WhenAll(Book(ada.Id), Book(bruno.Id)), success => success);
        Assert.Equal(2, (await access.EnrollmentsAsync(ownerA, a.Id, default)).Enrollments.Count);
        Assert.Empty((await access.EnrollmentsAsync(ownerB, b.Id, default)).Enrollments);
        var newSlot = await access.AddScheduleAsync(ownerA, a.Id,
            slot with { Day = DayOfWeek.Thursday, RoomId = null, Capacity = 1, From = future, To = null }, default);
        var independent = await access.AddScheduleAsync(ownerA, a.Id,
            slot with { GroupId = otherGroupId, Day = DayOfWeek.Friday, RoomId = null, From = future, To = null }, default);
        var newEnrollment = await access.RegisterEnrollmentAsync(ownerA, a.Id, linked.Id, groupId, replacement.From,
            null, [replacementId], default);
        await access.RegisterEnrollmentAsync(ownerA, a.Id, linked.Id, otherGroupId, replacement.From, null, [independent], default);
        var pendingChange = Assert.Single((await access.EnrollmentsAsync(ownerA, a.Id, default)).Enrollments, x => x.Id == newEnrollment);
        var changeDate = replacement.From.AddDays(14);
        Assert.True(await access.ChangeEnrollmentSlotsAsync(ownerA, a.Id, newEnrollment, pendingChange.Version,
            changeDate, [newSlot], default));
        var changed = Assert.Single((await access.EnrollmentsAsync(ownerA, a.Id, default)).Enrollments, x => x.Id == newEnrollment);
        Assert.Equal(changeDate, Assert.Single(changed.Slots, x => x.Id == replacementId).To);
        Assert.Equal(changeDate, Assert.Single(changed.Slots, x => x.Id == newSlot).From);
        var endDate = changeDate.AddDays(14);
        Assert.True(await access.EndEnrollmentAsync(ownerA, a.Id, newEnrollment, changed.Version, endDate, default));
        var closed = Assert.Single((await access.EnrollmentsAsync(ownerA, a.Id, default)).Enrollments, x => x.Id == newEnrollment);
        Assert.Equal(endDate, closed.To);
        Assert.Equal(endDate, Assert.Single(closed.Slots, x => x.Id == newSlot).To);
        var futureEnrollment = await access.RegisterEnrollmentAsync(ownerA, a.Id, ada.Id, groupId, endDate, null, [newSlot], default);
        var futureRow = Assert.Single((await access.EnrollmentsAsync(ownerA, a.Id, default)).Enrollments, x => x.Id == futureEnrollment);
        await access.EndEnrollmentAsync(ownerA, a.Id, futureEnrollment, futureRow.Version, endDate, default);
        Assert.True(Assert.Single((await access.EnrollmentsAsync(ownerA, a.Id, default)).Enrollments,
            x => x.Id == futureEnrollment).Cancelled);
        await access.RegisterEnrollmentAsync(ownerA, a.Id, ada.Id, groupId, endDate, null, [newSlot], default);

        var holiday = await access.AddCalendarClosureAsync(ownerA, a.Id, monday, monday,
            Academy.Domain.Academic.CalendarExceptionType.Holiday, "Festivo sintético", default);
        var week = await access.CalendarWeekAsync(ownerA, a.Id, monday.AddDays(2), groupId, null, null, linked.Id, default);
        Assert.Equal(monday, week.Monday);
        Assert.Equal(bookedSlot.Id, Assert.Single(week.Days[0].Classes).ScheduleId);
        Assert.Equal(1, Assert.Single(week.Days[0].Classes).Enrolled);
        Assert.Equal(holiday, Assert.Single(week.Days[0].Closures).Id);
        Assert.Empty(week.Days[1].Closures);
        var runs = await Task.WhenAll(access.GenerateSessionsAsync(ownerA, a.Id, monday, default),
            access.GenerateSessionsAsync(ownerA, a.Id, monday.AddDays(10), default));
        Assert.Single(runs, x => x.Sessions > 0);
        var month = await access.SessionsAsync(ownerA, a.Id, monday, default);
        Assert.Equal(runs.Sum(x => x.Sessions), month.Sessions.Count);
        Assert.Equal(runs.Sum(x => x.Participants), month.Sessions.Sum(x => x.Participants));
        var cancelledSession = Assert.Single(month.Sessions, x => x.Date == monday &&
            x.Group == "Grupo mixto" && x.LocalStart.Hour == 16);
        Assert.Equal(Academy.Domain.Academic.ClassSessionStatus.Cancelled, cancelledSession.Status);
        Assert.False(cancelledSession.Billable);
        Assert.Null(cancelledSession.TeacherPayable);
        Assert.Equal(0, cancelledSession.Participants);
        var regularSession = Assert.Single(month.Sessions, x => x.Date == monday.AddDays(7) &&
            x.Group == "Grupo mixto" && x.LocalStart.Hour == 16);
        Assert.True(regularSession.Billable);
        Assert.Equal(1, regularSession.Participants);
        Assert.Empty((await access.SessionsAsync(ownerB, b.Id, monday, default)).Sessions);
        await using (var tenantSessions = AcademyStore.ForTenant(db, a.Id))
        {
            var stored = await tenantSessions.Set<Academy.Domain.Academic.ClassSession>()
                .SingleAsync(x => x.ClassScheduleId == bookedSlot.Id && x.OriginDate == monday.AddDays(7));
            Assert.Equal(new DateTime(2026, 9, 14, 14, 0, 0, DateTimeKind.Utc), stored.StartsAt);
        }
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => access.CancelCalendarClosureAsync(ownerB, b.Id, holiday, default));
        Assert.True(await access.CancelCalendarClosureAsync(ownerA, a.Id, holiday, default));
        var reopened = await access.CalendarWeekAsync(ownerA, a.Id, monday, groupId, null, null, linked.Id, default);
        Assert.True(Assert.Single(reopened.Closures).Cancelled);
        Assert.Empty(reopened.Days[0].Closures);
        Assert.Equal(0, (await access.GenerateSessionsAsync(ownerA, a.Id, monday, default)).Sessions);
        var bookedEnrollment = Assert.Single((await access.EnrollmentsAsync(ownerA, a.Id, default)).Enrollments,
            row => row.GroupId == groupId && row.From == monday);
        Assert.True(await access.AddEnrollmentRateAsync(ownerA, a.Id, bookedEnrollment.Id, 9.005m,
            monday.AddDays(7), monday.AddDays(14), "Tarifa sintética", default));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            access.AddEnrollmentRateAsync(ownerB, b.Id, bookedEnrollment.Id, 5m, monday, monday.AddDays(1), "Ajena", default));
        var preview = await access.PreviewBillingAsync(ownerA, a.Id, monday, default);
        var studentPreview = Assert.Single(preview.Students, x => x.StudentId == linked.Id);
        Assert.Equal(33.01m, studentPreview.Total);
        Assert.Equal(new[] { 9.005m, 12m, 12m }, studentPreview.Lines.Select(x => x.HourlyRate!.Value));
        Assert.Equal(PreviewRateSource.Enrollment, studentPreview.Lines[0].Source);
        Assert.DoesNotContain(studentPreview.Lines, x => x.Date == monday);
        Assert.Empty((await access.PreviewBillingAsync(ownerB, b.Id, monday, default)).Students);
        var draftRuns = await Task.WhenAll(access.GenerateMonthlyDraftsAsync(ownerA, a.Id, monday, default),
            access.GenerateMonthlyDraftsAsync(ownerA, a.Id, monday.AddDays(10), default));
        Assert.All(draftRuns, run => Assert.Equal(1, run.Ready));
        var storedDraft = Assert.Single((await access.PreviewBillingAsync(ownerA, a.Id, monday, default)).Drafts);
        Assert.Equal(33.01m, storedDraft.Total);
        Assert.False(storedDraft.RequiresReview);
        Assert.True(storedDraft.Ready);
        Assert.Empty((await access.PreviewBillingAsync(ownerB, b.Id, monday, default)).Drafts);
        await using (var tenantDrafts = AcademyStore.ForTenant(db, a.Id))
        {
            var storedLines = await tenantDrafts.Set<Academy.Domain.Billing.ChargeLine>().ToListAsync();
            Assert.Equal(3, storedLines.Count);
            var customLine = Assert.Single(storedLines, line => line.HourlyRate == 9.005m);
            Assert.Equal(9.01m, customLine.Amount);
        }

        var missingService = await access.AddServiceAsync(ownerA, a.Id, "Sin tarifa", "", default);
        var missingGroup = await access.AddGroupAsync(ownerA, a.Id, "Servicio sin tarifa", missingService, [], [], default);
        var missingSlot = await access.AddScheduleAsync(ownerA, a.Id,
            slot with { GroupId = missingGroup, Day = DayOfWeek.Saturday, RoomId = null, Start = new TimeOnly(11, 0), End = new TimeOnly(12, 30) }, default);
        await access.RegisterEnrollmentAsync(ownerA, a.Id, linked.Id, missingGroup, monday, monday.AddDays(28), [missingSlot], default);
        await access.GenerateSessionsAsync(ownerA, a.Id, monday, default);
        var afterEnrollment = await access.PreviewBillingAsync(ownerA, a.Id, monday, default);
        var missing = Assert.Single(afterEnrollment.Students, x => x.StudentId == linked.Id);
        Assert.Null(missing.Total);
        Assert.Contains(missing.Lines, x => x.Source == PreviewRateSource.Missing && x.Minutes == 90 && x.Amount == null);
        var outdated = Assert.Single(afterEnrollment.Drafts);
        Assert.True(outdated.Outdated);
        Assert.False(outdated.Ready);
        var dueDate = preview.Today.AddDays(10);
        var staleIssue = await access.IssueMonthlyDraftsAsync(ownerA, a.Id, monday, dueDate,
            [new(storedDraft.Id, storedDraft.Version)], default);
        Assert.Equal(0, staleIssue.Issued);
        Assert.Equal(1, staleIssue.RequiresReview);
        var flagged = await access.GenerateMonthlyDraftsAsync(ownerA, a.Id, monday, default);
        Assert.Equal(1, flagged.RequiresReview);
        var review = Assert.Single((await access.PreviewBillingAsync(ownerA, a.Id, monday, default)).Drafts);
        Assert.True(review.RequiresReview);
        Assert.Null(review.Total);
        await access.AddServiceRateAsync(ownerA, a.Id, missingService, 4m, effective, null, default);
        await access.GenerateMonthlyDraftsAsync(ownerA, a.Id, monday, default);
        var currentDraft = Assert.Single((await access.PreviewBillingAsync(ownerA, a.Id, monday, default)).Drafts);
        Assert.Equal(51.01m, currentDraft.Total);
        Assert.True(currentDraft.Ready);
        Assert.NotEqual(storedDraft.Version, currentDraft.Version);
        var approvals = new[] { new DraftForIssue(currentDraft.Id, currentDraft.Version) };
        await Assert.ThrowsAsync<ChargeDueDateException>(() =>
            access.IssueMonthlyDraftsAsync(ownerA, a.Id, monday, preview.Today.AddDays(-1), approvals, default));
        Assert.Equal(0, (await access.IssueMonthlyDraftsAsync(ownerB, b.Id, monday, dueDate, approvals, default)).Issued);
        var issuedRuns = await Task.WhenAll(access.IssueMonthlyDraftsAsync(ownerA, a.Id, monday, dueDate, approvals, default),
            access.IssueMonthlyDraftsAsync(ownerA, a.Id, monday, dueDate.AddDays(1), approvals, default));
        Assert.Equal(1, issuedRuns.Sum(x => x.Issued));
        Assert.Equal(1, issuedRuns.Sum(x => x.AlreadyIssued));
        var emitted = Assert.Single((await access.PreviewBillingAsync(ownerA, a.Id, monday, default)).Issued);
        Assert.Equal(51.01m, emitted.Total);
        Assert.Equal(preview.Today, emitted.IssuedOn);
        Assert.Equal(Assert.Single(issuedRuns, x => x.Issued == 1).DueDate, emitted.DueOn);
        await access.AddEnrollmentRateAsync(ownerA, a.Id, bookedEnrollment.Id, 20m, monday.AddDays(14),
            monday.AddDays(28), "Cambio posterior", default);
        await access.GenerateMonthlyDraftsAsync(ownerA, a.Id, monday, default);
        var retainedCharge = await access.PreviewBillingAsync(ownerA, a.Id, monday, default);
        Assert.Empty(retainedCharge.Drafts);
        Assert.Equal(51.01m, Assert.Single(retainedCharge.Issued).Total);
        Assert.Equal(67.01m, Assert.Single(retainedCharge.Students, x => x.StudentId == linked.Id).Total);
        var adjustmentId = Guid.NewGuid();
        var repeatedAdjustment = await Task.WhenAll(
            access.AddChargeAdjustmentAsync(ownerA, a.Id, currentDraft.Id, adjustmentId, 5m, "Cargo adicional", default),
            access.AddChargeAdjustmentAsync(ownerA, a.Id, currentDraft.Id, adjustmentId, 5m, "Cargo adicional", default));
        Assert.Single(repeatedAdjustment, x => x);
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() =>
            access.AddChargeAdjustmentAsync(ownerA, a.Id, currentDraft.Id, adjustmentId, 6m, "Cargo adicional", default));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            access.AddChargeAdjustmentAsync(ownerB, b.Id, currentDraft.Id, Guid.NewGuid(), 1m, "Ajeno", default));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            access.AddChargeAdjustmentAsync(ownerA, a.Id, currentDraft.Id, Guid.NewGuid(), 0.001m, "Inválido", default));
        Assert.True(await access.AddChargeAdjustmentAsync(ownerA, a.Id, currentDraft.Id, Guid.NewGuid(), -6m, "Corrección", default));

        async Task<bool> ReduceCharge()
        {
            try
            {
                return await access.AddChargeAdjustmentAsync(ownerA, a.Id, currentDraft.Id, Guid.NewGuid(), -40m, "Reducción", default);
            }
            catch (ChargeCreditPendingException)
            {
                return false;
            }
        }
        Assert.Single(await Task.WhenAll(ReduceCharge(), ReduceCharge()), x => x);
        var adjusted = await access.ChargeAdjustmentsAsync(ownerA, a.Id, currentDraft.Id, default);
        Assert.Equal(51.01m, adjusted.Original);
        Assert.Equal(10.01m, adjusted.Adjusted);
        Assert.Equal(3, adjusted.Adjustments.Count);
        await access.GenerateMonthlyDraftsAsync(ownerA, a.Id, monday, default);
        var kept = Assert.Single((await access.PreviewBillingAsync(ownerA, a.Id, monday, default)).Issued);
        Assert.Equal(51.01m, kept.Total);
        Assert.Equal(10.01m, kept.AdjustedTotal);
        var bankTransfer = Academy.Domain.Billing.PaymentMethod.BankTransfer;
        var paymentDate = preview.Today;
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            access.RecordFullPaymentAsync(ownerB, b.Id, currentDraft.Id, Guid.NewGuid(), bankTransfer, paymentDate, 10.01m, default));
        await Assert.ThrowsAsync<ChargePaymentDateException>(() =>
            access.RecordFullPaymentAsync(ownerA, a.Id, currentDraft.Id, Guid.NewGuid(), bankTransfer,
                paymentDate.AddDays(-1), 10.01m, default));
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() =>
            access.RecordFullPaymentAsync(ownerA, a.Id, currentDraft.Id, Guid.NewGuid(), bankTransfer, paymentDate, 5m, default));

        async Task<(Guid Operation, bool Posted)> TryPayment()
        {
            var operation = Guid.NewGuid();
            try
            {
                return (operation, await access.RecordFullPaymentAsync(ownerA, a.Id, currentDraft.Id, operation,
                    bankTransfer, paymentDate, 10.01m, default));
            }
            catch (DbUpdateConcurrencyException)
            {
                return (operation, false);
            }
        }
        var winningPayment = Assert.Single(await Task.WhenAll(TryPayment(), TryPayment()), attempt => attempt.Posted);
        Assert.False(await access.RecordFullPaymentAsync(ownerA, a.Id, currentDraft.Id, winningPayment.Operation,
            bankTransfer, paymentDate, 10.01m, default));
        var paidCharge = await access.ChargePaymentsAsync(ownerA, a.Id, currentDraft.Id, default);
        Assert.Equal(0m, paidCharge.Balance);
        Assert.Equal(10.01m, Assert.Single(paidCharge.Payments).Amount);
        Assert.Equal(bankTransfer, Assert.Single(paidCharge.Payments).Method);
        var paidPreview = Assert.Single((await access.PreviewBillingAsync(ownerA, a.Id, monday, default)).Issued);
        Assert.Equal(10.01m, paidPreview.Paid);
        Assert.Equal(0m, paidPreview.Balance);
        var usedRate = Assert.Single(await access.ServiceRatesAsync(ownerA, a.Id, service, default), r => r.Used);
        await Assert.ThrowsAsync<CatalogRateException>(() => access.UpdateServiceRateAsync(ownerA, a.Id,
            service, usedRate.Id, usedRate.Version, 99m, usedRate.From, usedRate.To, default));
        await Assert.ThrowsAsync<CatalogRateException>(() => access.ArchiveServiceRateAsync(ownerA, a.Id,
            service, usedRate.Id, usedRate.Version, default));
        var annual = await access.AnnualBillingAsync(ownerA, a.Id, monday, default);
        var annualCharge = Assert.Single(annual.Charges, charge => charge.Id == currentDraft.Id);
        Assert.Equal(10.01m, annualCharge.Paid);
        Assert.Equal(0m, annualCharge.Balance);
        Assert.Empty((await access.AnnualBillingAsync(ownerB, b.Id, monday, default)).Charges);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            access.AnnualBillingAsync(ownerB, a.Id, monday, default));
        var receipts = await access.CashReceiptsAsync(ownerA, a.Id, paymentDate, paymentDate, default);
        var receipt = Assert.Single(receipts.Receipts);
        Assert.Equal(10.01m, receipt.Amount);
        Assert.Equal(bankTransfer, receipt.Method);
        var proof = await access.PaymentReceiptAsync(ownerA, a.Id, receipt.Id, default);
        Assert.Equal("Centro A", proof.Academy);
        Assert.Equal(paymentDate, proof.Date);
        Assert.Equal(10.01m, proof.Amount);
        Assert.Equal("EUR", proof.Currency);
        var allocation = Assert.Single(proof.Allocations);
        Assert.Equal(currentDraft.Id, allocation.ChargeId);
        Assert.Equal(monday.Year, allocation.Year);
        Assert.Equal(monday.Month, allocation.Month);
        Assert.Equal(10.01m, allocation.Amount);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            access.PaymentReceiptAsync(ownerB, b.Id, receipt.Id, default));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            access.PaymentReceiptAsync(ownerB, a.Id, receipt.Id, default));
        Assert.Empty((await access.CashReceiptsAsync(ownerB, b.Id, paymentDate, paymentDate, default)).Receipts);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            access.CashReceiptsAsync(ownerB, a.Id, paymentDate, paymentDate, default));
        await Assert.ThrowsAsync<ChargeCreditPendingException>(() =>
            access.AddChargeAdjustmentAsync(ownerA, a.Id, currentDraft.Id, Guid.NewGuid(), -1m, "Generaría un crédito", default));
        var laterMonth = new DateOnly(preview.Today.Year, preview.Today.Month, 1).AddMonths(5);
        var laterEnd = laterMonth.AddMonths(1);
        var splitDay = laterMonth.AddDays(14);
        await access.RegisterStudentAsync(ownerA, a.Id, "Matriculada posterior", "Prueba", laterMonth, "", default);
        var lateStudent = Assert.Single(await access.StudentsAsync(ownerA, a.Id, "Matriculada posterior", default));
        var baseService = await access.AddServiceAsync(ownerA, a.Id, "Servicio inicial", "", default);
        await access.AddServiceRateAsync(ownerA, a.Id, baseService, 6m, laterMonth, null, default);
        var extraService = await access.AddServiceAsync(ownerA, a.Id, "Servicio posterior", "", default);
        await access.AddServiceRateAsync(ownerA, a.Id, extraService, 7.5m, laterMonth, null, default);
        var regularGroup = await access.AddGroupAsync(ownerA, a.Id, "Grupo inicial", baseService, [], [], default);
        var extraGroup = await access.AddGroupAsync(ownerA, a.Id, "Grupo posterior", extraService, [], [], default);
        var baseSlot = await access.AddScheduleAsync(ownerA, a.Id, slot with { GroupId = regularGroup,
            Day = DayOfWeek.Saturday, RoomId = null, Start = new TimeOnly(18, 0), End = new TimeOnly(19, 0),
            From = laterMonth, To = laterMonth.AddDays(7) }, default);
        var extraSlot = await access.AddScheduleAsync(ownerA, a.Id, slot with { GroupId = extraGroup,
            Day = DayOfWeek.Wednesday, RoomId = null, Start = new TimeOnly(20, 0), End = new TimeOnly(21, 30),
            From = laterMonth, To = laterEnd }, default);
        await access.RegisterEnrollmentAsync(ownerA, a.Id, lateStudent.Id, regularGroup, laterMonth, laterMonth.AddDays(7), [baseSlot], default);
        await access.GenerateMonthlyDraftsAsync(ownerA, a.Id, laterMonth, default);
        var initialDraft = Assert.Single((await access.PreviewBillingAsync(ownerA, a.Id, laterMonth, default)).Drafts,
            item => item.StudentId == lateStudent.Id);
        Assert.Equal(6m, initialDraft.Total);
        Assert.Equal(1, (await access.IssueMonthlyDraftsAsync(ownerA, a.Id, laterMonth, dueDate,
            [new(initialDraft.Id, initialDraft.Version)], default)).Issued);
        var extraEnrollment = await access.RegisterEnrollmentAsync(ownerA, a.Id, lateStudent.Id, extraGroup,
            splitDay, laterEnd, [extraSlot], default);
        var firstExtraDate = splitDay.AddDays(((int)DayOfWeek.Wednesday - (int)splitDay.DayOfWeek + 7) % 7);
        await access.AddCalendarClosureAsync(ownerA, a.Id, firstExtraDate, firstExtraDate,
            Academy.Domain.Academic.CalendarExceptionType.Holiday, "Festivo posterior", default);
        var supplements = await access.PrepareSupplementalChargesAsync(ownerA, a.Id, initialDraft.Id, default);
        Assert.NotEmpty(supplements.Lines);
        Assert.All(supplements.Lines, line =>
        {
            Assert.True(line.Date > firstExtraDate);
            Assert.Equal(90, line.Minutes);
            Assert.Equal(11.25m, line.Amount);
        });
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            access.PrepareSupplementalChargesAsync(ownerB, b.Id, initialDraft.Id, default));
        await access.AddEnrollmentRateAsync(ownerA, a.Id, extraEnrollment, 9m, splitDay, laterEnd, "Tarifa personalizada", default);
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() =>
            access.IssueSupplementalChargesAsync(ownerA, a.Id, initialDraft.Id, supplements.Lines, default));
        var recalculated = await access.PrepareSupplementalChargesAsync(ownerA, a.Id, initialDraft.Id, default);
        var runsForSupplement = await Task.WhenAll(
            access.IssueSupplementalChargesAsync(ownerA, a.Id, initialDraft.Id, recalculated.Lines, default),
            access.IssueSupplementalChargesAsync(ownerA, a.Id, initialDraft.Id, recalculated.Lines, default));
        Assert.Single(runsForSupplement, run => run.Lines > 0);
        Assert.Equal(recalculated.Lines.Count * 13.50m, runsForSupplement.Sum(run => run.Amount));
        Assert.Empty((await access.PrepareSupplementalChargesAsync(ownerA, a.Id, initialDraft.Id, default)).Lines);
        var withSupplement = Assert.Single((await access.PreviewBillingAsync(ownerA, a.Id, laterMonth, default)).Issued);
        Assert.Equal(6m, withSupplement.Total);
        Assert.Equal(recalculated.Total, withSupplement.AdditionalTotal);
        Assert.Equal(6m + recalculated.Total, withSupplement.AdjustedTotal);
        Assert.Equal(dueDate, withSupplement.DueOn);
        Assert.Equal(new SessionGeneration(0, 0), await access.ReconcileSessionsAsync(ownerA, a.Id, monday, default));
        Assert.Equal(Academy.Domain.Academic.ClassSessionStatus.Cancelled, Assert.Single(
            (await access.SessionsAsync(ownerA, a.Id, monday, default)).Sessions,
            x => x.Date == monday && x.Group == "Grupo mixto" && x.LocalStart.Hour == 16).Status);

        var distant = DateOnly.FromDateTime(DateTime.UtcNow).AddMonths(2);
        var futureMonth = new DateOnly(distant.Year, distant.Month, 1);
        var limit = futureMonth.AddMonths(1);
        var saturday = futureMonth.AddDays(((int)DayOfWeek.Saturday - (int)futureMonth.DayOfWeek + 7) % 7);
        var plan = slot with { Day = DayOfWeek.Saturday, Start = new TimeOnly(10, 0), End = new TimeOnly(11, 0),
            RoomId = null, From = futureMonth, To = limit };
        var registeredSlot = await access.AddScheduleAsync(ownerA, a.Id, plan, default);
        await access.RegisterStudentAsync(ownerA, a.Id, "Rosa", "Prueba", futureMonth, "", default);
        await access.RegisterStudentAsync(ownerA, a.Id, "Irene", "Prueba", futureMonth, "", default);
        var rosa = Assert.Single(await access.StudentsAsync(ownerA, a.Id, "Rosa", default));
        var irene = Assert.Single(await access.StudentsAsync(ownerA, a.Id, "Irene", default));
        var rosaEnrollment = await access.RegisterEnrollmentAsync(ownerA, a.Id, rosa.Id, groupId, futureMonth, limit, [registeredSlot], default);
        await access.GenerateSessionsAsync(ownerA, a.Id, futureMonth, default);

        var saturdayClosure = await access.AddCalendarClosureAsync(ownerA, a.Id, saturday, saturday,
            Academy.Domain.Academic.CalendarExceptionType.Holiday, "Cierre futuro", default);
        var updatedSessions = await access.ReconcileSessionsAsync(ownerA, a.Id, futureMonth, default);
        Assert.Equal(1, updatedSessions.Updated);
        Assert.Equal(1, updatedSessions.ParticipantsRemoved);
        await access.CancelCalendarClosureAsync(ownerA, a.Id, saturdayClosure, default);
        Assert.Equal(1, (await access.ReconcileSessionsAsync(ownerA, a.Id, futureMonth, default)).Participants);

        var enrollmentForChange = Assert.Single((await access.EnrollmentsAsync(ownerA, a.Id, default)).Enrollments, x => x.Id == rosaEnrollment);
        var switchDate = saturday.AddDays(7);
        await access.EndEnrollmentAsync(ownerA, a.Id, rosaEnrollment, enrollmentForChange.Version, switchDate, default);
        await access.RegisterEnrollmentAsync(ownerA, a.Id, irene.Id, groupId, switchDate, limit, [registeredSlot], default);
        Assert.Equal(new SessionGeneration(0, 0), await access.ReconcileSessionsAsync(ownerA, a.Id, futureMonth, default));

        var independentPlan = plan with { Day = DayOfWeek.Sunday, Start = new TimeOnly(9, 0), End = new TimeOnly(10, 0) };
        var independentId = await access.AddScheduleAsync(ownerA, a.Id, independentPlan, default);
        await access.GenerateSessionsAsync(ownerA, a.Id, futureMonth, default);
        var independentRow = Assert.Single((await access.SchedulesAsync(ownerA, a.Id, default)).Schedules, x => x.Id == independentId);
        await access.ChangeScheduleAsync(ownerA, a.Id, independentId, independentRow.Version,
            independentPlan with { From = futureMonth.AddDays(7), Start = new TimeOnly(8, 0), End = new TimeOnly(9, 0) }, default);
        var revisedMonth = await access.ReconcileSessionsAsync(ownerA, a.Id, futureMonth, default);
        Assert.Equal(revisedMonth.Sessions, revisedMonth.Withdrawn);
        Assert.True(revisedMonth.Withdrawn > 0);
        Assert.Equal(new SessionGeneration(0, 0), await access.ReconcileSessionsAsync(ownerA, a.Id, futureMonth, default));

        var localToday = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeBySystemTimeZoneId(DateTime.UtcNow, "Europe/Madrid"));
        var nextMonth = new DateOnly(localToday.Year, localToday.Month, 1).AddMonths(1);
        var catchUpPlan = plan with
        {
            Day = nextMonth.DayOfWeek, From = nextMonth, To = nextMonth.AddDays(1),
            Start = new TimeOnly(20, 0), End = new TimeOnly(21, 0)
        };
        await access.AddScheduleAsync(ownerA, a.Id, catchUpPlan, default);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            access.CatchUpSessionsAsync(ownerB, a.Id, monday, default));
        var catchUp = await access.CatchUpSessionsAsync(ownerA, a.Id, monday, default);
        Assert.Equal(new DateOnly(monday.Year, monday.Month, 1), catchUp[0].Month);
        Assert.True(catchUp.Single(item => item.Month == nextMonth).Changes.Sessions > 0);
        Assert.Single((await access.SessionsAsync(ownerA, a.Id, nextMonth, default)).Sessions,
            row => row.Date == nextMonth && row.LocalStart.Hour == 20);
        Assert.All(await access.CatchUpSessionsAsync(ownerA, a.Id, monday, default),
            item => Assert.Equal(new SessionGeneration(0, 0), item.Changes));
        Assert.Equal(Academy.Domain.Academic.ClassSessionStatus.Cancelled, Assert.Single(
            (await access.SessionsAsync(ownerA, a.Id, monday, default)).Sessions,
            x => x.Date == monday && x.Group == "Grupo mixto" && x.LocalStart.Hour == 16).Status);

        await using (var tenantSessions = AcademyStore.ForTenant(db, a.Id))
        {
            var futureSession = await tenantSessions.Set<Academy.Domain.Academic.ClassSession>()
                .SingleAsync(x => x.ClassScheduleId == registeredSlot && x.OriginDate == switchDate);
            var subscriptions = await tenantSessions.Set<Academy.Domain.Academic.SessionParticipant>()
                .Where(x => x.ClassSessionId == futureSession.Id).ToListAsync();
            Assert.Equal(irene.Id, Assert.Single(subscriptions, x => x.IsActive).StudentId);
            Assert.Equal(rosa.Id, Assert.Single(subscriptions, x => !x.IsActive).StudentId);
        }
        var otherGroups = await access.GroupsAsync(ownerB, b.Id, default);
        Assert.Empty(otherGroups.Groups);
        Assert.Empty(otherGroups.Rooms);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            access.UpdateSubjectAsync(ownerB, b.Id, subjectEntry.Id, subjectEntry.Version, "Otro", false, default));
        Assert.True(await access.UpdateSubjectAsync(ownerA, a.Id, subjectEntry.Id, subjectEntry.Version, "Matemáticas I", false, default));
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() =>
            access.UpdateSubjectAsync(ownerA, a.Id, subjectEntry.Id, subjectEntry.Version, "Obsoleto", true, default));
        Assert.True(await access.UpdateServiceAsync(ownerA, a.Id, service, serviceEntry.Version, "Servicio anterior", "", false, default));
        Assert.True(await access.UpdateEducationLevelAsync(ownerA, a.Id, level, levelEntry.Version, "Nivel histórico", school, false, default));
        var updated = await access.CatalogAsync(ownerA, a.Id, default);
        Assert.False(Assert.Single(updated.Subjects, x => x.Id == subjectEntry.Id).IsActive);
        Assert.False(Assert.Single(updated.Services, x => x.Id == service).IsActive);
        Assert.Equal(2, (await access.ServiceRatesAsync(ownerA, a.Id, service, default)).Count);
        await Assert.ThrowsAsync<CatalogRateException>(() =>
            access.AddServiceRateAsync(ownerA, a.Id, service, 14m, effective.AddMonths(2), null, default));
        var retained = await access.AcademicHistoryAsync(ownerA, a.Id, student.Id, default);
        Assert.DoesNotContain(retained.Levels, entry => entry.Id == level);
        Assert.All(retained.Records, entry => Assert.Equal("Nivel histórico", entry.Level));
        var profileA = await access.ReadAsync(ownerA, a.Id, default);
        var profileB = await access.ReadAsync(ownerB, b.Id, default);
        Assert.Single(await access.ListAsync(ownerA, default));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => access.ReadAsync(ownerA, b.Id, default));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            access.RenameAsync(ownerA, a.Id, profileB.Id, profileB.Version, "Otro", default));
        await access.RenameAsync(ownerA, a.Id, profileA.Id, profileA.Version, "Nuevo", default);
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() =>
            access.RenameAsync(ownerA, a.Id, profileA.Id, profileA.Version, "Antiguo", default));

        await provision.AddTeacherAsync(ownerB, b.Id, "a@example.invalid", default);
        var accountWithoutProfile = Assert.Single(await access.UnlinkedTeacherAccountsAsync(ownerB, b.Id, default));
        Assert.Equal("a@example.invalid", accountWithoutProfile.UserName);
        Assert.Equal(TeacherAccessStatus.Active, accountWithoutProfile.Access);
        Assert.Empty(await access.UnlinkedTeacherAccountsAsync(ownerA, a.Id, default));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => access.UnlinkedTeacherAccountsAsync(ownerA, b.Id, default));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => access.AcademicCatalogAsync(ownerA, b.Id, default));
        Assert.Equal(2, (await access.ListAsync(ownerA, default)).Count);
        Assert.False((await access.ReadAsync(ownerA, b.Id, default)).CanManage);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            access.RenameAsync(ownerA, b.Id, profileB.Id, profileB.Version, "Otro", default));
        var member = await db.Memberships.SingleAsync(m => m.AcademyId == b.Id && m.UserId == ownerA);
        member.IsActive = false;
        await db.SaveChangesAsync();
        Assert.Equal(TeacherAccessStatus.Disabled,
            Assert.Single(await access.UnlinkedTeacherAccountsAsync(ownerB, b.Id, default)).Access);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => access.ReadAsync(ownerA, b.Id, default));

        await using var tenant = AcademyStore.ForTenant(db, a.Id);
        Assert.Single(await tenant.Profiles.ToListAsync());
        tenant.Profiles.Add(new AcademyProfile(b.Id, "Otro"));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => tenant.SaveChangesAsync());
        tenant.ChangeTracker.Clear();
        tenant.Audit.Add(new() { AcademyId = a.Id, ProfileId = profileB.Id, ActorId = ownerA, Action = "test" });
        var error = await Assert.ThrowsAsync<DbUpdateException>(() => tenant.SaveChangesAsync());
        Assert.Equal("23503", Assert.IsType<Npgsql.PostgresException>(error.InnerException).SqlState);
        Assert.Equal("Centro B", (await access.ReadAsync(ownerB, b.Id, default)).Name);
    }
}
