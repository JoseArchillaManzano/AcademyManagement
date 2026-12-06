using System.Text.Json;
using Academy.Application.Academies;
using Academy.Domain.Billing;
using Academy.Domain.Teachers;
using Microsoft.EntityFrameworkCore;

namespace Academy.Infrastructure.Persistence;

public sealed partial class AcademyStore
{
    public Task<bool> ApproveTeacherSettlementAsync(string actor, Guid academy, Guid id, Guid version, Guid operation,
        CancellationToken token) => ChangeTeacherSettlementApprovalAsync(actor, academy, id, version, operation, null, token);

    public Task<bool> RevokeTeacherSettlementApprovalAsync(string actor, Guid academy, Guid id, Guid version, Guid operation,
        string reason, CancellationToken token) =>
        ChangeTeacherSettlementApprovalAsync(actor, academy, id, version, operation, RequiredSettlementReason(reason), token);

    private Task<bool> ChangeTeacherSettlementApprovalAsync(string actor, Guid academy, Guid id, Guid version, Guid operation,
        string? revocationReason, CancellationToken token) =>
        WithTenantAccessAsync(actor, academy, AcademyRoles.Manage, true, async db =>
        {
            ValidateSettlementOperation(operation);
            var record = await db.Set<TeacherSettlementEvent>().SingleOrDefaultAsync(e => e.OperationId == operation, token);
            if (record is not null)
            {
                if (record.SettlementId == id && record.Actor == actor && record.ExpectedVersion == version && record.Reason == revocationReason) return false;
                throw new DbUpdateConcurrencyException();
            }

            var settlement = await LoadTeacherSettlementForWriteAsync(db, id, token);
            if (settlement.Version != version) throw new DbUpdateConcurrencyException();
            var month = new DateOnly(settlement.Year, settlement.Month, 1);
            await RequireOpenFinancialPeriodAsync(db, month, token);
            var now = DateTimeOffset.UtcNow;
            string? snapshot = null;

            if (revocationReason is null)
            {
                var today = DateOnly.FromDateTime(await AcademyLocalTimeAsync(db, token));
                if (month.AddMonths(1) > today)
                    throw new TeacherSettlementException("Solo puedes aprobar liquidaciones de meses finalizados.");
                if (settlement.ApprovedAt is not null || SettlementTotal(settlement) is not decimal total ||
                    total is < 0 or > 999999999999.99m)
                    throw new TeacherSettlementException("La liquidación no está lista para aprobar. Revisa las incidencias, sesiones e importe.");
                await SynchronizeSessionsCoreAsync(db, academy, month, false, actor, token);
                await SynchronizeSessionsCoreAsync(db, academy, month, true, actor, token);
                var actual = await CalculateTeacherSettlementLinesAsync(db, month, token);
                var lines = SettlementLineViews(settlement);
                if (!actual.TryGetValue(settlement.TeacherId, out var current) || !current.SequenceEqual(lines) ||
                    settlement.Currency != await BillingCurrencyAsync(db, token))
                    throw new TeacherSettlementException("Las sesiones o tarifas han cambiado. Actualiza el borrador y vuelve a revisarlo.");

                snapshot = JsonSerializer.Serialize(new TeacherSettlementApprovalSnapshot(settlement.Currency, lines,
                    settlement.Adjustments.Sum(a => a.Amount), total));
                settlement.ApprovedAt = now;
                settlement.ApprovedBy = actor;
            }
            else
            {
                if (settlement.ApprovedAt is null || ActiveTeacherPayments(settlement) > 0)
                    throw new TeacherSettlementException("Solo se puede retirar la aprobación de una liquidación sin pagos vigentes.");
                settlement.ApprovedAt = null;
                settlement.ApprovedBy = null;
            }

            settlement.Version = Guid.NewGuid();
            db.Add(new TeacherSettlementEvent { AcademyId = academy, SettlementId = id, ExpectedVersion = version,
                OperationId = operation, Approved = revocationReason is null, Snapshot = snapshot, Reason = revocationReason,
                Actor = actor, OccurredAt = now });
            await AddGroupAuditAsync(db, actor, id, revocationReason is null ? "settlement.approved" : "settlement.approval_revoked", token);
            await db.SaveChangesAsync(token);
            return true;
        }, token);

