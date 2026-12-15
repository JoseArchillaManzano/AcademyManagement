using Academy.Application.Academies;
using Academy.Domain.Billing;
using Microsoft.EntityFrameworkCore;

namespace Academy.Infrastructure.Persistence;

public sealed partial class AcademyStore
{
    public Task<bool> ReversePaymentAsync(string actor, Guid academy, Guid chargeId, Guid paymentId,
        Guid operationId, string reason, CancellationToken token) =>
        WithTenantAccessAsync(actor, academy, AcademyRoles.CorrectPayments, true, async db =>
        {
            reason = reason.Trim();
            if (operationId == Guid.Empty || reason.Length is < 1 or > 200)
                throw new ArgumentException("Invalid payment reversal.");

            var payment = await db.Set<Payment>().Include(p => p.Reversal)
                .SingleOrDefaultAsync(p => p.Id == paymentId &&
                    db.Set<MonthlyCharge>().Any(c => c.Id == chargeId && c.Status == MonthlyChargeStatus.Issued &&
                        c.Payments.Any(a => a.PaymentId == p.Id)), token)
                ?? throw new UnauthorizedAccessException();

            if (payment.Reversal is { } recorded && recorded.OperationId == operationId &&
                recorded.ReversedBy == actor && recorded.Reason == reason) return false;

            if (payment.Status != PaymentStatus.Posted) throw new PaymentAlreadyReversedException();
            if (await db.Set<PaymentReversal>().AnyAsync(r => r.OperationId == operationId, token))
                throw new DbUpdateConcurrencyException("Reversal operation was already used.");

            if (await db.Set<CancellationCorrection>().AnyAsync(c => c.Cancellation.RestoredAt == null &&
                c.SourceCharge.Payments.Any(p => p.PaymentId == paymentId) &&
                (c.Kind == CancellationCorrectionKind.Compensation || c.Kind == CancellationCorrectionKind.Review), token))
                throw new PaymentCancellationReviewException();
            await RequireOpenFinancialPeriodAsync(db, payment.PaymentDate, token);
            var now = DateTimeOffset.UtcNow;
            var zone = await SessionTimeZoneAsync(db, token);
            payment.Status = PaymentStatus.Voided;
            db.Add(new PaymentReversal
            {
                AcademyId = academy, StudentId = payment.StudentId, PaymentId = payment.Id, OperationId = operationId,
                Reason = reason, ReversedBy = actor, ReversedAt = now,
                ReversedOn = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime)
            });
            await AddGroupAuditAsync(db, actor, payment.Id, "payment.reversed", token);
            await db.SaveChangesAsync(token);
            return true;
        }, token);
}

public sealed class PaymentAlreadyReversedException() : InvalidOperationException("The payment has already been reversed.");

public sealed class PaymentCancellationReviewException() : InvalidOperationException("Revisa las compensaciones vinculadas a la cuota antes de anular su cobro.");
