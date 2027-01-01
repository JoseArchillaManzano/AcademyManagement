using Academy.Application.Academies;
using Academy.Domain.Academic;
using Microsoft.EntityFrameworkCore;

namespace Academy.Infrastructure.Persistence;

public sealed class RecoveryReviewRequiredException(string message) : InvalidOperationException(message);

public sealed partial class AcademyStore
{
    public Task<bool> NotifyRecoveryTransferAsync(string actor, Guid academy, Guid sessionId, Guid participantId,
        CancellationToken token) =>
        WithTenantAccessAsync(actor, academy, AcademyRoles.ManageAttendance, true, async (directory, db) =>
        {
            var scope = await GetAttendanceScopeAsync(directory, db, actor, token);
            var (session, participant) = await GetTransferOrigin(db, scope, sessionId, participantId, token);
            if (participant.ReleasedForRecovery) return false;
            if (!await HasOriginEnrollmentAsync(db, session, participant.EnrollmentId, token) ||
                await db.Set<CalendarException>().AnyAsync(x => !x.IsCancelled && x.StartDate <= session.OriginDate &&
                    session.OriginDate < x.EndDate, token))
                throw new RecoveryBookingException("La sesión de origen o su matrícula ya no admite un aviso previo.");
            var now = db.Clock.GetUtcNow();
            var minutes = RecoveryBookingRules.Minutes(session.StartsAt, session.EndsAt);
            if (session.StartsAt <= now.UtcDateTime || session.Status != ClassSessionStatus.Scheduled || !session.IsBillable || minutes <= 0)
                throw new RecoveryBookingException("El aviso previo requiere una sesión futura con duración válida.");
            var credit = await db.Set<RecoveryCredit>().SingleOrDefaultAsync(x => x.OriginParticipantId == participantId, token);
            if (credit?.WithdrawnAt is not null)
                throw new RecoveryBookingException("La recuperación fue anulada definitivamente por el propietario.");
            if (credit is { IsRevoked: false })
                throw new RecoveryBookingException("Ya existe un derecho activo para esta sesión.");

            if (credit is null)
            {
                credit = new RecoveryCredit
                {
                    AcademyId = academy, OriginParticipantId = participantId, Minutes = minutes,
                    GrantedBy = actor, GrantedAt = now, ManuallyGranted = true
                };
                db.Add(credit);
            }
            credit.Minutes = minutes;
            credit.AdvanceNotice = true;
            credit.IsRevoked = false;
            participant.ReleasedForRecovery = true;
            await AddGroupAuditAsync(db, actor, credit.Id, "recovery.advance_notice", token);
            await db.SaveChangesAsync(token);
            return true;
        }, token);

