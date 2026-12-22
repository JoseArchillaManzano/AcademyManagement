using Academy.Domain.Academic;
using Academy.Domain.Teachers;
using Microsoft.EntityFrameworkCore;

namespace Academy.Infrastructure.Persistence;

public sealed record ScheduleInput(Guid GroupId, Guid TeacherId, Guid? RoomId, DayOfWeek Day, TimeOnly Start,
    TimeOnly End, int Capacity, DateOnly From, DateOnly? To);
public sealed record ScheduleRow(Guid Id, string Group, string Teacher, string? Room, DayOfWeek Day, TimeOnly Start,
    TimeOnly End, int Capacity, DateOnly From, DateOnly? To, Guid GroupId, Guid TeacherId, Guid? RoomId, uint Version);
public sealed record ScheduleOccupancy(int Capacity, List<GroupOption> Students, bool CanEnroll);
public sealed record SchedulesView(List<ScheduleRow> Schedules, List<GroupOption> Groups, List<GroupOption> Teachers,
    List<ClassroomRow> Rooms, DateOnly Today);

public sealed partial class AcademyStore
{
    private const string ManageSchedules = "schedules.manage";

    public Task<SchedulesView> SchedulesAsync(string actor, Guid academy, CancellationToken token) =>
        WithTenantAccessAsync(actor, academy, ManageSchedules, false, async db =>
        {
            var schedules = await db.Set<ClassSchedule>().OrderBy(x => (7 + (int)x.DayOfWeek - 1) % 7)
                .ThenBy(x => x.StartTime).ThenBy(x => x.Group.Name).ThenBy(x => x.ValidFrom)
                .Select(x => new ScheduleRow(x.Id, x.Group.Name, x.Teacher.Name,
                    x.Classroom == null ? null : x.Classroom.Name, x.DayOfWeek,
                    x.StartTime, x.EndTime, x.Capacity, x.ValidFrom, x.ValidTo, x.ClassGroupId, x.TeacherId,
                    x.ClassroomId, EF.Property<uint>(x, "Version"))).ToListAsync(token);
            var groups = await db.Set<ClassGroup>().Where(x => x.IsActive).OrderBy(x => x.Name)
                .Select(x => new GroupOption(x.Id, x.Name, x.IsActive)).ToListAsync(token);
            var teachers = await db.Set<Teacher>().Where(x => x.IsActive).OrderBy(x => x.Name)
                .Select(x => new GroupOption(x.Id, x.Name, x.IsActive)).ToListAsync(token);
            var rooms = await db.Set<Classroom>().Where(x => x.IsActive).OrderBy(x => x.Name)
                .Select(x => new ClassroomRow(x.Id, x.Name, x.Capacity, x.IsActive, EF.Property<uint>(x, "Version"))).ToListAsync(token);
            var now = await AcademyLocalTimeAsync(db, token);
            return new SchedulesView(schedules, groups, teachers, rooms, DateOnly.FromDateTime(now));
        }, token);

    public Task<ScheduleOccupancy?> ScheduleOccupancyAsync(string actor, Guid academy, Guid id, DateOnly date, CancellationToken token) =>
        WithTenantAccessAsync<ScheduleOccupancy?>(actor, academy, ManageSchedules, false, async (directory, db) =>
        {
            var slot = await db.Set<ClassSchedule>().Where(x => x.Id == id && x.ValidFrom <= date &&
                    (x.ValidTo == null || x.ValidTo > date))
                .Select(x => new { x.Capacity, ActiveGroup = x.Group.IsActive }).SingleOrDefaultAsync(token);
            if (slot is null) return null;

            var students = await db.Set<EnrollmentSchedule>()
                .Where(x => x.ClassScheduleId == id && x.ValidFrom <= date && (x.ValidTo == null || x.ValidTo > date) &&
                    !x.Enrollment.IsCancelled && x.Enrollment.StartDate <= date &&
                    (x.Enrollment.EndDate == null || x.Enrollment.EndDate > date))
                .Select(x => new { x.Enrollment.StudentId, x.Enrollment.Student.FirstName, x.Enrollment.Student.LastName })
                .Distinct().OrderBy(x => x.LastName).ThenBy(x => x.FirstName).ThenBy(x => x.StudentId)
                .Select(x => new GroupOption(x.StudentId, x.FirstName + " " + x.LastName)).ToListAsync(token);
            var today = DateOnly.FromDateTime(await AcademyLocalTimeAsync(db, token));
            var canEnroll = slot.ActiveGroup && date >= today && students.Count < slot.Capacity &&
                await HasAccess(directory, actor, academy, ManageEnrollments, token);
            return new ScheduleOccupancy(slot.Capacity, students, canEnroll);
        }, token);

