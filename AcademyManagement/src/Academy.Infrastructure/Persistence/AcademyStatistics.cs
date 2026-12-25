using Academy.Application.Academies;
using Academy.Domain.Academic;
using Academy.Domain.Billing;
using Academy.Domain.Teachers;
using Microsoft.EntityFrameworkCore;

namespace Academy.Infrastructure.Persistence;

public sealed record StatisticsMonth(DateOnly Month, DateOnly Reference, List<DashboardCurrencyTotals> Finance,
    DashboardActivity Activity, DashboardRecoveries Recoveries);
public sealed record StatisticsMargin(Guid Id, string Name, string Currency, decimal Income, decimal TeacherCost)
{
    public decimal Margin => Income - TeacherCost;
}
public sealed record StatisticsReconciliation(string Currency, decimal ChargeAdjustments, decimal TeacherAdjustments, decimal GeneralExpenses);
public sealed record StatisticsTeacherCost(Guid Id, string Name, string Currency, decimal ApprovedCost, decimal Paid);
public sealed record AcademyStatisticsView(DateOnly First, DateOnly Last, DateOnly Today, List<StatisticsMonth> Months,
    List<StatisticsMargin> Groups, List<StatisticsMargin> Services, List<StatisticsReconciliation> Reconciliation,
    List<StatisticsTeacherCost> TeacherCosts);

