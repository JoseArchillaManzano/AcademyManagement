using Academy.Domain.Academic;
using Academy.Domain.Billing;
using Academy.Domain.Teachers;
using Microsoft.EntityFrameworkCore;

namespace Academy.Infrastructure.Persistence;

public sealed record FinancialPeriodIssues(int MissingSessions, int UnissuedCharges, int PendingSupplementalCharges,
    int ChargeTariffIssues, int UnapprovedSettlements, int TeacherPayDecisions, int TeacherRateIssues, int RecurringExpenses,
    int InconsistentApprovedSessions = 0, int CancellationReviews = 0)
{
    public bool BlocksClosing => MissingSessions > 0 || UnissuedCharges > 0 || PendingSupplementalCharges > 0 ||
        ChargeTariffIssues > 0 || UnapprovedSettlements > 0 || TeacherPayDecisions > 0 || TeacherRateIssues > 0 ||
        RecurringExpenses > 0 || InconsistentApprovedSessions > 0 || CancellationReviews > 0;
}

public sealed record FinancialClosingTotals(decimal IssuedCharges, decimal GeneralExpenses, decimal ApprovedTeacherCost,
    decimal RecordedOperatingResult, decimal Receipts, decimal GeneralPayments, decimal TeacherPayments,
    decimal CashFlow, decimal Outstanding, decimal PendingCompensations = 0m, decimal ExternalRefunds = 0m);

public sealed record FinancialClosingCurrency(string Currency, FinancialClosingTotals Totals, decimal UnpaidGeneralExpenses,
    decimal UnpaidTeacherSettlements);

public sealed record FinancialClosingSnapshot(List<FinancialClosingCurrency> Amounts);

public sealed partial class AcademyStore
{
    private static async Task<FinancialPeriodIssues> ReviewFinancialIssuesAsync(BusinessDb db, DateOnly month, DateOnly end,
        DateOnly today, CancellationToken token)
    {
        var preview = await CalculateBillingPreviewAsync(db, month, token);
        var issued = await db.Set<MonthlyCharge>().AsNoTracking().Include(c => c.Lines)
            .Where(c => c.Year == month.Year && c.Month == month.Month && c.Status == MonthlyChargeStatus.Issued)
            .ToDictionaryAsync(c => c.StudentId, token);
        var pending = preview.Students.Where(c => !issued.ContainsKey(c.StudentId)).ToList();
        var unissued = pending.Select(c => c.StudentId).Union(preview.Drafts.Select(c => c.StudentId)).Count();
        var supplements = 0;
        var chargeTariffs = pending.SelectMany(c => c.Lines).Count(l => l.Amount is null);
        foreach (var student in preview.Students)
        {
            if (!issued.TryGetValue(student.StudentId, out var charge)) continue;
            var extra = await EligibleSupplementalLinesAsync(db, charge, student.Lines, token);
            supplements += extra.Count;
            chargeTariffs += extra.Count(l => l.Amount is null);
        }

        var teacherLines = await CalculateTeacherSettlementLinesAsync(db, month, token);
        var drafts = await db.Set<TeacherSettlement>().Where(s => s.Year == month.Year && s.Month == month.Month && s.ApprovedAt == null)
            .Select(s => s.TeacherId).ToListAsync(token);
        var unapproved = teacherLines.Keys.Union(drafts).Count();
        var payDecisions = teacherLines.Values.SelectMany(l => l).Count(l => l.Issue == TeacherSettlementIssue.PendingDecision);
        var teacherRates = teacherLines.Values.SelectMany(l => l)
            .Count(l => l.Issue != TeacherSettlementIssue.None && l.Issue != TeacherSettlementIssue.PendingDecision);
        var missingSessions = await CountMissingPeriodSessionsAsync(db, month, end, token);
        var recurring = await PendingRecurringRowsAsync(db, today, month, token);

        var inconsistent = await CountInconsistentApprovedSessionsAsync(db, month, token);
        var cancellationReviews = await db.Set<CancellationCorrection>().CountAsync(c => c.Kind == CancellationCorrectionKind.Review &&
            c.Cancellation.RestoredAt == null && (c.Cancellation.Date >= month && c.Cancellation.Date < end ||
                c.SourceCharge.Year == month.Year && c.SourceCharge.Month == month.Month), token);
        return new FinancialPeriodIssues(missingSessions, unissued, supplements, chargeTariffs,
            unapproved, payDecisions, teacherRates, recurring.Count, inconsistent, cancellationReviews);
    }

    private static async Task<int> CountMissingPeriodSessionsAsync(BusinessDb db, DateOnly month, DateOnly end,
        CancellationToken token)
    {
        var schedules = await db.Set<ClassSchedule>().Where(s => s.ValidFrom < end && (s.ValidTo == null || s.ValidTo > month))
            .Select(s => new { s.Id, s.DayOfWeek, s.ValidFrom, s.ValidTo }).ToListAsync(token);
        var sessions = await db.Set<ClassSession>().Where(s => s.OriginDate >= month && s.OriginDate < end)
            .Select(s => new { s.ClassScheduleId, s.OriginDate }).ToListAsync(token);
        var materialized = sessions.Select(s => (s.ClassScheduleId, s.OriginDate)).ToHashSet();
        var missing = 0;
        for (var day = month; day < end; day = day.AddDays(1))
        {
            missing += schedules.Count(s => s.DayOfWeek == day.DayOfWeek && s.ValidFrom <= day &&
                (s.ValidTo == null || day < s.ValidTo) && !materialized.Contains((s.Id, day)));
        }
        return missing;
    }

    private static async Task<FinancialClosingSnapshot> ReadClosingSnapshotAsync(BusinessDb db, DateOnly month, DateOnly end,
        DateOnly today, CancellationToken token)
    {
        var finance = await ReadDashboardFinanceAsync(db, month, end, today, token);
        var expenses = await db.Set<Expense>().Where(e => !e.IsVoided && e.AccrualDate >= month && e.AccrualDate < end &&
                !e.Payments.Any(p => p.Status == PaymentStatus.Posted))
            .GroupBy(e => e.Currency).ToDictionaryAsync(g => g.Key, g => g.Sum(e => e.Amount), token);
        var teachers = await db.Set<TeacherSettlement>()
            .Where(s => s.Year == month.Year && s.Month == month.Month && s.ApprovedAt != null)
            .Select(s => new { s.Currency, Amount = s.Lines.Sum(l => l.Amount ?? 0m) + s.Adjustments.Sum(a => a.Amount) -
                 s.Payments.Where(p => p.Status == PaymentStatus.Posted).Sum(p => p.Amount) })
            .ToListAsync(token);
        var pendingTeachers = teachers.GroupBy(s => s.Currency).ToDictionary(g => g.Key, g => g.Sum(s => s.Amount));
        return new FinancialClosingSnapshot(finance.Currencies.Select(t =>
            new FinancialClosingCurrency(t.Currency,
                new FinancialClosingTotals(t.IssuedCharges, t.GeneralExpenses, t.ApprovedTeacherCost, t.RecordedOperatingResult,
                    t.Receipts, t.GeneralPayments, t.TeacherPayments, t.CashFlow, t.Outstanding, t.PendingCompensations, t.ExternalRefunds),
                expenses.GetValueOrDefault(t.Currency), pendingTeachers.GetValueOrDefault(t.Currency))).ToList());
    }
}
