using Academy.Application.Academies;
using Academy.Domain.Academic;
using Academy.Domain.Billing;
using Academy.Domain.Teachers;
using Microsoft.EntityFrameworkCore;

namespace Academy.Infrastructure.Persistence;

public sealed record TeacherSettlementLineView(Guid SessionId, Guid GroupId, string Group, DateOnly Date, int Minutes, bool? Payable,
    decimal? Rate, decimal? Amount, TeacherSettlementIssue Issue, ClassSessionStatus SessionStatus, Guid ServiceId);
public sealed record TeacherSettlementSummary(Guid Id, string Teacher, int PlannedMinutes, int PayableMinutes, int NonPayableMinutes,
    decimal? Total, decimal Paid, DateTimeOffset? ApprovedAt, string Currency)
{
    public int UndecidedMinutes => PlannedMinutes - PayableMinutes - NonPayableMinutes;
}
public sealed record TeacherSettlementMonth(DateOnly Month, DateOnly Today, bool IsOwner, List<TeacherSettlementSummary> Rows);
public sealed record TeacherSettlementApprovalSnapshot(string Currency, TeacherSettlementLineView[] Lines, decimal Adjustments, decimal Total);
public sealed record TeacherSettlementDetail(TeacherSettlementSummary Summary, Guid Version, DateOnly Month, DateOnly Today, bool IsOwner,
    TeacherSettlementLineView[] Lines, List<TeacherSettlementAdjustment> Adjustments, List<TeacherPayment> Payments,
    List<TeacherSettlementEvent> Events, List<TeacherSessionPayDecision> Decisions, Dictionary<Guid, string> CancellationReasons);
public sealed record TeacherSettlementVisibility(bool Allowed, Guid Version);

public sealed partial class AcademyStore
{
    public Task<TeacherSettlementVisibility> TeacherSettlementVisibilityAsync(string actor, Guid academy, CancellationToken token) =>
        WithTenantAccessAsync(actor, academy, AcademyRoles.Manage, false, db => db.Profiles
            .Select(p => new TeacherSettlementVisibility(p.AllowTeacherOwnSettlement, p.Version)).SingleAsync(token), token);

    public Task<bool> ChangeTeacherSettlementVisibilityAsync(string actor, Guid academy, Guid version, bool allowed,
        CancellationToken token) =>
        WithTenantAccessAsync(actor, academy, AcademyRoles.Manage, true, async db =>
        {
            var profile = await db.Profiles.SingleAsync(token);
            if (profile.Version != version) throw new DbUpdateConcurrencyException();
            if (!profile.ChangeTeacherSettlementVisibility(allowed)) return false;
            await AddGroupAuditAsync(db, actor, profile.Id,
                allowed ? "settlement.teacher_access_enabled" : "settlement.teacher_access_disabled", token);
            await db.SaveChangesAsync(token);
            return true;
        }, token);


    public Task<TeacherSettlementMonth> TeacherSettlementsAsync(string actor, Guid academy, DateOnly? date, CancellationToken token) =>
        WithTenantAccessAsync(actor, academy, AcademyRoles.ReadOwnSettlements, false, async (directory, db) =>
        {
            var today = DateOnly.FromDateTime(await AcademyLocalTimeAsync(db, token));
            var (month, _) = MonthRange(date ?? today);
            var (owner, qualified) = await SettlementScopeAsync(directory, db, actor, token);
            var rows = await SettlementRows(db, owner, qualified)
                .Where(s => s.Year == month.Year && s.Month == month.Month)
                .Include(s => s.Lines).Include(s => s.Adjustments).Include(s => s.Payments)
                .AsSplitQuery().ToListAsync(token);
            var teacherIds = rows.Select(s => s.TeacherId).Distinct().ToArray();
            var names = await db.Set<Teacher>().Where(t => teacherIds.Contains(t.Id)).ToDictionaryAsync(t => t.Id, t => t.Name, token);
            return new TeacherSettlementMonth(month, today, owner, rows
                .Select(s => SettlementSummary(s, names[s.TeacherId]))
                .OrderBy(x => x.Teacher).ThenBy(x => x.Id).ToList());
        }, token);

