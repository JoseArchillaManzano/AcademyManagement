using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Academy.Domain.Academic;
using Academy.Domain.Billing;
using Academy.Domain.Teachers;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace Academy.Infrastructure.Persistence;

public sealed record AgendaDiagnosticRow(DateOnly Date, TimeOnly Start, string Group, string Teacher, string? Room,
    string Reason, Guid? SessionId = null);
public sealed record AgendaDiagnostic(DateOnly Month, bool Historical, bool Closed, string? Issue,
    IReadOnlyList<AgendaDiagnosticRow> Rows, FinancialPeriodIssues? Financial, bool CanComplete);
public sealed record AgendaChangeDifference(string Field, string Before, string After);
public sealed record AgendaChangeRow(DateOnly Date, TimeOnly Start, string Group, string Kind, string Before, string After,
    int Added, int Removed, int Reassigned, string? ClosureReason, IReadOnlyList<AgendaChangeDifference> Differences);
public sealed record AgendaChangePreview(DateOnly Month, Guid Revision, string? Version, string? Issue,
    IReadOnlyList<AgendaChangeRow> Rows, SessionGeneration? Totals, int InvalidatedNotices = 0, int CancelledRecoveries = 0,
    AgendaDiagnosticRow? BlockedRow = null)
{
    public bool CanConfirm => Version is not null && Issue is null;
}
public sealed class AgendaPreviewChangedException() : InvalidOperationException("La planificación ha cambiado. Consulta de nuevo la vista previa antes de confirmar.");

public sealed partial class AcademyStore
{
    private static bool IsPreviewEligible(AgendaReconciliation item) =>
        item.RosterSessionIds.Length == 0 && item.Issue is (null or "missing" or "transient");

    // Read-only: the same session planner tracks changes in a short-lived context but defers SaveChanges.
    // No queue, audit or financial period write is performed during preview.
    public Task<AgendaChangePreview> PreviewPendingAgendaUpdateAsync(string actor, Guid academy, DateOnly date, CancellationToken token) =>
        WithTenantAccessAsync(actor, academy, ManageSchedules, false, async db =>
        {
            var month = MonthRange(date).From;
            var item = await db.Set<AgendaReconciliation>().SingleOrDefaultAsync(x => x.Month == month, token);
            if (item is null) return new AgendaChangePreview(month, Guid.Empty, null, "not-pending", [], null);
            var today = DateOnly.FromDateTime(await AcademyLocalTimeAsync(db, token));
            if (month < MonthRange(today).From) return new AgendaChangePreview(month, item.Revision, null, "review", [], null);
            if (item.RosterSessionIds.Length > 0) return new AgendaChangePreview(month, item.Revision, null, "roster", [], null);
            DateOnly? candidateDate = null;
            Guid? candidateSchedule = null;
            try
            {
                if (await db.Set<FinancialPeriod>().AnyAsync(p => p.Month == month && p.IsClosed, token))
                    throw new FinancialPeriodClosedException(month);
                if (await db.Set<FinancialPeriodEvent>().AnyAsync(p => p.Month == month && !p.Closed, token))
                    throw new AgendaManualReviewException();
                var result = await SynchronizeSessionsCoreAsync(db, academy, month, true, actor, token, automatic: true,
                    deferSave: true, inspecting: (day, schedule) => { candidateDate = day; candidateSchedule = schedule; });
                var preview = await DescribeAgendaChangesAsync(db, item, result, token);
                return IsPreviewEligible(item) ? preview : preview with { Version = null, Issue = item.Issue };
            }
            catch (Exception ex) when (AgendaIssue(ex) is not null)
            {
                AgendaDiagnosticRow? row = null;
                if (AgendaIssue(ex) != "transient" && candidateDate is DateOnly day && candidateSchedule is Guid schedule)
                    row = await AgendaCandidateAsync(db, day, schedule, AgendaIssue(ex)!, token);
                return new AgendaChangePreview(month, item.Revision, null, AgendaIssue(ex), [], null, BlockedRow: row);
            }
        }, token);

