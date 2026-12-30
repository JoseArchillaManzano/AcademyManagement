using Academy.Domain.Billing;
using Academy.Domain.Academic;
using Microsoft.EntityFrameworkCore;

namespace Academy.Infrastructure.Persistence;

public sealed record SessionRow(Guid Id, DateOnly Date, DateTime LocalStart, DateTime LocalEnd, string Group, string Teacher,
    string? Room, int Participants, ClassSessionStatus Status, bool Billable, bool? TeacherPayable, int Capacity, bool Started, bool Ended, bool AttendancePending, Guid GroupId, Guid TeacherId, Guid? RoomId, string? CancellationReason, DateTimeOffset? CancelledAt);
public sealed record SessionMonth(DateOnly Month, List<SessionRow> Sessions, DateOnly Today);
public sealed record SessionGeneration(int Sessions, int Participants, int Updated = 0, int Withdrawn = 0, int ParticipantsRemoved = 0);

public sealed partial class AcademyStore
{
    public Task<SessionMonth> SessionsAsync(string actor, Guid academy, DateOnly? date, CancellationToken token, Guid? student = null, bool week = false) =>
        WithTenantAccessAsync(actor, academy, ManageSchedules, false, async db =>
        {
            var zone = await SessionTimeZoneAsync(db, token);
            var now = db.Clock.GetUtcNow().UtcDateTime;
            var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(now, zone));
            var selected = date ?? today;
            var (month, to) = MonthRange(selected);
            var from = month;
            if (week)
            {
                from = selected.AddDays(-((int)selected.DayOfWeek + 6) % 7);
                to = from.AddDays(7);
            }
            var rows = await db.Set<ClassSession>().Where(x => x.OriginDate >= from && x.OriginDate < to &&
                    (student == null || db.Set<SessionParticipant>().Any(p => p.ClassSessionId == x.Id && p.StudentId == student && p.IsActive)))
                .OrderBy(x => x.StartsAt).ThenBy(x => x.Group.Name).ThenBy(x => x.Id)
                .Select(x => new
                {
                    x.Id, x.OriginDate, x.StartsAt, x.EndsAt, Group = x.Group.Name, Teacher = x.Teacher.Name,
                    Room = x.Classroom == null ? null : x.Classroom.Name,
                    Count = db.Set<SessionParticipant>().Count(p => p.ClassSessionId == x.Id && p.IsActive && !p.ReleasedForRecovery),
                    Pending = db.Set<SessionParticipant>().Any(p => p.ClassSessionId == x.Id && p.IsActive &&
                        !p.ReleasedForRecovery && db.Set<AttendanceMark>().Where(m => m.ParticipantId == p.Id)
                            .OrderByDescending(m => m.Revision).Select(m => m.Status).FirstOrDefault() == AttendanceStatus.Unrecorded),
                    x.Status, x.IsBillable, x.IsTeacherPayable, x.Capacity, x.ClassGroupId, x.TeacherId, x.ClassroomId, x.CancellationReason, x.CancelledAt
                }).ToListAsync(token);
            return new SessionMonth(month, rows.Select(x => new SessionRow(x.Id, x.OriginDate,
                TimeZoneInfo.ConvertTimeFromUtc(x.StartsAt, zone), TimeZoneInfo.ConvertTimeFromUtc(x.EndsAt, zone),
                x.Group, x.Teacher, x.Room, x.Count, x.Status, x.IsBillable, x.IsTeacherPayable, x.Capacity, x.StartsAt <= now, x.EndsAt <= now,
                x.StartsAt <= now && x.Status == ClassSessionStatus.Scheduled && x.Pending, x.ClassGroupId, x.TeacherId, x.ClassroomId, x.CancellationReason, x.CancelledAt)).ToList(), today);
        }, token);

    public Task<SessionGeneration> GenerateSessionsAsync(string actor, Guid academy, DateOnly month, CancellationToken token) =>
        SynchronizeSessionsAsync(actor, academy, month, false, token);

    public Task<SessionGeneration> ReconcileSessionsAsync(string actor, Guid academy, DateOnly month, CancellationToken token,
        bool ownerReview = false) => SynchronizeSessionsAsync(actor, academy, month, true, token, ownerReview);

    private Task<SessionGeneration> SynchronizeSessionsAsync(string actor, Guid academy, DateOnly month, bool reconcile,
        CancellationToken token, bool ownerReview = false) =>
        WithTenantAccessAsync(actor, academy, ManageSchedules, true,
            async db =>
            {
                var period = MonthRange(month).From;
                var today = DateOnly.FromDateTime(await AcademyLocalTimeAsync(db, token));
                var historical = period < MonthRange(today).From;
                var result = await SynchronizeSessionsCoreAsync(db, academy, month, reconcile, actor, token, ownerReview);
                var item = await db.Set<AgendaReconciliation>().SingleOrDefaultAsync(x => x.Month == period, token);
                if (item is not null && (reconcile ? !historical : historical || item.Issue == "missing"))
                {
                    if (historical) await RequireOpenFinancialPeriodAsync(db, period, token);
                    await FinishAgendaPeriodAsync(db, item, today, historical, token);
                }
                return result;
            }, token);

    private static async Task<SessionGeneration> SynchronizeSessionsCoreAsync(BusinessDb db, Guid academy, DateOnly month,
        bool reconcile, string actor, CancellationToken token, bool ownerReview = false, bool automatic = false,
        bool deferSave = false, Action<DateOnly, Guid>? inspecting = null)
    {
        var now = db.Clock.GetUtcNow().UtcDateTime;
        var (from, to) = MonthRange(month);
        var zone = await SessionTimeZoneAsync(db, token);
        var localNow = TimeZoneInfo.ConvertTimeFromUtc(now, zone);
        var today = DateOnly.FromDateTime(localNow);
        var firstDay = reconcile && today > from ? today : from;
        if (firstDay >= to) return new SessionGeneration(0, 0);

        var schedules = await db.Set<ClassSchedule>().Include(x => x.Group).Where(x => x.ValidFrom < to &&
            (x.ValidTo == null || x.ValidTo > firstDay)).OrderBy(x => x.Id).ToListAsync(token);
        var scheduleIds = schedules.Select(s => s.Id).ToArray();
        var existing = await db.Set<ClassSession>().Where(x => x.OriginDate >= firstDay && x.OriginDate < to)
            .ToDictionaryAsync(x => (x.ClassScheduleId, x.OriginDate), token);
        var futureIds = reconcile ? existing.Values.Where(x => x.StartsAt > now).Select(x => x.Id).ToArray() : [];
        var approvedIds = futureIds.Length == 0 ? [] : (await SessionsInApprovedSettlements(db)
            .Where(s => futureIds.Contains(s.Id)).Select(s => s.Id).ToArrayAsync(token)).ToHashSet();
        var issuedLines = futureIds.Length == 0 ? [] : await db.Set<MonthlyCharge>()
            .Where(charge => charge.Status == MonthlyChargeStatus.Issued)
            .SelectMany(charge => charge.Lines)
            .Where(line => futureIds.Contains(line.ClassSessionId))
            .Select(line => new { line.ClassSessionId, line.EnrollmentId }).ToListAsync(token);
        var issuedEnrollments = issuedLines.ToLookup(line => line.ClassSessionId, line => line.EnrollmentId);
        var currentParticipants = (await db.Set<SessionParticipant>().Where(x => futureIds.Contains(x.ClassSessionId))
            .ToListAsync(token)).ToLookup(x => x.ClassSessionId);
        var closures = await db.Set<CalendarException>().Where(x => !x.IsCancelled && x.StartDate < to && x.EndDate > firstDay)
            .ToListAsync(token);
        var enrollmentLinks = await db.Set<EnrollmentSchedule>().Where(x => scheduleIds.Contains(x.ClassScheduleId) &&
            !x.Enrollment.IsCancelled && x.ValidFrom < to && (x.ValidTo == null || x.ValidTo > firstDay))
            .Select(x => new ParticipantPlan(x.ClassScheduleId, x.EnrollmentId, x.Enrollment.StudentId, x.ValidFrom, x.ValidTo))
            .ToListAsync(token);
        var linksBySchedule = enrollmentLinks.ToLookup(x => x.ScheduleId);
        var expected = new HashSet<(Guid ScheduleId, DateOnly Day)>();
        var result = new SessionGeneration(0, 0);

        for (var day = firstDay; day < to; day = day.AddDays(1))
        {
            var closed = closures.Any(x => x.StartDate <= day && day < x.EndDate);
            foreach (var schedule in schedules.Where(x => x.DayOfWeek == day.DayOfWeek && x.ValidFrom <= day &&
                (x.ValidTo == null || day < x.ValidTo)))
            {
                expected.Add((schedule.Id, day));
                var found = existing.TryGetValue((schedule.Id, day), out var session);
                if (found && (!reconcile || session!.CancelledAt != null || session.StartsAt <= now)) continue;
                if (reconcile && day == today && schedule.StartTime <= TimeOnly.FromDateTime(localNow)) continue;

                inspecting?.Invoke(day, schedule.Id);
                var starts = ToSessionUtc(day, schedule.StartTime, zone);
                var ends = ToSessionUtc(day, schedule.EndTime, zone);
                if (reconcile && starts <= now) continue;

                var participants = closed ? [] : linksBySchedule[schedule.Id].Where(x => x.From <= day &&
                    (x.To == null || day < x.To)).ToList();
                if (participants.Count > schedule.Capacity ||
                    participants.Select(x => x.StudentId).Distinct().Count() != participants.Count)
                    throw new SessionCapacityException();

                if (!found)
                {
                    session = new ClassSession
                    {
                        AcademyId = academy, ClassGroupId = schedule.ClassGroupId, ClassScheduleId = schedule.Id, OriginDate = day
                    };
                    db.Add(session);
                    result = result with { Sessions = result.Sessions + 1 };
                }

                var current = currentParticipants[session!.Id].ToList();
                if (found && issuedEnrollments.Contains(session.Id) &&
                    (closed && session.Status != ClassSessionStatus.Cancelled ||
                     automatic && (closed || !session.IsBillable || session.StartsAt != starts || session.EndsAt != ends ||
                     session.TeachingServiceId != schedule.Group.TeachingServiceId ||
                     issuedEnrollments[session.Id].Any(enrollment => !participants.Any(plan => plan.EnrollmentId == enrollment)))))
                    throw new AgendaIssuedChargeException();
                if (found)
                {
                    var invalidOrigins = current.Where(p => p.ReleasedForRecovery &&
                        (closed || !session.IsBillable || session.StartsAt != starts || session.EndsAt != ends ||
                         session.TeachingServiceId != schedule.Group.TeachingServiceId ||
                         !participants.Any(plan => plan.StudentId == p.StudentId && plan.EnrollmentId == p.EnrollmentId)))
                        .Select(p => p.Id).ToArray();
                    if (invalidOrigins.Length > 0)
                        await InvalidateAdvanceNoticesAsync(db, db.Set<SessionParticipant>().Where(p => invalidOrigins.Contains(p.Id)),
                            actor, ownerReview, token);
                }
                var recoveries = current.Where(p => p.EnrollmentId == null && p.IsActive).ToList();
                if (recoveries.Count > 0)
                {
                    var released = current.Where(p => p.EnrollmentId != null && p.ReleasedForRecovery)
                        .Select(p => p.StudentId).ToHashSet();
                    if (closed || session.StartsAt != starts || session.EndsAt != ends ||
                        session.TeachingServiceId != schedule.Group.TeachingServiceId ||
                        participants.Count(p => !released.Contains(p.StudentId)) + recoveries.Count > schedule.Capacity ||
                        participants.Any(p => recoveries.Any(r => r.StudentId == p.StudentId)))
                        throw new RecoveryBookingException("Reprograma o cancela las recuperaciones antes de cambiar la sesión.");
                }
                var changed = ApplySessionPlan(session!, schedule, starts, ends, closed, approvedIds.Contains(session!.Id));
                var (added, removed, reassigned) = ApplyParticipants(db, session!, currentParticipants[session!.Id], participants);
                result = result with
                {
                    Updated = result.Updated + (found && (changed || added > 0 || removed > 0 || reassigned) ? 1 : 0),
                    Participants = result.Participants + added,
                    ParticipantsRemoved = result.ParticipantsRemoved + removed
                };
            }
        }

        if (reconcile)
        {
            foreach (var (key, session) in existing)
            {
                if (expected.Contains(key) || session.CancelledAt != null || session.StartsAt <= now || session.Status == ClassSessionStatus.Withdrawn) continue;
                inspecting?.Invoke(session.OriginDate, session.ClassScheduleId);
                if (approvedIds.Contains(session.Id)) throw ApprovedSessionChange();
                if (automatic && issuedEnrollments.Contains(session.Id)) throw new AgendaIssuedChargeException();
                if (currentParticipants[session.Id].Any(p => p.EnrollmentId == null && p.IsActive))
                    throw new RecoveryBookingException("Reprograma o cancela las recuperaciones antes de retirar la sesión.");
                if (currentParticipants[session.Id].Any(p => p.ReleasedForRecovery))
                    await InvalidateAdvanceNoticesAsync(db, FutureAdvanceNotices(db, now).Where(p => p.ClassSessionId == session.Id),
                        actor, ownerReview, token);
                session.Status = ClassSessionStatus.Withdrawn;
                session.IsBillable = false;
                session.IsTeacherPayable = null;
                var (_, removed, _) = ApplyParticipants(db, session, currentParticipants[session.Id], []);
                result = result with { Withdrawn = result.Withdrawn + 1, ParticipantsRemoved = result.ParticipantsRemoved + removed };
            }
        }

        if (!deferSave && db.ChangeTracker.HasChanges())
        {
            if (to <= today) await RequireOpenFinancialPeriodAsync(db, from, token);
            await SaveAgendaPlanAsync(db, academy, month, token);
        }
        return result;
    }

    private static async Task SaveAgendaPlanAsync(BusinessDb db, Guid academy, DateOnly month, CancellationToken token)
    {
        var calendarChanges = db.ChangeTracker.Entries<ClassSession>()
            .Where(e => e.State == EntityState.Modified && e.Entity.CancelledAt == null &&
                e.Entity.Status != e.OriginalValues.GetValue<ClassSessionStatus>(nameof(ClassSession.Status)) &&
                (e.Entity.Status == ClassSessionStatus.Cancelled ||
                    e.OriginalValues.GetValue<ClassSessionStatus>(nameof(ClassSession.Status)) == ClassSessionStatus.Cancelled))
            .Select(e => new { e.Entity.Id, e.Entity.TeacherId,
                PreviousTeacher = e.OriginalValues.GetValue<Guid>(nameof(ClassSession.TeacherId)) }).ToArray();
        if (calendarChanges.Length > 0) await RequireOpenFinancialPeriodAsync(db, month, token);
        await db.SaveChangesAsync(token);
        if (calendarChanges.Length == 0) return;
        var ids = calendarChanges.Select(s => s.Id).ToArray();
        var students = await db.Set<SessionParticipant>().Where(p => ids.Contains(p.ClassSessionId) && p.EnrollmentId != null)
            .Select(p => p.StudentId).Distinct().ToArrayAsync(token);
        if (students.Length > 0) await RefreshMonthlyDraftsAsync(db, academy, month, token, students);
        foreach (var teacher in calendarChanges.SelectMany(s => new[] { s.TeacherId, s.PreviousTeacher }).Distinct().Order())
            await RefreshTeacherSettlementDraftsAsync(db, academy, MonthRange(month).From, token, teacher);
    }

    private static IQueryable<ClassSession> SessionsInApprovedSettlements(BusinessDb db) =>
        db.Set<ClassSession>().Where(session => db.Set<Academy.Domain.Teachers.TeacherSettlement>()
            .Any(s => s.ApprovedAt != null && s.Lines.Any(l => l.ClassSessionId == session.Id)));

    private static TeacherSettlementException ApprovedSessionChange() =>
        new("La sesión pertenece a una liquidación aprobada. Revisa la aprobación antes de cambiar la sesión.");

    private static bool ApplySessionPlan(ClassSession session, ClassSchedule schedule, DateTime starts, DateTime ends,
        bool closed, bool settled)
    {
        var status = closed ? ClassSessionStatus.Cancelled : ClassSessionStatus.Scheduled;
        var payable = closed ? (session.Status == status ? session.IsTeacherPayable : null) : true;
        var changed = (session.TeachingServiceId, session.TeacherId, session.ClassroomId, session.StartsAt, session.EndsAt, session.Capacity,
            session.Status, session.IsBillable, session.IsTeacherPayable) !=
            (schedule.Group.TeachingServiceId, schedule.TeacherId, schedule.ClassroomId, starts, ends, schedule.Capacity, status, !closed, payable);
        if (!changed) return false;
        if (settled && (session.TeachingServiceId, session.TeacherId, session.StartsAt, session.EndsAt, session.Status, session.IsBillable,
                session.IsTeacherPayable) != (schedule.Group.TeachingServiceId, schedule.TeacherId, starts, ends, status, !closed, payable))
            throw ApprovedSessionChange();

        session.TeachingServiceId = schedule.Group.TeachingServiceId;
        session.TeacherId = schedule.TeacherId;
        session.ClassroomId = schedule.ClassroomId;
        session.StartsAt = starts;
        session.EndsAt = ends;
        session.Capacity = schedule.Capacity;
        session.Status = status;
        session.IsBillable = !closed;
        session.IsTeacherPayable = payable;
        return true;
    }

    private static (int Added, int Removed, bool Reassigned) ApplyParticipants(BusinessDb db, ClassSession session,
        IEnumerable<SessionParticipant> current, IReadOnlyCollection<ParticipantPlan> planned)
    {
        var byStudent = current.Where(p => p.EnrollmentId != null).ToDictionary(x => x.StudentId);
        var expectedStudents = planned.ToDictionary(x => x.StudentId);
        var added = 0;
        var removed = 0;
        var reassigned = false;
        foreach (var participant in byStudent.Values)
        {
            if (participant.IsActive && !expectedStudents.ContainsKey(participant.StudentId))
            {
                participant.IsActive = false;
                removed++;
            }
        }
        foreach (var plan in planned)
        {
            if (!byStudent.TryGetValue(plan.StudentId, out var participant))
            {
                db.Add(new SessionParticipant
                {
                    AcademyId = session.AcademyId, ClassGroupId = session.ClassGroupId, ClassSessionId = session.Id,
                    StudentId = plan.StudentId, EnrollmentId = plan.EnrollmentId
                });
                added++;
                continue;
            }

            if (!participant.IsActive) added++;
            if (participant.EnrollmentId != plan.EnrollmentId) reassigned = true;
            participant.IsActive = true;
            participant.EnrollmentId = plan.EnrollmentId;
        }
        return (added, removed, reassigned);
    }

    private sealed record ParticipantPlan(Guid ScheduleId, Guid EnrollmentId, Guid StudentId, DateOnly From, DateOnly? To);

    private static async Task<TimeZoneInfo> SessionTimeZoneAsync(BusinessDb db, CancellationToken token)
    {
        var zone = await db.Set<Organization>().Where(x => x.Id == db.TenantId).Select(x => x.TimeZone).SingleAsync(token);
        return TimeZoneInfo.FindSystemTimeZoneById(zone);
    }

    private static (DateOnly From, DateOnly To) MonthRange(DateOnly day)
    {
        if (day.Year == 9999 && day.Month == 12) throw new ArgumentOutOfRangeException(nameof(day));
        var from = new DateOnly(day.Year, day.Month, 1);
        return (from, from.AddMonths(1));
    }

    private static DateTime ToSessionUtc(DateOnly day, TimeOnly time, TimeZoneInfo zone)
    {
        var local = day.ToDateTime(time, DateTimeKind.Unspecified);
        if (zone.IsInvalidTime(local) || zone.IsAmbiguousTime(local)) throw new SessionLocalTimeException(day, time);
        return TimeZoneInfo.ConvertTimeToUtc(local, zone);
    }
}

public sealed class SessionLocalTimeException(DateOnly date, TimeOnly time) : InvalidOperationException("Ambiguous or invalid session time.")
{
    public DateOnly Date { get; } = date;
    public TimeOnly Time { get; } = time;
}