    public Task<TeacherSettlementDetail> TeacherSettlementAsync(string actor, Guid academy, Guid settlementId, CancellationToken token) =>
        WithTenantAccessAsync(actor, academy, AcademyRoles.ReadOwnSettlements, false, async (directory, db) =>
        {
            var (owner, qualified) = await SettlementScopeAsync(directory, db, actor, token);
            var query = SettlementRows(db, owner, qualified).Where(s => s.Id == settlementId)
                .Include(s => s.Lines).Include(s => s.Adjustments).Include(s => s.Payments).ThenInclude(p => p.Reversal)
                .AsSplitQuery();
            var settlement = await (owner ? query.Include(s => s.Events) : query).SingleOrDefaultAsync(token)
                ?? throw new UnauthorizedAccessException();
            var name = await db.Set<Teacher>().Where(t => t.Id == settlement.TeacherId).Select(t => t.Name).SingleAsync(token);
            var lines = SettlementLineViews(settlement);
            var sessions = lines.Select(l => l.SessionId).ToArray();
            var decisions = owner ? await db.Set<TeacherSessionPayDecision>().Where(d => sessions.Contains(d.ClassSessionId))
                .OrderByDescending(d => d.DecidedAt).ToListAsync(token) : [];
            var cancellationReasons = new Dictionary<Guid, string>();
            if (owner)
            {
                var cancelled = await db.Set<ClassSession>().Where(s => sessions.Contains(s.Id) && s.Status == ClassSessionStatus.Cancelled)
                    .Select(s => new { s.Id, s.OriginDate, s.CancellationReason, s.CancelledAt }).ToListAsync(token);
                var calendar = await db.Set<CalendarException>().Where(c => !c.IsCancelled &&
                    c.StartDate < new DateOnly(settlement.Year, settlement.Month, 1).AddMonths(1) &&
                    c.EndDate > new DateOnly(settlement.Year, settlement.Month, 1))
                    .Select(c => new { c.StartDate, c.EndDate, c.Reason }).ToListAsync(token);
                foreach (var session in cancelled)
                {
                    if (session.CancellationReason is { } storedReason && !string.IsNullOrWhiteSpace(storedReason))
                        cancellationReasons[session.Id] = storedReason;
                    else if (session.CancelledAt is null)
                    {
                        var reasons = calendar.Where(c => c.StartDate <= session.OriginDate && session.OriginDate < c.EndDate)
                            .Select(c => c.Reason).Distinct().ToArray();
                        if (reasons.Length > 0) cancellationReasons[session.Id] = "Cierre vigente: " + string.Join(" · ", reasons);
                    }
                }
            }
            var today = DateOnly.FromDateTime(await AcademyLocalTimeAsync(db, token));
            return new TeacherSettlementDetail(SettlementSummary(settlement, name), settlement.Version,
                new DateOnly(settlement.Year, settlement.Month, 1), today, owner, lines,
                settlement.Adjustments.OrderByDescending(a => a.OccurredAt).ToList(),
                settlement.Payments.OrderByDescending(p => p.PaymentDate).ThenByDescending(p => p.Id).ToList(),
                settlement.Events.OrderByDescending(e => e.OccurredAt).ToList(), decisions, cancellationReasons);
        }, token);

    public Task<int> GenerateTeacherSettlementDraftsAsync(string actor, Guid academy, DateOnly date, CancellationToken token) =>
        WithTenantAccessAsync(actor, academy, AcademyRoles.Manage, true, async db =>
        {
            var (month, _) = MonthRange(date);
            await RequireOpenFinancialPeriodAsync(db, month, token);
            await SynchronizeSessionsCoreAsync(db, academy, month, false, actor, token);
            await SynchronizeSessionsCoreAsync(db, academy, month, true, actor, token);
            return await RefreshTeacherSettlementDraftsAsync(db, academy, month, token);
        }, token);

