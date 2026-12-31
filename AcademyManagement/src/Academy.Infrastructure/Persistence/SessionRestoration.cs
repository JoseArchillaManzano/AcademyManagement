using Academy.Application.Academies;
using Academy.Domain.Academic;
using Academy.Domain.Billing;
using Microsoft.EntityFrameworkCore;

namespace Academy.Infrastructure.Persistence;

public sealed partial class AcademyStore
{
    public Task<bool> RestoreCancelledSessionAsync(string actor, Guid academy, Guid sessionId, DateTimeOffset expectedCancellation,
        string reason, CancellationToken token) => WithTenantAccessAsync(actor, academy, AcademyRoles.Manage, true,
            db => RestoreCancelledSessionCoreAsync(db, actor, academy, sessionId, expectedCancellation, reason, token), token);

    private static async Task<bool> RestoreCancelledSessionCoreAsync(BusinessDb db, string actor, Guid academy, Guid sessionId,
        DateTimeOffset expectedCancellation, string reason, CancellationToken token)
        {
            reason = RequiredCorrectionReason(reason);
            var session = await db.Set<ClassSession>().SingleOrDefaultAsync(s => s.Id == sessionId, token)
                ?? throw new UnauthorizedAccessException();
            var cancellation = await db.Set<ClassCancellationEvent>().SingleOrDefaultAsync(c =>
                c.SessionId == sessionId && c.CreatedAt == expectedCancellation, token);
            if (cancellation?.RestoredAt != null)
            {
                if (cancellation.RestoredBy == actor && cancellation.RestorationReason == reason) return false;
                throw new DbUpdateConcurrencyException();
            }
            if (session.CancelledAt != expectedCancellation || session.Status != ClassSessionStatus.Cancelled)
                throw new DbUpdateConcurrencyException();

            if (expectedCancellation.UtcDateTime >= session.StartsAt)
                throw new SessionCancellationException("Una clase no celebrada registrada retrospectivamente no se restaura por este procedimiento.");

            var now = db.Clock.GetUtcNow();
            var zone = await SessionTimeZoneAsync(db, token);
            var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime);
            if (session.StartsAt <= now.UtcDateTime)
                throw new SessionCancellationException("Solo se pueden restaurar clases futuras.");
            await RequireOpenFinancialPeriodAsync(db, today, token);
            await RequireOpenFinancialPeriodAsync(db, session.OriginDate, token);
            if (await SessionsInApprovedSettlements(db).AnyAsync(s => s.Id == session.Id, token)) throw ApprovedSessionChange();

            var schedule = await db.Set<ClassSchedule>().Include(s => s.Group).SingleAsync(s => s.Id == session.ClassScheduleId, token);
            var date = session.OriginDate;
            if (schedule.ValidFrom > date || schedule.ValidTo <= date || schedule.DayOfWeek != date.DayOfWeek ||
                !schedule.Group.IsActive || schedule.Group.TeachingServiceId != session.TeachingServiceId ||
                schedule.TeacherId != session.TeacherId || schedule.ClassroomId != session.ClassroomId ||
                ToSessionUtc(date, schedule.StartTime, zone) != session.StartsAt || ToSessionUtc(date, schedule.EndTime, zone) != session.EndsAt ||
                await db.Set<CalendarException>().AnyAsync(c => !c.IsCancelled && c.StartDate <= date && date < c.EndDate, token))
                throw new SessionCancellationException("La franja original ya no está disponible para esta fecha.");
            if (!await db.Set<Academy.Domain.Teachers.Teacher>().AnyAsync(t => t.Id == session.TeacherId && t.IsActive, token) ||
                (session.ClassroomId is Guid room && !await db.Set<Classroom>()
                    .AnyAsync(r => r.Id == room && r.IsActive && r.Capacity >= schedule.Capacity, token)))
                throw new SessionCancellationException("Revisa la disponibilidad del profesor y del aula.");
            if (await db.Set<ClassSession>().AnyAsync(s => s.Id != session.Id && s.Status == ClassSessionStatus.Scheduled &&
                s.StartsAt < session.EndsAt && session.StartsAt < s.EndsAt &&
                (s.ClassGroupId == session.ClassGroupId || s.TeacherId == session.TeacherId ||
                 session.ClassroomId != null && s.ClassroomId == session.ClassroomId), token))
                throw new SessionCancellationException("Hay otra clase que ocupa el grupo, profesor o aula.");

