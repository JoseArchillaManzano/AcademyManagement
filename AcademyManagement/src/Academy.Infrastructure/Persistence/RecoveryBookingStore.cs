using Academy.Application.Academies;
using Academy.Domain.Academic;
using Microsoft.EntityFrameworkCore;

namespace Academy.Infrastructure.Persistence;

public sealed record RecoveryOption(Guid Id, string Group, string Teacher, DateTime Start, int Seats);
public sealed record RecoveryReservationView(Guid Id, string Group, DateTime Start, RecoveryBookingStatus Status, bool CanCancel, string? DenialReason);
public sealed record RecoveryRightView(Guid Id, Guid OriginSessionId, Guid StudentId, string Student, string Group, DateTime OriginStart, int Minutes,
    bool Revoked, bool AdvanceNotice, bool Released, List<RecoveryReservationView> Bookings,
    bool CanWithdraw, DateTime? WithdrawnAt, string? WithdrawalReason, string? WithdrawalBlockedReason);

public sealed partial class AcademyStore
{
    public Task<List<RecoveryRightView>> RecoveryRightsAsync(string actor, Guid academy, CancellationToken token) =>
        WithTenantAccessAsync(actor, academy, AcademyRoles.ManageAttendance, false, async (directory, db) =>
        {
            var scope = await GetAttendanceScopeAsync(directory, db, actor, token);
            var zone = await SessionTimeZoneAsync(db, token);
            var now = db.Clock.GetUtcNow().UtcDateTime;
            var rights = await ScopedCredits(db, scope).OrderByDescending(x => x.Origin.Session.StartsAt)
                .Select(x => new
                {
                    x.Id, OriginSessionId = x.Origin.ClassSessionId, x.Origin.StudentId, Group = x.Origin.Session.Group.Name, OriginStart = x.Origin.Session.StartsAt,
                    x.Minutes, x.IsRevoked, x.AdvanceNotice, x.Origin.ReleasedForRecovery, x.WithdrawnAt, x.WithdrawalReason,
                    Bookings = db.Set<RecoveryBooking>().Where(b => b.CreditId == x.Id).OrderByDescending(b => b.BookedAt)
                        .Select(b => new { b.Id, Group = b.Target.Session.Group.Name, Start = b.Target.Session.StartsAt, b.Status, b.DenialReason }).ToList()
                }).ToListAsync(token);
            var ids = rights.Select(x => x.StudentId).Distinct().ToArray();
            var students = await db.Set<Academy.Domain.Students.Student>().Where(x => ids.Contains(x.Id))
                .ToDictionaryAsync(x => x.Id, x => x.FirstName + " " + x.LastName, token);
            return rights.Select(x =>
            {
                var held = x.Bookings.FirstOrDefault(b => RecoveryBookingRules.HoldsRight(b.Status));
                var eligible = scope.IsOwner && !x.IsRevoked && x.Minutes > 0 &&
                    (held is null || held.Status == RecoveryBookingStatus.Reserved && held.Start > now);
                var futureOrigin = x.AdvanceNotice && x.OriginStart > now;
                var canWithdraw = eligible && !futureOrigin;
                return new RecoveryRightView(x.Id, x.OriginSessionId, x.StudentId, students[x.StudentId], x.Group,
                    TimeZoneInfo.ConvertTimeFromUtc(x.OriginStart, zone), x.Minutes, x.IsRevoked, x.AdvanceNotice,
                    x.ReleasedForRecovery, x.Bookings.Select(b => new RecoveryReservationView(b.Id, b.Group,
                        TimeZoneInfo.ConvertTimeFromUtc(b.Start, zone), b.Status, b.Start > now, b.DenialReason)).ToList(),
                    canWithdraw, x.WithdrawnAt is { } withdrawn ? TimeZoneInfo.ConvertTime(withdrawn, zone).DateTime : null, x.WithdrawalReason,
                    eligible && futureOrigin ? "La sesión de origen aún no ha comenzado. Revisa el aviso previo." : null);
            }).ToList();
        }, token);

