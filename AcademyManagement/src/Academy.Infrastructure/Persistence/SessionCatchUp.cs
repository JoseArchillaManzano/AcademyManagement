using Microsoft.EntityFrameworkCore;

namespace Academy.Infrastructure.Persistence;

public sealed record SessionCatchUpMonth(DateOnly Month, SessionGeneration Changes, bool Closed = false);

public sealed partial class AcademyStore
{
    private const int SessionHorizonDays = 60;

    public async Task<DateOnly> CurrentSessionMonthAsync(string actor, Guid academy, CancellationToken token) =>
        MonthRange(await SessionLocalDateAsync(actor, academy, token)).From;

    private Task<DateOnly> SessionLocalDateAsync(string actor, Guid academy, CancellationToken token) =>
        WithTenantAccessAsync(actor, academy, ManageSchedules, false,
            async db => DateOnly.FromDateTime(await AcademyLocalTimeAsync(db, token)), token);

    public async Task<IReadOnlyList<SessionCatchUpMonth>> CatchUpSessionsAsync(
        string actor, Guid academy, DateOnly? from, CancellationToken token, bool automatic = false)
    {
        var today = await SessionLocalDateAsync(actor, academy, token);
        var current = MonthRange(today).From;
        var first = MonthRange(from ?? current).From;
        var last = MonthRange(today.AddDays(SessionHorizonDays)).From;
        if (first > current) throw new ArgumentOutOfRangeException(nameof(from), "Choose the current month or an earlier month.");

        var results = new List<SessionCatchUpMonth>();
        for (var month = first; month <= last; month = month.AddMonths(1))
        {
            token.ThrowIfCancellationRequested();
            try
            {
                var result = month == current
                    ? await FillAndReconcileCurrentMonthAsync(actor, academy, month, token, automatic)
                    : automatic
                        ? await WithTenantAccessAsync(actor, academy, ManageSchedules, true, async db =>
                        {
                            await RequireAutomaticAgendaPeriodAsync(db, month, token);
                            return await SynchronizeSessionsCoreAsync(db, academy, month, month > current, actor, token, automatic: true);
                        }, token)
                        : await SynchronizeSessionsAsync(actor, academy, month, month > current, token);
                results.Add(new SessionCatchUpMonth(month, result));
            }
            catch (FinancialPeriodClosedException ex) when (ex.Month == month)
            {
                results.Add(new SessionCatchUpMonth(month, new SessionGeneration(0, 0), Closed: true));
            }
            catch (Exception ex) when (automatic && AgendaIssue(ex) is { } issue && issue != "transient")
            {
                await WithTenantAccessAsync(actor, academy, ManageSchedules, true, db =>
                    db.Database.ExecuteSqlInterpolatedAsync($"""
                        INSERT INTO "AgendaReconciliation" ("AcademyId", "Month", "Revision", "Issue", "RosterSessionIds")
                        VALUES ({academy}, {month}, {Guid.NewGuid()}, {issue}, ARRAY[]::uuid[])
                        ON CONFLICT ("AcademyId", "Month") DO UPDATE SET "Issue" = EXCLUDED."Issue"
                        WHERE "AgendaReconciliation"."Issue" IS NULL OR "AgendaReconciliation"."Issue" = 'transient'
                        """, token), token);
            }
        }
        return results;
    }

    private Task<SessionGeneration> FillAndReconcileCurrentMonthAsync(
        string actor, Guid academy, DateOnly month, CancellationToken token, bool automatic) =>
        WithTenantAccessAsync(actor, academy, ManageSchedules, true, async db =>
        {
            if (automatic) await RequireAutomaticAgendaPeriodAsync(db, month, token);
            var generated = await SynchronizeSessionsCoreAsync(db, academy, month, false, actor, token);
            var reconciled = await SynchronizeSessionsCoreAsync(db, academy, month, true, actor, token, automatic: automatic);
            if (!automatic && await db.Set<AgendaReconciliation>().SingleOrDefaultAsync(x => x.Month == month, token) is { } item)
                await FinishAgendaPeriodAsync(db, item, DateOnly.FromDateTime(await AcademyLocalTimeAsync(db, token)), historical: false, token);
            return reconciled with
            {
                Sessions = generated.Sessions + reconciled.Sessions,
                Participants = generated.Participants + reconciled.Participants
            };
        }, token);
}