            var plans = await db.Set<EnrollmentSchedule>().Where(l => l.ClassScheduleId == schedule.Id && !l.Enrollment.IsCancelled &&
                l.ValidFrom <= date && (l.ValidTo == null || date < l.ValidTo))
                .Select(l => new ParticipantPlan(l.ClassScheduleId, l.EnrollmentId, l.Enrollment.StudentId, l.ValidFrom, l.ValidTo)).ToListAsync(token);
            if (plans.Count > schedule.Capacity || plans.Select(p => p.StudentId).Distinct().Count() != plans.Count)
                throw new SessionCancellationException("Las matrículas vigentes exceden la capacidad de la clase.");
            foreach (var plan in plans)
            {
                if (await HasRecoveryConflict(db, plan.StudentId, session, date, zone, null, token))
                    throw new SessionCancellationException("Una matrícula tiene otra clase o recuperación en ese horario.");
            }

            if (cancellation is null)
            {
                cancellation = new ClassCancellationEvent
                {
                    Id = Guid.NewGuid(), AcademyId = academy, SessionId = sessionId, GroupId = session.ClassGroupId,
                    Date = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(expectedCancellation, zone).DateTime),
                    CreatedAt = expectedCancellation, CreatedBy = session.CancelledBy!, Reason = session.CancellationReason!
                };
                db.Add(cancellation);
            }
            var corrections = await db.Set<CancellationCorrection>().Where(c => c.CancellationId == cancellation.Id)
                .Include(c => c.SourceCharge).Include(c => c.Applications).ToListAsync(token);
            if (corrections.Any(c => c.Applications.Any(a => a.ReversedAt == null && a.RefundMethod != null)))
                throw new SessionCancellationException("Hay compensaciones devueltas. Se necesita revisión económica explícita antes de restaurar.");
            if (corrections.Any(c => c.Applications.Any(a => a.ReversedAt == null)))
                throw new SessionCancellationException("Hay compensaciones aplicadas. Se necesita revisión económica antes de restaurar.");
            foreach (var source in corrections.Select(c => new DateOnly(c.SourceCharge.Year, c.SourceCharge.Month, 1)).Distinct().Order())
                await RequireOpenFinancialPeriodAsync(db, source, token);
            if (session.StartsAt <= db.Clock.GetUtcNow().UtcDateTime) throw new SessionCancellationException("La clase ya ha comenzado.");

            cancellation.RestoredAt = now;
            cancellation.RestoredOn = today;
            cancellation.RestoredBy = actor;
            cancellation.RestorationReason = reason;
            session.CancelledAt = null;
            session.CancelledBy = null;
            session.CancellationReason = null;
            session.Status = ClassSessionStatus.Scheduled;
            session.IsBillable = true;
            session.IsTeacherPayable = true;
            session.Capacity = schedule.Capacity;
            var participants = await db.Set<SessionParticipant>().Where(p => p.ClassSessionId == session.Id).ToListAsync(token);
            ApplyParticipants(db, session, participants, plans);
            await AddGroupAuditAsync(db, actor, cancellation.Id, "session.restored", token);
            await db.SaveChangesAsync(token);
            var students = participants.Select(p => p.StudentId).Union(plans.Select(p => p.StudentId)).ToArray();
            if (students.Length > 0) await RefreshMonthlyDraftsAsync(db, academy, date, token, students);
            await RefreshTeacherSettlementDraftsAsync(db, academy, MonthRange(date).From, token, session.TeacherId);
            return true;
        }
}