    public Task<List<RecoveryOption>> RecoveryOptionsAsync(string actor, Guid academy, Guid creditId, Guid? replacing,
        CancellationToken token) =>
        WithTenantAccessAsync(actor, academy, AcademyRoles.ManageAttendance, false, async (directory, db) =>
        {
            var scope = await GetAttendanceScopeAsync(directory, db, actor, token);
            var credit = await GetScopedCredit(db, scope, creditId, token);
            var now = db.Clock.GetUtcNow().UtcDateTime;
            await CheckRecoveryRight(db, credit, replacing, now, token);
            var zone = await SessionTimeZoneAsync(db, token);
            var sessions = await db.Set<ClassSession>().Include(s => s.Group).Include(s => s.Teacher)
                .Where(x => x.Id != credit.Origin.ClassSessionId && x.TeachingServiceId == credit.Origin.Session.TeachingServiceId &&
                    x.Status == ClassSessionStatus.Scheduled && x.Group.IsActive && x.StartsAt > now)
                .OrderBy(x => x.StartsAt).ThenBy(x => x.Id).ToListAsync(token);
            var available = new List<RecoveryOption>();
            foreach (var target in sessions)
            {
                var seats = await CheckRecoveryTarget(db, credit, target, replacing, now, zone, token);
                if (seats > 0) available.Add(new RecoveryOption(target.Id, target.Group.Name, target.Teacher.Name,
                    TimeZoneInfo.ConvertTimeFromUtc(target.StartsAt, zone), seats));
            }
            return available;
        }, token);

    public Task<Guid> ReserveRecoveryAsync(string actor, Guid academy, Guid creditId, Guid targetId, Guid operationId,
        Guid? replacing, CancellationToken token) =>
        WithTenantAccessAsync(actor, academy, AcademyRoles.ManageAttendance, true, async (directory, db) =>
        {
            if (operationId == Guid.Empty) throw new ArgumentException("Invalid recovery operation.");
            var scope = await GetAttendanceScopeAsync(directory, db, actor, token);
            var credit = await GetScopedCredit(db, scope, creditId, token);
            var replay = await db.Set<RecoveryBooking>().Include(x => x.Target)
                .SingleOrDefaultAsync(x => x.OperationId == operationId, token);
            if (replay is not null)
            {
                if (replay.CreditId == creditId && replay.Target.ClassSessionId == targetId && replay.BookedBy == actor) return replay.Id;
                throw new DbUpdateConcurrencyException();
            }

            var now = db.Clock.GetUtcNow();
            var old = await CheckRecoveryRight(db, credit, replacing, now.UtcDateTime, token);
            var target = await db.Set<ClassSession>().Include(x => x.Group).SingleOrDefaultAsync(s => s.Id == targetId, token)
                ?? throw new UnauthorizedAccessException();
            var zone = await SessionTimeZoneAsync(db, token);
            if (await CheckRecoveryTarget(db, credit, target, replacing, now.UtcDateTime, zone, token) <= 0)
                throw new RecoveryBookingException("La sesión ya no es compatible, se solapa o no tiene plazas libres.");

            if (old is not null)
            {
                await CancelRecovery(db, old, actor, "recovery.reprogrammed", token);
                await db.SaveChangesAsync(token);
            }

            var participant = await db.Set<SessionParticipant>().SingleOrDefaultAsync(p =>
                p.ClassSessionId == target.Id && p.StudentId == credit.Origin.StudentId && p.EnrollmentId == null, token);
            if (participant is { IsActive: true })
                throw new RecoveryBookingException("El alumno ya figura en esta sesión.");
            if (participant is null)
            {
                participant = new SessionParticipant
                {
                    AcademyId = academy, ClassSessionId = target.Id, ClassGroupId = target.ClassGroupId,
                    StudentId = credit.Origin.StudentId
                };
                db.Add(participant);
            }
            participant.IsActive = true;
            var booking = new RecoveryBooking
            {
                AcademyId = academy, CreditId = creditId, TargetParticipantId = participant.Id,
                OperationId = operationId, BookedBy = actor, BookedAt = now, Minutes = credit.Minutes
            };
            db.Add(booking);
            await AddGroupAuditAsync(db, actor, booking.Id, "recovery.reserved", token);
            await db.SaveChangesAsync(token);
            return booking.Id;
        }, token);

    public Task<bool> CancelRecoveryAsync(string actor, Guid academy, Guid creditId, Guid bookingId, CancellationToken token) =>
        ChangeRecoveryBookingAsync(actor, academy, creditId, bookingId, review: false, token);

