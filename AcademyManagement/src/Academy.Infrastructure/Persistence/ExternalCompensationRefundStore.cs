using Academy.Application.Academies;
using Academy.Domain.Billing;
using Microsoft.EntityFrameworkCore;

namespace Academy.Infrastructure.Persistence;

public sealed partial class AcademyStore
{
    public Task<bool> RegisterExternalCompensationRefundAsync(string actor, Guid academy, Guid correctionId,
        Guid operation, DateOnly date, PaymentMethod method, string? reference, string reason, CancellationToken token) =>
        WithTenantAccessAsync(actor, academy, AcademyRoles.Manage, true, async db =>
        {
            reason = RequiredCorrectionReason(reason);
            reference = string.IsNullOrWhiteSpace(reference) ? null : reference.Trim();
            if (operation == Guid.Empty || !Enum.IsDefined(method) || reference?.Length > 120)
                throw new SessionCancellationException("Comprueba el método, la referencia y la operación de devolución.");

            var correction = await db.Set<CancellationCorrection>().Include(c => c.Cancellation)
                .SingleOrDefaultAsync(c => c.Id == correctionId, token) ?? throw new UnauthorizedAccessException();
            var replay = await db.Set<CompensationApplication>().SingleOrDefaultAsync(a => a.Id == operation, token);
            if (replay is not null)
            {
                if (replay.CorrectionId == correctionId && replay.CreatedBy == actor && replay.Date == date &&
                    replay.RefundMethod == method && replay.RefundReference == reference && replay.RefundReason == reason) return false;
                throw new DbUpdateConcurrencyException();
            }

            var today = DateOnly.FromDateTime(await AcademyLocalTimeAsync(db, token));
            if (date < correction.Cancellation.Date || date > today)
                throw new SessionCancellationException("La fecha efectiva debe estar entre la fecha de cancelación y hoy.");
            if (correction.Kind != CancellationCorrectionKind.Compensation || correction.Cancellation.RestoredAt != null ||
                await db.Set<CompensationApplication>().AnyAsync(a => a.CorrectionId == correctionId && a.ReversedAt == null, token))
                throw new SessionCancellationException("La compensación ya no está disponible para devolución.");

            await RequireOpenFinancialPeriodAsync(db, date, token);
            db.Add(new CompensationApplication
            {
                Id = operation, AcademyId = academy, CorrectionId = correctionId, StudentId = correction.StudentId,
                Amount = correction.Amount, Date = date, RefundMethod = method, RefundReference = reference, RefundReason = reason,
                CreatedBy = actor, CreatedAt = DateTimeOffset.UtcNow
            });
            await AddGroupAuditAsync(db, actor, operation, "class_cancellation.external_refund_recorded", token);
            await db.SaveChangesAsync(token);
            return true;
        }, token);
}
