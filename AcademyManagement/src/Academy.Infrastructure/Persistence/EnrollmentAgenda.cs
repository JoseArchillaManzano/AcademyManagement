using Academy.Domain.Academic;
using Academy.Domain.Billing;
using Microsoft.EntityFrameworkCore;

namespace Academy.Infrastructure.Persistence;

public sealed partial class AcademyStore
{
    private static async Task ReconcileEnrollmentRosterAsync(BusinessDb db, Enrollment enrollment, DateOnly from,
        DateOnly? until, CancellationToken token)
    {
        var today = DateOnly.FromDateTime(await AcademyLocalTimeAsync(db, token));
        if (from < today) from = today;
        if (until <= from) return;

        var sessions = await db.Set<ClassSession>().Where(s => s.ClassGroupId == enrollment.ClassGroupId &&
            s.Status == ClassSessionStatus.Scheduled && s.OriginDate >= from && (until == null || s.OriginDate < until))
            .OrderBy(s => s.OriginDate).ThenBy(s => s.Id)
            .Select(s => new
            {
                Session = s,
                Expected = db.Set<EnrollmentSchedule>().Any(l => l.EnrollmentId == enrollment.Id && !l.Enrollment.IsCancelled &&
                    l.ClassScheduleId == s.ClassScheduleId && l.ValidFrom <= s.OriginDate &&
                    (l.ValidTo == null || s.OriginDate < l.ValidTo)),
                Regular = db.Set<SessionParticipant>().SingleOrDefault(p => p.ClassSessionId == s.Id &&
                    p.EnrollmentId != null && p.StudentId == enrollment.StudentId),
                Occupancy = db.Set<SessionParticipant>().Count(p => p.ClassSessionId == s.Id && p.IsActive && !p.ReleasedForRecovery),
                Recovery = db.Set<SessionParticipant>().Any(p => p.ClassSessionId == s.Id &&
                    p.IsActive && p.EnrollmentId == null && p.StudentId == enrollment.StudentId),
                Closed = db.Set<CalendarException>().Any(c => !c.IsCancelled && c.StartDate <= s.OriginDate && s.OriginDate < c.EndDate),
                Issued = db.Set<MonthlyCharge>().Any(c => c.Status == MonthlyChargeStatus.Issued &&
                    c.Lines.Any(l => l.ClassSessionId == s.Id && l.EnrollmentId == enrollment.Id))
            }).ToListAsync(token);
        var requiresReview = new List<ClassSession>();
        foreach (var row in sessions)
        {
            var participant = row.Regular;
            if (row.Closed) continue;
            var expected = row.Expected;
            var currentlyEnrolled = participant?.IsActive == true && participant.EnrollmentId == enrollment.Id;
            if (currentlyEnrolled == expected) continue;

            if (row.Session.StartsAt <= db.Clock.GetUtcNow().UtcDateTime ||
                (!expected && row.Issued) ||
                (expected && (row.Recovery || row.Occupancy >= row.Session.Capacity || participant?.IsActive == true)) ||
                participant?.ReleasedForRecovery == true)
            {
                requiresReview.Add(row.Session);
                continue;
            }

            ApplyParticipants(db, row.Session, participant is null ? [] : [participant],
                expected ? [new ParticipantPlan(row.Session.ClassScheduleId, enrollment.Id, enrollment.StudentId, from, until)] : []);
        }

        foreach (var month in requiresReview.GroupBy(s => MonthRange(s.OriginDate).From).OrderBy(g => g.Key))
            await KeepRosterReviewAsync(db, month.Key, month.Select(s => s.Id).ToArray(), token);
        if (db.ChangeTracker.HasChanges()) await db.SaveChangesAsync(token);
    }
}