    public async Task<Guid> AddScheduleAsync(string actor, Guid academy, ScheduleInput input, CancellationToken token) =>
        (await AddSchedulesAsync(actor, academy, input, [input.Day], token)).Single();

    public Task<IReadOnlyList<Guid>> AddSchedulesAsync(string actor, Guid academy, ScheduleInput template,
        IReadOnlyCollection<DayOfWeek> days, CancellationToken token) =>
        WithTenantAccessAsync<IReadOnlyList<Guid>>(actor, academy, ManageSchedules, true, async db =>
        {
            if (days.Count is < 1 or > 7 || days.Distinct().Count() != days.Count)
                throw new ArgumentException("Select distinct weekdays.");
            var inputs = days.OrderBy(day => ((int)day + 6) % 7).Select(day => template with { Day = day }).ToArray();
            foreach (var input in inputs)
                await ValidateScheduleAsync(db, input, null, token);

            var today = DateOnly.FromDateTime(await AcademyLocalTimeAsync(db, token));
            var (current, _) = MonthRange(today);
            if (template.From < current)
            {
                var (first, _) = MonthRange(template.From);
                for (var month = first; month < current && (template.To == null || month < template.To); month = month.AddMonths(1))
                {
                    var firstDay = template.From > month ? template.From : month;
                    var next = month.AddMonths(1);
                    var last = template.To is DateOnly limit && limit < next ? limit : next;
                    if (days.Any(day => ClassSchedule.OccursWithin(day, firstDay, last)))
                        await RequireOpenFinancialPeriodAsync(db, month, token);
                }
            }

            var created = new List<Guid>(inputs.Length);
            foreach (var input in inputs)
            {
                var schedule = new ClassSchedule { AcademyId = academy, ClassGroupId = input.GroupId };
                ApplySchedule(schedule, input);
                db.Add(schedule);
                await AddGroupAuditAsync(db, actor, schedule.Id, "class_schedule.created", token);
                created.Add(schedule.Id);
            }
            await db.SaveChangesAsync(token);
            await QueueAgendaRangeAsync(db, template.From, template.To, token);
            return created;
        }, token);

    public Task<Guid> ChangeScheduleAsync(string actor, Guid academy, Guid id, uint version, ScheduleInput input,
        CancellationToken token) =>
        WithTenantAccessAsync(actor, academy, ManageSchedules, true, async db =>
        {
            var original = await db.Set<ClassSchedule>().SingleOrDefaultAsync(x => x.Id == id, token)
                ?? throw new UnauthorizedAccessException();
            if (db.Entry(original).Property<uint>("Version").CurrentValue != version)
                throw new DbUpdateConcurrencyException();

            // The new segment stays within the selected version's range and keeps its group.
            input = input with { GroupId = original.ClassGroupId, To = original.ValidTo };
            var now = await AcademyLocalTimeAsync(db, token);
            var today = DateOnly.FromDateTime(now);
            var time = TimeOnly.FromDateTime(now);
            if (input.From < today || input.From < original.ValidFrom || input.From >= original.ValidTo ||
                (input.From == today &&
                    ((original.DayOfWeek == today.DayOfWeek && original.StartTime <= time) ||
                     (input.Day == today.DayOfWeek && input.Start <= time))))
                throw new ScheduleEffectiveDateException();

            if (await db.Set<EnrollmentSchedule>().AnyAsync(x => x.ClassScheduleId == id && !x.Enrollment.IsCancelled &&
                (x.ValidTo == null || x.ValidTo > input.From), token))
                throw new EnrollmentValidationException("Hay matrículas que utilizan esta franja después de la fecha del cambio.");
            var utcNow = db.Clock.GetUtcNow().UtcDateTime;
            var changesSessions = (original.ValidFrom, original.TeacherId, original.DayOfWeek, original.StartTime, original.EndTime) !=
                (input.From, input.TeacherId, input.Day, input.Start, input.End);
            if (changesSessions && await SessionsInApprovedSettlements(db).AnyAsync(s =>
                s.ClassScheduleId == id && s.StartsAt > utcNow && s.OriginDate >= input.From, token))
                throw ApprovedSessionChange();
            if (await db.Set<RecoveryBooking>().AnyAsync(b => b.Status == RecoveryBookingStatus.Reserved &&
                b.Target.Session.ClassScheduleId == id && b.Target.Session.StartsAt > utcNow &&
                b.Target.Session.OriginDate >= input.From, token))
                throw new RecoveryBookingException("Reprograma o cancela las recuperaciones pendientes antes de cambiar la franja.");
            await ValidateScheduleAsync(db, input, id, token);
            if (input.From == original.ValidFrom)
            {
                ApplySchedule(original, input);
                if (!db.ChangeTracker.HasChanges()) return original.Id;
                await AddGroupAuditAsync(db, actor, original.Id, "class_schedule.updated", token);
                await db.SaveChangesAsync(token);
                await QueueAgendaRangeAsync(db, input.From, input.To, token);
                return original.Id;
            }

            var replacement = new ClassSchedule
            {
                AcademyId = academy, ClassGroupId = original.ClassGroupId, PreviousScheduleId = original.Id
            };
            ApplySchedule(replacement, input);
            original.ValidTo = input.From;
            db.Add(replacement);
            await AddGroupAuditAsync(db, actor, original.Id, "class_schedule.superseded", token);
            await AddGroupAuditAsync(db, actor, replacement.Id, "class_schedule.replacement_created", token);
            await db.SaveChangesAsync(token);
            await QueueAgendaRangeAsync(db, input.From, input.To, token);
            return replacement.Id;
        }, token);