    public Task<bool> ReopenRecoveryAsync(string actor, Guid academy, Guid creditId, Guid bookingId, CancellationToken token) =>
        ChangeRecoveryBookingAsync(actor, academy, creditId, bookingId, review: true, token);

    public Task<bool> DenyRecoveryAsync(string actor, Guid academy, Guid creditId, Guid bookingId, string reason,
        CancellationToken token) =>
        WithTenantAccessAsync(actor, academy, AcademyRoles.ManageAttendance, true, async (directory, db) =>
        {
            reason = reason.Trim();
            if (reason.Length is < 1 or > 500)
                throw new RecoveryBookingException("Introduce un motivo de entre 1 y 500 caracteres.");
            var scope = await GetAttendanceScopeAsync(directory, db, actor, token);
            var credit = await GetScopedCredit(db, scope, creditId, token);
            var booking = await db.Set<RecoveryBooking>().SingleOrDefaultAsync(b => b.Id == bookingId && b.CreditId == creditId, token)
                ?? throw new UnauthorizedAccessException();
            if (booking.Status == RecoveryBookingStatus.DeniedAfterReview && booking.DenialReason == reason) return false;
            if (credit.IsRevoked || booking.Status != RecoveryBookingStatus.NeedsReview)
                throw new RecoveryBookingException("Solo se puede denegar definitivamente un derecho pendiente de revisión.");
            booking.Status = RecoveryBookingStatus.DeniedAfterReview;
            booking.DenialReason = reason;
            await AddGroupAuditAsync(db, actor, booking.Id, "recovery.denied_after_review", token);
            await db.SaveChangesAsync(token);
            return true;
        }, token);

    public Task<bool> WithdrawRecoveryAsync(string actor, Guid academy, Guid creditId, Guid? expectedBookingId,
        string reason, CancellationToken token) =>
        WithTenantAccessAsync(actor, academy, AcademyRoles.Manage, true, async (directory, db) =>
        {
            reason = reason.Trim();
            if (reason.Length is < 1 or > 500)
                throw new RecoveryBookingException("Introduce un motivo de entre 1 y 500 caracteres.");
            var scope = await GetAttendanceScopeAsync(directory, db, actor, token);
            if (!scope.IsOwner) throw new UnauthorizedAccessException();
            var credit = await GetScopedCredit(db, scope, creditId, token);
            if (credit.WithdrawnAt is not null && credit.WithdrawalReason == reason) return false;
            if (credit.IsRevoked || credit.Minutes <= 0)
                throw new RecoveryBookingException("Solo se pueden anular recuperaciones disponibles o con reserva futura.");

            var now = db.Clock.GetUtcNow();
            if (credit.AdvanceNotice && credit.Origin.Session.StartsAt > now.UtcDateTime)
                throw new RecoveryBookingException("La sesión de origen aún no ha comenzado. Revisa el aviso previo desde la sesión original.");
            var held = await HeldBooking(db, credit.Id, token);
            if (held?.Id != expectedBookingId)
                throw new RecoveryBookingException("La reserva ha cambiado. Actualiza la lista y revisa de nuevo la anulación.");
            if (held is not null && (held.Status != RecoveryBookingStatus.Reserved || held.Target.Session.StartsAt <= now.UtcDateTime))
                throw new RecoveryBookingException("La recuperación ya comenzó o requiere revisión. Utiliza el procedimiento de asistencia o revisión.");
            if (held is not null)
                await CancelRecovery(db, held, actor, "recovery.cancelled_after_withdrawal", token);

            credit.IsRevoked = true;
            credit.WithdrawnAt = now;
            credit.WithdrawalReason = reason;
            await AddGroupAuditAsync(db, actor, credit.Id, "recovery.credit_withdrawn", token);
            await db.SaveChangesAsync(token);
            return true;
        }, token);

