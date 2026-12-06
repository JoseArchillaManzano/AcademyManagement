using Academy.Domain.Billing;
using Academy.Domain.Teachers;
using Microsoft.EntityFrameworkCore;

namespace Academy.Infrastructure.Persistence;

public sealed record DashboardCurrencyTotals(string Currency, decimal IssuedCharges, decimal AppliedReceipts, decimal DraftCharges,
    decimal GeneralExpenses, decimal ApprovedTeacherCost, decimal DraftTeacherCost, decimal Receipts,
    decimal GeneralPayments, decimal TeacherPayments)
{
    public decimal Outstanding => IssuedCharges - AppliedReceipts;
    public decimal RecordedOperatingResult => IssuedCharges - GeneralExpenses - ApprovedTeacherCost;
    public decimal CashFlow => Receipts - GeneralPayments - TeacherPayments;
}

public sealed record DashboardFinance(List<DashboardCurrencyTotals> Currencies, int Debtors, int OverdueDebtors, int ChargeDrafts,
    int ChargeDraftsForReview, int TeacherDrafts, int TeacherDraftsForReview, int UnpaidGeneralExpenses);

public sealed partial class AcademyStore
{
    private static async Task<DashboardFinance> ReadDashboardFinanceAsync(BusinessDb db, DateOnly first, DateOnly end,
        DateOnly today, CancellationToken token)
    {
        var currency = await BillingCurrencyAsync(db, token);
        var charges = db.Set<MonthlyCharge>().Where(c => c.Year == first.Year && c.Month == first.Month);
        var issued = await IssuedChargeTotals(charges).ToListAsync(token);
        var drafts = await charges.Where(c => c.Status == MonthlyChargeStatus.Draft)
            .Select(c => new { c.RequiresReview, Total = c.Lines.Sum(l => l.Amount) }).ToListAsync(token);
        var receipts = await db.Set<Payment>().Where(p => p.Status == PaymentStatus.Posted &&
            p.PaymentDate >= first && p.PaymentDate < end).SumAsync(p => p.Amount, token);

        var general = db.Set<Expense>().Where(e => !e.IsVoided && e.AccrualDate >= first && e.AccrualDate < end);
        var accruedExpenses = await general.GroupBy(e => e.Currency)
            .ToDictionaryAsync(g => g.Key, g => g.Sum(e => e.Amount), token);
        var paidExpenses = await (from expense in db.Set<Expense>()
                                  from payment in expense.Payments
                                  where payment.Status == PaymentStatus.Posted && payment.PaymentDate >= first && payment.PaymentDate < end
                                  select new { expense.Currency, payment.Amount })
            .GroupBy(p => p.Currency).ToDictionaryAsync(g => g.Key, g => g.Sum(e => e.Amount), token);

        var settlements = await db.Set<TeacherSettlement>().Where(s => s.Year == first.Year && s.Month == first.Month)
            .Select(s => new
            {
                s.Currency, Approved = s.ApprovedAt != null,
                RequiresReview = !s.Lines.Any() || s.Lines.Any(l => l.Issue != TeacherSettlementIssue.None),
                Total = s.Lines.Sum(l => l.Amount ?? 0m) + s.Adjustments.Sum(a => a.Amount)
            }).ToListAsync(token);
        var approvedTeacher = settlements.Where(s => s.Approved).GroupBy(s => s.Currency)
            .ToDictionary(g => g.Key, g => g.Sum(s => s.Total));
        var pendingTeacher = settlements.Where(s => !s.Approved && !s.RequiresReview && s.Total >= 0)
            .GroupBy(s => s.Currency).ToDictionary(g => g.Key, g => g.Sum(s => s.Total));
        var paidTeachers = await (from settlement in db.Set<TeacherSettlement>()
                                  from payment in settlement.Payments
                                  where payment.Status == PaymentStatus.Posted && payment.PaymentDate >= first && payment.PaymentDate < end
                                  select new { settlement.Currency, payment.Amount })
            .GroupBy(p => p.Currency).ToDictionaryAsync(g => g.Key, g => g.Sum(s => s.Amount), token);

        var currencies = new[] { currency }.Union(accruedExpenses.Keys).Union(paidExpenses.Keys)
            .Union(approvedTeacher.Keys).Union(pendingTeacher.Keys).Union(paidTeachers.Keys);
        var totals = currencies.Select(code => new DashboardCurrencyTotals(code,
            code == currency ? issued.Sum(c => c.Total) : 0m,
            code == currency ? issued.Sum(c => c.Paid) : 0m,
            code == currency ? drafts.Where(c => !c.RequiresReview).Sum(c => c.Total) : 0m,
            accruedExpenses.GetValueOrDefault(code), approvedTeacher.GetValueOrDefault(code),
            pendingTeacher.GetValueOrDefault(code), code == currency ? receipts : 0m,
            paidExpenses.GetValueOrDefault(code), paidTeachers.GetValueOrDefault(code))).ToList();

        var debt = issued.Where(c => c.Balance > 0).ToList();
        return new DashboardFinance(totals, debt.Select(c => c.StudentId).Distinct().Count(),
            debt.Where(c => c.DueDate < today).Select(c => c.StudentId).Distinct().Count(),
            drafts.Count, drafts.Count(c => c.RequiresReview), settlements.Count(s => !s.Approved),
            settlements.Count(s => !s.Approved && (s.RequiresReview || s.Total < 0)),
            await general.CountAsync(e => !e.Payments.Any(p => p.Status == PaymentStatus.Posted), token));
    }
}