    private static void ApplySchedule(ClassSchedule schedule, ScheduleInput input)
    {
        schedule.TeacherId = input.TeacherId;
        schedule.ClassroomId = input.RoomId;
        schedule.DayOfWeek = input.Day;
        schedule.StartTime = input.Start;
        schedule.EndTime = input.End;
        schedule.Capacity = input.Capacity;
        schedule.ValidFrom = input.From;
        schedule.ValidTo = input.To;
    }

    private static async Task<DateTime> AcademyLocalTimeAsync(BusinessDb db, CancellationToken token)
    {
        var zone = await db.Set<Organization>().Where(x => x.Id == db.TenantId).Select(x => x.TimeZone).SingleAsync(token);
        return TimeZoneInfo.ConvertTime(db.Clock.GetUtcNow(), TimeZoneInfo.FindSystemTimeZoneById(zone)).DateTime;
    }

    private static async Task ValidateScheduleAsync(BusinessDb db, ScheduleInput input, Guid? excluded, CancellationToken token)
    {
        if (!Enum.IsDefined(input.Day) || input.Start >= input.End || input.Capacity < 1 ||
            input.To <= input.From || !ClassSchedule.OccursWithin(input.Day, input.From, input.To))
            throw new ArgumentException("Invalid weekly schedule.");

        if (!await db.Set<ClassGroup>().AnyAsync(x => x.Id == input.GroupId && x.IsActive, token) ||
            !await db.Set<Teacher>().AnyAsync(x => x.Id == input.TeacherId && x.IsActive, token))
            throw new ArgumentException("The selected group and teacher must be active in the academy.");

        if (input.RoomId is Guid roomId)
        {
            var room = await db.Set<Classroom>().SingleOrDefaultAsync(x => x.Id == roomId && x.IsActive, token);
            if (room == null || input.Capacity > room.Capacity)
                throw new ArgumentException("Invalid classroom or classroom capacity exceeded.");
        }

        var candidates = await db.Set<ClassSchedule>().Where(x =>
                (excluded == null || x.Id != excluded) && x.DayOfWeek == input.Day && x.StartTime < input.End && input.Start < x.EndTime &&
                (x.ValidTo == null || input.From < x.ValidTo) && (input.To == null || x.ValidFrom < input.To) &&
                (x.TeacherId == input.TeacherId || (input.RoomId != null && x.ClassroomId == input.RoomId)))
            .Select(x => new { x.ValidFrom, x.ValidTo, x.TeacherId }).ToListAsync(token);

        foreach (var existing in candidates)
        {
            var from = existing.ValidFrom > input.From ? existing.ValidFrom : input.From;
            var to = existing.ValidTo is DateOnly end && (input.To == null || end < input.To)
                ? existing.ValidTo : input.To;
            if (ClassSchedule.OccursWithin(input.Day, from, to))
                throw new ScheduleConflictException(existing.TeacherId == input.TeacherId, input.Day);
        }
    }
}

public sealed class ScheduleConflictException(bool teacherConflict, DayOfWeek? day = null) : InvalidOperationException("Weekly schedule overlaps.")
{
    public bool TeacherConflict { get; } = teacherConflict;
    public DayOfWeek? Day { get; } = day;
}

public sealed class ScheduleEffectiveDateException() : ArgumentException("Invalid effective date for the selected schedule.");