    private Task<bool> ChangeRecoveryBookingAsync(string actor, Guid academy, Guid creditId, Guid bookingId, bool review,
        CancellationToken token) =>
        WithTenantAccessAsync(actor, academy, AcademyRoles.ManageAttendance, true, async (directory, db) =>
        {
            var scope = await GetAttendanceScopeAsync(directory, db, actor, token);
            var credit = await GetScopedCredit(db, scope, creditId, token);
            var booking = await db.Set<RecoveryBooking>().Include(x => x.Target).ThenInclude(p => p.Session)
                .SingleOrDefaultAsync(x => x.Id == bookingId && x.CreditId == credit.Id, token)
                ?? throw new UnauthorizedAccessException();
            if (review)
            {
                if (booking.Status == RecoveryBookingStatus.ReleasedAfterReview) return false;
                if (credit.IsRevoked || booking.Status != RecoveryBookingStatus.NeedsReview)
                    throw new RecoveryBookingException("Solo se puede rehabilitar un derecho pendiente por falta a la recuperación.");
                booking.Status = RecoveryBookingStatus.ReleasedAfterReview;
                await AddGroupAuditAsync(db, actor, booking.Id, "recovery.reopened_after_review", token);
            }
            else
            {
                if (booking.Status == RecoveryBookingStatus.Cancelled) return false;
                if (booking.Status != RecoveryBookingStatus.Reserved || booking.Target.Session.StartsAt <= db.Clock.GetUtcNow().UtcDateTime)
                    throw new RecoveryBookingException("Solo se puede cancelar anticipadamente una reserva pendiente.");
                await CancelRecovery(db, booking, actor, "recovery.cancelled", token);
            }
            await db.SaveChangesAsync(token);
            return true;
        }, token);

    private static IQueryable<RecoveryCredit> ScopedCredits(BusinessDb db, AttendanceScope scope) =>
        db.Set<RecoveryCredit>().Where(x => scope.IsOwner || x.Origin.Session.TeacherId == scope.TeacherId);

    private static async Task<RecoveryCredit> GetScopedCredit(BusinessDb db, AttendanceScope scope, Guid creditId,
        CancellationToken token) =>
        await ScopedCredits(db, scope).Include(x => x.Origin).ThenInclude(p => p.Session)
            .SingleOrDefaultAsync(x => x.Id == creditId, token) ?? throw new UnauthorizedAccessException();

    private static async Task<RecoveryBooking?> CheckRecoveryRight(BusinessDb db, RecoveryCredit credit, Guid? replacing,
        DateTime now, CancellationToken token)
    {
        if (credit.IsRevoked || credit.Minutes <= 0)
            throw new RecoveryBookingException("Este derecho no está disponible para reservar.");
        if (credit.AdvanceNotice)
        {
            var origin = credit.Origin.Session;
            if (!credit.Origin.IsActive || origin.Status != ClassSessionStatus.Scheduled || !origin.IsBillable ||
                RecoveryBookingRules.Minutes(origin.StartsAt, origin.EndsAt) != credit.Minutes ||
                (origin.StartsAt > now && await db.Set<CalendarException>().AnyAsync(x => !x.IsCancelled && x.StartDate <= origin.OriginDate &&
                    origin.OriginDate < x.EndDate, token)) ||
                !await HasOriginEnrollmentAsync(db, origin, credit.Origin.EnrollmentId, token))
                throw new RecoveryBookingException("La sesión de origen o su matrícula ya no admite esta recuperación.");
        }
        var booking = await HeldBooking(db, credit.Id, token);
        if (replacing is null && booking is null) return null;
        if (booking is { Status: RecoveryBookingStatus.Reserved } && booking.Id == replacing &&
            booking.Target.Session.StartsAt > now) return booking;
        throw new RecoveryBookingException("El derecho ya tiene una reserva o requiere revisión.");
    }

