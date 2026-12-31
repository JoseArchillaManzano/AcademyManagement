using Academy.Domain.Academic;
using Academy.Domain.Students;
using Academy.Domain.Teachers;
using Microsoft.EntityFrameworkCore;

namespace Academy.Infrastructure.Persistence;

public sealed record CalendarClosure(Guid Id, DateOnly From, DateOnly To, string Reason,
    CalendarExceptionType Type, bool Cancelled);
public sealed record CalendarClass(Guid ScheduleId, Guid GroupId, string Group, Guid TeacherId, string Teacher,
    Guid? RoomId, string? Room, DayOfWeek Day, TimeOnly Start, TimeOnly End, DateOnly From, DateOnly? To, int Capacity, int Enrolled = 0);
public sealed record CalendarDay(DateOnly Date, List<CalendarClass> Classes, List<CalendarClosure> Closures);
public sealed record CalendarWeek(DateOnly Monday, List<CalendarDay> Days, List<CalendarClosure> Closures);

public sealed record CalendarFilters(List<GroupOption> Groups, List<GroupOption> Teachers, List<GroupOption> Rooms, List<GroupOption> Students);

public sealed partial class AcademyStore
{
    public Task<List<CalendarClosure>> CalendarClosuresAsync(string actor, Guid academy, DateOnly from, DateOnly to,
        CancellationToken token, bool includeCancelled = false) =>
        WithTenantAccessAsync(actor, academy, ManageSchedules, false, db =>
            db.Set<CalendarException>().Where(x => x.StartDate < to && x.EndDate > from && (includeCancelled || !x.IsCancelled))
                .OrderBy(x => x.StartDate).ThenBy(x => x.Reason).ThenBy(x => x.Id)
                .Select(x => new CalendarClosure(x.Id, x.StartDate, x.EndDate, x.Reason, x.Type, x.IsCancelled))
                .ToListAsync(token), token);

    public Task<CalendarFilters> CalendarFiltersAsync(string actor, Guid academy, CancellationToken token) =>
        WithTenantAccessAsync(actor, academy, ManageSchedules, false, async db =>
        {
            var groups = await db.Set<ClassGroup>().OrderBy(x => x.Name)
                .Select(x => new GroupOption(x.Id, x.Name)).ToListAsync(token);
            var teachers = await db.Set<Teacher>().OrderBy(x => x.Name)
                .Select(x => new GroupOption(x.Id, x.Name)).ToListAsync(token);
            var rooms = await db.Set<Classroom>().OrderBy(x => x.Name)
                .Select(x => new GroupOption(x.Id, x.Name)).ToListAsync(token);
            var students = await db.Set<Student>().OrderBy(x => x.LastName).ThenBy(x => x.FirstName)
                .Select(x => new GroupOption(x.Id, x.FirstName + " " + x.LastName)).ToListAsync(token);
            return new CalendarFilters(groups, teachers, rooms, students);
        }, token);

    public Task<CalendarWeek> CalendarWeekAsync(string actor, Guid academy, DateOnly? date, Guid? group,
        Guid? teacher, Guid? room, Guid? student, CancellationToken token) =>
        WithTenantAccessAsync(actor, academy, ManageSchedules, false, async db =>
        {
            var day = date ?? DateOnly.FromDateTime(await AcademyLocalTimeAsync(db, token));
            var monday = day.AddDays(-((int)day.DayOfWeek + 6) % 7);
            if (monday.DayNumber > DateOnly.MaxValue.DayNumber - 7) throw new ArgumentOutOfRangeException(nameof(date));
            var end = monday.AddDays(7);
            var classes = await db.Set<ClassSchedule>().Where(x => x.ValidFrom < end &&
                    (x.ValidTo == null || x.ValidTo > monday) && (group == null || x.ClassGroupId == group) &&
                    (teacher == null || x.TeacherId == teacher) && (room == null || x.ClassroomId == room))
                .OrderBy(x => x.StartTime).ThenBy(x => x.Group.Name).ThenBy(x => x.Id)
                .Select(x => new CalendarClass(x.Id, x.ClassGroupId, x.Group.Name, x.TeacherId, x.Teacher.Name,
                    x.ClassroomId, x.Classroom == null ? null : x.Classroom.Name, x.DayOfWeek,
                    x.StartTime, x.EndTime, x.ValidFrom, x.ValidTo, x.Capacity, 0)).ToListAsync(token);
            var scheduleIds = classes.Select(x => x.ScheduleId).ToArray();
            var links = await db.Set<EnrollmentSchedule>().Where(x => scheduleIds.Contains(x.ClassScheduleId) && !x.Enrollment.IsCancelled &&
                    x.ValidFrom < end && (x.ValidTo == null || x.ValidTo > monday))
                .Select(x => new { x.ClassScheduleId, x.Enrollment.StudentId, x.ValidFrom, x.ValidTo })
                .ToListAsync(token);
            var bySchedule = links.ToLookup(x => x.ClassScheduleId);
            var closures = await db.Set<CalendarException>().Where(x => x.StartDate < end && x.EndDate > monday)
                .OrderBy(x => x.StartDate).ThenBy(x => x.Reason)
                .Select(x => new CalendarClosure(x.Id, x.StartDate, x.EndDate, x.Reason, x.Type, x.IsCancelled))
                .ToListAsync(token);

            var days = new List<CalendarDay>(7);
            for (var index = 0; index < 7; index++)
            {
                var current = monday.AddDays(index);
                var dailyClasses = new List<CalendarClass>();
                foreach (var slot in classes.Where(x => x.Day == current.DayOfWeek && x.From <= current &&
                    (x.To == null || x.To > current)))
                {
                    var attendees = bySchedule[slot.ScheduleId].Where(x =>
                        x.ValidFrom <= current && (x.ValidTo == null || x.ValidTo > current)).ToList();
                    if (student == null || attendees.Any(x => x.StudentId == student))
                        dailyClasses.Add(slot with { Enrolled = attendees.Count });
                }
                var dailyClosures = closures.Where(x => !x.Cancelled && x.From <= current && x.To > current).ToList();
                days.Add(new CalendarDay(current, dailyClasses, dailyClosures));
            }
            return new CalendarWeek(monday, days, closures);
        }, token);

