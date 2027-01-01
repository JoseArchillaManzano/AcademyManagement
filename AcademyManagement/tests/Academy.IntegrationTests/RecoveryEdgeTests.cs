using Academy.Domain.Academic;
using Academy.Domain.Billing;
using Academy.Infrastructure.Persistence;
using Academy.Testing;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Academy.IntegrationTests;

public sealed class RecoveryEdgeTests
{
    [Fact]
    public async Task ClosingTheOriginCancelsItsFutureReservation()
    {
        await using var scenario = await Scenario.CreateAsync();
        var (credit, _) = await scenario.ReserveAdvanceAsync();

        await scenario.Store.AddCalendarClosureAsync(scenario.Owner, scenario.Academy, scenario.OriginDay,
            scenario.OriginDay, CalendarExceptionType.Holiday, "Cierre sintético", default);

        var right = await scenario.ReadRightAsync(credit);
        Assert.True(right.Revoked);
        Assert.Equal(RecoveryBookingStatus.Cancelled, Assert.Single(right.Bookings).Status);
        Assert.Empty((await scenario.Store.SessionAttendanceAsync(scenario.Owner, scenario.Academy, scenario.Target, default)).Participants);
        await Assert.ThrowsAsync<RecoveryBookingException>(() => scenario.NotifyAsync());
        await scenario.Store.ReconcileSessionsAsync(scenario.Owner, scenario.Academy, scenario.OriginDay, default);
        var sessions = await scenario.Store.SessionsAsync(scenario.Owner, scenario.Academy, scenario.OriginDay, default);
        var cancelled = Assert.Single(sessions.Sessions, s => s.Id == scenario.Origin);
        Assert.Equal(ClassSessionStatus.Cancelled, cancelled.Status);
        Assert.False(cancelled.Billable);
    }

    [Fact]
    public async Task EnrollmentAvailabilityIncludesReservedRecoveryAtFullSession()
    {
        await using var scenario = await Scenario.CreateAsync(targetCapacity: 1);
        await scenario.ReserveAdvanceAsync();
        var view = await scenario.Store.EnrollmentsAsync(scenario.Owner, scenario.Academy, default);
        var target = Assert.Single(view.DirectoryGroups, x => x.Name == "Grupo de destino");
        var slot = Assert.Single(view.DirectorySlots, x => x.GroupId == target.Id);
        var availability = Assert.Single(await scenario.Store.EnrollmentAvailabilityAsync(scenario.Owner,
            scenario.Academy, target.Id, null, scenario.TargetDay, scenario.TargetDay.AddDays(1), default));
        Assert.Equal(slot.Id, availability.SlotId);
        Assert.Equal(1, availability.MinimumFree); // no habitual enrollment
        Assert.False(availability.Available); // the concrete occurrence is full
        Assert.Contains("recuperaciones reservadas", availability.Issue!);
        Assert.Contains(scenario.TargetDay.ToString("dd/MM/yyyy"), availability.Issue!);
    }