    // Recalculate with the same planner under the existing serializable transaction and period guard.
    // The fingerprint covers changes to sessions, participant identities and recovery state, not just totals.
    public Task<SessionGeneration> ConfirmAgendaUpdateAsync(string actor, Guid academy, DateOnly date, Guid revision,
        string version, CancellationToken token) =>
        WithTenantAccessAsync(actor, academy, ManageSchedules, true, async db =>
        {
            var month = MonthRange(date).From;
            var item = await db.Set<AgendaReconciliation>().SingleOrDefaultAsync(x => x.Month == month && x.Revision == revision, token);
            var today = DateOnly.FromDateTime(await AcademyLocalTimeAsync(db, token));
            if (item is null || !IsPreviewEligible(item) || month < MonthRange(today).From)
                throw new AgendaPreviewChangedException();
            SessionGeneration result;
            try
            {
                await RequireAutomaticAgendaPeriodAsync(db, month, token);
                result = await SynchronizeSessionsCoreAsync(db, academy, month, true, actor, token, automatic: true, deferSave: true);
            }
            catch (Exception ex) when (AgendaIssue(ex) is { } issue && issue != "transient")
            {
                throw new AgendaPreviewChangedException();
            }
            var fresh = await DescribeAgendaChangesAsync(db, item, result, token);
            if (fresh.Version != version) throw new AgendaPreviewChangedException();
            if (db.ChangeTracker.HasChanges()) await SaveAgendaPlanAsync(db, academy, month, token);
            await FinishAgendaPeriodAsync(db, item, today, historical: false, token);
            return result;
        }, token);