    private static async Task<int> RefreshTeacherSettlementDraftsAsync(BusinessDb db, Guid academy, DateOnly month,
        CancellationToken token, Guid? affectedTeacher = null)
    {
        var lines = await CalculateTeacherSettlementLinesAsync(db, month, token);
        var settlements = await db.Set<TeacherSettlement>().Where(s => s.Year == month.Year && s.Month == month.Month)
            .Where(s => affectedTeacher == null || s.TeacherId == affectedTeacher)
            .Include(s => s.Lines).ToDictionaryAsync(s => s.TeacherId, token);
        var currency = await BillingCurrencyAsync(db, token);

        foreach (var teacherId in (affectedTeacher.HasValue ? settlements.Keys.AsEnumerable() : lines.Keys.Union(settlements.Keys)).Order())
        {
            var computed = lines.GetValueOrDefault(teacherId) ?? [];
            if (!settlements.TryGetValue(teacherId, out var draft))
            {
                draft = new TeacherSettlement { AcademyId = academy, TeacherId = teacherId, Year = month.Year,
                    Month = month.Month, Currency = currency };
                db.Add(draft);
            }
            if (draft.ApprovedAt is not null) continue;
            if (draft.Currency == currency && SettlementLineViews(draft).SequenceEqual(computed)) continue;

            var existing = draft.Lines.ToDictionary(l => l.ClassSessionId);
            var actualIds = computed.Select(l => l.SessionId).ToHashSet();
            db.RemoveRange(existing.Values.Where(l => !actualIds.Contains(l.ClassSessionId)));
            foreach (var line in computed)
            {
                if (!existing.TryGetValue(line.SessionId, out var saved))
                {
                    saved = new TeacherSettlementLine { AcademyId = academy, SettlementId = draft.Id,
                        ClassSessionId = line.SessionId, GroupName = line.Group };
                    db.Add(saved);
                }
                saved.ClassGroupId = line.GroupId;
                saved.TeachingServiceId = line.ServiceId;
                saved.GroupName = line.Group;
                saved.SessionDate = line.Date;
                saved.Minutes = line.Minutes;
                saved.Payable = line.Payable;
                saved.HourlyRate = line.Rate;
                saved.Amount = line.Amount;
                saved.Issue = line.Issue;
                saved.SessionStatus = line.SessionStatus;
            }
            draft.Currency = currency;
            draft.Version = Guid.NewGuid();
        }

        if (db.ChangeTracker.HasChanges()) await db.SaveChangesAsync(token);
        return lines.Count;
    }

    public Task<bool> DecideTeacherSessionPayAsync(string actor, Guid academy, Guid sessionId, bool? expected, bool payable,
        string reason, CancellationToken token) =>
        WithTenantAccessAsync(actor, academy, AcademyRoles.Manage, true, async db =>
        {
            reason = RequiredSettlementReason(reason);
            var session = await db.Set<ClassSession>().SingleOrDefaultAsync(s => s.Id == sessionId, token)
                ?? throw new UnauthorizedAccessException();
            if (session.Status != ClassSessionStatus.Cancelled)
                throw new TeacherSettlementException("Solo se decide expresamente la remuneración de una sesión cancelada.");
            if (session.IsTeacherPayable == payable) return false;
            if (session.IsTeacherPayable != expected) throw new DbUpdateConcurrencyException();
            if (await db.Set<TeacherSettlement>().AnyAsync(s => s.ApprovedAt != null &&
                s.Lines.Any(l => l.ClassSessionId == sessionId), token))
                throw new TeacherSettlementException("La sesión pertenece a una liquidación aprobada.");
            await RequireOpenFinancialPeriodAsync(db, session.OriginDate, token);
            session.IsTeacherPayable = payable;
            var decision = new TeacherSessionPayDecision { AcademyId = academy, ClassSessionId = session.Id,
                ClassGroupId = session.ClassGroupId, Payable = payable, Reason = reason, DecidedBy = actor,
                DecidedAt = db.Clock.GetUtcNow() };
            db.Add(decision);
            await AddGroupAuditAsync(db, actor, decision.Id, "settlement.session_pay_decided", token);
            await db.SaveChangesAsync(token);
            return true;
        }, token);