    public Task<bool> AdjustTeacherSettlementAsync(string actor, Guid academy, Guid id, Guid version, Guid operation,
        decimal amount, string reason, CancellationToken token) =>
        WithTenantAccessAsync(actor, academy, AcademyRoles.Manage, true, async db =>
        {
            ValidateSettlementOperation(operation);
            reason = RequiredSettlementReason(reason);
            if (amount is 0 or < -999999999999.99m or > 999999999999.99m || decimal.Round(amount, 2) != amount)
                throw new TeacherSettlementException("El ajuste debe ser distinto de cero y tener como máximo dos decimales.");
            var saved = await db.Set<TeacherSettlementAdjustment>().SingleOrDefaultAsync(a => a.OperationId == operation, token);
            if (saved is not null)
            {
                if (saved.SettlementId == id && saved.Actor == actor && saved.Amount == amount && saved.Reason == reason) return false;
                throw new DbUpdateConcurrencyException();
            }
            var settlement = await LoadTeacherSettlementForWriteAsync(db, id, token);
            if (settlement.Version != version) throw new DbUpdateConcurrencyException();
            if (settlement.ApprovedAt is not null || ActiveTeacherPayments(settlement) > 0 ||
                SettlementTotal(settlement) is not decimal total || total + amount is < 0 or > 999999999999.99m)
                throw new TeacherSettlementException("El ajuste requiere un borrador calculado y un total resultante válido, mayor o igual a cero.");
            await RequireOpenFinancialPeriodAsync(db, new DateOnly(settlement.Year, settlement.Month, 1), token);
            var adjustment = new TeacherSettlementAdjustment { AcademyId = academy, SettlementId = id,
                OperationId = operation, Amount = amount, Reason = reason, Actor = actor, OccurredAt = DateTimeOffset.UtcNow };
            db.Add(adjustment);
            settlement.Version = Guid.NewGuid();
            await AddGroupAuditAsync(db, actor, adjustment.Id, "settlement.adjusted", token);
            await db.SaveChangesAsync(token);
            return true;
        }, token);

    public Task<bool> RecordTeacherPaymentAsync(string actor, Guid academy, Guid id, Guid operation, PaymentMethod method,
        DateOnly date, decimal balance, CancellationToken token) =>
        WithTenantAccessAsync(actor, academy, AcademyRoles.Manage, true, async db =>
        {
            ValidateSettlementOperation(operation);
            if (!Enum.IsDefined(method) || date == default || balance <= 0 ||
                balance > 999999999999.99m || decimal.Round(balance, 2) != balance)
                throw new TeacherSettlementException("Indica una fecha, un método y un importe de pago válidos.");
            var saved = await db.Set<TeacherPayment>().SingleOrDefaultAsync(p => p.OperationId == operation, token);
            if (saved is not null)
            {
                if (saved.SettlementId == id && saved.RecordedBy == actor && saved.PaymentDate == date &&
                    saved.Method == method && saved.Amount == balance) return false;
                throw new DbUpdateConcurrencyException();
            }
            var settlement = await LoadTeacherSettlementForWriteAsync(db, id, token);
            if (settlement.ApprovedAt is null || SettlementTotal(settlement) != balance || ActiveTeacherPayments(settlement) > 0)
                throw new TeacherSettlementException("El pago debe cubrir todo el saldo de una liquidación aprobada pendiente de pago.");
            if (date > DateOnly.FromDateTime(await AcademyLocalTimeAsync(db, token)))
                throw new TeacherSettlementException("La fecha efectiva del pago no puede ser futura.");
            await RequireOpenFinancialPeriodAsync(db, date, token);
            var payment = new TeacherPayment { AcademyId = academy, SettlementId = id, OperationId = operation,
                PaymentDate = date, Amount = balance, Method = method, RecordedBy = actor };
            db.Add(payment);
            settlement.Version = Guid.NewGuid();
            await AddGroupAuditAsync(db, actor, payment.Id, "settlement.payment_recorded", token);
            await db.SaveChangesAsync(token);
            return true;
        }, token);

    public Task<bool> VoidTeacherPaymentAsync(string actor, Guid academy, Guid id, Guid paymentId, Guid operation,
        string reason, CancellationToken token) =>
        WithTenantAccessAsync(actor, academy, AcademyRoles.Manage, true, async db =>
        {
            ValidateSettlementOperation(operation);
            reason = RequiredSettlementReason(reason);
            var settlement = await LoadTeacherSettlementForWriteAsync(db, id, token);
            var payment = settlement.Payments.SingleOrDefault(p => p.Id == paymentId) ?? throw new UnauthorizedAccessException();
            var saved = await db.Set<TeacherPaymentReversal>().SingleOrDefaultAsync(r => r.OperationId == operation, token);
            if (saved is not null)
            {
                if (saved.PaymentId == paymentId && saved.ReversedBy == actor && saved.Reason == reason) return false;
                throw new DbUpdateConcurrencyException();
            }
            if (settlement.ApprovedAt is null || payment.Status != PaymentStatus.Posted)
                throw new TeacherSettlementException("El registro de pago ya no está vigente.");
            await RequireOpenFinancialPeriodAsync(db, payment.PaymentDate, token);
            payment.Status = PaymentStatus.Voided;
            db.Add(new TeacherPaymentReversal { AcademyId = academy, PaymentId = paymentId, OperationId = operation,
                ReversedBy = actor, Reason = reason, ReversedAt = DateTimeOffset.UtcNow });
            settlement.Version = Guid.NewGuid();
            await AddGroupAuditAsync(db, actor, paymentId, "settlement.payment_voided", token);
            await db.SaveChangesAsync(token);
            return true;
        }, token);

    private static async Task<TeacherSettlement> LoadTeacherSettlementForWriteAsync(BusinessDb db, Guid id, CancellationToken token) =>
        await db.Set<TeacherSettlement>().Include(s => s.Lines).Include(s => s.Adjustments).Include(s => s.Payments)
            .AsSplitQuery().SingleOrDefaultAsync(s => s.Id == id, token) ?? throw new UnauthorizedAccessException();

    private static void ValidateSettlementOperation(Guid operation)
    {
        if (operation == Guid.Empty) throw new ArgumentException("A settlement operation identifier is required.", nameof(operation));
    }
}
