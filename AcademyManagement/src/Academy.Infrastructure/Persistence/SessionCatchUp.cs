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
        string actor, Guid academy, DateOnly? from, CancellationToken token)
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
                    ? await FillAndReconcileCurrentMonthAsync(actor, academy, month, token)
                    : await SynchronizeSessionsAsync(actor, academy, month, month > current, token);
                results.Add(new SessionCatchUpMonth(month, result));
            }
            catch (FinancialPeriodClosedException ex) when (ex.Month == month)
            {
                results.Add(new SessionCatchUpMonth(month, new SessionGeneration(0, 0), Closed: true));
            }
        }
        return results;
    }

    private Task<SessionGeneration> FillAndReconcileCurrentMonthAsync(
        string actor, Guid academy, DateOnly month, CancellationToken token) =>
        WithTenantAccessAsync(actor, academy, ManageSchedules, true, async db =>
        {
            var generated = await SynchronizeSessionsCoreAsync(db, academy, month, false, actor, token);
            var reconciled = await SynchronizeSessionsCoreAsync(db, academy, month, true, actor, token);
            return reconciled with
            {
                Sessions = generated.Sessions + reconciled.Sessions,
                Participants = generated.Participants + reconciled.Participants
            };
        }, token);
}
