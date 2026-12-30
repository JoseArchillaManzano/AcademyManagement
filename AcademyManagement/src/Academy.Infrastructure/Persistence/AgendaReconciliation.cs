using Academy.Domain.Academic;
using Academy.Domain.Billing;
using Microsoft.EntityFrameworkCore;

namespace Academy.Infrastructure.Persistence;

public sealed class AgendaReconciliation
{
    public Guid AcademyId { get; set; }
    public DateOnly Month { get; set; }
    public Guid Revision { get; set; }
    public string? Issue { get; set; }
    public Guid[] RosterSessionIds { get; set; } = [];
}

public sealed record AgendaUpdate(DateOnly Month, string? Issue, bool RosterReview);

public sealed partial class AcademyStore
{
    private static async Task QueueAgendaRangeAsync(BusinessDb db, DateOnly? from, DateOnly? until, CancellationToken token)
    {
        var today = DateOnly.FromDateTime(await AcademyLocalTimeAsync(db, token));
        var last = MonthRange(today.AddDays(SessionHorizonDays)).To;
        var start = from > today ? from.Value : today;
        var end = until < last ? until.Value : last;
        if (start >= end) return;

        for (var month = MonthRange(start).From; month < end; month = month.AddMonths(1))
        {
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO "AgendaReconciliation" ("AcademyId", "Month", "Revision", "RosterSessionIds")
                VALUES ({db.TenantId}, {month}, {Guid.NewGuid()}, ARRAY[]::uuid[])
                ON CONFLICT ("AcademyId", "Month") DO UPDATE
                SET "Revision" = EXCLUDED."Revision", "Issue" = NULL
                """, token);
        }
    }

    public Task<List<AgendaUpdate>> AgendaUpdatesAsync(string actor, Guid academy, CancellationToken token) =>
        WithTenantAccessAsync(actor, academy, ManageSchedules, false, db => db.Set<AgendaReconciliation>()
            .OrderBy(x => x.Month).Select(x => new AgendaUpdate(x.Month, x.Issue, x.RosterSessionIds.Length > 0)).ToListAsync(token), token);

    public async Task ProcessAgendaUpdatesAsync(string actor, Guid academy, CancellationToken token)
    {
        var work = await WithTenantAccessAsync(actor, academy, ManageSchedules, false, db =>
            db.Set<AgendaReconciliation>().Where(x => x.Issue == null || x.Issue == "transient" || x.Issue == "missing")
                .OrderBy(x => x.Month).ToListAsync(token), token);

        foreach (var request in work)
        {
            token.ThrowIfCancellationRequested();
            await ProcessAgendaUpdateAsync(actor, academy, request, token);
        }
    }

    // Only the selected, pending period; use the same guarded reconciliation as the background job.
    public async Task<SessionGeneration?> ApplyPendingAgendaUpdateAsync(string actor, Guid academy, DateOnly date, CancellationToken token)
    {
        var month = MonthRange(date).From;
        var request = await WithTenantAccessAsync(actor, academy, ManageSchedules, false, db =>
            db.Set<AgendaReconciliation>().SingleOrDefaultAsync(x => x.Month == month &&
                (x.Issue == null || x.Issue == "transient" || x.Issue == "missing") &&
                x.RosterSessionIds.Length == 0, token), token);
        return request is null ? null : await ProcessAgendaUpdateAsync(actor, academy, request, token, singlePeriod: true);
    }

    private async Task<SessionGeneration?> ProcessAgendaUpdateAsync(string actor, Guid academy, AgendaReconciliation request,
        CancellationToken token, bool singlePeriod = false)
    {
        try
        {
            return await WithTenantAccessAsync<SessionGeneration?>(actor, academy, ManageSchedules, true, async db =>
            {
                var item = await db.Set<AgendaReconciliation>().SingleOrDefaultAsync(x =>
                    x.Month == request.Month && x.Revision == request.Revision, token);
                if (item is null || singlePeriod && (item.RosterSessionIds.Length > 0 ||
                    item.Issue is not (null or "transient" or "missing"))) return null;
                var today = DateOnly.FromDateTime(await AcademyLocalTimeAsync(db, token));
                if (item.Month < MonthRange(today).From) throw new AgendaManualReviewException();
                await RequireAutomaticAgendaPeriodAsync(db, item.Month, token);
                var result = await SynchronizeSessionsCoreAsync(db, academy, item.Month, true, actor, token, automatic: true);
                await FinishAgendaPeriodAsync(db, item, today, historical: false, token);
                return result;
            }, token);
        }
        catch (Exception ex) when (AgendaIssue(ex) is not null)
        {
            var issue = AgendaIssue(ex)!;
            await WithTenantAccessAsync(actor, academy, ManageSchedules, true, db =>
                db.Set<AgendaReconciliation>().Where(x => x.Month == request.Month && x.Revision == request.Revision)
                    .ExecuteUpdateAsync(setters => setters.SetProperty(x => x.Issue, issue), token), token);
            if (issue == "transient") throw;
            return null;
        }
    }

    private static Task<int> KeepRosterReviewAsync(BusinessDb db, DateOnly month, Guid[] sessions, CancellationToken token) =>
        db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "AgendaReconciliation" ("AcademyId", "Month", "Revision", "Issue", "RosterSessionIds")
            VALUES ({db.TenantId}, {month}, {Guid.NewGuid()}, 'roster', {sessions})
            ON CONFLICT ("AcademyId", "Month") DO UPDATE SET "RosterSessionIds" = ARRAY(
                SELECT DISTINCT unnest("AgendaReconciliation"."RosterSessionIds" || EXCLUDED."RosterSessionIds"))
            """, token);

    private static async Task FinishAgendaPeriodAsync(BusinessDb db, AgendaReconciliation item, DateOnly today,
        bool historical, CancellationToken token)
    {
        var period = db.Set<AgendaReconciliation>().Where(x => x.Month == item.Month && x.Revision == item.Revision);
        var end = item.Month.AddMonths(1);
        var from = historical || item.Issue == "missing" || today < item.Month ? item.Month : today;
        var pendingRosters = item.RosterSessionIds.Length == 0 ? [] : await UnreconciledRostersAsync(db, item.RosterSessionIds, token);
        string? issue = null;
        if (await CountMissingPeriodSessionsAsync(db, from, end, token) > 0)
            issue = historical ? "review" : "missing";
        else if (historical && (await ReviewFinancialIssuesAsync(db, item.Month, end, today, token)).BlocksClosing)
            issue = "historical-finance";
        else if (pendingRosters.Length > 0)
            issue = "roster";

        if (issue is null) await period.ExecuteDeleteAsync(token);
        else await period.ExecuteUpdateAsync(setters => setters.SetProperty(x => x.Issue, issue)
            .SetProperty(x => x.RosterSessionIds, pendingRosters), token);
    }

    private static Task<Guid[]> UnreconciledRostersAsync(BusinessDb db, Guid[] sessions, CancellationToken token)
    {
        var links = db.Set<EnrollmentSchedule>().Where(l => !l.Enrollment.IsCancelled);
        var participants = db.Set<SessionParticipant>().Where(p => p.IsActive && p.EnrollmentId != null);
        return db.Set<ClassSession>().Where(s => sessions.Contains(s.Id) && s.Status == ClassSessionStatus.Scheduled &&
            (links.Any(l => l.ClassScheduleId == s.ClassScheduleId && l.ValidFrom <= s.OriginDate &&
                (l.ValidTo == null || s.OriginDate < l.ValidTo) &&
                !participants.Any(p => p.ClassSessionId == s.Id && p.EnrollmentId == l.EnrollmentId)) ||
             participants.Any(p => p.ClassSessionId == s.Id && !links.Any(l => l.EnrollmentId == p.EnrollmentId &&
                l.ClassScheduleId == s.ClassScheduleId && l.ValidFrom <= s.OriginDate &&
                (l.ValidTo == null || s.OriginDate < l.ValidTo)))))
            .Select(s => s.Id).ToArrayAsync(token);
    }

    public Task<bool> CompleteHistoricAgendaReviewAsync(string actor, Guid academy, DateOnly date, CancellationToken token) =>
        WithTenantAccessAsync(actor, academy, ManageSchedules, true, async db =>
        {
            var (month, end) = MonthRange(date);
            var today = DateOnly.FromDateTime(await AcademyLocalTimeAsync(db, token));
            if (end > today) return false;
            var item = await db.Set<AgendaReconciliation>().SingleOrDefaultAsync(x => x.Month == month, token);
            if (item is null) return true;
            var closed = await db.Set<FinancialPeriod>().AnyAsync(p => p.Month == month && p.IsClosed, token);
            if (!CanReviewHistoricalIssue(item, closed)) return false;
            if (item.RosterSessionIds.Length > 0 &&
                (await UnreconciledRostersAsync(db, item.RosterSessionIds, token)).Length > 0) return false;
            if (await CountMissingPeriodSessionsAsync(db, month, end, token) > 0 ||
                (await ReviewFinancialIssuesAsync(db, month, end, today, token)).BlocksClosing) return false;
            // Do not touch the period or its immutable closing history; only acknowledge the checked revision.
            return await db.Set<AgendaReconciliation>().Where(x => x.Month == month && x.Revision == item.Revision)
                .ExecuteDeleteAsync(token) == 1;
        }, token);

    private static bool CanReviewHistoricalIssue(AgendaReconciliation item, bool closed) =>
        item.Issue is (null or "review" or "missing" or "historical-finance" or "roster") ||
        closed && item.Issue == "closed";

    // A reverted planning change can leave a dirty flag without any actual work.
    // Revalidate in a serializable transaction; never save the simulated plan.
    public async Task<int> ResolveUnchangedAgendaUpdatesAsync(string actor, Guid academy, CancellationToken token,
        DateOnly? from = null, DateOnly? until = null)
    {
        var first = from is DateOnly day ? MonthRange(day).From : (DateOnly?)null;
        var candidates = await WithTenantAccessAsync(actor, academy, ManageSchedules, false, db =>
        {
            IQueryable<AgendaReconciliation> query = db.Set<AgendaReconciliation>();
            if (first is DateOnly start) query = query.Where(x => x.Month >= start);
            if (until is DateOnly end) query = query.Where(x => x.Month < end);
            return query.OrderBy(x => x.Month).ToListAsync(token);
        }, token);
        var cleared = 0;
        foreach (var request in candidates)
        {
            if (!IsPreviewEligible(request)) continue;
            try
            {
                if (await WithTenantAccessAsync(actor, academy, ManageSchedules, true, async db =>
                {
                    var item = await db.Set<AgendaReconciliation>().SingleOrDefaultAsync(x =>
                        x.Month == request.Month && x.Revision == request.Revision, token);
                    var today = DateOnly.FromDateTime(await AcademyLocalTimeAsync(db, token));
                    if (item is null || !IsPreviewEligible(item) || item.Month < MonthRange(today).From ||
                        await db.Set<FinancialPeriod>().AnyAsync(p => p.Month == item.Month && p.IsClosed, token) ||
                        await db.Set<FinancialPeriodEvent>().AnyAsync(p => p.Month == item.Month && !p.Closed, token))
                        return false;
                    await SynchronizeSessionsCoreAsync(db, academy, item.Month, true, actor, token,
                        automatic: true, deferSave: true);
                    if (db.ChangeTracker.HasChanges() ||
                        await CountMissingPeriodSessionsAsync(db, item.Month, item.Month.AddMonths(1), token) > 0)
                        return false;
                    return await db.Set<AgendaReconciliation>().Where(x => x.Month == item.Month && x.Revision == item.Revision)
                        .ExecuteDeleteAsync(token) == 1;
                }, token)) cleared++;
            }
            catch (Exception ex) when (AgendaIssue(ex) is { } issue && issue != "transient")
            {
                // Leave genuinely blocked periods for manual review.
            }
        }
        return cleared;
    }

    private static string? AgendaIssue(Exception ex) => ex switch
    {
        FinancialPeriodClosedException => "closed",
        AgendaManualReviewException => "review",
        RecoveryBookingException or RecoveryReviewRequiredException => "recovery",
        TeacherSettlementException => "settlement",
        AgendaIssuedChargeException => "billing",
        SessionLocalTimeException => "time",
        SessionCapacityException => "capacity",
        DbUpdateConcurrencyException or Npgsql.NpgsqlException { IsTransient: true } => "transient",
        _ => null
    };

    private static async Task RequireAutomaticAgendaPeriodAsync(BusinessDb db, DateOnly month, CancellationToken token, bool updateVersion = false)
    {
        var period = await LockFinancialPeriodAsync(db, month, updateVersion ? Guid.NewGuid() : null, token);
        if (period.Closed) throw new FinancialPeriodClosedException(month);
        if (await db.Set<FinancialPeriodEvent>().AnyAsync(x => x.Month == month && !x.Closed, token))
            throw new AgendaManualReviewException();
    }

    public sealed class AgendaManualReviewException : InvalidOperationException;
    public sealed class AgendaIssuedChargeException : InvalidOperationException
    {
        public AgendaIssuedChargeException() : base("La modificación afecta a una cuota emitida. Revisa las cuotas antes de actualizar la agenda.") { }
    }
    private sealed class SessionCapacityException : InvalidOperationException
    {
        public SessionCapacityException() : base("The schedule has inconsistent enrollment capacity.") { }
    }
}