    private static async Task<Dictionary<Guid, TeacherSettlementLineView[]>> CalculateTeacherSettlementLinesAsync(
        BusinessDb db, DateOnly month, CancellationToken token)
    {
        var (from, to) = MonthRange(month);
        var sessions = await db.Set<ClassSession>()
            .Where(s => s.OriginDate >= from && s.OriginDate < to && s.Status != ClassSessionStatus.Withdrawn &&
                !db.Set<TeacherSettlement>().Any(a => a.ApprovedAt != null && a.Lines.Any(l => l.ClassSessionId == s.Id)))
            .Select(s => new { s.Id, s.TeacherId, s.ClassGroupId, Group = s.Group.Name, s.OriginDate, s.StartsAt, s.EndsAt, s.IsTeacherPayable, s.Status, s.TeachingServiceId })
            .ToListAsync(token);
        var teachers = sessions.Select(s => s.TeacherId).Distinct().ToArray();
        var rates = (await db.Set<TeacherRate>().Where(r => teachers.Contains(r.TeacherId) &&
            r.ValidFrom < to && (r.ValidTo == null || r.ValidTo > from)).ToListAsync(token)).ToLookup(r => r.TeacherId);

        return sessions.GroupBy(s => s.TeacherId).ToDictionary(g => g.Key, g => OrderedSettlementLines(g.Select(s =>
        {
            var minutes = RecoveryBookingRules.Minutes(s.StartsAt, s.EndsAt);
            var matching = rates[s.TeacherId].Where(r => r.ValidFrom <= s.OriginDate && (r.ValidTo == null || s.OriginDate < r.ValidTo)).ToArray();
            var issue = (s.IsTeacherPayable, minutes, matching.Length) switch
            {
                (null, _, _) => TeacherSettlementIssue.PendingDecision,
                (false, _, _) => TeacherSettlementIssue.None,
                (true, 0, _) => TeacherSettlementIssue.InvalidDuration,
                (true, _, 0) => TeacherSettlementIssue.MissingRate,
                (true, _, > 1) => TeacherSettlementIssue.OverlappingRates,
                _ => TeacherSettlementIssue.None
            };
            decimal? rate = s.IsTeacherPayable == true && matching.Length == 1 ? matching[0].PricePerHour : null;
            decimal? amount = s.IsTeacherPayable == false ? 0m
                : issue == TeacherSettlementIssue.None && rate is decimal price ? ChargePreview.Calculate(minutes, price) : null;
            return new TeacherSettlementLineView(s.Id, s.ClassGroupId, s.Group, s.OriginDate, minutes, s.IsTeacherPayable, rate, amount, issue, s.Status, s.TeachingServiceId);
        })));
    }