    [Fact]
    public async Task OwnerWithdrawalOfAvailableRecoveryIsPermanentAndAudited()
    {
        await using var scenario = await Scenario.CreateAsync();
        var store = scenario.Store;
        await scenario.StartSessionAsync(scenario.Origin);
        await store.SaveAttendanceAsync(scenario.Owner, scenario.Academy, scenario.Origin,
            [new(scenario.Participant, 0, AttendanceStatus.Excused)], default);
        var right = Assert.Single(await store.RecoveryRightsAsync(scenario.Owner, scenario.Academy, default));
        Assert.True(right.CanWithdraw);
        Assert.False(Assert.Single(await store.RecoveryRightsAsync(scenario.OriginActor, scenario.Academy, default)).CanWithdraw);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => store.WithdrawRecoveryAsync(
            scenario.OriginActor, scenario.Academy, right.Id, null, "No procede", default));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => store.WithdrawRecoveryAsync(
            scenario.Owner, Guid.NewGuid(), right.Id, null, "No procede", default));
        await Assert.ThrowsAsync<RecoveryBookingException>(() => store.WithdrawRecoveryAsync(
            scenario.Owner, scenario.Academy, right.Id, null, "  ", default));

        Assert.True(await store.WithdrawRecoveryAsync(scenario.Owner, scenario.Academy, right.Id, null, "No procede", default));
        Assert.False(await store.WithdrawRecoveryAsync(scenario.Owner, scenario.Academy, right.Id, null, "No procede", default));
        var withdrawn = await scenario.ReadRightAsync(right.Id);
        Assert.True(withdrawn.Revoked);
        Assert.NotNull(withdrawn.WithdrawnAt);
        Assert.Equal("No procede", withdrawn.WithdrawalReason);
        Assert.False(withdrawn.CanWithdraw);
        Assert.Empty(withdrawn.Bookings);
        Assert.True(await scenario.HasAuditAsync(right.Id, "recovery.credit_withdrawn", scenario.Owner));
        var attendance = await store.SessionAttendanceAsync(scenario.Owner, scenario.Academy, scenario.Origin, default);
        Assert.Contains(scenario.Participant, attendance.WithdrawnRecoveryCredits);
        Assert.Equal(AttendanceStatus.Excused, Assert.Single(attendance.Participants).Status);
        await Assert.ThrowsAsync<RecoveryBookingException>(() => store.RecoveryOptionsAsync(
            scenario.Owner, scenario.Academy, right.Id, null, default));
        await Assert.ThrowsAsync<RecoveryBookingException>(() => store.ReserveRecoveryAsync(
            scenario.Owner, scenario.Academy, right.Id, scenario.Target, Guid.NewGuid(), null, default));

        // A later attendance correction must not silently restore a withdrawn credit.
        await store.SaveAttendanceAsync(scenario.Owner, scenario.Academy, scenario.Origin,
            [new(scenario.Participant, 1, AttendanceStatus.Present)], default);
        await store.SaveAttendanceAsync(scenario.Owner, scenario.Academy, scenario.Origin,
            [new(scenario.Participant, 2, AttendanceStatus.Excused)], default);
        await Assert.ThrowsAsync<RecoveryBookingException>(() => store.GrantRecoveryCreditAsync(
            scenario.Owner, scenario.Academy, scenario.Origin, scenario.Participant, 3, default));
        Assert.Equal(withdrawn.WithdrawnAt, (await scenario.ReadRightAsync(right.Id)).WithdrawnAt);
        await scenario.AssertNoEconomicMovementsAsync();
    }

    [Fact]
    public async Task WithdrawingFutureReservationIsAtomicAndRequiresCurrentBooking()
    {
        await using var scenario = await Scenario.CreateAsync();
        var (credit, booking) = await scenario.ReserveAdvanceAsync();
        var store = scenario.Store;
        Assert.False((await scenario.ReadRightAsync(credit)).CanWithdraw);
        await Assert.ThrowsAsync<RecoveryBookingException>(() => store.WithdrawRecoveryAsync(
            scenario.Owner, scenario.Academy, credit, booking, "Fin de vigencia", default));
        await scenario.StartSessionAsync(scenario.Origin);
        Assert.True((await scenario.ReadRightAsync(credit)).CanWithdraw);
        await Assert.ThrowsAsync<RecoveryBookingException>(() => store.WithdrawRecoveryAsync(
            scenario.Owner, scenario.Academy, credit, null, "Fin de vigencia", default));

        var changes = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => store.WithdrawRecoveryAsync(
            scenario.Owner, scenario.Academy, credit, booking, "Fin de vigencia", default)));
        Assert.Single(changes, result => result);
        var withdrawn = await scenario.ReadRightAsync(credit);
        Assert.NotNull(withdrawn.WithdrawnAt);
        Assert.Equal(RecoveryBookingStatus.Cancelled, Assert.Single(withdrawn.Bookings).Status);
        Assert.Empty((await store.SessionAttendanceAsync(scenario.Owner, scenario.Academy, scenario.Target, default)).Participants);
        Assert.True(await scenario.HasAuditAsync(credit, "recovery.credit_withdrawn", scenario.Owner));
        Assert.True(await scenario.HasAuditAsync(booking, "recovery.cancelled_after_withdrawal", scenario.Owner));
        Assert.True(withdrawn.Released); // historical notice is not rewritten
        await scenario.AssertNoEconomicMovementsAsync();
    }

    [Fact]
    public async Task ReservingAndWithdrawingTheSameAvailableCreditCannotBothSucceed()
    {
        await using var scenario = await Scenario.CreateAsync();
        await scenario.StartSessionAsync(scenario.Origin);
        var store = scenario.Store;
        await store.SaveAttendanceAsync(scenario.Owner, scenario.Academy, scenario.Origin,
            [new(scenario.Participant, 0, AttendanceStatus.Excused)], default);
        var right = Assert.Single(await store.RecoveryRightsAsync(scenario.Owner, scenario.Academy, default));
        var results = await Task.WhenAll(Try(async () =>
        {
            await store.ReserveRecoveryAsync(scenario.Owner, scenario.Academy, right.Id, scenario.Target, Guid.NewGuid(), null, default);
        }), Try(async () =>
        {
            await store.WithdrawRecoveryAsync(scenario.Owner, scenario.Academy, right.Id, null, "No procede", default);
        }));
        Assert.Single(results, result => result);
        var final = await scenario.ReadRightAsync(right.Id);
        if (final.WithdrawnAt is not null)
        {
            Assert.True(final.Revoked);
            Assert.Empty(final.Bookings);
        }
        else
        {
            Assert.False(final.Revoked);
            Assert.Equal(RecoveryBookingStatus.Reserved, Assert.Single(final.Bookings).Status);
        }

        static async Task<bool> Try(Func<Task> action)
        {
            try { await action(); return true; }
            catch (Exception ex) when (ex is RecoveryBookingException or DbUpdateConcurrencyException) { return false; }
        }
    }

    [Theory]
    [InlineData(AttendanceStatus.Unrecorded)]
    [InlineData(AttendanceStatus.Present)]
    [InlineData(AttendanceStatus.Absent)]
    public async Task StartedRecoveryCannotBeWithdrawnThroughOrdinaryFlow(AttendanceStatus status)
    {
        await using var scenario = await Scenario.CreateAsync();
        var (credit, booking) = await scenario.ReserveAdvanceAsync();
        await scenario.StartSessionAsync(scenario.Origin);
        if (status == AttendanceStatus.Unrecorded) await scenario.StartSessionAsync(scenario.Target);
        else await scenario.RecordRecoveryAsync(status);
        Assert.False((await scenario.ReadRightAsync(credit)).CanWithdraw);
        await Assert.ThrowsAsync<RecoveryBookingException>(() => scenario.Store.WithdrawRecoveryAsync(
            scenario.Owner, scenario.Academy, credit, booking, "No procede", default));
        Assert.Null((await scenario.ReadRightAsync(credit)).WithdrawnAt);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RemovingTheOriginFromTheEnrollmentInvalidatesItsCredit(bool endEnrollment)
    {
        await using var scenario = await Scenario.CreateAsync();
        var (credit, _) = await scenario.ReserveAdvanceAsync();
        var enrollment = Assert.Single((await scenario.Store.EnrollmentsAsync(scenario.Owner, scenario.Academy, default)).Enrollments);
        if (endEnrollment)
            await scenario.Store.EndEnrollmentAsync(scenario.Owner, scenario.Academy, enrollment.Id, enrollment.Version,
                scenario.OriginDay, default);
        else
            await scenario.Store.ChangeEnrollmentSlotsAsync(scenario.Owner, scenario.Academy, enrollment.Id, enrollment.Version,
                scenario.OriginDay, [scenario.AlternativeSlot], default);

        var right = await scenario.ReadRightAsync(credit);
        Assert.True(right.Revoked);
        Assert.Equal(RecoveryBookingStatus.Cancelled, Assert.Single(right.Bookings).Status);
    }

    [Fact]
    public async Task ConsumedRecoveryRequiresExplicitOwnerReviewBeforeClosingItsOrigin()
    {
        await using var scenario = await Scenario.CreateAsync();
        var (credit, _) = await scenario.ReserveAdvanceAsync();
        await scenario.RecordRecoveryAsync(AttendanceStatus.Present);

        await Assert.ThrowsAsync<RecoveryReviewRequiredException>(() => scenario.Store.AddCalendarClosureAsync(
            scenario.Owner, scenario.Academy, scenario.OriginDay, scenario.OriginDay,
            CalendarExceptionType.Holiday, "Cierre sintético", default));
        Assert.False((await scenario.ReadRightAsync(credit)).Revoked);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => scenario.Store.AddCalendarClosureAsync(
            scenario.OriginActor, scenario.Academy, scenario.OriginDay, scenario.OriginDay,
            CalendarExceptionType.Holiday, "Cierre sintético", default, ownerReview: true));

        await scenario.Store.AddCalendarClosureAsync(scenario.Owner, scenario.Academy, scenario.OriginDay, scenario.OriginDay,
            CalendarExceptionType.Holiday, "Cierre sintético", default, ownerReview: true);
        var reviewed = await scenario.ReadRightAsync(credit);
        Assert.True(reviewed.Revoked);
        var booking = Assert.Single(reviewed.Bookings);
        Assert.Equal(RecoveryBookingStatus.Completed, booking.Status);
        Assert.True(await scenario.HasAuditAsync(booking.Id, "recovery.origin_correction_reviewed", scenario.Owner));
        await scenario.AssertNoEconomicMovementsAsync();
    }

    [Fact]
    public async Task RestoreAfterStartDoesNotChangeTheOriginalRoster()
    {
        await using var scenario = await Scenario.CreateAsync();
        var (credit, _) = await scenario.ReserveAdvanceAsync();
        await scenario.StartSessionAsync(scenario.Origin);

        await Assert.ThrowsAsync<RecoveryBookingException>(() => scenario.Store.RestoreRecoveryOriginAsync(
            scenario.Owner, scenario.Academy, scenario.Origin, scenario.Participant, true, default));
        var participant = Assert.Single((await scenario.Store.SessionAttendanceAsync(
            scenario.Owner, scenario.Academy, scenario.Origin, default)).Participants);
        Assert.True(participant.ReleasedForRecovery);
        Assert.Empty(participant.History);
        Assert.Equal(RecoveryBookingStatus.Reserved, Assert.Single((await scenario.ReadRightAsync(credit)).Bookings).Status);

        var correction = new AttendanceChange(scenario.Participant, 0, AttendanceStatus.Present, true);
        await Assert.ThrowsAsync<RecoveryReviewRequiredException>(() => scenario.Store.SaveAttendanceAsync(
            scenario.OriginActor, scenario.Academy, scenario.Origin, [correction], default));
        Assert.Equal(1, await scenario.Store.SaveAttendanceAsync(scenario.Owner, scenario.Academy, scenario.Origin, [correction], default));
        var corrected = Assert.Single((await scenario.Store.SessionAttendanceAsync(
            scenario.Owner, scenario.Academy, scenario.Origin, default)).Participants);
        Assert.True(corrected.ReleasedForRecovery);
        Assert.Equal(AttendanceStatus.Present, Assert.Single(corrected.History).Status);
        Assert.Equal(RecoveryBookingStatus.Cancelled, Assert.Single((await scenario.ReadRightAsync(credit)).Bookings).Status);
        Assert.True(await scenario.HasAuditAsync(credit, "recovery.advance_notice_attendance_corrected", scenario.Owner));
    }

    [Fact]
    public async Task CancelledOccurrenceDoesNotBlockACompatibleRecoveryAtTheSameTime()
    {
        await using var scenario = await Scenario.CreateAsync();
        var slot = await scenario.AddSlotAsync(scenario.Group, scenario.Teacher, scenario.TargetDay, 12);
        var enrollment = Assert.Single((await scenario.Store.EnrollmentsAsync(scenario.Owner, scenario.Academy, default)).Enrollments);
        await scenario.Store.ChangeEnrollmentSlotsAsync(scenario.Owner, scenario.Academy, enrollment.Id, enrollment.Version,
            scenario.TargetDay, [slot], default);
        await scenario.Store.GenerateSessionsAsync(scenario.Owner, scenario.Academy, scenario.TargetDay, default);
        var credit = await scenario.NotifyAsync();
        Assert.DoesNotContain(await scenario.Store.RecoveryOptionsAsync(scenario.Owner, scenario.Academy, credit, null, default),
            option => option.Id == scenario.Target);
        await scenario.SetOccurrenceCancelledAsync(slot);

        Assert.Contains(await scenario.Store.RecoveryOptionsAsync(scenario.Owner, scenario.Academy, credit, null, default),
            option => option.Id == scenario.Target);
        Assert.NotEqual(Guid.Empty, await scenario.Store.ReserveRecoveryAsync(
            scenario.Owner, scenario.Academy, credit, scenario.Target, Guid.NewGuid(), null, default));
    }

    [Fact]
    public async Task DenialRequiresAReasonAndClosesTheRightWithoutConsumingIt()
    {
        await using var scenario = await Scenario.CreateAsync();
        var (credit, booking) = await scenario.ReserveAdvanceAsync();
        await Assert.ThrowsAsync<RecoveryBookingException>(() => scenario.Store.DenyRecoveryAsync(
            scenario.Owner, scenario.Academy, credit, booking, "Motivo antes de la falta", default));
        await scenario.RecordRecoveryAsync(AttendanceStatus.Absent);
        await Assert.ThrowsAsync<RecoveryBookingException>(() => scenario.Store.DenyRecoveryAsync(
            scenario.OriginActor, scenario.Academy, credit, booking, "   ", default));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => scenario.Store.DenyRecoveryAsync(
            scenario.TargetActor, scenario.Academy, credit, booking, "Motivo sintético", default));
        var changes = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => scenario.Store.DenyRecoveryAsync(
            scenario.OriginActor, scenario.Academy, credit, booking, "  Motivo sintético  ", default)));
        Assert.Single(changes, result => result);
        var denied = Assert.Single((await scenario.ReadRightAsync(credit)).Bookings);
        Assert.Equal(RecoveryBookingStatus.DeniedAfterReview, denied.Status);
        Assert.Equal("Motivo sintético", denied.DenialReason);
        Assert.True(await scenario.HasAuditAsync(booking, "recovery.denied_after_review", scenario.OriginActor));
        await Assert.ThrowsAsync<RecoveryBookingException>(() =>
            scenario.Store.ReopenRecoveryAsync(scenario.Owner, scenario.Academy, credit, booking, default));
        await Assert.ThrowsAsync<RecoveryBookingException>(() =>
            scenario.Store.RecoveryOptionsAsync(scenario.Owner, scenario.Academy, credit, null, default));
        await scenario.AssertNoEconomicMovementsAsync();
    }

    [Fact]
    public async Task ChangingTheOriginServiceInvalidatesItsUnreservedAdvanceNotice()
    {
        await using var scenario = await Scenario.CreateAsync();
        var credit = await scenario.NotifyAsync();
        var groups = await scenario.Store.GroupsAsync(scenario.Owner, scenario.Academy, default);
        var group = Assert.Single(groups.Groups, row => row.Id == scenario.Group);
        var newService = await scenario.Store.AddServiceAsync(scenario.Owner, scenario.Academy, "Servicio alternativo", "", default);
        await scenario.Store.UpdateGroupAsync(scenario.Owner, scenario.Academy, group.Id, group.Version, group.Name,
            newService, [], [], true, default);

        var right = await scenario.ReadRightAsync(credit);
        Assert.True(right.Revoked);
        Assert.Empty(right.Bookings);
    }

    [Fact]
    public async Task ScheduleEditWithActiveEnrollmentKeepsTheExistingProtectionAndReservation()
    {
        await using var scenario = await Scenario.CreateAsync();
        var (credit, booking) = await scenario.ReserveAdvanceAsync();
        var schedules = await scenario.Store.SchedulesAsync(scenario.Owner, scenario.Academy, default);
        var schedule = Assert.Single(schedules.Schedules, row => row.GroupId == scenario.Group && row.Start.Hour == 12);
        var change = new ScheduleInput(schedule.GroupId, schedule.TeacherId, null, schedule.Day,
            new(12, 0), new(13, 30), schedule.Capacity, scenario.OriginDay, schedule.To);
        await Assert.ThrowsAsync<EnrollmentValidationException>(() => scenario.Store.ChangeScheduleAsync(
            scenario.Owner, scenario.Academy, schedule.Id, schedule.Version, change, default));

        var right = await scenario.ReadRightAsync(credit);
        Assert.False(right.Revoked);
        Assert.Contains(right.Bookings, b => b.Id == booking && b.Status == RecoveryBookingStatus.Reserved);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SessionCancellationDistinguishesTheOriginFromTheDestination(bool cancelOrigin)
    {
        await using var scenario = await Scenario.CreateAsync();
        var (credit, booking) = await scenario.ReserveAdvanceAsync();
        var session = cancelOrigin ? scenario.Origin : scenario.Target;
        var impact = await scenario.Store.PreviewSessionCancellationAsync(scenario.Owner, scenario.Academy, session, default);

        Assert.Equal(cancelOrigin ? 1 : 0, impact.AdvanceNotices);
        Assert.Equal(cancelOrigin ? 0 : 1, impact.ReservedRecoveries);
        Assert.Null(impact.Blocker);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            scenario.Store.CancelSessionAsync(scenario.OriginActor, scenario.Academy, impact, "Motivo", null, default));

        Assert.True(await scenario.Store.CancelSessionAsync(scenario.Owner, scenario.Academy, impact, "Cierre puntual", null, default));
        Assert.False(await scenario.Store.CancelSessionAsync(scenario.Owner, scenario.Academy, impact, "Duplicado", true, default));
        var right = await scenario.ReadRightAsync(credit);
        Assert.Equal(cancelOrigin, right.Revoked);
        Assert.Equal(RecoveryBookingStatus.Cancelled, Assert.Single(right.Bookings).Status);
        Assert.True(await scenario.HasAuditAsync(booking,
            cancelOrigin ? "recovery.cancelled_after_origin_correction" : "recovery.target_session_cancelled", scenario.Owner));
        Assert.True(await scenario.HasAuditAsync(session, "session.cancelled", scenario.Owner));
        if (!cancelOrigin)
        {
            Assert.True(right.Released);
            var cancelled = Assert.Single((await scenario.Store.SessionsAsync(scenario.Owner, scenario.Academy,
                scenario.TargetDay, default)).Sessions, s => s.Id == session);
            Assert.True(await scenario.Store.RestoreCancelledSessionAsync(scenario.Owner, scenario.Academy, session,
                cancelled.CancelledAt!.Value, "Restauración de prueba", default));
            Assert.Equal(RecoveryBookingStatus.Cancelled, Assert.Single((await scenario.ReadRightAsync(credit)).Bookings).Status);
            Assert.Empty((await scenario.Store.SessionAttendanceAsync(scenario.Owner, scenario.Academy, session, default)).Participants);
        }
        await scenario.AssertNoEconomicMovementsAsync();
    }

    [Fact]
    public async Task SessionCancellationRejectsStartedSessionsAndConsumedAdvanceNotices()
    {
        await using var scenario = await Scenario.CreateAsync();
        var (credit, _) = await scenario.ReserveAdvanceAsync();
        var target = await scenario.Store.PreviewSessionCancellationAsync(scenario.Owner, scenario.Academy, scenario.Target, default);
        await scenario.RecordRecoveryAsync(AttendanceStatus.Present);
        var origin = await scenario.Store.PreviewSessionCancellationAsync(scenario.Owner, scenario.Academy, scenario.Origin, default);
        Assert.Contains("recuperación", origin.Blocker);
        await Assert.ThrowsAsync<SessionCancellationException>(() =>
            scenario.Store.CancelSessionAsync(scenario.Owner, scenario.Academy, origin, "Motivo", null, default));
        await Assert.ThrowsAsync<SessionCancellationException>(() =>
            scenario.Store.CancelSessionAsync(scenario.Owner, scenario.Academy, target, "Motivo", null, default));
        Assert.False((await scenario.ReadRightAsync(credit)).Revoked);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task HistoricalClosureCorrectionRequiresReviewOfRecoveryDestination(bool attended)
    {
        await using var scenario = await Scenario.CreateAsync();
        var (credit, booking) = await scenario.ReserveAdvanceAsync();
        var store = await scenario.StoreAfterStartAsync(scenario.Target);
        if (attended)
        {
            var participant = Assert.Single((await store.SessionAttendanceAsync(scenario.Owner, scenario.Academy, scenario.Target, default)).Participants);
            await store.SaveAttendanceAsync(scenario.Owner, scenario.Academy, scenario.Target, [new(participant.Id, 0, AttendanceStatus.Present)], default);
        }
        var closure = await store.AddCalendarClosureAsync(scenario.Owner, scenario.Academy, scenario.TargetDay, scenario.TargetDay,
            CalendarExceptionType.Holiday, "Festivo omitido", default);
        var impact = await store.CalendarClosureImpactAsync(scenario.Owner, scenario.Academy, closure, default);
        var row = Assert.Single(impact.Rows, r => r.SessionId == scenario.Target);
        var operation = Guid.NewGuid();
        if (attended)
        {
            Assert.False(row.CanRecordNotHeld);
            await Assert.ThrowsAsync<SessionCancellationException>(() => store.RecordClosureClassNotHeldAsync(scenario.Owner,
                scenario.Academy, closure, impact.Version, scenario.Target, "No celebrada", true, operation, default));
            Assert.Equal(RecoveryBookingStatus.Completed, Assert.Single((await scenario.ReadRightAsync(credit)).Bookings).Status);
        }
        else
        {
            Assert.True(row.CanRecordNotHeld);
            Assert.True(row.RequiresRecoveryConfirmation);
            await Assert.ThrowsAsync<SessionCancellationException>(() => store.RecordClosureClassNotHeldAsync(scenario.Owner,
                scenario.Academy, closure, impact.Version, scenario.Target, "No celebrada", false, operation, default));
            Assert.True(await store.RecordClosureClassNotHeldAsync(scenario.Owner, scenario.Academy, closure,
                impact.Version, scenario.Target, "No celebrada", true, operation, default));
            var right = await scenario.ReadRightAsync(credit);
            Assert.False(right.Revoked);
            Assert.Equal(RecoveryBookingStatus.Cancelled, Assert.Single(right.Bookings).Status);
            Assert.True(await scenario.HasAuditAsync(booking, "recovery.target_session_cancelled", scenario.Owner));
        }
        await scenario.AssertNoEconomicMovementsAsync();
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class Scenario : IAsyncDisposable
    {
        private readonly PostgresFixture postgres = new();
        private ServiceProvider services = null!;
        private DirectoryDb directory = null!;
        public AcademyStore Store { get; private set; } = null!;
        public string Owner { get; private set; } = "";
        public string OriginActor { get; private set; } = "";
        public string TargetActor { get; private set; } = "";
        public Guid Academy { get; private set; }
        public Guid Teacher { get; private set; }
        public Guid Group { get; private set; }
        public Guid Origin { get; private set; }
        public Guid Target { get; private set; }
        public Guid Participant { get; private set; }
        public Guid AlternativeSlot { get; private set; }
        public DateOnly OriginDay { get; private set; }
        public DateOnly TargetDay => OriginDay.AddDays(1);

        public static async Task<Scenario> CreateAsync(int targetCapacity = 3)
        {
            var scenario = new Scenario();
            try
            {
                await scenario.InitializeAsync(targetCapacity);
                return scenario;
            }
            catch
            {
                await scenario.DisposeAsync();
                throw;
            }
        }

        private async Task InitializeAsync(int targetCapacity)
        {
            await postgres.StartAsync();
            var collection = new ServiceCollection();
            collection.AddLogging();
            collection.AddDbContextFactory<DirectoryDb>(options => options.UseNpgsql(postgres.ConnectionString));
            collection.AddIdentityCore<ApplicationUser>().AddEntityFrameworkStores<DirectoryDb>();
            collection.AddTransient<Provisioning>();
            collection.AddTransient<AcademyStore>();
            services = collection.BuildServiceProvider();
            directory = services.GetRequiredService<DirectoryDb>();
            Store = services.GetRequiredService<AcademyStore>();
            await directory.Database.MigrateAsync();
            await using (var schema = AcademyStore.ForTenant(directory, Guid.Empty))
                await schema.Database.MigrateAsync();
            var provision = services.GetRequiredService<Provisioning>();
            const string address = "edge-owner@example.invalid";
            await provision.BootstrapAsync("edge-recovery", "Academia sintética", address, Guid.NewGuid().ToString("N") + "aA!", default);
            var organization = await directory.Organizations.SingleAsync();
            Academy = organization.Id;
            Owner = (await directory.Users.SingleAsync()).Id;
            OriginDay = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeBySystemTimeZoneId(DateTime.UtcNow, organization.TimeZone)).AddDays(2);
            const string originAddress = "edge-origin@example.invalid";
            const string targetAddress = "edge-target@example.invalid";
            Teacher = await Store.CreateTeacherAsync(Owner, Academy, "Docente del origen", "", "", true, originAddress, null, default);
            var receiver = await Store.CreateTeacherAsync(Owner, Academy, "Docente del destino", "", "", true, targetAddress, null, default);
            OriginActor = (await directory.Users.SingleAsync(u => u.Email == originAddress)).Id;
            TargetActor = (await directory.Users.SingleAsync(u => u.Email == targetAddress)).Id;
            var service = await Store.AddServiceAsync(Owner, Academy, "Servicio sintético", "", default);
            Group = await Store.AddGroupAsync(Owner, Academy, "Grupo de origen", service, [], [], default);
            var targetGroup = await Store.AddGroupAsync(Owner, Academy, "Grupo de destino", service, [], [], default);
            var originSlot = await AddSlotAsync(Group, Teacher, OriginDay, 12);
            AlternativeSlot = await AddSlotAsync(Group, Teacher, OriginDay, 14);
            await AddSlotAsync(targetGroup, receiver, TargetDay, 12, targetCapacity);
            await Store.RegisterStudentAsync(Owner, Academy, "Alumno", "Sintético", OriginDay, "", default);
            var student = Assert.Single(await Store.StudentsAsync(Owner, Academy, "Alumno", default));
            await Store.RegisterEnrollmentAsync(Owner, Academy, student.Id, Group, OriginDay, OriginDay.AddDays(2), [originSlot], default);
            await Store.GenerateSessionsAsync(Owner, Academy, OriginDay, default);
            if (OriginDay.Month != TargetDay.Month) await Store.GenerateSessionsAsync(Owner, Academy, TargetDay, default);
            Origin = Assert.Single((await Store.SessionsAsync(Owner, Academy, OriginDay, default)).Sessions,
                session => session.Date == OriginDay && session.LocalStart.Hour == 12).Id;
            Target = Assert.Single((await Store.SessionsAsync(Owner, Academy, TargetDay, default)).Sessions,
                session => session.Group == "Grupo de destino").Id;
            Participant = Assert.Single((await Store.SessionAttendanceAsync(Owner, Academy, Origin, default)).Participants).Id;
        }

        public Task<Guid> AddSlotAsync(Guid group, Guid teacher, DateOnly date, int hour, int capacity = 3) =>
            Store.AddScheduleAsync(Owner, Academy,
                new ScheduleInput(group, teacher, null, date.DayOfWeek, new(hour, 0), new(hour + 1, 0), capacity, date, date.AddDays(2)), default);

        public async Task<Guid> NotifyAsync()
        {
            Assert.True(await Store.NotifyRecoveryTransferAsync(Owner, Academy, Origin, Participant, default));
            return Assert.Single(await Store.RecoveryRightsAsync(Owner, Academy, default)).Id;
        }

        public async Task<(Guid Credit, Guid Booking)> ReserveAdvanceAsync()
        {
            var credit = await NotifyAsync();
            var booking = await Store.ReserveRecoveryAsync(Owner, Academy, credit, Target, Guid.NewGuid(), null, default);
            return (credit, booking);
        }

        public async Task<RecoveryRightView> ReadRightAsync(Guid id) =>
            Assert.Single(await Store.RecoveryRightsAsync(Owner, Academy, default), right => right.Id == id);

        public async Task<AcademyStore> StoreAfterStartAsync(Guid id)
        {
            await using var data = AcademyStore.ForTenant(directory, Academy);
            var starts = await data.Set<ClassSession>().Where(s => s.Id == id).Select(s => s.StartsAt).SingleAsync();
            return new AcademyStore(services.GetRequiredService<IDbContextFactory<DirectoryDb>>(),
                services.GetRequiredService<IServiceScopeFactory>(), new FixedClock(new DateTimeOffset(starts.AddMinutes(10))));
        }

        public async Task StartSessionAsync(Guid id)
        {
            await using var data = AcademyStore.ForTenant(directory, Academy);
            var start = DateTime.UtcNow.AddMinutes(-5);
            await data.Set<ClassSession>().Where(session => session.Id == id)
                .ExecuteUpdateAsync(update => update.SetProperty(session => session.StartsAt, start)
                    .SetProperty(session => session.EndsAt, start.AddHours(1)));
        }

        public async Task RecordRecoveryAsync(AttendanceStatus status)
        {
            await StartSessionAsync(Target);
            var participant = Assert.Single((await Store.SessionAttendanceAsync(Owner, Academy, Target, default)).Participants);
            await Store.SaveAttendanceAsync(Owner, Academy, Target, [new(participant.Id, 0, status)], default);
        }

        public async Task SetOccurrenceCancelledAsync(Guid slot)
        {
            await using var data = AcademyStore.ForTenant(directory, Academy);
            Assert.Equal(1, await data.Set<ClassSession>().Where(session => session.ClassScheduleId == slot)
                .ExecuteUpdateAsync(update => update.SetProperty(session => session.Status, ClassSessionStatus.Cancelled)
                    .SetProperty(session => session.IsBillable, false)));
        }

        public async Task<bool> HasAuditAsync(Guid subject, string action, string actor)
        {
            await using var data = AcademyStore.ForTenant(directory, Academy);
            return await data.Audit.CountAsync(row => row.SubjectId == subject.ToString() &&
                row.Action == action && row.ActorId == actor) == 1;
        }

        public async Task AssertNoEconomicMovementsAsync()
        {
            await using var data = AcademyStore.ForTenant(directory, Academy);
            Assert.False(await data.Set<ChargeAdjustment>().AnyAsync());
            Assert.False(await data.Set<Payment>().AnyAsync());
        }

        public async ValueTask DisposeAsync()
        {
            if (services is not null) await services.DisposeAsync();
            await postgres.DisposeAsync();
        }
    }
}