    public Task<bool> RestoreRecoveryOriginAsync(string actor, Guid academy, Guid sessionId, Guid participantId,
        bool ownerReview, CancellationToken token) =>
        WithTenantAccessAsync(actor, academy, AcademyRoles.ManageAttendance, true, async (directory, db) =>
        {
            var scope = await GetAttendanceScopeAsync(directory, db, actor, token);
            var (session, participant) = await GetTransferOrigin(db, scope, sessionId, participantId, token);
            if (!participant.ReleasedForRecovery) return false;
            if (session.StartsAt <= db.Clock.GetUtcNow().UtcDateTime)
                throw new RecoveryBookingException("La sesión ya comenzó. Registra la incidencia desde su lista de asistencia.");
            if (session.Status != ClassSessionStatus.Scheduled || await RecoveryOccupancy(db, session, token) >= session.Capacity)
                throw new RecoveryBookingException("La sesión original ya no tiene una plaza disponible.");

            var credit = await db.Set<RecoveryCredit>().SingleAsync(x => x.OriginParticipantId == participantId, token);
            var booking = await HeldBooking(db, credit.Id, token);
            var zone = await SessionTimeZoneAsync(db, token);
            var date = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(session.StartsAt, zone));
            if (await HasRecoveryConflict(db, participant.StudentId, session, date, zone, booking?.Id, token))
                throw new RecoveryBookingException("La sesión original se solapa con otra clase del alumno.");
            await ResolveCreditCorrection(db, booking, scope.IsOwner && ownerReview, actor, token);
            participant.ReleasedForRecovery = false;
            credit.IsRevoked = true;
            await AddGroupAuditAsync(db, actor, credit.Id, "recovery.advance_notice_reverted", token);
            await db.SaveChangesAsync(token);
            return true;
        }, token);

    private static async Task<(ClassSession Session, SessionParticipant Participant)> GetTransferOrigin(
        BusinessDb db, AttendanceScope scope, Guid sessionId, Guid participantId, CancellationToken token)
    {
        var session = await scope.Sessions(db).SingleOrDefaultAsync(s => s.Id == sessionId, token)
            ?? throw new UnauthorizedAccessException();
        var participant = await db.Set<SessionParticipant>().SingleOrDefaultAsync(p => p.Id == participantId &&
            p.ClassSessionId == sessionId && p.IsActive && p.EnrollmentId != null, token)
            ?? throw new UnauthorizedAccessException();
        return (session, participant);
    }

    private static Task<bool> HasOriginEnrollmentAsync(BusinessDb db, ClassSession session, Guid? enrollmentId,
        CancellationToken token) =>
        db.Set<EnrollmentSchedule>().AnyAsync(x => x.EnrollmentId == enrollmentId &&
            x.ClassScheduleId == session.ClassScheduleId && !x.Enrollment.IsCancelled &&
            x.ValidFrom <= session.OriginDate && (x.ValidTo == null || session.OriginDate < x.ValidTo), token);

    private static Task<RecoveryBooking?> HeldBooking(BusinessDb db, Guid creditId, CancellationToken token) =>
        db.Set<RecoveryBooking>().Include(b => b.Target).ThenInclude(p => p.Session)
            .SingleOrDefaultAsync(b => b.CreditId == creditId &&
                (b.Status == RecoveryBookingStatus.Reserved || b.Status == RecoveryBookingStatus.Completed ||
                 b.Status == RecoveryBookingStatus.NeedsReview || b.Status == RecoveryBookingStatus.DeniedAfterReview), token);

    private static async Task ResolveCreditCorrection(BusinessDb db, RecoveryBooking? booking, bool ownerReview,
        string actor, CancellationToken token)
    {
        if (booking is null || booking.Status == RecoveryBookingStatus.DeniedAfterReview) return;
        if (booking.Status == RecoveryBookingStatus.Reserved && booking.Target.Session.StartsAt > db.Clock.GetUtcNow().UtcDateTime)
        {
            await CancelRecovery(db, booking, actor, "recovery.cancelled_after_origin_correction", token);
            return;
        }
        if (!ownerReview) throw new RecoveryReviewRequiredException("El propietario debe revisar y confirmar la corrección de esta recuperación.");
        if (booking.Status == RecoveryBookingStatus.Reserved) booking.Status = RecoveryBookingStatus.NeedsReview;
        await AddGroupAuditAsync(db, actor, booking.Id, "recovery.origin_correction_reviewed", token);
    }

    private static async Task InvalidateAdvanceNoticesAsync(BusinessDb db, IQueryable<SessionParticipant> affected,
        string actor, bool ownerReview, CancellationToken token)
    {
        var ids = affected.Select(p => p.Id);
        var credits = await db.Set<RecoveryCredit>().Include(c => c.Origin)
            .Where(c => c.AdvanceNotice && !c.IsRevoked && ids.Contains(c.OriginParticipantId))
            .OrderBy(c => c.Id).ToListAsync(token);
        foreach (var credit in credits)
        {
            await ResolveCreditCorrection(db, await HeldBooking(db, credit.Id, token), ownerReview, actor, token);
            credit.IsRevoked = true;
            credit.Origin.ReleasedForRecovery = false;
            await AddGroupAuditAsync(db, actor, credit.Id, "recovery.advance_notice_invalidated", token);
        }
    }

    private static IQueryable<SessionParticipant> FutureAdvanceNotices(BusinessDb db, DateTime now) =>
        db.Set<SessionParticipant>().Where(p => p.ReleasedForRecovery && p.Session.StartsAt > now);

    private static async Task RecordRecoveryAttendance(BusinessDb db, AttendanceMark mark, string actor,
        CancellationToken token)
    {
        var booking = await db.Set<RecoveryBooking>().Where(b => b.TargetParticipantId == mark.ParticipantId &&
                b.Status != RecoveryBookingStatus.Cancelled)
            .OrderByDescending(b => b.BookedAt).ThenByDescending(b => b.Id).FirstOrDefaultAsync(token);
        if (booking is null) throw new RecoveryBookingException("Esta participación de recuperación ya no está disponible.");
        var status = mark.Status switch
        {
            AttendanceStatus.Present => RecoveryBookingStatus.Completed,
            AttendanceStatus.Absent or AttendanceStatus.Excused => RecoveryBookingStatus.NeedsReview,
            _ => RecoveryBookingStatus.Reserved
        };
        if (booking.Status == status) return;
        if (booking.Status is RecoveryBookingStatus.ReleasedAfterReview or RecoveryBookingStatus.DeniedAfterReview)
        {
            if (status == RecoveryBookingStatus.NeedsReview) return;
            throw new RecoveryBookingException("El derecho ya se resolvió tras la revisión. Consulta su historial antes de cambiar el estado de la recuperación.");
        }
        booking.Status = status;
        await AddGroupAuditAsync(db, actor, booking.Id, status switch
        {
            RecoveryBookingStatus.Completed => "recovery.completed",
            RecoveryBookingStatus.NeedsReview => "recovery.missed",
            _ => "recovery.attendance_reset"
        }, token);
    }
}
