using Academy.Application.Academies;
using Academy.Domain.Billing;
using Academy.Domain.Students;
using Microsoft.EntityFrameworkCore;

namespace Academy.Infrastructure.Persistence;

public sealed record CompensationCharge(Guid Id, DateOnly Month, decimal Balance);
public sealed record CompensationAdjustment(Guid Id, decimal Amount, string Reason);
public sealed record CompensationEntry(Guid Id, DateOnly Date, DateOnly? ChargeMonth, bool Reversed, string? ReversalReason,
    PaymentMethod? RefundMethod, string? RefundReference, string? RefundReason, DateOnly? ReversedOn);
public sealed record CancellationCompensation(Guid Id, Guid StudentId, string Student, bool Active, DateOnly Date,
    DateOnly SessionDate, decimal Amount, string Currency, CancellationCorrectionKind Kind, bool Restored,
    List<CompensationCharge> EligibleCharges, List<CompensationAdjustment> PreviousAdjustments, List<CompensationEntry> Applications);

public sealed partial class AcademyStore
{
    private sealed record ChargeAmounts(MonthlyCharge Charge, decimal Total, decimal Paid, decimal Compensated)
    {
        public decimal Balance => Total - Paid - Compensated;
    }

    private static IQueryable<ChargeAmounts> ChargeAmountsFor(IQueryable<MonthlyCharge> charges) =>
        charges.Select(c => new ChargeAmounts(c,
            c.Lines.Sum(l => l.Amount) + c.Adjustments.Sum(a => a.Amount)
                - c.CancellationCorrections.Where(x => x.Kind == CancellationCorrectionKind.DebtAdjustment &&
                    x.Cancellation.RestoredAt == null).Sum(x => x.Amount)
                + c.CancellationCorrections.Where(x => x.Kind == CancellationCorrectionKind.LinkedAdjustment &&
                    x.Cancellation.RestoredAt != null).Sum(x => x.Amount),
            c.Payments.Where(p => p.Payment.Status == PaymentStatus.Posted).Sum(p => p.Amount),
            c.Compensations.Where(a => a.ReversedAt == null).Sum(a => a.Amount)));

    private static async Task RegisterCancellationCorrectionsAsync(BusinessDb db, ClassCancellationEvent cancellation, CancellationToken token)
    {
        await RequireOpenFinancialPeriodAsync(db, cancellation.Date, token);
        var charges = await ChargeAmountsFor(db.Set<MonthlyCharge>().Where(c => c.Status == MonthlyChargeStatus.Issued &&
            c.Lines.Any(l => l.ClassSessionId == cancellation.SessionId && l.Amount > 0))).ToListAsync(token);
        foreach (var amounts in charges.OrderBy(c => c.Charge.Year).ThenBy(c => c.Charge.Month).ThenBy(c => c.Charge.Id))
        {
            var charge = amounts.Charge;
            await RequireOpenFinancialPeriodAsync(db, new DateOnly(charge.Year, charge.Month, 1), token);
            var lines = await db.Set<ChargeLine>().Where(l => l.MonthlyChargeId == charge.Id &&
                l.ClassSessionId == cancellation.SessionId && l.Amount > 0).OrderBy(l => l.Id).ToListAsync(token);
            var hasUnlinkedAdjustment = await UnlinkedAdjustments(db, charge.Id).AnyAsync(token);
            var kind = hasUnlinkedAdjustment ? CancellationCorrectionKind.Review
                : ClassifyCorrection(amounts, lines.Sum(l => l.Amount));
            foreach (var line in lines)
            {
                db.Add(new CancellationCorrection
                {
                    AcademyId = db.TenantId, CancellationId = cancellation.Id, SourceChargeId = charge.Id,
                    StudentId = charge.StudentId, LineId = line.Id, Amount = line.Amount, Kind = kind
                });
            }
        }
    }

    private static CancellationCorrectionKind ClassifyCorrection(ChargeAmounts charge, decimal amount) =>
        charge.Balance >= amount ? CancellationCorrectionKind.DebtAdjustment
        : charge.Balance == 0 && charge.Paid + charge.Compensated > 0 ? CancellationCorrectionKind.Compensation
        : CancellationCorrectionKind.Review;

    private static IQueryable<ChargeAdjustment> UnlinkedAdjustments(BusinessDb db, Guid charge) =>
        db.Set<ChargeAdjustment>().Where(a => a.MonthlyChargeId == charge && a.Amount < 0 &&
            !db.Set<CancellationCorrection>().Any(c => c.LinkedAdjustmentId == a.Id));

