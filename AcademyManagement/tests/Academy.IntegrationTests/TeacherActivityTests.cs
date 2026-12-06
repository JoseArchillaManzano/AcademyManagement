using Academy.Domain.Academic;
using Academy.Infrastructure.Persistence;
using Academy.Testing;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Academy.IntegrationTests;

public sealed class TeacherActivityTests
{
    [Fact]
    public async Task TeacherReadsOnlyOwnSessionsAndStudentsEvenWithinSharedGroup()
    {
        await using var postgres = new PostgresFixture();
        await postgres.StartAsync();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDbContextFactory<DirectoryDb>(options => options.UseNpgsql(postgres.ConnectionString));
        services.AddIdentityCore<ApplicationUser>().AddEntityFrameworkStores<DirectoryDb>();
        services.AddScoped<Provisioning>();
        services.AddScoped<AcademyStore>();
        await using var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        var directory = scope.ServiceProvider.GetRequiredService<DirectoryDb>();
        await directory.Database.MigrateAsync();
        await using (var schema = AcademyStore.ForTenant(directory, Guid.Empty))
            await schema.Database.MigrateAsync();

        var provision = scope.ServiceProvider.GetRequiredService<Provisioning>();
        var password = Guid.NewGuid().ToString("N") + "aA!";
        await provision.BootstrapAsync("teaching", "Academia sintética", "owner@example.invalid", password, default);
        await provision.BootstrapAsync("foreign", "Otra academia", "owner-other@example.invalid", password, default);
        var academy = await directory.Organizations.SingleAsync(o => o.Slug == "teaching");
        var foreign = await directory.Organizations.SingleAsync(o => o.Slug == "foreign");
        var owner = (await directory.Users.SingleAsync(u => u.Email == "owner@example.invalid")).Id;
        var store = scope.ServiceProvider.GetRequiredService<AcademyStore>();
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeBySystemTimeZoneId(DateTime.UtcNow, academy.TimeZone));
        var end = today.AddDays(1);

        var firstTeacher = await store.CreateTeacherAsync(owner, academy.Id, "Primer docente", "", "", true,
            "first@example.invalid", null, default);
        var secondTeacher = await store.CreateTeacherAsync(owner, academy.Id, "Segundo docente", "", "", true,
            "second@example.invalid", null, default);
        var firstActor = (await directory.Users.SingleAsync(u => u.Email == "first@example.invalid")).Id;
        var secondActor = (await directory.Users.SingleAsync(u => u.Email == "second@example.invalid")).Id;
        var service = await store.AddServiceAsync(owner, academy.Id, "Servicio sintético", "", default);
        var group = await store.AddGroupAsync(owner, academy.Id, "Grupo compartido", service, [], [], default);

        var firstSlot = await store.AddScheduleAsync(owner, academy.Id,
            new ScheduleInput(group, firstTeacher, null, today.DayOfWeek, new(12, 0), new(13, 0), 5, today, end), default);
        var secondSlot = await store.AddScheduleAsync(owner, academy.Id,
            new ScheduleInput(group, secondTeacher, null, today.DayOfWeek, new(13, 0), new(14, 0), 5, today, end), default);

        async Task Assign(string firstName, Guid slot)
        {
            await store.RegisterStudentAsync(owner, academy.Id, firstName, "Sintético", today, "", default);
            var student = Assert.Single(await store.StudentsAsync(owner, academy.Id, firstName, default));
            await store.RegisterEnrollmentAsync(owner, academy.Id, student.Id, group, today, end, [slot], default);
        }
        await Assign("Nora", firstSlot);
        await Assign("Leo", secondSlot);
        await store.GenerateSessionsAsync(owner, academy.Id, today, default);

