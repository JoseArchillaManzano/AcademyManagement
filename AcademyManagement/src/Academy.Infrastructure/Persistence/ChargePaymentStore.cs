using Academy.Domain.Billing;
using Microsoft.EntityFrameworkCore;

namespace Academy.Infrastructure.Persistence;

public sealed record PaymentReversalView(DateOnly Date, string Reason);
public sealed record ChargePaymentRow(Guid Id, DateOnly Date, PaymentMethod Method, decimal Amount,
    PaymentStatus Status, PaymentReversalView? Reversal);
public sealed record ChargePaymentView(string Student, DateOnly Month, DateOnly IssueDate, DateOnly DueDate, DateOnly Today,
    string Currency, decimal Total, decimal Paid, List<ChargePaymentRow> Payments, decimal Compensated = 0m)
{
    public decimal Balance => Total - Paid - Compensated;
}

public sealed record ReceiptAllocation(Guid ChargeId, int Year, int Month, decimal Amount);

public sealed record PaymentReceiptView(Guid Id, string Academy, string Student, DateOnly Date,
    PaymentMethod Method, decimal Amount, string Currency, PaymentStatus Status, PaymentReversalView? Reversal, ReceiptAllocation[] Allocations)
{
    public Guid[] ChargeIds => Allocations.Select(a => a.ChargeId).Distinct().ToArray();
}

public sealed partial class AcademyStore
{
    private const string ReadPayments = "payments.read";
    private const string ManagePayments = "payments.manage";

    public Task<ChargePaymentView> ChargePaymentsAsync(string actor, Guid academy, Guid chargeId, CancellationToken token) =>
        WithTenantAccessAsync(actor, academy, ReadPayments, false, async db =>
        {
            var charge = await db.Set<MonthlyCharge>()
                .Where(x => x.Id == chargeId && x.Status == MonthlyChargeStatus.Issued)
                .Select(x => new
                {
                    Student = x.Student.FirstName + " " + x.Student.LastName,
                    x.Year, x.Month, IssueDate = x.IssueDate!.Value, DueDate = x.DueDate!.Value,
                    Total = x.Lines.Sum(l => l.Amount) + x.Adjustments.Sum(a => a.Amount)
                        - x.CancellationCorrections.Where(c => c.Kind == CancellationCorrectionKind.DebtAdjustment && c.Cancellation.RestoredAt == null).Sum(c => c.Amount)
                        + x.CancellationCorrections.Where(c => c.Kind == CancellationCorrectionKind.LinkedAdjustment && c.Cancellation.RestoredAt != null).Sum(c => c.Amount),
                    Compensated = x.Compensations.Where(a => a.ReversedAt == null).Sum(a => a.Amount),
                    Payments = x.Payments
                        .OrderByDescending(p => p.Payment.PaymentDate).ThenBy(p => p.PaymentId)
                        .Select(p => new ChargePaymentRow(p.PaymentId, p.Payment.PaymentDate, p.Payment.Method, p.Amount, p.Payment.Status,
                            p.Payment.Reversal == null ? null : new PaymentReversalView(p.Payment.Reversal.ReversedOn,
                                p.Payment.Reversal.Reason))).ToList()
                }).SingleOrDefaultAsync(token) ?? throw new UnauthorizedAccessException();
            return new ChargePaymentView(charge.Student, new DateOnly(charge.Year, charge.Month, 1),
                charge.IssueDate, charge.DueDate, DateOnly.FromDateTime(await AcademyLocalTimeAsync(db, token)),
                await BillingCurrencyAsync(db, token), charge.Total, charge.Payments.Where(x => x.Status == PaymentStatus.Posted).Sum(x => x.Amount), charge.Payments, charge.Compensated);
        }, token);