    public Task<List<CancellationCompensation>> CancellationCompensationsAsync(string actor, Guid academy, Guid? studentId,
        CancellationToken token) => WithTenantAccessAsync(actor, academy, ManageCharges, false, async db =>
        {
            var today = DateOnly.FromDateTime(await AcademyLocalTimeAsync(db, token));
            var rows = await db.Set<CancellationCorrection>().Where(c => studentId == null || c.StudentId == studentId)
                .OrderByDescending(c => c.Cancellation.Date).ThenBy(c => c.Id)
                .Select(c => new
                {
                    c.Id, c.StudentId, Student = c.SourceCharge.Student.FirstName + " " + c.SourceCharge.Student.LastName,
                    Active = c.SourceCharge.Student.JoinedOn <= today && (c.SourceCharge.Student.LeftOn == null || c.SourceCharge.Student.LeftOn > today),
                    c.Cancellation.Date, c.Line.SessionDate, c.Amount, c.Kind, Restored = c.Cancellation.RestoredAt != null,
                    c.SourceChargeId, c.SourceCharge.Year, c.SourceCharge.Month,
                    Applications = c.Applications.OrderByDescending(a => a.CreatedAt).Select(a => new
                    { a.Id, a.Date, Year = (int?)a.Charge!.Year, Month = (int?)a.Charge!.Month, a.ReversedAt, a.ReversalReason, a.RefundMethod, a.RefundReference, a.RefundReason }).ToList()
                }).ToListAsync(token);
            var zone = await SessionTimeZoneAsync(db, token);
            var students = rows.Where(c => c.Kind == CancellationCorrectionKind.Compensation && !c.Restored &&
                c.Applications.All(a => a.ReversedAt != null)).Select(c => c.StudentId).Distinct().ToArray();
            var candidates = await ChargeAmountsFor(db.Set<MonthlyCharge>().Where(c => c.Status == MonthlyChargeStatus.Issued &&
                students.Contains(c.StudentId))).ToListAsync(token);
            var closed = await db.Set<FinancialPeriod>().Where(p => p.IsClosed).Select(p => p.Month).ToListAsync(token);
            var currency = await BillingCurrencyAsync(db, token);
            var result = new List<CancellationCompensation>();
            foreach (var row in rows)
            {
                var earliest = new DateOnly(row.Year, row.Month, 1);
                var eligible = row.Kind == CancellationCorrectionKind.Compensation && !row.Restored && row.Applications.All(a => a.ReversedAt != null)
                    ? candidates.Where(c => c.Charge.StudentId == row.StudentId && c.Charge.IssueDate <= today && c.Balance >= row.Amount)
                        .Select(c => new CompensationCharge(c.Charge.Id, new DateOnly(c.Charge.Year, c.Charge.Month, 1), c.Balance))
                        .Where(c => c.Month > earliest && !closed.Contains(c.Month)).OrderBy(c => c.Month).ToList()
                    : [];
                var adjustments = row.Kind == CancellationCorrectionKind.Review && !row.Restored
                    ? await UnlinkedAdjustments(db, row.SourceChargeId).OrderBy(a => a.CreatedAt)
                        .Select(a => new CompensationAdjustment(a.Id, a.Amount, a.Reason)).ToListAsync(token) : [];
                result.Add(new(row.Id, row.StudentId, row.Student, row.Active, row.Date, row.SessionDate, row.Amount, currency, row.Kind, row.Restored,
                    eligible, adjustments, row.Applications.Select(a => new CompensationEntry(a.Id, a.Date,
                        a.Year is int year && a.Month is int month ? new DateOnly(year, month, 1) : null, a.ReversedAt != null, a.ReversalReason,
                        a.RefundMethod, a.RefundReference, a.RefundReason, a.ReversedAt is { } reversedAt ?
                            DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(reversedAt, zone).DateTime) : null)).ToList()));
            }
            return result;
        }, token);

    public Task<bool> ReviewCancellationCorrectionAsync(string actor, Guid academy, Guid id, Guid? adjustmentId,
        string reason, CancellationToken token) => WithTenantAccessAsync(actor, academy, ManageCharges, true, async db =>
        {
            reason = RequiredCorrectionReason(reason);
            var correction = await db.Set<CancellationCorrection>().Include(c => c.Cancellation)
                .SingleOrDefaultAsync(c => c.Id == id, token) ?? throw new UnauthorizedAccessException();
            if (correction.Cancellation.RestoredAt != null) throw new SessionCancellationException("La clase ya fue restaurada.");
            if (correction.Kind != CancellationCorrectionKind.Review)
            {
                if (correction.ReviewedBy == actor && correction.LinkedAdjustmentId == adjustmentId && correction.ReviewReason == reason)
                    return false;
                throw new DbUpdateConcurrencyException();
            }
            await RequireOpenFinancialPeriodAsync(db, correction.Cancellation.Date, token);
            var source = await ChargeAmountsFor(db.Set<MonthlyCharge>().Where(c => c.Id == correction.SourceChargeId)).SingleAsync(token);
            await RequireOpenFinancialPeriodAsync(db, new DateOnly(source.Charge.Year, source.Charge.Month, 1), token);
            if (adjustmentId is Guid prior)
            {
                if (!await UnlinkedAdjustments(db, source.Charge.Id).AnyAsync(a => a.Id == prior && a.Amount == -correction.Amount, token))
                    throw new SessionCancellationException("Elige un ajuste sin vincular que compense íntegramente esa línea.");
                correction.LinkedAdjustmentId = prior;
                correction.Kind = CancellationCorrectionKind.LinkedAdjustment;
            }
            else
            {
                var kind = ClassifyCorrection(source, correction.Amount);
                if (kind == CancellationCorrectionKind.Review)
                    throw new SessionCancellationException("El saldo actual requiere revisión económica antes de cuantificar la corrección.");
                correction.Kind = kind;
            }
            correction.ReviewedAt = DateTimeOffset.UtcNow;
            correction.ReviewedBy = actor;
            correction.ReviewReason = reason;
            await AddGroupAuditAsync(db, actor, id, "class_cancellation.economics_reviewed", token);
            await db.SaveChangesAsync(token);
            return true;
        }, token);

    public Task<bool> ApplyCancellationCompensationAsync(string actor, Guid academy, Guid correctionId, Guid chargeId,
        Guid operation, CancellationToken token) => WithTenantAccessAsync(actor, academy, ManageCharges, true, async db =>
        {
            if (operation == Guid.Empty) throw new ArgumentException("Operation is required.");
            var correction = await db.Set<CancellationCorrection>().Include(c => c.Cancellation).Include(c => c.SourceCharge)
                .SingleOrDefaultAsync(c => c.Id == correctionId, token) ?? throw new UnauthorizedAccessException();
            var replay = await db.Set<CompensationApplication>().SingleOrDefaultAsync(a => a.Id == operation, token);
            if (replay is not null)
            {
                if (replay.ChargeId == chargeId && replay.CorrectionId == correctionId && replay.CreatedBy == actor) return false;
                throw new DbUpdateConcurrencyException();
            }
            if (correction.Kind != CancellationCorrectionKind.Compensation || correction.Cancellation.RestoredAt != null ||
                await db.Set<CompensationApplication>().AnyAsync(a => a.CorrectionId == correctionId && a.ReversedAt == null, token))
                throw new SessionCancellationException("Esta compensación ya no está disponible.");
            var today = DateOnly.FromDateTime(await AcademyLocalTimeAsync(db, token));
            var target = await ChargeAmountsFor(db.Set<MonthlyCharge>().Where(c => c.Id == chargeId &&
                c.StudentId == correction.StudentId && c.Status == MonthlyChargeStatus.Issued)).SingleOrDefaultAsync(token)
                ?? throw new UnauthorizedAccessException();
            var targetMonth = new DateOnly(target.Charge.Year, target.Charge.Month, 1);
            if (targetMonth <= new DateOnly(correction.SourceCharge.Year, correction.SourceCharge.Month, 1) ||
                target.Charge.IssueDate > today || target.Balance < correction.Amount)
                throw new SessionCancellationException("Selecciona una cuota posterior emitida con saldo suficiente.");
            await RequireOpenFinancialPeriodAsync(db, today, token);
            await RequireOpenFinancialPeriodAsync(db, targetMonth, token);
            db.Add(new CompensationApplication
            {
                Id = operation, AcademyId = academy, CorrectionId = correctionId, ChargeId = chargeId, StudentId = correction.StudentId,
                Amount = correction.Amount, Date = today, CreatedBy = actor, CreatedAt = DateTimeOffset.UtcNow
            });
            await AddGroupAuditAsync(db, actor, operation, "class_cancellation.compensation_applied", token);
            await db.SaveChangesAsync(token);
            return true;
        }, token);

    public Task<bool> ReverseCancellationApplicationAsync(string actor, Guid academy, Guid id, Guid operation, string reason,
        CancellationToken token) => WithTenantAccessAsync(actor, academy, AcademyRoles.Manage, true, async db =>
        {
            if (operation == Guid.Empty) throw new ArgumentException("Operation is required.");
            reason = RequiredCorrectionReason(reason);
            var application = await db.Set<CompensationApplication>().Include(a => a.Charge)
                .SingleOrDefaultAsync(a => a.Id == id, token) ?? throw new UnauthorizedAccessException();
            if (application.ReversedAt != null)
            {
                if (application.ReversalId == operation && application.ReversedBy == actor && application.ReversalReason == reason) return false;
                throw new DbUpdateConcurrencyException();
            }
            if (await db.Set<CompensationApplication>().AnyAsync(a => a.ReversalId == operation, token))
                throw new DbUpdateConcurrencyException();
            var today = DateOnly.FromDateTime(await AcademyLocalTimeAsync(db, token));
            await RequireOpenFinancialPeriodAsync(db, today, token);
            await RequireOpenFinancialPeriodAsync(db, application.Date, token);
            if (application.Charge is { } charge)
                await RequireOpenFinancialPeriodAsync(db, new DateOnly(charge.Year, charge.Month, 1), token);
            application.ReversalId = operation;
            application.ReversedAt = DateTimeOffset.UtcNow;
            application.ReversedBy = actor;
            application.ReversalReason = reason;
            await AddGroupAuditAsync(db, actor, id, application.ChargeId.HasValue
                ? "class_cancellation.application_reversed" : "class_cancellation.refund_reversed", token);
            await db.SaveChangesAsync(token);
            return true;
        }, token);

    private static string RequiredCorrectionReason(string reason)
    {
        reason = reason.Trim();
        if (reason.Length is 0 or > 200) throw new SessionCancellationException("Indica un motivo de entre 1 y 200 caracteres.");
        return reason;
    }
}
