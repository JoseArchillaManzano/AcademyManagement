using Academy.Domain.Billing;
using Microsoft.EntityFrameworkCore;

namespace Academy.Infrastructure.Persistence;

public sealed class AgendaReconciliation
{
    public Guid AcademyId { get; set; }
    public DateOnly Month { get; set; }
    public Guid Revision { get; set; }
    public string? Issue { get; set; }
}

public sealed record AgendaUpdate(DateOnly Month, string? Issue);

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
                INSERT INTO "AgendaReconciliation" ("AcademyId", "Month", "Revision")
                VALUES ({db.TenantId}, {month}, {Guid.NewGuid()})
                ON CONFLICT ("AcademyId", "Month") DO UPDATE
                SET "Revision" = EXCLUDED."Revision", "Issue" = NULL
                """, token);
        }
    }

    public Task<List<AgendaUpdate>> AgendaUpdatesAsync(string actor, Guid academy, CancellationToken token) =>
        WithTenantAccessAsync(actor, academy, ManageSchedules, false, db => db.Set<AgendaReconciliation>()
            .OrderBy(x => x.Month).Select(x => new AgendaUpdate(x.Month, x.Issue)).ToListAsync(token), token);

    public async Task ProcessAgendaUpdatesAsync(string actor, Guid academy, CancellationToken token)
    {
        var work = await WithTenantAccessAsync(actor, academy, ManageSchedules, false, db =>
            db.Set<AgendaReconciliation>().Where(x => x.Issue == null || x.Issue == "transient")
                .OrderBy(x => x.Month).ToListAsync(token), token);

        foreach (var request in work)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                await WithTenantAccessAsync(actor, academy, ManageSchedules, true, async db =>
                {
                    var item = await db.Set<AgendaReconciliation>().SingleOrDefaultAsync(x =>
                        x.Month == request.Month && x.Revision == request.Revision, token);
                    if (item is null) return false;
                    var current = MonthRange(DateOnly.FromDateTime(await AcademyLocalTimeAsync(db, token))).From;
                    if (item.Month < current) throw new AgendaManualReviewException();
                    await RequireAutomaticAgendaPeriodAsync(db, item.Month, token);
                    await SynchronizeSessionsCoreAsync(db, academy, item.Month, true, actor, token, automatic: true);
                    await db.Set<AgendaReconciliation>().Where(x =>
                        x.Month == item.Month && x.Revision == item.Revision).ExecuteDeleteAsync(token);
                    return true;
                }, token);
            }
            catch (Exception ex) when (AgendaIssue(ex) is not null)
            {
                var issue = AgendaIssue(ex)!;
                await WithTenantAccessAsync(actor, academy, ManageSchedules, true, db =>
                    db.Set<AgendaReconciliation>().Where(x => x.Month == request.Month && x.Revision == request.Revision)
                        .ExecuteUpdateAsync(setters => setters.SetProperty(x => x.Issue, issue), token), token);
                if (issue == "transient") throw;
            }
        }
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