    private static async Task<AgendaChangePreview> DescribeAgendaChangesAsync(BusinessDb db, AgendaReconciliation item,
        SessionGeneration result, CancellationToken token)
    {
        var sessions = db.ChangeTracker.Entries<ClassSession>().ToArray();
        var participants = db.ChangeTracker.Entries<SessionParticipant>().Where(e => e.State is EntityState.Added or EntityState.Modified).ToArray();
        var credits = db.ChangeTracker.Entries<RecoveryCredit>().Where(e => e.State == EntityState.Modified && e.Entity.IsRevoked).ToArray();
        var bookings = db.ChangeTracker.Entries<RecoveryBooking>().Where(e => e.State == EntityState.Modified && e.Entity.Status == RecoveryBookingStatus.Cancelled).ToArray();
        var changed = sessions.Where(e => e.State is (EntityState.Added or EntityState.Modified) ||
            participants.Any(p => p.Entity.ClassSessionId == e.Entity.Id && p.Entity.EnrollmentId != null)).ToArray();
        var groupIds = changed.Select(e => e.Entity.ClassGroupId).Distinct().ToArray();
        var groups = await db.Set<ClassGroup>().Where(g => groupIds.Contains(g.Id)).ToDictionaryAsync(g => g.Id, g => g.Name, token);
        var teacherIds = changed.SelectMany(e => new[] { e.Entity.TeacherId, e.State == EntityState.Added ? e.Entity.TeacherId : e.OriginalValues.GetValue<Guid>(nameof(ClassSession.TeacherId)) }).Distinct().ToArray();
        var teachers = await db.Set<Teacher>().Where(t => teacherIds.Contains(t.Id)).ToDictionaryAsync(t => t.Id, t => t.Name, token);
        var roomIds = changed.SelectMany(e => new[] { e.Entity.ClassroomId, e.State == EntityState.Added ? e.Entity.ClassroomId : e.OriginalValues.GetValue<Guid?>(nameof(ClassSession.ClassroomId)) }).OfType<Guid>().Distinct().ToArray();
        var rooms = await db.Set<Classroom>().Where(r => roomIds.Contains(r.Id)).ToDictionaryAsync(r => r.Id, r => r.Name, token);
        var serviceIds = changed.SelectMany(e => new[] { e.Entity.TeachingServiceId, e.State == EntityState.Added ? e.Entity.TeachingServiceId : e.OriginalValues.GetValue<Guid>(nameof(ClassSession.TeachingServiceId)) }).Distinct().ToArray();
        var services = await db.Set<TeachingService>().Where(t => serviceIds.Contains(t.Id)).ToDictionaryAsync(t => t.Id, t => t.Name, token);
        var zone = await SessionTimeZoneAsync(db, token);
        var endOfMonth = item.Month.AddMonths(1);
        var closures = await db.Set<CalendarException>().Where(c => !c.IsCancelled && c.StartDate < endOfMonth && c.EndDate > item.Month)
            .Select(c => new { c.StartDate, c.EndDate, c.Reason }).OrderBy(c => c.StartDate).ThenBy(c => c.Reason).ToListAsync(token);
        (string Name, string Value)[] Fields(PropertyValues values)
        {
            var start = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(values.GetValue<DateTime>(nameof(ClassSession.StartsAt)), DateTimeKind.Utc), zone);
            var end = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(values.GetValue<DateTime>(nameof(ClassSession.EndsAt)), DateTimeKind.Utc), zone);
            var status = values.GetValue<ClassSessionStatus>(nameof(ClassSession.Status)) switch
            {
                ClassSessionStatus.Cancelled => "Cancelada", ClassSessionStatus.Withdrawn => "Retirada", _ => "Programada"
            };
            var room = values.GetValue<Guid?>(nameof(ClassSession.ClassroomId));
            var payable = values.GetValue<bool?>(nameof(ClassSession.IsTeacherPayable));
            return [
                ("Horario", $"{start:HH:mm}–{end:HH:mm}"),
                ("Profesor", teachers.GetValueOrDefault(values.GetValue<Guid>(nameof(ClassSession.TeacherId)), "—")),
                ("Aula", room is Guid id ? rooms.GetValueOrDefault(id, "—") : "Sin aula"),
                ("Capacidad", $"{values.GetValue<int>(nameof(ClassSession.Capacity))} plazas"),
                ("Servicio", services.GetValueOrDefault(values.GetValue<Guid>(nameof(ClassSession.TeachingServiceId)), "—")),
                ("Estado", status),
                ("Facturación", values.GetValue<bool>(nameof(ClassSession.IsBillable)) ? "Facturable" : "No facturable"),
                ("Remuneración", payable == true ? "Remunerable" : payable == false ? "No remunerable" : "Remuneración pendiente")
            ];
        }
        string Summary(PropertyValues values) => string.Join(" · ", Fields(values).Select(f => f.Value));
        AgendaChangeDifference[] Differences(PropertyValues original, PropertyValues current)
        {
            var result = Fields(original).Zip(Fields(current), (left, right) => new AgendaChangeDifference(left.Name, left.Value, right.Value))
                .Where(d => d.Before != d.After).ToList();
            return result.ToArray();
        }
        var rows = changed.OrderBy(e => e.Entity.OriginDate).ThenBy(e => e.Entity.StartsAt).ThenBy(e => e.Entity.ClassScheduleId).Select(e =>
        {
            var session = e.Entity;
            var added = e.State == EntityState.Added;
            var oldStatus = added ? (ClassSessionStatus?)null : e.OriginalValues.GetValue<ClassSessionStatus>(nameof(ClassSession.Status));
            var kind = added ? session.Status == ClassSessionStatus.Cancelled ? "create-cancelled" : "create"
                : session.Status == ClassSessionStatus.Withdrawn && oldStatus != session.Status ? "withdraw"
                : session.Status == ClassSessionStatus.Cancelled && oldStatus != session.Status ? "cancel"
                : session.Status == ClassSessionStatus.Scheduled && oldStatus != session.Status ? "restore" : "update";
            var roster = participants.Where(p => p.Entity.ClassSessionId == session.Id && p.Entity.EnrollmentId != null).ToArray();
            return new AgendaChangeRow(session.OriginDate, TimeOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(session.StartsAt, zone)),
                groups.GetValueOrDefault(session.ClassGroupId, "—"), kind, added ? "No existe" : Summary(e.OriginalValues), Summary(e.CurrentValues),
                roster.Count(p => p.Entity.IsActive && (p.State == EntityState.Added || !p.OriginalValues.GetValue<bool>(nameof(SessionParticipant.IsActive)))),
                roster.Count(p => p.State == EntityState.Modified && p.OriginalValues.GetValue<bool>(nameof(SessionParticipant.IsActive)) && !p.Entity.IsActive),
                roster.Count(p => p.State == EntityState.Modified && p.OriginalValues.GetValue<Guid?>(nameof(SessionParticipant.EnrollmentId)) != p.Entity.EnrollmentId),
                session.Status == ClassSessionStatus.Cancelled ? string.Join(" · ", closures.Where(c => c.StartDate <= session.OriginDate && c.EndDate > session.OriginDate).Select(c => c.Reason)) : null,
                added ? [] : Differences(e.OriginalValues, e.CurrentValues));
        }).ToArray();

        // New IDs are random; normalize newly planned session IDs to the natural schedule/date key.
        var newSessions = sessions.Where(e => e.State == EntityState.Added)
            .ToDictionary(e => e.Entity.Id, e => $"{e.Entity.ClassScheduleId:N}/{e.Entity.OriginDate:yyyy-MM-dd}");
        var changes = db.ChangeTracker.Entries().Where(e => e.State is (EntityState.Added or EntityState.Modified) &&
            e.Entity is (ClassSession or SessionParticipant or RecoveryCredit or RecoveryBooking))
            .Select(e => JsonSerializer.Serialize(new
            {
                Type = e.Metadata.ClrType.Name,
                State = e.State.ToString(),
                Values = e.Properties.Where(p => !(e.State == EntityState.Added && p.Metadata.Name == "Id"))
                    .OrderBy(p => p.Metadata.Name, StringComparer.Ordinal).Select(p => new
                    {
                        Name = p.Metadata.Name,
                        Before = e.State == EntityState.Added ? null : p.OriginalValue,
                        After = p.Metadata.Name == nameof(SessionParticipant.ClassSessionId) && p.CurrentValue is Guid id && newSessions.TryGetValue(id, out var natural)
                            ? (object)natural : p.CurrentValue
                    }).ToArray()
            })).OrderBy(x => x, StringComparer.Ordinal).ToArray();
        var version = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new { item.Revision, changes, rows, result }))));
        return new(item.Month, item.Revision, version, null, rows, result, credits.Length, bookings.Length);
    }

    private static async Task<AgendaDiagnosticRow?> AgendaCandidateAsync(BusinessDb db, DateOnly date, Guid scheduleId, string issue,
        CancellationToken token)
    {
        var schedule = await db.Set<ClassSchedule>().Where(s => s.Id == scheduleId)
            .Select(s => new { s.StartTime, Group = s.Group.Name, Teacher = s.Teacher.Name, Room = s.Classroom == null ? null : s.Classroom.Name }).SingleOrDefaultAsync(token);
        if (schedule is null) return null;
        var id = await db.Set<ClassSession>().Where(s => s.ClassScheduleId == scheduleId && s.OriginDate == date)
            .Select(s => (Guid?)s.Id).SingleOrDefaultAsync(token);
        return new(date, schedule.StartTime, schedule.Group, schedule.Teacher, schedule.Room, issue, id);
    }

    private static async Task<List<AgendaDiagnosticRow>> MissingAgendaRowsAsync(BusinessDb db, DateOnly month, DateOnly end,
        CancellationToken token)
    {
        var schedules = await db.Set<ClassSchedule>().Where(s => s.ValidFrom < end && (s.ValidTo == null || s.ValidTo > month))
            .Select(s => new { s.Id, s.DayOfWeek, s.ValidFrom, s.ValidTo, s.StartTime, Group = s.Group.Name,
                Teacher = s.Teacher.Name, Room = s.Classroom == null ? null : s.Classroom.Name }).ToListAsync(token);
        var sessions = await db.Set<ClassSession>().Where(s => s.OriginDate >= month && s.OriginDate < end)
            .Select(s => new { s.ClassScheduleId, s.OriginDate }).ToListAsync(token);
        var materialized = sessions.Select(s => (s.ClassScheduleId, s.OriginDate)).ToHashSet();
        var missing = new List<AgendaDiagnosticRow>();
        for (var day = month; day < end; day = day.AddDays(1))
            foreach (var s in schedules.Where(s => s.DayOfWeek == day.DayOfWeek && s.ValidFrom <= day &&
                (s.ValidTo == null || day < s.ValidTo) && !materialized.Contains((s.Id, day))))
                missing.Add(new(day, s.StartTime, s.Group, s.Teacher, s.Room, "missing"));
        return missing.OrderBy(r => r.Date).ThenBy(r => r.Start).ThenBy(r => r.Group).ToList();
    }

    public Task<AgendaDiagnostic> DiagnoseAgendaAsync(string actor, Guid academy, DateOnly date, CancellationToken token) =>
        WithTenantAccessAsync(actor, academy, ManageSchedules, false, async db =>
        {
            var (month, end) = MonthRange(date);
            var today = DateOnly.FromDateTime(await AcademyLocalTimeAsync(db, token));
            var historical = end <= today;
            var item = await db.Set<AgendaReconciliation>().SingleOrDefaultAsync(x => x.Month == month, token);
            var closed = await db.Set<FinancialPeriod>().AnyAsync(p => p.Month == month && p.IsClosed, token);
            var rows = await MissingAgendaRowsAsync(db, month, end, token);
            if (item is not null && item.RosterSessionIds.Length > 0)
            {
                var ids = await UnreconciledRostersAsync(db, item.RosterSessionIds, token);
                var zone = await SessionTimeZoneAsync(db, token);
                var affected = await db.Set<ClassSession>().Where(s => ids.Contains(s.Id))
                    .Select(s => new { s.Id, s.OriginDate, s.StartsAt, Group = s.Group.Name, Teacher = s.Teacher.Name,
                        Room = s.Classroom == null ? null : s.Classroom.Name }).ToListAsync(token);
                rows.AddRange(affected.Select(s => new AgendaDiagnosticRow(s.OriginDate,
                    TimeOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(s.StartsAt, zone)), s.Group, s.Teacher, s.Room, "roster", s.Id)));
            }
            var finance = historical && item is not null ? await ReviewFinancialIssuesAsync(db, month, end, today, token) : null;
            return new AgendaDiagnostic(month, historical, closed, item?.Issue, rows.OrderBy(r => r.Date).ThenBy(r => r.Start).ToList(), finance,
                item is not null && historical && rows.Count == 0 && finance?.BlocksClosing == false &&
                CanReviewHistoricalIssue(item, closed));
        }, token);
}