public sealed partial class AcademyStore
{
    public Task<AcademyStatisticsView> AcademyStatisticsAsync(string actor, Guid academy, DateOnly? from, DateOnly? through,
        CancellationToken token) =>
        WithTenantAccessAsync(actor, academy, AcademyRoles.Manage, false, async db =>
        {
            var zone = await SessionTimeZoneAsync(db, token);
            var utcNow = db.Clock.GetUtcNow().UtcDateTime;
            var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(utcNow, zone));
            var (last, end) = MonthRange(through ?? today);
            var (first, _) = MonthRange(from ?? last.AddMonths(-5));
            if (first > last || last > today)
                throw new ArgumentOutOfRangeException(nameof(from), "Choose a valid range ending in the current month or earlier.");

            var months = new List<StatisticsMonth>();
            for (var month = first; month <= last; month = month.AddMonths(1))
            {
                token.ThrowIfCancellationRequested();
                var next = month.AddMonths(1);
                var reference = next <= today ? next.AddDays(-1) : today;
                var finance = await ReadDashboardFinanceAsync(db, month, next, today, token);
                var activity = await ReadDashboardActivityAsync(db, month, next, reference, utcNow, token);
                var recoveries = await ReadDashboardRecoveriesAsync(db, month, next, reference, today, utcNow, zone, token);
                months.Add(new StatisticsMonth(month, reference, finance.Currencies, activity, recoveries));
            }

            var (groups, services, reconciliation) = await ReadStatisticsMarginAsync(db, first, last, months, token);
            var teacherCosts = await ReadStatisticsTeacherCostsAsync(db, first, last, end, token);
            return new AcademyStatisticsView(first, last, today, months, groups, services, reconciliation, teacherCosts);
        }, token);

    private sealed record MarginAmount(Guid GroupId, Guid ServiceId, string Currency, decimal Income, decimal TeacherCost);

    private static async Task<(List<StatisticsMargin> Groups, List<StatisticsMargin> Services, List<StatisticsReconciliation> Unattributed)>
        ReadStatisticsMarginAsync(BusinessDb db, DateOnly first, DateOnly last, IReadOnlyList<StatisticsMonth> months, CancellationToken token)
    {
        var minimum = PeriodKey(first);
        var maximum = PeriodKey(last);
        var currency = await BillingCurrencyAsync(db, token);
        var chargeLines = from charge in db.Set<MonthlyCharge>()
                          where charge.Status == MonthlyChargeStatus.Issued &&
                              charge.Year * 100 + charge.Month >= minimum && charge.Year * 100 + charge.Month <= maximum
                          from line in charge.Lines
                          select line;
        var income = await chargeLines.GroupBy(l => new { l.ClassGroupId, l.TeachingServiceId })
            .Select(g => new MarginAmount(g.Key.ClassGroupId, g.Key.TeachingServiceId, currency, g.Sum(l => l.Amount), 0m))
            .ToListAsync(token);
        var approved = ApprovedSettlements(db, minimum, maximum);
        var teacherLines = from settlement in approved
                           from line in settlement.Lines
                           select new { line.ClassGroupId, line.TeachingServiceId, settlement.Currency, line.Amount };
        var teacherCost = await teacherLines.GroupBy(l => new { l.ClassGroupId, l.TeachingServiceId, l.Currency })
            .Select(g => new MarginAmount(g.Key.ClassGroupId, g.Key.TeachingServiceId, g.Key.Currency, 0m, g.Sum(l => l.Amount ?? 0m)))
            .ToListAsync(token);

        var end = last.AddMonths(1);
        var corrections = await db.Set<CancellationCorrection>().Where(c => c.Kind != CancellationCorrectionKind.Review &&
                (c.Cancellation.Date >= first && c.Cancellation.Date < end ||
                 c.Cancellation.RestoredOn >= first && c.Cancellation.RestoredOn < end))
            .GroupBy(c => new { c.Line.ClassGroupId, c.Line.TeachingServiceId })
            .Select(g => new MarginAmount(g.Key.ClassGroupId, g.Key.TeachingServiceId, currency,
                g.Sum(c => (c.Cancellation.RestoredOn >= first && c.Cancellation.RestoredOn < end ? c.Amount : 0m)
                    - (c.Cancellation.Date >= first && c.Cancellation.Date < end ? c.Amount : 0m)), 0m)).ToListAsync(token);
        var amounts = income.Concat(corrections).Concat(teacherCost).ToArray();
        var groupIds = amounts.Select(l => l.GroupId).Distinct().ToArray();
        var serviceIds = amounts.Select(l => l.ServiceId).Distinct().ToArray();
        var groupNames = await db.Set<ClassGroup>().Where(g => groupIds.Contains(g.Id)).ToDictionaryAsync(g => g.Id, g => g.Name, token);
        var serviceNames = await db.Set<TeachingService>().Where(s => serviceIds.Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => s.Name, token);

        var groups = BucketMargin(amounts, l => l.GroupId, groupNames);
        var services = BucketMargin(amounts, l => l.ServiceId, serviceNames);
        var reconciliation = months.SelectMany(m => m.Finance).GroupBy(c => c.Currency)
            .Select(c => new StatisticsReconciliation(c.Key, c.Sum(m => m.IssuedCharges) - groups.Where(g => g.Currency == c.Key).Sum(g => g.Income),
                c.Sum(m => m.ApprovedTeacherCost) - groups.Where(g => g.Currency == c.Key).Sum(g => g.TeacherCost),
                c.Sum(m => m.GeneralExpenses))).OrderBy(c => c.Currency).ToList();
        return (groups, services, reconciliation);
    }

    private static List<StatisticsMargin> BucketMargin(IEnumerable<MarginAmount> amounts, Func<MarginAmount, Guid> key,
        IReadOnlyDictionary<Guid, string> names) =>
        amounts.GroupBy(l => (Id: key(l), l.Currency))
            .Select(g => new StatisticsMargin(g.Key.Id, names[g.Key.Id], g.Key.Currency, g.Sum(l => l.Income), g.Sum(l => l.TeacherCost)))
            .OrderBy(row => row.Name).ThenBy(row => row.Currency).ThenBy(row => row.Id).ToList();

    private static async Task<List<StatisticsTeacherCost>> ReadStatisticsTeacherCostsAsync(
        BusinessDb db, DateOnly first, DateOnly last, DateOnly end, CancellationToken token)
    {
        var approved = await ApprovedSettlements(db, PeriodKey(first), PeriodKey(last))
            .Select(s => new { s.TeacherId, s.Currency, Amount = s.Lines.Sum(l => l.Amount ?? 0m) + s.Adjustments.Sum(a => a.Amount) })
            .ToListAsync(token);
        var paid = await (from settlement in db.Set<TeacherSettlement>()
                          from payment in settlement.Payments
                          where payment.Status == PaymentStatus.Posted && payment.PaymentDate >= first && payment.PaymentDate < end
                          select new { settlement.TeacherId, settlement.Currency, payment.Amount })
            .GroupBy(p => new { p.TeacherId, p.Currency })
            .Select(g => new { g.Key.TeacherId, g.Key.Currency, Amount = g.Sum(p => p.Amount) }).ToListAsync(token);
        var keys = approved.Select(s => (s.TeacherId, s.Currency)).Union(paid.Select(p => (p.TeacherId, p.Currency))).ToArray();
        var ids = keys.Select(k => k.TeacherId).Distinct().ToArray();
        var names = await db.Set<Teacher>().Where(t => ids.Contains(t.Id)).ToDictionaryAsync(t => t.Id, t => t.Name, token);
        var accruedByTeacher = approved.ToLookup(s => (s.TeacherId, s.Currency), s => s.Amount);
        var paidByTeacher = paid.ToDictionary(p => (p.TeacherId, p.Currency), p => p.Amount);

        return keys.Select(k => new StatisticsTeacherCost(k.TeacherId, names[k.TeacherId], k.Currency,
                accruedByTeacher[k].Sum(), paidByTeacher.GetValueOrDefault(k)))
            .OrderBy(c => c.Name).ThenBy(c => c.Currency).ThenBy(c => c.Id).ToList();
    }

    private static IQueryable<TeacherSettlement> ApprovedSettlements(BusinessDb db, int minimum, int maximum) =>
        db.Set<TeacherSettlement>().Where(s => s.ApprovedAt != null && s.Year * 100 + s.Month >= minimum &&
            s.Year * 100 + s.Month <= maximum);

    private static int PeriodKey(DateOnly month) => month.Year * 100 + month.Month;
}
