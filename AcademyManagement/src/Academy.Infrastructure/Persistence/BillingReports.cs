using Academy.Domain.Billing;
using Academy.Domain.Students;
using Microsoft.EntityFrameworkCore;

namespace Academy.Infrastructure.Persistence;

public sealed record AnnualCharge(Guid Id, Guid StudentId, int Year, int Month, DateOnly DueDate, decimal Total, decimal Paid, decimal Compensated = 0m)
{
    public decimal Balance => Total - Paid - Compensated;
}

public sealed record AnnualStudent(Guid Id, string Name, bool Active);
public sealed record AnnualBillingView(DateOnly Start, DateOnly Today, string Currency,
    List<AnnualStudent> Students, List<AnnualCharge> Charges);
public sealed record CashReceipt(Guid Id, DateOnly Date, string Student, PaymentMethod Method, decimal Amount, string RecordedBy, PaymentStatus Status, PaymentReversalView? Reversal);
public sealed record CashRefund(Guid Id, DateOnly Date, string Student, PaymentMethod Method, decimal Amount,
    string? Reference, string Reason, bool Reversed, string? ReversalReason);
public sealed record CashReceiptsView(DateOnly From, DateOnly Through, string Currency, List<CashReceipt> Entries, List<CashRefund> Refunds)
{
    public DateOnly Today { get; init; }
    public decimal Received => Receipts.Sum(x => x.Amount);
    public decimal Returned => Refunds.Where(x => !x.Reversed).Sum(x => x.Amount);
    public decimal Net => Received - Returned;
    public decimal NetFor(PaymentMethod method) =>
        Receipts.Where(x => x.Method == method).Sum(x => x.Amount)
        - Refunds.Where(x => !x.Reversed && x.Method == method).Sum(x => x.Amount);
    public IEnumerable<CashReceipt> Receipts => Entries.Where(payment => payment.Status == PaymentStatus.Posted);
}

public sealed partial class AcademyStore
{
    public Task<AnnualBillingView> AnnualBillingAsync(string actor, Guid academy, DateOnly? start, CancellationToken token) =>
        WithTenantAccessAsync(actor, academy, ReadPayments, false, async db =>
        {
            var today = DateOnly.FromDateTime(await AcademyLocalTimeAsync(db, token));
            var selected = start ?? new DateOnly(today.Year, 1, 1);
            if (selected.Year == 9999) throw new ArgumentOutOfRangeException(nameof(start));
            var first = new DateOnly(selected.Year, selected.Month, 1);
            var last = first.AddMonths(11);
            var end = first.AddMonths(12);
            var periodCharges = db.Set<MonthlyCharge>().Where(x => first.Year == last.Year ? x.Year == first.Year
                : (x.Year == first.Year && x.Month >= first.Month) || (x.Year == last.Year && x.Month <= last.Month));
            var charges = await IssuedChargeTotals(periodCharges).ToListAsync(token);
            var chargedStudents = charges.Select(x => x.StudentId).Distinct().ToArray();
            var students = await db.Set<Student>()
                .Where(s => s.JoinedOn < end && (s.LeftOn == null || s.LeftOn > first) || chargedStudents.Contains(s.Id))
                .OrderBy(s => s.LastName).ThenBy(s => s.FirstName).ThenBy(s => s.Id)
                .Select(s => new AnnualStudent(s.Id, s.FirstName + " " + s.LastName,
                    s.JoinedOn <= today && (s.LeftOn == null || s.LeftOn > today)))
                .ToListAsync(token);
            return new AnnualBillingView(first, today, await BillingCurrencyAsync(db, token), students, charges);
        }, token);

    private static IQueryable<AnnualCharge> IssuedChargeTotals(IQueryable<MonthlyCharge> charges) =>
        ChargeAmountsFor(charges.Where(c => c.Status == MonthlyChargeStatus.Issued))
            .Select(x => new AnnualCharge(x.Charge.Id, x.Charge.StudentId, x.Charge.Year, x.Charge.Month,
                x.Charge.DueDate!.Value, x.Total, x.Paid, x.Compensated));


    public Task<CashReceiptsView> CashReceiptsAsync(string actor, Guid academy, DateOnly? from, DateOnly? through,
        CancellationToken token) =>
        WithTenantAccessAsync(actor, academy, ReadPayments, false, async (directory, db) =>
        {
            var today = DateOnly.FromDateTime(await AcademyLocalTimeAsync(db, token));
            var first = from ?? new DateOnly(today.Year, today.Month, 1);
            var last = through ?? today;
            if (last < first) throw new ArgumentException("Invalid receipt dates.");

            var payments = await db.Set<Payment>().Where(p => p.PaymentDate >= first && p.PaymentDate <= last)
                .OrderByDescending(p => p.PaymentDate).ThenBy(p => p.Id)
                .Select(p => new { p.Id, p.PaymentDate, Student = p.Student.FirstName + " " + p.Student.LastName,
                    p.Method, p.Amount, p.RecordedBy, p.Status,
                    Reversal = p.Reversal == null ? null : new PaymentReversalView(p.Reversal.ReversedOn, p.Reversal.Reason) })
                .ToListAsync(token);
            var users = payments.Select(x => x.RecordedBy).Distinct().ToArray();
            var recordedBy = await directory.Users.Where(u => users.Contains(u.Id))
                .ToDictionaryAsync(u => u.Id, u => u.Name == "" ? u.Email : u.Name, token);
            var refunds = await db.Set<CompensationApplication>().Where(a => a.RefundMethod != null &&
                a.Date >= first && a.Date <= last).OrderByDescending(a => a.Date).ThenBy(a => a.Id)
                .Select(a => new CashRefund(a.Id, a.Date, a.Correction.SourceCharge.Student.FirstName + " " +
                    a.Correction.SourceCharge.Student.LastName, a.RefundMethod!.Value, a.Amount, a.RefundReference,
                    a.RefundReason!, a.ReversedAt != null, a.ReversalReason)).ToListAsync(token);
            return new CashReceiptsView(first, last, await BillingCurrencyAsync(db, token),
                payments.Select(p => new CashReceipt(p.Id, p.PaymentDate, p.Student, p.Method, p.Amount,
                    recordedBy.GetValueOrDefault(p.RecordedBy) ?? "—", p.Status, p.Reversal)).ToList(), refunds) { Today = today };
        }, token);
}