    private static async Task<int> CountInconsistentApprovedSessionsAsync(BusinessDb db, DateOnly month, CancellationToken token)
    {
        var lines = await db.Set<TeacherSettlement>().Where(s => s.Year == month.Year && s.Month == month.Month && s.ApprovedAt != null)
            .SelectMany(s => s.Lines.Select(l => new { s.TeacherId, l.ClassSessionId, l.ClassGroupId, l.TeachingServiceId,
                l.SessionDate, l.Minutes, l.Payable, l.SessionStatus })).ToListAsync(token);
        if (lines.Count == 0) return 0;

        var ids = lines.Select(l => l.ClassSessionId).Distinct().ToArray();
        var sessions = await db.Set<ClassSession>().Where(s => ids.Contains(s.Id))
            .Select(s => new { s.Id, s.TeacherId, s.ClassGroupId, s.TeachingServiceId, s.OriginDate, s.StartsAt, s.EndsAt,
                s.IsTeacherPayable, s.Status }).ToDictionaryAsync(s => s.Id, token);
        return lines.GroupBy(l => l.ClassSessionId).Count(group => group.Count() != 1 || group.Any(l =>
            !sessions.TryGetValue(l.ClassSessionId, out var current) ||
            (l.TeacherId, l.ClassGroupId, l.TeachingServiceId, l.SessionDate, l.Payable, l.SessionStatus, l.Minutes) !=
            (current.TeacherId, current.ClassGroupId, current.TeachingServiceId, current.OriginDate, current.IsTeacherPayable,
                current.Status, RecoveryBookingRules.Minutes(current.StartsAt, current.EndsAt))));
    }

    private static async Task<(bool IsOwner, Guid? TeacherId)> SettlementScopeAsync(DirectoryDb directory, BusinessDb db,
        string actor, CancellationToken token)
    {
        if (await HasAccess(directory, actor, db.TenantId, AcademyRoles.Manage, token)) return (true, null);
        return (false, await OwnSettlementTeacherAsync(db, actor, token) ?? throw new UnauthorizedAccessException());
    }

    private static async Task<Guid?> OwnSettlementTeacherAsync(BusinessDb db, string actor, CancellationToken token) =>
        await db.Profiles.AnyAsync(p => p.AllowTeacherOwnSettlement, token) ? (await LinkedTeacher(db, actor, token))?.Id : null;

    private static IQueryable<TeacherSettlement> SettlementRows(BusinessDb db, bool owner, Guid? teacher) =>
        db.Set<TeacherSettlement>().Where(s => owner || s.TeacherId == teacher && s.ApprovedAt != null);

    private static TeacherSettlementSummary SettlementSummary(TeacherSettlement s, string name) =>
        new(s.Id, name, s.Lines.Sum(l => l.Minutes), s.Lines.Where(l => l.Payable == true).Sum(l => l.Minutes),
            s.Lines.Where(l => l.Payable == false).Sum(l => l.Minutes), SettlementTotal(s), ActiveTeacherPayments(s), s.ApprovedAt, s.Currency);

    private static TeacherSettlementLineView[] SettlementLineViews(TeacherSettlement draft) =>
        OrderedSettlementLines(draft.Lines.Select(l => new TeacherSettlementLineView(l.ClassSessionId, l.ClassGroupId, l.GroupName,
            l.SessionDate, l.Minutes, l.Payable, l.HourlyRate, l.Amount, l.Issue, l.SessionStatus, l.TeachingServiceId)));

    private static TeacherSettlementLineView[] OrderedSettlementLines(IEnumerable<TeacherSettlementLineView> lines) =>
        lines.OrderBy(l => l.Date).ThenBy(l => l.Group, StringComparer.Ordinal).ThenBy(l => l.SessionId).ToArray();

    private static decimal? SettlementTotal(TeacherSettlement s) => s.Lines.Count == 0 || s.Lines.Any(l => l.Issue != TeacherSettlementIssue.None)
        ? null : s.Lines.Sum(l => l.Amount ?? 0m) + s.Adjustments.Sum(a => a.Amount);

    private static decimal ActiveTeacherPayments(TeacherSettlement s) => s.Payments
        .Where(p => p.Status == PaymentStatus.Posted).Sum(p => p.Amount);

    private static string RequiredSettlementReason(string reason)
    {
        reason = reason.Trim();
        if (reason.Length is < 1 or > 500) throw new TeacherSettlementException("Introduce un motivo de entre 1 y 500 caracteres.");
        return reason;
    }
}

public sealed class TeacherSettlementException(string message) : InvalidOperationException(message);
