using Academy.Domain.Billing;
using Academy.Domain.Teachers;
using Microsoft.EntityFrameworkCore;

namespace Academy.Infrastructure.Persistence;

public sealed record DashboardCurrencyTotals(string Currency, decimal IssuedCharges, decimal AppliedReceipts, decimal DraftCharges,
    decimal GeneralExpenses, decimal ApprovedTeacherCost, decimal DraftTeacherCost, decimal Receipts,
    decimal GeneralPayments, decimal TeacherPayments, decimal? ChargeBalance = null, decimal PendingCompensations = 0m, decimal ExternalRefunds = 0m)
{
    public decimal Outstanding => ChargeBalance ?? IssuedCharges - AppliedReceipts;
    public decimal RecordedOperatingResult => IssuedCharges - GeneralExpenses - ApprovedTeacherCost;
    public decimal CashFlow => Receipts - GeneralPayments - TeacherPayments - ExternalRefunds;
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
        var corrections = db.Set<CancellationCorrection>().Where(c => c.Kind != CancellationCorrectionKind.Review);
        var recognized = await corrections.Where(c => c.Cancellation.Date >= first && c.Cancellation.Date < end).SumAsync(c => c.Amount, token);
        var restored = await corrections.Where(c => c.Cancellation.RestoredOn >= first && c.Cancellation.RestoredOn < end).SumAsync(c => c.Amount, token);
        var transferred = await corrections.Where(c => c.Kind == CancellationCorrectionKind.LinkedAdjustment &&
            c.SourceCharge.Year == first.Year && c.SourceCharge.Month == first.Month).SumAsync(c => c.Amount, token);
        var balanceAdjustment = await corrections.Where(c => c.SourceCharge.Year == first.Year && c.SourceCharge.Month == first.Month &&
            (c.Kind == CancellationCorrectionKind.DebtAdjustment && c.Cancellation.RestoredAt == null ||
             c.Kind == CancellationCorrectionKind.LinkedAdjustment && c.Cancellation.RestoredAt != null))
            .SumAsync(c => c.Kind == CancellationCorrectionKind.DebtAdjustment ? c.Amount : -c.Amount, token);
        var pendingCompensations = await corrections.Where(c => c.Kind == CancellationCorrectionKind.Compensation &&
            c.Cancellation.Date < end && c.Cancellation.RestoredAt == null && !c.Applications.Any(a => a.ReversedAt == null))
            .SumAsync(c => c.Amount, token);
        var externalRefunds = await db.Set<CompensationApplication>().Where(a => a.RefundMethod != null &&
            a.ReversedAt == null && a.Date >= first && a.Date < end).SumAsync(a => a.Amount, token);
        var totals = currencies.Select(code => new DashboardCurrencyTotals(code,
            code == currency ? issued.Sum(c => c.Total) + balanceAdjustment + transferred - recognized + restored : 0m,
            code == currency ? issued.Sum(c => c.Paid) : 0m,
            code == currency ? drafts.Where(c => !c.RequiresReview).Sum(c => c.Total) : 0m,
            accruedExpenses.GetValueOrDefault(code), approvedTeacher.GetValueOrDefault(code),
            pendingTeacher.GetValueOrDefault(code), code == currency ? receipts : 0m,
            paidExpenses.GetValueOrDefault(code), paidTeachers.GetValueOrDefault(code),
            code == currency ? issued.Sum(c => c.Balance) : 0m, code == currency ? pendingCompensations : 0m,
            code == currency ? externalRefunds : 0m)).ToList();

        var debt = issued.Where(c => c.Balance > 0).ToList();
        return new DashboardFinance(totals, debt.Select(c => c.StudentId).Distinct().Count(),
            debt.Where(c => c.DueDate < today).Select(c => c.StudentId).Distinct().Count(),
            drafts.Count, drafts.Count(c => c.RequiresReview), settlements.Count(s => !s.Approved),
            settlements.Count(s => !s.Approved && (s.RequiresReview || s.Total < 0)),
            await general.CountAsync(e => !e.Payments.Any(p => p.Status == PaymentStatus.Posted), token));
    }
}