        var daily = await store.TeacherAgendaAsync(firstActor, academy.Id, today, false, default);
        Assert.Equal("Primer docente", daily.Teacher);
        var session = Assert.Single(daily.Sessions);
        Assert.Equal(12, session.Start.Hour);
        Assert.Equal(1, session.Students);
        Assert.Equal(60, session.Minutes);
        var weekly = await store.TeacherAgendaAsync(firstActor, academy.Id, today, true, default);
        Assert.Equal(DayOfWeek.Monday, weekly.From.DayOfWeek);
        Assert.Equal(session.Id, Assert.Single(weekly.Sessions).Id);
        Assert.Equal(13, Assert.Single((await store.TeacherAgendaAsync(secondActor, academy.Id, today, false, default)).Sessions).Start.Hour);
        Assert.Equal("Nora Sintético", Assert.Single((await store.AssignedStudentsAsync(firstActor, academy.Id, default)).Students).Name);
        Assert.Equal("Leo Sintético", Assert.Single((await store.AssignedStudentsAsync(secondActor, academy.Id, default)).Students).Name);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            store.TeacherAgendaAsync(firstActor, foreign.Id, today, true, default));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            store.AssignedStudentsAsync(firstActor, foreign.Id, default));

        var prior = today.AddDays(-1);
        await store.AddServiceRateAsync(owner, academy.Id, service, 12m, prior, null, default);
        var priorSlot = await store.AddScheduleAsync(owner, academy.Id,
            new ScheduleInput(group, firstTeacher, null, prior.DayOfWeek, new(12, 0), new(13, 0), 5, prior, today), default);
        var futureSlot = await store.AddScheduleAsync(owner, academy.Id,
            new ScheduleInput(group, firstTeacher, null, end.DayOfWeek, new(12, 0), new(13, 0), 1, end, end.AddDays(1)), default);
        await store.RegisterStudentAsync(owner, academy.Id, "Ada", "Sintético", prior, "", default);
        await store.RegisterStudentAsync(owner, academy.Id, "Bruno", "Sintético", prior, "", default);
        var ada = Assert.Single(await store.StudentsAsync(owner, academy.Id, "Ada", default));
        var bruno = Assert.Single(await store.StudentsAsync(owner, academy.Id, "Bruno", default));
        await store.RegisterEnrollmentAsync(owner, academy.Id, ada.Id, group, prior, today, [priorSlot], default);
        await store.RegisterEnrollmentAsync(owner, academy.Id, bruno.Id, group, prior, today, [priorSlot], default);
        await store.RegisterEnrollmentAsync(owner, academy.Id, ada.Id, group, end, end.AddDays(1), [futureSlot], default);
        await store.GenerateSessionsAsync(owner, academy.Id, prior, default);
        await store.GenerateSessionsAsync(owner, academy.Id, end, default);
        var priorSession = Assert.Single((await store.TeacherAgendaAsync(firstActor, academy.Id, prior, false, default)).Sessions);
        var futureSession = Assert.Single((await store.TeacherAgendaAsync(firstActor, academy.Id, end, false, default)).Sessions);
        var initial = await store.SessionAttendanceAsync(firstActor, academy.Id, priorSession.Id, default);
        Assert.True(initial.CanEdit);
        Assert.Equal(2, initial.Participants.Count);
        Assert.All(initial.Participants, entry =>
        {
            Assert.Equal(AttendanceStatus.Unrecorded, entry.Status);
            Assert.Empty(entry.History);
        });
        var futureSheet = await store.SessionAttendanceAsync(firstActor, academy.Id, futureSession.Id, default);
        Assert.False(futureSheet.CanEdit);
        await Assert.ThrowsAsync<AttendanceNotOpenException>(() => store.SaveAttendanceAsync(firstActor, academy.Id,
            futureSession.Id, [new(Assert.Single(futureSheet.Participants).Id, 0, AttendanceStatus.Absent)], default));

        var mark = new AttendanceChange(Assert.Single(initial.Participants, entry => entry.StudentId == ada.Id).Id, 0, AttendanceStatus.Present);
        var feeBefore = await store.PreviewBillingAsync(owner, academy.Id, prior, default);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            store.SaveAttendanceAsync(secondActor, academy.Id, priorSession.Id, [mark], default));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            store.StudentAttendanceAsync(secondActor, academy.Id, ada.Id, default));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            store.SessionAttendanceAsync(firstActor, foreign.Id, priorSession.Id, default));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            store.SaveAttendanceAsync(firstActor, academy.Id, priorSession.Id,
                [new(Assert.Single(futureSheet.Participants).Id, 0, AttendanceStatus.Absent)], default));

        var saves = await Task.WhenAll(
            store.SaveAttendanceAsync(firstActor, academy.Id, priorSession.Id, [mark], default),
            store.SaveAttendanceAsync(firstActor, academy.Id, priorSession.Id, [mark], default));
        Assert.Equal(1, saves.Sum());
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() =>
            store.SaveAttendanceAsync(owner, academy.Id, priorSession.Id, [mark with { Status = AttendanceStatus.Absent }], default));
        Assert.Equal(1, await store.SaveAttendanceAsync(owner, academy.Id, priorSession.Id,
            [mark with { ExpectedRevision = 1, Status = AttendanceStatus.Excused }], default));
        var history = await store.StudentAttendanceAsync(firstActor, academy.Id, ada.Id, default);
        var corrected = Assert.Single(history.Sessions).Attendance;
        Assert.Equal(AttendanceStatus.Excused, corrected.Status);
        Assert.Collection(corrected.History,
            change => Assert.Equal("owner@example.invalid", change.RecordedBy),
            change => Assert.Equal(AttendanceStatus.Present, change.Status));
        var brunoHistory = await store.StudentAttendanceAsync(firstActor, academy.Id, bruno.Id, default);
        Assert.Equal(AttendanceStatus.Unrecorded, Assert.Single(brunoHistory.Sessions).Attendance.Status);

        var settings = await store.RecoveryPolicyAsync(owner, academy.Id, default);
        Assert.Equal(RecoveryGrantPolicy.AutomaticForExcused, settings.Policy);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            store.ChangeRecoveryPolicyAsync(firstActor, academy.Id, settings.Version, RecoveryGrantPolicy.Manual, default));
        var sheetWithCredit = await store.SessionAttendanceAsync(firstActor, academy.Id, priorSession.Id, default);
        Assert.True(sheetWithCredit.ActiveRecoveryCredits[mark.ParticipantId]);
        var brunoParticipant = Assert.Single(initial.Participants, entry => entry.StudentId == bruno.Id).Id;
        await store.SaveAttendanceAsync(firstActor, academy.Id, priorSession.Id,
            [new(brunoParticipant, 0, AttendanceStatus.Absent)], default);
        Assert.False((await store.SessionAttendanceAsync(firstActor, academy.Id, priorSession.Id, default))
            .ActiveRecoveryCredits.ContainsKey(brunoParticipant));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            store.GrantRecoveryCreditAsync(secondActor, academy.Id, priorSession.Id, brunoParticipant, 1, default));
        var manualGrants = await Task.WhenAll(
            store.GrantRecoveryCreditAsync(firstActor, academy.Id, priorSession.Id, brunoParticipant, 1, default),
            store.GrantRecoveryCreditAsync(owner, academy.Id, priorSession.Id, brunoParticipant, 1, default));
        Assert.Single(manualGrants, granted => granted);

        await using var recoveryData = AcademyStore.ForTenant(directory, academy.Id);
        var originalRight = await recoveryData.Set<RecoveryCredit>().AsNoTracking()
            .SingleAsync(credit => credit.OriginParticipantId == mark.ParticipantId);
        Assert.Equal(2, originalRight.OriginRevision);
        Assert.False(originalRight.ManuallyGranted);
        await store.SaveAttendanceAsync(owner, academy.Id, priorSession.Id,
            [mark with { ExpectedRevision = 2, Status = AttendanceStatus.Present }], default);
        Assert.False((await store.SessionAttendanceAsync(owner, academy.Id, priorSession.Id, default))
            .ActiveRecoveryCredits[mark.ParticipantId]);
        await store.SaveAttendanceAsync(owner, academy.Id, priorSession.Id,
            [mark with { ExpectedRevision = 3, Status = AttendanceStatus.Excused }], default);
        var restoredRight = await recoveryData.Set<RecoveryCredit>().AsNoTracking()
            .SingleAsync(credit => credit.OriginParticipantId == mark.ParticipantId);
        Assert.Equal(originalRight.Id, restoredRight.Id);
        Assert.Equal(2, restoredRight.OriginRevision);
        Assert.False(restoredRight.IsRevoked);

        Assert.True(await store.ChangeRecoveryPolicyAsync(owner, academy.Id, settings.Version, RecoveryGrantPolicy.Manual, default));
        var otherOwner = (await directory.Users.SingleAsync(u => u.Email == "owner-other@example.invalid")).Id;
        Assert.Equal(RecoveryGrantPolicy.AutomaticForExcused, (await store.RecoveryPolicyAsync(otherOwner, foreign.Id, default)).Policy);
        await store.SaveAttendanceAsync(owner, academy.Id, priorSession.Id,
            [mark with { ExpectedRevision = 4, Status = AttendanceStatus.Present }], default);
        await store.SaveAttendanceAsync(owner, academy.Id, priorSession.Id,
            [mark with { ExpectedRevision = 5, Status = AttendanceStatus.Excused }], default);
        Assert.False((await store.SessionAttendanceAsync(owner, academy.Id, priorSession.Id, default))
            .ActiveRecoveryCredits[mark.ParticipantId]);
        Assert.True(await store.GrantRecoveryCreditAsync(owner, academy.Id, priorSession.Id, mark.ParticipantId, 6, default));
        Assert.Equal(2, await recoveryData.Set<RecoveryCredit>().CountAsync());
        Assert.Contains(await recoveryData.Audit.AsNoTracking().ToListAsync(), x =>
            x.Action == "recovery.credit_revoked_after_attendance_change" && x.SubjectId == originalRight.Id.ToString());
        var feeAfter = await store.PreviewBillingAsync(owner, academy.Id, prior, default);
        Assert.Equal(feeBefore.Students.Select(x => x.Total), feeAfter.Students.Select(x => x.Total));

        // Upgrade with existing grant records by using the schema immediately before bookings.
        await using (var schema = AcademyStore.ForTenant(directory, Guid.Empty))
        {
            await schema.GetService<IMigrator>().MigrateAsync("20261206152517_RecoveryGrantPolicies");
            await schema.Database.MigrateAsync();
        }
        var migratedRight = await recoveryData.Set<RecoveryCredit>().AsNoTracking()
            .SingleAsync(credit => credit.Id == originalRight.Id);
        Assert.Equal(60, migratedRight.Minutes);
        Assert.Equal(originalRight.OriginRevision, migratedRight.OriginRevision);
        Assert.Equal(originalRight.GrantedBy, migratedRight.GrantedBy);
        Assert.Equal(originalRight.GrantedAt, migratedRight.GrantedAt);

        var later = end.AddDays(1);
        var schoolLevel = await store.AddEducationLevelAsync(owner, academy.Id, "Nivel de prueba", LevelCategory.School, default);
        var restrictedGroup = await store.AddGroupAsync(owner, academy.Id, "Grupo restringido", service, [], [schoolLevel], default);
        await store.AddScheduleAsync(owner, academy.Id,
            new ScheduleInput(restrictedGroup, secondTeacher, null, later.DayOfWeek, new(15, 0), new(16, 0), 2, later, later.AddDays(1)), default);
        var targetGroup = await store.AddGroupAsync(owner, academy.Id, "Grupo de recuperación", service, [], [], default);
        await store.AddScheduleAsync(owner, academy.Id,
            new ScheduleInput(targetGroup, secondTeacher, null, later.DayOfWeek, new(12, 0), new(13, 0), 1, later, later.AddDays(1)), default);
        await store.AddScheduleAsync(owner, academy.Id,
            new ScheduleInput(targetGroup, secondTeacher, null, later.DayOfWeek, new(13, 0), new(13, 30), 3, later, later.AddDays(1)), default);
        await store.AddScheduleAsync(owner, academy.Id,
            new ScheduleInput(targetGroup, secondTeacher, null, later.DayOfWeek, new(14, 0), new(15, 0), 2, later, later.AddDays(1)), default);
        await store.GenerateSessionsAsync(owner, academy.Id, later, default);
        var targetSessions = (await store.TeacherAgendaAsync(secondActor, academy.Id, later, false, default)).Sessions;
        var target = Assert.Single(targetSessions, s => s.Start.Hour == 12);
        var shortTarget = Assert.Single(targetSessions, s => s.Start.Hour == 13);
        var alternative = Assert.Single(targetSessions, s => s.Start.Hour == 14);
        var bookingRights = await store.RecoveryRightsAsync(firstActor, academy.Id, default);
        Assert.Equal(2, bookingRights.Count);
        Assert.All(bookingRights, right => Assert.Equal(60, right.Minutes));
        Assert.Empty(await store.RecoveryRightsAsync(secondActor, academy.Id, default));
        Assert.Empty(await store.RecoveryRightsAsync(otherOwner, foreign.Id, default));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            store.RecoveryOptionsAsync(secondActor, academy.Id, originalRight.Id, null, default));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            store.RecoveryOptionsAsync(otherOwner, foreign.Id, originalRight.Id, null, default));
        var options = await store.RecoveryOptionsAsync(firstActor, academy.Id, originalRight.Id, null, default);
        Assert.Contains(options, x => x.Id == target.Id && x.Seats == 1);
        Assert.DoesNotContain(options, x => x.Id == shortTarget.Id || x.Group == "Grupo restringido");
        Assert.DoesNotContain(options, x => x.Id == futureSession.Id); // Regular class on Ada's schedule.
        await Assert.ThrowsAsync<RecoveryBookingException>(() =>
            store.ReserveRecoveryAsync(firstActor, academy.Id, originalRight.Id, shortTarget.Id, Guid.NewGuid(), null, default));

        var replayOperation = Guid.NewGuid();
        var repeatedRequests = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ =>
            store.ReserveRecoveryAsync(firstActor, academy.Id, originalRight.Id, alternative.Id, replayOperation, null, default)));
        Assert.Equal(repeatedRequests[0], repeatedRequests[1]);
        Assert.Single(await recoveryData.Set<RecoveryBooking>().Where(b => b.OperationId == replayOperation).ToListAsync());
        Assert.Single(await recoveryData.Audit.Where(a => a.Action == "recovery.reserved" &&
            a.SubjectId == repeatedRequests[0].ToString()).ToListAsync());
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() =>
            store.ReserveRecoveryAsync(firstActor, academy.Id, originalRight.Id, target.Id, replayOperation, null, default));
        Assert.True(await store.CancelRecoveryAsync(firstActor, academy.Id, originalRight.Id, repeatedRequests[0], default));

        async Task<(Guid Credit, Guid Operation, Guid Booking)> TryBook(Guid creditId, Guid targetId)
        {
            var operation = Guid.NewGuid();
            try
            {
                return (creditId, operation,
                    await store.ReserveRecoveryAsync(firstActor, academy.Id, creditId, targetId, operation, null, default));
            }
            catch (RecoveryBookingException)
            {
                return (creditId, operation, Guid.Empty);
            }
        }
        var sameCredit = await Task.WhenAll(TryBook(originalRight.Id, target.Id), TryBook(originalRight.Id, alternative.Id));
        var onlyBooking = Assert.Single(sameCredit, attempt => attempt.Booking != Guid.Empty);
        Assert.True(await store.CancelRecoveryAsync(firstActor, academy.Id, originalRight.Id, onlyBooking.Booking, default));

        var competing = await Task.WhenAll(bookingRights.Select(right => TryBook(right.Id, target.Id)));
        var winner = Assert.Single(competing, x => x.Booking != Guid.Empty);
        await Assert.ThrowsAsync<RecoveryBookingException>(() => store.AddCalendarClosureAsync(owner, academy.Id,
            later, later, CalendarExceptionType.Holiday, "Cierre sintético", default));
        var loser = Assert.Single(competing, x => x.Booking == Guid.Empty);
        Assert.Equal(winner.Booking,
            await store.ReserveRecoveryAsync(firstActor, academy.Id, winner.Credit, target.Id, winner.Operation, null, default));
        Assert.DoesNotContain(await store.RecoveryOptionsAsync(firstActor, academy.Id, loser.Credit, null, default),
            x => x.Id == target.Id);

        await Assert.ThrowsAsync<RecoveryBookingException>(() => store.ReserveRecoveryAsync(firstActor, academy.Id,
            winner.Credit, shortTarget.Id, Guid.NewGuid(), winner.Booking, default));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            store.CancelRecoveryAsync(secondActor, academy.Id, winner.Credit, winner.Booking, default));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            store.CancelRecoveryAsync(otherOwner, foreign.Id, winner.Credit, winner.Booking, default));
        Assert.Contains(Assert.Single(await store.RecoveryRightsAsync(firstActor, academy.Id, default),
                x => x.Id == winner.Credit).Bookings,
            b => b.Id == winner.Booking && b.Status == RecoveryBookingStatus.Reserved);
        Assert.Single((await store.SessionAttendanceAsync(secondActor, academy.Id, target.Id, default)).Participants);

        var reprogrammed = await store.ReserveRecoveryAsync(firstActor, academy.Id, winner.Credit,
            alternative.Id, Guid.NewGuid(), winner.Booking, default);
        Assert.NotEqual(winner.Booking, reprogrammed);
        Assert.True(await store.CancelRecoveryAsync(firstActor, academy.Id, winner.Credit, reprogrammed, default));
        Assert.False(await store.CancelRecoveryAsync(firstActor, academy.Id, winner.Credit, reprogrammed, default));
        Assert.Empty((await store.SessionAttendanceAsync(secondActor, academy.Id, alternative.Id, default)).Participants);

        var advanceOrigin = Assert.Single(futureSheet.Participants);
        var futureFeeBefore = await store.PreviewBillingAsync(owner, academy.Id, end, default);
        Assert.True(await store.NotifyRecoveryTransferAsync(firstActor, academy.Id, futureSession.Id, advanceOrigin.Id, default));
        Assert.False(await store.NotifyRecoveryTransferAsync(firstActor, academy.Id, futureSession.Id, advanceOrigin.Id, default));
        var advanceRight = Assert.Single(await store.RecoveryRightsAsync(firstActor, academy.Id, default), x => x.AdvanceNotice);
        var advanceSheet = await store.SessionAttendanceAsync(firstActor, academy.Id, futureSession.Id, default);
        var advanceParticipant = Assert.Single(advanceSheet.Participants);
        Assert.True(advanceParticipant.ReleasedForRecovery);
        Assert.Equal(AttendanceStatus.Unrecorded, advanceParticipant.Status);
        Assert.Empty(advanceParticipant.History);
        Assert.Equal(0, Assert.Single((await store.TeacherAgendaAsync(firstActor, academy.Id, end, false, default)).Sessions).Students);
        var advanceBooking = await store.ReserveRecoveryAsync(firstActor, academy.Id, advanceRight.Id, target.Id, Guid.NewGuid(), null, default);
        Assert.True(Assert.Single((await store.SessionAttendanceAsync(secondActor, academy.Id, target.Id, default)).Participants).IsRecovery);
        var brunoRight = Assert.Single(bookingRights, x => x.Id != originalRight.Id);
        var fillReleasedSeat = await store.ReserveRecoveryAsync(firstActor, academy.Id, brunoRight.Id, futureSession.Id, Guid.NewGuid(), null, default);
        await Assert.ThrowsAsync<RecoveryBookingException>(() =>
            store.RestoreRecoveryOriginAsync(firstActor, academy.Id, futureSession.Id, advanceOrigin.Id, false, default));
        var duringTransfer = await store.SessionsAsync(owner, academy.Id, end, default);
        Assert.True(Assert.Single(duringTransfer.Sessions, s => s.Id == futureSession.Id).TeacherPayable);
        Assert.True(Assert.Single((await store.SessionsAsync(owner, academy.Id, later, default)).Sessions,
            s => s.Id == target.Id).TeacherPayable);
        var feeDuringTransfer = await store.PreviewBillingAsync(owner, academy.Id, end, default);
        Assert.Equal(futureFeeBefore.Students.Select(x => x.Total), feeDuringTransfer.Students.Select(x => x.Total));
        Assert.True(await store.CancelRecoveryAsync(firstActor, academy.Id, brunoRight.Id, fillReleasedSeat, default));
        Assert.True(await store.RestoreRecoveryOriginAsync(firstActor, academy.Id, futureSession.Id, advanceOrigin.Id, false, default));
        Assert.False(await store.RestoreRecoveryOriginAsync(firstActor, academy.Id, futureSession.Id, advanceOrigin.Id, false, default));
        var reverted = Assert.Single(await store.RecoveryRightsAsync(firstActor, academy.Id, default), x => x.Id == advanceRight.Id);
        Assert.True(reverted.Revoked);
        Assert.Contains(reverted.Bookings, b => b.Id == advanceBooking && b.Status == RecoveryBookingStatus.Cancelled);
        var futureFeeAfter = await store.PreviewBillingAsync(owner, academy.Id, end, default);
        Assert.Equal(futureFeeBefore.Students.Select(x => x.Total), futureFeeAfter.Students.Select(x => x.Total));

        var correctedBooking = await store.ReserveRecoveryAsync(firstActor, academy.Id, winner.Credit, target.Id, Guid.NewGuid(), null, default);
        var winningOriginId = winner.Credit == originalRight.Id ? mark.ParticipantId : brunoParticipant;
        var winningOrigin = Assert.Single((await store.SessionAttendanceAsync(firstActor, academy.Id, priorSession.Id, default)).Participants,
            p => p.Id == winningOriginId);
        await store.SaveAttendanceAsync(firstActor, academy.Id, priorSession.Id,
            [new(winningOriginId, winningOrigin.Revision, AttendanceStatus.Present)], default);
        Assert.Contains(Assert.Single(await store.RecoveryRightsAsync(firstActor, academy.Id, default),
                x => x.Id == winner.Credit).Bookings,
            b => b.Id == correctedBooking && b.Status == RecoveryBookingStatus.Cancelled);
        await store.SaveAttendanceAsync(firstActor, academy.Id, priorSession.Id,
            [new(winningOriginId, winningOrigin.Revision + 1, AttendanceStatus.Absent)], default);
        await store.GrantRecoveryCreditAsync(firstActor, academy.Id, priorSession.Id,
            winningOriginId, winningOrigin.Revision + 2, default);

        var missed = await store.ReserveRecoveryAsync(firstActor, academy.Id, winner.Credit, target.Id, Guid.NewGuid(), null, default);
        var attended = await store.ReserveRecoveryAsync(firstActor, academy.Id, loser.Credit, alternative.Id, Guid.NewGuid(), null, default);
        var feeWithBookings = await store.PreviewBillingAsync(owner, academy.Id, end, default);
        Assert.Equal(futureFeeBefore.Students.Select(x => x.Total), feeWithBookings.Students.Select(x => x.Total));
        await store.ReconcileSessionsAsync(owner, academy.Id, later, default);
        var started = DateTime.UtcNow.AddMinutes(-90);
        await recoveryData.Set<ClassSession>().Where(s => s.Id == target.Id || s.Id == alternative.Id)
            .ExecuteUpdateAsync(setters => setters.SetProperty(s => s.StartsAt, started).SetProperty(s => s.EndsAt, started.AddHours(1)));
        var missedParticipant = Assert.Single((await store.SessionAttendanceAsync(secondActor, academy.Id, target.Id, default)).Participants);
        var attendedParticipant = Assert.Single((await store.SessionAttendanceAsync(secondActor, academy.Id, alternative.Id, default)).Participants);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => store.SaveAttendanceAsync(firstActor, academy.Id,
            target.Id, [new(missedParticipant.Id, 0, AttendanceStatus.Absent)], default));
        Assert.Equal(1, await store.SaveAttendanceAsync(secondActor, academy.Id, target.Id,
            [new(missedParticipant.Id, 0, AttendanceStatus.Absent)], default));
        Assert.Equal(1, await store.SaveAttendanceAsync(secondActor, academy.Id, alternative.Id,
            [new(attendedParticipant.Id, 0, AttendanceStatus.Present)], default));
        Assert.Equal(3, await recoveryData.Set<RecoveryCredit>().CountAsync());
        var reviewedRights = await store.RecoveryRightsAsync(firstActor, academy.Id, default);
        Assert.Contains(Assert.Single(reviewedRights, x => x.Id == winner.Credit).Bookings,
            b => b.Id == missed && b.Status == RecoveryBookingStatus.NeedsReview);
        Assert.Contains(Assert.Single(reviewedRights, x => x.Id == loser.Credit).Bookings,
            b => b.Id == attended && b.Status == RecoveryBookingStatus.Completed);
        await Assert.ThrowsAsync<RecoveryBookingException>(() =>
            store.CancelRecoveryAsync(firstActor, academy.Id, winner.Credit, missed, default));
        Assert.True(await store.ReopenRecoveryAsync(firstActor, academy.Id, winner.Credit, missed, default));
        Assert.False(await store.ReopenRecoveryAsync(firstActor, academy.Id, winner.Credit, missed, default));

        var attendedOriginId = loser.Credit == originalRight.Id ? mark.ParticipantId : brunoParticipant;
        var attendedOrigin = Assert.Single((await store.SessionAttendanceAsync(owner, academy.Id, priorSession.Id, default)).Participants,
            p => p.Id == attendedOriginId);
        await Assert.ThrowsAsync<RecoveryReviewRequiredException>(() => store.SaveAttendanceAsync(firstActor, academy.Id,
            priorSession.Id, [new(attendedOriginId, attendedOrigin.Revision, AttendanceStatus.Present, true)], default));
        Assert.Equal(1, await store.SaveAttendanceAsync(owner, academy.Id, priorSession.Id,
            [new(attendedOriginId, attendedOrigin.Revision, AttendanceStatus.Present, true)], default));
        Assert.Contains(await recoveryData.Audit.AsNoTracking().ToListAsync(), x =>
            x.Action == "recovery.origin_correction_reviewed" && x.SubjectId == attended.ToString());

        Assert.True(await store.NotifyRecoveryTransferAsync(firstActor, academy.Id, futureSession.Id, advanceOrigin.Id, default));
        await recoveryData.Set<ClassSession>().Where(s => s.Id == futureSession.Id)
            .ExecuteUpdateAsync(setters => setters.SetProperty(s => s.StartsAt, started).SetProperty(s => s.EndsAt, started.AddHours(1)));
        await store.SaveAttendanceAsync(firstActor, academy.Id, futureSession.Id,
            [new(advanceOrigin.Id, 0, AttendanceStatus.Excused)], default);
        Assert.Equal(advanceRight.Id, (await recoveryData.Set<RecoveryCredit>().AsNoTracking()
            .SingleAsync(c => c.OriginParticipantId == advanceOrigin.Id)).Id);
        Assert.Equal(3, await recoveryData.Set<RecoveryCredit>().CountAsync());

        var membership = await directory.Memberships.SingleAsync(m => m.UserId == firstActor);
        membership.IsActive = false;
        await directory.SaveChangesAsync();
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            store.TeacherAgendaAsync(firstActor, academy.Id, today, false, default));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            store.AssignedStudentsAsync(firstActor, academy.Id, default));
    }
}
