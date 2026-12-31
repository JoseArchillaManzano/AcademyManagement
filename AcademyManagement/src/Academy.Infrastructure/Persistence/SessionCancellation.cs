using Academy.Application.Academies;
using Academy.Domain.Academic;
using Academy.Domain.Billing;
using Academy.Domain.Teachers;
using Microsoft.EntityFrameworkCore;

namespace Academy.Infrastructure.Persistence;

public sealed record SessionCancellationImpact(Guid SessionId, DateTime StartsAt, DateTime EndsAt, Guid TeacherId,
    int RegularParticipants, int ReservedRecoveries, int AdvanceNotices, string? Blocker,
    int IssuedLines, decimal IssuedAmount);

public sealed partial class AcademyStore
{
    public Task<SessionCancellationImpact> PreviewSessionCancellationAsync(string actor, Guid academy, Guid sessionId, CancellationToken token) =>
        WithTenantAccessAsync(actor, academy, AcademyRoles.Manage, false, async db =>
        {
            var session = await db.Set<ClassSession>().SingleOrDefaultAsync(x => x.Id == sessionId, token)
                ?? throw new UnauthorizedAccessException();
            return await CancellationImpactAsync(db, session, token);
        }, token);

    public Task<bool> CancelSessionAsync(string actor, Guid academy, SessionCancellationImpact expected, string reason,
        bool? teacherPayable, CancellationToken token, Guid? operationId = null) =>
        WithTenantAccessAsync(actor, academy, AcademyRoles.Manage, true,
            db => CancelSessionCoreAsync(db, actor, academy, expected, reason, teacherPayable, token, operationId), token);

    private static async Task<bool> CancelSessionCoreAsync(BusinessDb db, string actor, Guid academy,
        SessionCancellationImpact expected, string reason, bool? teacherPayable, CancellationToken token, Guid? operationId = null, bool notHeld = false)
        {
            var session = await db.Set<ClassSession>().SingleOrDefaultAsync(x => x.Id == expected.SessionId, token)
                ?? throw new UnauthorizedAccessException();
            if (operationId is Guid operation && await db.Set<ClassCancellationEvent>()
                .AnyAsync(c => c.Id == operation && c.SessionId == session.Id && c.CreatedBy == actor, token)) return false;
            if (session.CancelledAt is not null) return false;

            reason = reason.Trim();
            if (reason.Length is 0 or > 200)
                throw new SessionCancellationException("Indica un motivo de cancelación de entre 1 y 200 caracteres.");

            await RequireOpenFinancialPeriodAsync(db, session.OriginDate, token);
            var impact = await CancellationImpactAsync(db, session, token, notHeld);
            if (impact.Blocker is not null) throw new SessionCancellationException(impact.Blocker);
            if (impact != expected) throw new DbUpdateConcurrencyException();

            var participants = db.Set<SessionParticipant>().Where(p => p.ClassSessionId == session.Id);
            var targetBookings = await db.Set<RecoveryBooking>().Include(b => b.Target)
                .Where(b => b.Target.ClassSessionId == session.Id && b.Status == RecoveryBookingStatus.Reserved)
                .OrderBy(b => b.Id).ToListAsync(token);
            await InvalidateAdvanceNoticesAsync(db, participants, actor, false, token);
            foreach (var booking in targetBookings.Where(b => b.Status == RecoveryBookingStatus.Reserved))
                await CancelRecovery(db, booking, actor, "recovery.target_session_cancelled", token);

            var students = await participants.Where(p => p.EnrollmentId != null).Select(p => p.StudentId).Distinct().ToArrayAsync(token);
            var cancelledAt = db.Clock.GetUtcNow();
            if ((!notHeld && session.StartsAt <= cancelledAt.UtcDateTime) ||
                (notHeld && session.StartsAt > cancelledAt.UtcDateTime))
                throw new SessionCancellationException(notHeld ? "La situación temporal de la clase ha cambiado. Revisa de nuevo el impacto."
                    : "La clase ya ha comenzado. Revisa el histórico de asistencia.");

            var day = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(cancelledAt, await SessionTimeZoneAsync(db, token)).DateTime);
            var cancellation = new ClassCancellationEvent
            {
                Id = operationId ?? Guid.NewGuid(), AcademyId = academy, SessionId = session.Id, GroupId = session.ClassGroupId,
                Date = day, CreatedAt = cancelledAt, CreatedBy = actor, Reason = reason
            };
            db.Add(cancellation);
            await RegisterCancellationCorrectionsAsync(db, cancellation, token);

