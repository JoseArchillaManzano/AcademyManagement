using Academy.Domain.Billing;
using Microsoft.EntityFrameworkCore;

namespace Academy.Infrastructure.Persistence;

public sealed record AdjustmentRow(decimal Amount, string Reason, DateTimeOffset CreatedAt);
public sealed record ChargeAdjustmentView(string Student, DateOnly Month, string Currency, decimal Original,
    decimal Additional, decimal Adjusted, List<AdjustmentRow> Adjustments, decimal CancellationAdjustment = 0m);

public sealed partial class AcademyStore
{
    public Task<ChargeAdjustmentView> ChargeAdjustmentsAsync(string actor, Guid academy, Guid chargeId, CancellationToken token) =>
        WithTenantAccessAsync(actor, academy, ManageCharges, false, async db =>
        {
            var charge = await db.Set<MonthlyCharge>().Where(x => x.Id == chargeId && x.Status == MonthlyChargeStatus.Issued)
                .Select(x => new
                {
                    Student = x.Student.FirstName + " " + x.Student.LastName,
                    x.Year, x.Month,
                    Original = x.Lines.Where(line => line.SupplementalAt == null).Sum(line => line.Amount),
                    Additional = x.Lines.Where(line => line.SupplementalAt != null).Sum(line => line.Amount),
                    CancellationAdjustment =
                        x.CancellationCorrections.Where(c => c.Kind == CancellationCorrectionKind.LinkedAdjustment && c.Cancellation.RestoredAt != null).Sum(c => c.Amount)
                        - x.CancellationCorrections.Where(c => c.Kind == CancellationCorrectionKind.DebtAdjustment && c.Cancellation.RestoredAt == null).Sum(c => c.Amount),
                    Adjustments = x.Adjustments.OrderByDescending(a => a.CreatedAt).ThenBy(a => a.Id)
                        .Select(a => new AdjustmentRow(a.Amount, a.Reason, a.CreatedAt)).ToList()
                }).SingleOrDefaultAsync(token) ?? throw new UnauthorizedAccessException();
            return new ChargeAdjustmentView(charge.Student, new DateOnly(charge.Year, charge.Month, 1),
                await BillingCurrencyAsync(db, token), charge.Original,
                charge.Additional, charge.Original + charge.Additional + charge.Adjustments.Sum(x => x.Amount) + charge.CancellationAdjustment, charge.Adjustments, charge.CancellationAdjustment);
        }, token);

    public Task<bool> AddChargeAdjustmentAsync(string actor, Guid academy, Guid chargeId, Guid operationId, decimal amount,
        string reason, CancellationToken token) =>
        WithTenantAccessAsync(actor, academy, ManageCharges, true, async db =>
        {
            reason = reason.Trim();
            if (operationId == Guid.Empty || amount is 0 or < -999999999999.99m or > 999999999999.99m ||
                decimal.Round(amount, 2) != amount || reason.Length is < 1 or > 200)
                throw new ArgumentException("Invalid charge adjustment.");

            var charge = await db.Set<MonthlyCharge>().Where(x => x.Id == chargeId && x.Status == MonthlyChargeStatus.Issued)
                .Select(x => new
                {
                    x.Year, x.Month, Original = x.Lines.Sum(l => l.Amount), Adjustments = x.Adjustments.Sum(a => a.Amount)
                        - x.CancellationCorrections.Where(c => c.Kind == CancellationCorrectionKind.DebtAdjustment && c.Cancellation.RestoredAt == null).Sum(c => c.Amount)
                        + x.CancellationCorrections.Where(c => c.Kind == CancellationCorrectionKind.LinkedAdjustment && c.Cancellation.RestoredAt != null).Sum(c => c.Amount),
                    Compensated = x.Compensations.Where(a => a.ReversedAt == null).Sum(a => a.Amount),
                    Paid = x.Payments.Where(p => p.Payment.Status == PaymentStatus.Posted).Sum(p => p.Amount)
                })
                .SingleOrDefaultAsync(token) ?? throw new UnauthorizedAccessException();
            var existing = await db.Set<ChargeAdjustment>().SingleOrDefaultAsync(x => x.OperationId == operationId, token);
            if (existing != null)
            {
                if (existing.MonthlyChargeId == chargeId && existing.Amount == amount &&
                    existing.Reason == reason && existing.CreatedBy == actor) return false;
                throw new DbUpdateConcurrencyException("Adjustment operation was already used with different details.");
            }
            if (charge.Original + charge.Adjustments + amount < charge.Paid + charge.Compensated) throw new ChargeCreditPendingException();

            await RequireOpenFinancialPeriodAsync(db, new DateOnly(charge.Year, charge.Month, 1), token);
            var adjustment = new ChargeAdjustment
            {
                AcademyId = academy, MonthlyChargeId = chargeId, OperationId = operationId,
                Amount = amount, Reason = reason, CreatedBy = actor, CreatedAt = DateTimeOffset.UtcNow
            };
            db.Add(adjustment);
            await AddGroupAuditAsync(db, actor, adjustment.Id, "monthly_charge.adjustment_added", token);
            await db.SaveChangesAsync(token);
            return true;
        }, token);
}

public sealed class ChargeCreditPendingException() : ArgumentException("Adjustment would create a credit.");