    public Task<PaymentReceiptView> PaymentReceiptAsync(string actor, Guid academy, Guid paymentId, CancellationToken token) =>
        WithTenantAccessAsync(actor, academy, ReadPayments, false, async db =>
        {
            var payment = await db.Set<Payment>().Where(p => p.Id == paymentId)
                .Select(p => new { p.Id, Student = p.Student.FirstName + " " + p.Student.LastName,
                    p.PaymentDate, p.Method, p.Amount, p.Status,
                    Reversal = p.Reversal == null ? null : new PaymentReversalView(p.Reversal.ReversedOn, p.Reversal.Reason) })
                .SingleOrDefaultAsync(token)
                ?? throw new UnauthorizedAccessException();
            var academyName = await db.Profiles.Select(p => p.Name).SingleAsync(token);
            var allocations = await (from allocation in db.Set<PaymentAllocation>()
                join charge in db.Set<MonthlyCharge>() on allocation.MonthlyChargeId equals charge.Id
                where allocation.PaymentId == payment.Id
                orderby charge.Year, charge.Month, charge.Id
                select new ReceiptAllocation(charge.Id, charge.Year, charge.Month, allocation.Amount)).ToArrayAsync(token);
            return new PaymentReceiptView(payment.Id, academyName, payment.Student, payment.PaymentDate,
                payment.Method, payment.Amount, await BillingCurrencyAsync(db, token), payment.Status, payment.Reversal, allocations);
        }, token);

    public Task<bool> RecordFullPaymentAsync(string actor, Guid academy, Guid chargeId, Guid operationId, PaymentMethod method,
        DateOnly date, decimal expectedBalance, CancellationToken token) =>
        WithTenantAccessAsync(actor, academy, ManagePayments, true, async db =>
        {
            if (operationId == Guid.Empty || !Enum.IsDefined(method) || expectedBalance <= 0 ||
                expectedBalance > 999999999999.99m || decimal.Round(expectedBalance, 2) != expectedBalance)
                throw new ArgumentException("Invalid payment details.");

            var charge = await db.Set<MonthlyCharge>().Where(x => x.Id == chargeId && x.Status == MonthlyChargeStatus.Issued)
                .Select(x => new
                {
                    x.StudentId, IssueDate = x.IssueDate!.Value,
                    Total = x.Lines.Sum(l => l.Amount) + x.Adjustments.Sum(a => a.Amount)
                        - x.CancellationCorrections.Where(c => c.Kind == CancellationCorrectionKind.DebtAdjustment && c.Cancellation.RestoredAt == null).Sum(c => c.Amount)
                        + x.CancellationCorrections.Where(c => c.Kind == CancellationCorrectionKind.LinkedAdjustment && c.Cancellation.RestoredAt != null).Sum(c => c.Amount),
                    Compensated = x.Compensations.Where(a => a.ReversedAt == null).Sum(a => a.Amount),
                    Paid = x.Payments.Where(p => p.Payment.Status == PaymentStatus.Posted).Sum(p => p.Amount)
                }).SingleOrDefaultAsync(token) ?? throw new UnauthorizedAccessException();
            var existing = await db.Set<Payment>().Where(x => x.OperationId == operationId)
                .Select(x => new
                {
                    x.Amount, x.PaymentDate, x.Method, x.RecordedBy,
                    ForCharge = db.Set<PaymentAllocation>().Any(p => p.PaymentId == x.Id && p.MonthlyChargeId == chargeId)
                }).SingleOrDefaultAsync(token);
            if (existing != null)
            {
                if (existing.ForCharge && existing.Amount == expectedBalance && existing.Method == method &&
                    existing.PaymentDate == date && existing.RecordedBy == actor) return false;
                throw new DbUpdateConcurrencyException("Payment operation was already used with different details.");
            }
            var today = DateOnly.FromDateTime(await AcademyLocalTimeAsync(db, token));
            if (date < charge.IssueDate || date > today) throw new ChargePaymentDateException();
            var pending = charge.Total - charge.Paid - charge.Compensated;
            if (pending <= 0 || expectedBalance != pending)
                throw new DbUpdateConcurrencyException("The charge balance changed since review.");

            await RequireOpenFinancialPeriodAsync(db, date, token);
            var payment = new Payment
            {
                AcademyId = academy, StudentId = charge.StudentId, OperationId = operationId,
                Amount = pending, Method = method, PaymentDate = date, RecordedBy = actor
            };
            db.Add(payment);
            db.Add(new PaymentAllocation
            {
                AcademyId = academy, StudentId = charge.StudentId, PaymentId = payment.Id, MonthlyChargeId = chargeId, Amount = pending
            });
            await AddGroupAuditAsync(db, actor, payment.Id, "payment.recorded", token);
            await db.SaveChangesAsync(token);
            return true;
        }, token);
}

public sealed class ChargePaymentDateException() : ArgumentException("Payment date is outside the allowed period.");