            session.Status = ClassSessionStatus.Cancelled;
            session.IsBillable = false;
            session.IsTeacherPayable = teacherPayable;
            session.CancellationReason = reason;
            session.CancelledAt = cancelledAt;
            session.CancelledBy = actor;
            await AddGroupAuditAsync(db, actor, session.Id, "session.cancelled", token);
            if (notHeld)
                await AddGroupAuditAsync(db, actor, cancellation.Id, "session.not_held_recorded", token);

            if (teacherPayable is bool payable)
            {
                var decision = new TeacherSessionPayDecision { AcademyId = academy, ClassSessionId = session.Id,
                    ClassGroupId = session.ClassGroupId, Payable = payable, Reason = reason, DecidedBy = actor, DecidedAt = cancelledAt };
                db.Add(decision);
                await AddGroupAuditAsync(db, actor, decision.Id, "settlement.session_pay_decided", token);
            }
            await db.SaveChangesAsync(token);

            if (students.Length > 0) await RefreshMonthlyDraftsAsync(db, academy, session.OriginDate, token, students);
            await RefreshTeacherSettlementDraftsAsync(db, academy, MonthRange(session.OriginDate).From, token, session.TeacherId);
            return true;
        }

    private static async Task<SessionCancellationImpact> CancellationImpactAsync(BusinessDb db, ClassSession session, CancellationToken token, bool notHeld = false)
    {
        var now = db.Clock.GetUtcNow().UtcDateTime;
        var month = MonthRange(session.OriginDate).From;
        var participants = db.Set<SessionParticipant>().Where(p => p.ClassSessionId == session.Id);
        var originCredits = db.Set<RecoveryCredit>().Where(c => c.AdvanceNotice && !c.IsRevoked &&
            participants.Any(p => p.Id == c.OriginParticipantId));
        var targetBookings = db.Set<RecoveryBooking>().Where(b => b.Target.ClassSessionId == session.Id &&
            b.Status == RecoveryBookingStatus.Reserved);

        string? blocker = null;
        if (session.Status != ClassSessionStatus.Scheduled || (!notHeld && session.StartsAt <= now) ||
            (notHeld && session.StartsAt > now))
            blocker = notHeld ? "Solo se pueden corregir clases programadas cuya hora de inicio ya pasó."
                : "Solo se pueden cancelar clases programadas que aún no han comenzado.";
        else if (await db.Set<FinancialPeriod>().AnyAsync(p => p.Month == month && p.IsClosed, token))
            blocker = "El periodo económico está cerrado. Revisa el cierre mensual.";
        else if (await SessionsInApprovedSettlements(db).AnyAsync(s => s.Id == session.Id, token))
            blocker = ApprovedSessionChange().Message;
        else if (await db.Set<RecoveryBooking>().AnyAsync(b => originCredits.Any(c => c.Id == b.CreditId) &&
            (b.Status == RecoveryBookingStatus.Completed || b.Status == RecoveryBookingStatus.NeedsReview ||
             b.Status == RecoveryBookingStatus.Reserved && b.Target.Session.StartsAt <= now), token))
            blocker = "Un aviso de esta clase tiene una recuperación ya iniciada o pendiente de revisión. Revisa su historial antes de cancelar.";

        var issued = await db.Set<MonthlyCharge>().Where(c => c.Status == MonthlyChargeStatus.Issued)
            .SelectMany(c => c.Lines).Where(l => l.ClassSessionId == session.Id && l.Amount > 0)
            .Select(l => l.Amount).ToListAsync(token);
        return new SessionCancellationImpact(session.Id, session.StartsAt, session.EndsAt, session.TeacherId,
            await participants.CountAsync(p => p.EnrollmentId != null && p.IsActive, token),
            await targetBookings.CountAsync(token), await originCredits.CountAsync(token), blocker, issued.Count, issued.Sum());
    }
}

public sealed class SessionCancellationException(string message) : InvalidOperationException(message);
