using Academy.Application.Academies;
using Academy.Domain.Academic;
using Academy.Domain.Students;
using Microsoft.EntityFrameworkCore;

namespace Academy.Infrastructure.Persistence;

public sealed record DashboardActivity(int ActiveStudents, int Admissions, int Departures, int ScheduledSessions,
    int CancelledSessions, int AssignedSeats, int Capacity, int Present, int Absent, int Excused, int Unrecorded, int SessionsWithoutRegister)
{
    public int AttendanceRecorded => Present + Absent + Excused;
    public int AttendanceExpected => AttendanceRecorded + Unrecorded;
    public decimal? AttendanceRate => Percent(Present, AttendanceRecorded);
    public decimal? RegistrationCoverage => Percent(AttendanceRecorded, AttendanceExpected);
    public decimal? OccupancyRate => Percent(AssignedSeats, Capacity);

    private static decimal? Percent(int count, int total) => total == 0 ? null : count * 100m / total;
}

public sealed record DashboardRecoveries(int Available, int Reserved, int NeedsReview, int CompletedInMonth)
{
    public int Pending => Available + Reserved + NeedsReview;
}

public sealed record DashboardUpcomingSession(Guid Id, string Group, string Teacher, DateTime LocalStart);
public sealed record OwnerDashboardView(DateOnly Month, DateOnly Reference, DateOnly Today, DashboardFinance Finance,
    DashboardActivity Activity, DashboardRecoveries Recoveries, List<DashboardUpcomingSession> Upcoming);

public sealed partial class AcademyStore
{
    public Task<OwnerDashboardView> OwnerDashboardAsync(string actor, Guid academy, DateOnly? date, CancellationToken token) =>
        WithTenantAccessAsync(actor, academy, AcademyRoles.Manage, false, async db =>
        {
            var zone = await SessionTimeZoneAsync(db, token);
            var utcNow = db.Clock.GetUtcNow().UtcDateTime;
            var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(utcNow, zone));
            var (first, end) = MonthRange(date ?? today);
            if (first > today) throw new ArgumentOutOfRangeException(nameof(date), "The dashboard requires the current month or an earlier month.");
            var reference = end <= today ? end.AddDays(-1) : today;
            var finance = await ReadDashboardFinanceAsync(db, first, end, today, token);
            var activity = await ReadDashboardActivityAsync(db, first, end, reference, utcNow, token);
            var recoveries = await ReadDashboardRecoveriesAsync(db, first, end, reference, today, utcNow, zone, token);
            var upcoming = await OpenDashboardSessions(db).Where(s => s.StartsAt > utcNow)
                .OrderBy(s => s.StartsAt).ThenBy(s => s.Id).Take(5)
                .Select(s => new { s.Id, Group = s.Group.Name, Teacher = s.Teacher.Name, s.StartsAt }).ToListAsync(token);
            return new OwnerDashboardView(first, reference, today, finance, activity, recoveries, upcoming
                .Select(s => new DashboardUpcomingSession(s.Id, s.Group, s.Teacher,
                    TimeZoneInfo.ConvertTimeFromUtc(s.StartsAt, zone))).ToList());
        }, token);

    private static IQueryable<ClassSession> OpenDashboardSessions(BusinessDb db) =>
        db.Set<ClassSession>().Where(s => s.Status == ClassSessionStatus.Scheduled &&
            !db.Set<CalendarException>().Any(c => !c.IsCancelled && c.StartDate <= s.OriginDate && s.OriginDate < c.EndDate));

    private static async Task<DashboardActivity> ReadDashboardActivityAsync(BusinessDb db, DateOnly first, DateOnly end,
        DateOnly reference, DateTime utcNow, CancellationToken token)
    {
        var enrolled = await db.Set<Enrollment>().Where(e => !e.IsCancelled && e.StartDate <= reference &&
                (e.EndDate == null || reference < e.EndDate) && e.Student.JoinedOn <= reference &&
                (e.Student.LeftOn == null || reference < e.Student.LeftOn))
            .Select(e => e.StudentId).Distinct().CountAsync(token);
        var admissions = await db.Set<Student>().CountAsync(s => s.JoinedOn >= first && s.JoinedOn <= reference, token);
        var departures = await db.Set<Student>().CountAsync(s => s.LeftOn >= first && s.LeftOn <= reference, token);

        var sessions = OpenDashboardSessions(db).Where(s => s.OriginDate >= first && s.OriginDate < end);
        var occupied = await sessions.Select(s => new
        {
            s.Capacity,
            Assigned = db.Set<SessionParticipant>().Count(p => p.ClassSessionId == s.Id && p.IsActive && !p.ReleasedForRecovery)
        }).ToListAsync(token);
        var cancellations = await db.Set<ClassSession>().CountAsync(s => s.OriginDate >= first && s.OriginDate < end &&
            s.Status == ClassSessionStatus.Cancelled, token);

        var attendance = await (
            from session in sessions
            where session.StartsAt <= utcNow
            join p in db.Set<SessionParticipant>() on session.Id equals p.ClassSessionId
            where p.IsActive
            select new
            {
                p.ClassSessionId, p.ReleasedForRecovery,
                Status = db.Set<AttendanceMark>().Where(m => m.ParticipantId == p.Id)
                    .OrderByDescending(m => m.Revision).Select(m => m.Status).FirstOrDefault()
            }).Where(p => !p.ReleasedForRecovery || p.Status != AttendanceStatus.Unrecorded).ToListAsync(token);
        return new DashboardActivity(enrolled, admissions, departures, occupied.Count, cancellations,
            occupied.Sum(s => s.Assigned), occupied.Sum(s => s.Capacity),
            attendance.Count(p => p.Status == AttendanceStatus.Present),
            attendance.Count(p => p.Status == AttendanceStatus.Absent),
            attendance.Count(p => p.Status == AttendanceStatus.Excused),
            attendance.Count(p => p.Status == AttendanceStatus.Unrecorded),
            attendance.GroupBy(p => p.ClassSessionId).Count(g => g.All(p => p.Status == AttendanceStatus.Unrecorded)));
    }
}