    private static async Task<int> CheckRecoveryTarget(BusinessDb db, RecoveryCredit credit, ClassSession target,
        Guid? replacing, DateTime now, TimeZoneInfo zone, CancellationToken token)
    {
        if (target.Id == credit.Origin.ClassSessionId || target.StartsAt <= now ||
            target.Status != ClassSessionStatus.Scheduled || !target.Group.IsActive ||
            target.TeachingServiceId != credit.Origin.Session.TeachingServiceId ||
            RecoveryBookingRules.Minutes(target.StartsAt, target.EndsAt) != credit.Minutes ||
            await db.Set<CalendarException>().AnyAsync(x => !x.IsCancelled &&
                x.StartDate <= target.OriginDate && target.OriginDate < x.EndDate, token))
            return 0;

        var studentId = credit.Origin.StudentId;
        var date = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(target.StartsAt, zone));
        var level = await db.Set<StudentAcademicRecord>().Where(x => x.StudentId == studentId &&
                x.AcademicYear.StartDate <= date && date < x.AcademicYear.EndDate)
            .OrderByDescending(x => x.AcademicYear.StartDate).ThenBy(x => x.AcademicYearId)
            .Select(x => (Guid?)x.EducationLevelId).FirstOrDefaultAsync(token);
        var levels = await db.Set<ClassGroupEducationLevel>().Where(x => x.ClassGroupId == target.ClassGroupId)
            .Select(x => x.EducationLevelId).ToListAsync(token);
        if (levels.Count > 0 && (level is null || !levels.Contains(level.Value))) return 0;

        if (await db.Set<SessionParticipant>().AnyAsync(p => p.ClassSessionId == target.Id &&
                p.StudentId == studentId && p.IsActive, token)) return 0;
        if (await HasRecoveryConflict(db, studentId, target, date, zone, replacing, token)) return 0;
        return target.Capacity - await RecoveryOccupancy(db, target, token);
    }

    private static Task<bool> HasRecoveryConflict(BusinessDb db, Guid studentId, ClassSession target, DateOnly date,
        TimeZoneInfo zone, Guid? replacing, CancellationToken token)
    {
        var start = TimeOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(target.StartsAt, zone));
        var end = TimeOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(target.EndsAt, zone));
        return Check();

        async Task<bool> Check()
        {
            var regular = await db.Set<EnrollmentSchedule>().AnyAsync(x => x.Enrollment.StudentId == studentId &&
                !x.Enrollment.IsCancelled && x.ValidFrom <= date && (x.ValidTo == null || date < x.ValidTo) &&
                x.Schedule.DayOfWeek == date.DayOfWeek &&
                (db.Set<ClassSession>().Any(s => s.ClassScheduleId == x.ClassScheduleId && s.OriginDate == date &&
                    s.Status == ClassSessionStatus.Scheduled && s.StartsAt < target.EndsAt && target.StartsAt < s.EndsAt &&
                    !db.Set<SessionParticipant>().Any(p => p.ClassSessionId == s.Id && p.StudentId == studentId && p.ReleasedForRecovery)) ||
                 (!db.Set<ClassSession>().Any(s => s.ClassScheduleId == x.ClassScheduleId && s.OriginDate == date) &&
                    x.Schedule.StartTime < end && start < x.Schedule.EndTime)), token);
            if (regular) return true;
            return await db.Set<RecoveryBooking>().AnyAsync(x => x.Id != replacing && x.Status == RecoveryBookingStatus.Reserved &&
                x.Target.StudentId == studentId && x.Target.Session.Status == ClassSessionStatus.Scheduled && x.Target.Session.StartsAt < target.EndsAt &&
                target.StartsAt < x.Target.Session.EndsAt, token);
        }
    }

    private static async Task<int> RecoveryOccupancy(BusinessDb db, ClassSession session, CancellationToken token)
    {
        var typical = await db.Set<EnrollmentSchedule>().CountAsync(x => x.ClassScheduleId == session.ClassScheduleId &&
            !x.Enrollment.IsCancelled && x.ValidFrom <= session.OriginDate &&
            (x.ValidTo == null || session.OriginDate < x.ValidTo) &&
            !db.Set<SessionParticipant>().Any(p => p.ClassSessionId == session.Id &&
                p.StudentId == x.Enrollment.StudentId && p.ReleasedForRecovery), token);
        var booked = await db.Set<SessionParticipant>().CountAsync(x => x.ClassSessionId == session.Id &&
            x.EnrollmentId == null && x.IsActive, token);
        return typical + booked;
    }

    private static async Task CancelRecovery(BusinessDb db, RecoveryBooking booking, string actor, string reason,
        CancellationToken token)
    {
        booking.Status = RecoveryBookingStatus.Cancelled;
        booking.Target.IsActive = false;
        await AddGroupAuditAsync(db, actor, booking.Id, reason, token);
    }
}

public sealed class RecoveryBookingException(string message) : InvalidOperationException(message);