    public Task<Guid> AddCalendarClosureAsync(string actor, Guid academy, DateOnly from, DateOnly through,
        CalendarExceptionType type, string reason, CancellationToken token, bool ownerReview = false, string? impactVersion = null) =>
        WithTenantAccessAsync(actor, academy, ManageSchedules, true, async db =>
        {
            reason = reason.Trim();
            if (through < from || through == DateOnly.MaxValue || !Enum.IsDefined(type) || reason.Length is < 1 or > 200)
                throw new ArgumentException("Invalid calendar closure.");
            if (impactVersion is not null &&
                (await CalculateClosureImpactAsync(db, from, through, null, token)).Version != impactVersion)
                throw new ClosureImpactChangedException();
            var now = db.Clock.GetUtcNow().UtcDateTime;
            if (await SessionsInApprovedSettlements(db).AnyAsync(s => s.StartsAt > now &&
                s.Status == ClassSessionStatus.Scheduled && s.OriginDate >= from && s.OriginDate <= through, token))
                throw ApprovedSessionChange();
            if (await db.Set<RecoveryBooking>().AnyAsync(b => b.Status == RecoveryBookingStatus.Reserved &&
                b.Target.Session.StartsAt > now && b.Target.Session.OriginDate >= from &&
                b.Target.Session.OriginDate <= through, token))
                throw new RecoveryBookingException("Reprograma o cancela las recuperaciones de esas fechas antes de registrar el cierre.");
            await InvalidateAdvanceNoticesAsync(db, FutureAdvanceNotices(db, now)
                .Where(p => p.Session.OriginDate >= from && p.Session.OriginDate <= through), actor, ownerReview, token);
            var closure = new CalendarException
            {
                AcademyId = academy, StartDate = from, EndDate = through.AddDays(1), Type = type, Reason = reason
            };
            db.Add(closure);
            await AddGroupAuditAsync(db, actor, closure.Id, "calendar_exception.created", token);
            await QueueAgendaRangeAsync(db, closure.StartDate, closure.EndDate, token);
            await db.SaveChangesAsync(token);
            return closure.Id;
        }, token);

    public Task<bool> CancelCalendarClosureAsync(string actor, Guid academy, Guid id, CancellationToken token,
        string? reviewVersion = null) =>
        WithTenantAccessAsync(actor, academy, ManageSchedules, true, async db =>
        {
            var closure = await db.Set<CalendarException>().SingleOrDefaultAsync(x => x.Id == id, token)
                ?? throw new UnauthorizedAccessException();
            if (closure.IsCancelled) return false;
            if (reviewVersion is not null &&
                (await CalculateClosureReopeningAsync(db, new CalendarClosure(closure.Id, closure.StartDate, closure.EndDate,
                    closure.Reason, closure.Type, closure.IsCancelled), token)).Version != reviewVersion)
                throw new ClosureImpactChangedException();
            var now = db.Clock.GetUtcNow().UtcDateTime;
            if (await SessionsInApprovedSettlements(db).AnyAsync(s => s.StartsAt > now &&
                s.Status == ClassSessionStatus.Cancelled && s.OriginDate >= closure.StartDate && s.OriginDate < closure.EndDate &&
                !db.Set<CalendarException>().Any(c => c.Id != id && !c.IsCancelled &&
                    c.StartDate <= s.OriginDate && c.EndDate > s.OriginDate), token))
                throw ApprovedSessionChange();
            closure.IsCancelled = true;
            await AddGroupAuditAsync(db, actor, id, "calendar_exception.cancelled", token);
            await QueueAgendaRangeAsync(db, closure.StartDate, closure.EndDate, token);
            await db.SaveChangesAsync(token);
            return true;
        }, token);
}
