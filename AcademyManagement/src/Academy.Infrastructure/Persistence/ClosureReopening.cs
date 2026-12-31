using System.Security.Cryptography;
using System.Text.Json;
using Academy.Application.Academies;
using Academy.Domain.Academic;
using Academy.Domain.Billing;
using Microsoft.EntityFrameworkCore;

namespace Academy.Infrastructure.Persistence;

public enum ClosureReopeningState { AgendaPending, IndividualReview, OtherClosure, Historical, Scheduled }
public sealed record ClosureReopeningRow(Guid SessionId, DateOnly Date, DateTime Start, DateTime End, string Group,
    string Teacher, ClosureReopeningState State, DateTimeOffset? CancelledAt, string? CancellationReason, bool RecordedNotHeld, bool IsCancelled, string? Blocker,
    decimal DebtToRestore, decimal CompensationToWithdraw, decimal AmountUnderReview, decimal ActiveApplications, decimal ActiveRefunds)
{
    public bool CanReview => State == ClosureReopeningState.IndividualReview && Blocker is null && CancelledAt.HasValue;
}

public sealed record ClosureSupplementRow(Guid ChargeId, string Student, DateOnly Month, int Lines, decimal? Amount);
public sealed record ClosureReopening(CalendarClosure Closure, string Currency, string Version,
    List<ClosureReopeningRow> Rows, List<ClosureSupplementRow> Supplements, List<ClosureSupplementRow> Unverified, int Unmaterialized, bool BeyondHorizon);

public sealed partial class AcademyStore
{
    public Task<ClosureReopening> PreviewClosureReopeningAsync(string actor, Guid academy, Guid closureId, CancellationToken token) =>
        WithTenantAccessAsync(actor, academy, AcademyRoles.Manage, false, async db =>
        {
            var closure = await RequireCalendarClosureAsync(db, closureId, token);
            return await CalculateClosureReopeningAsync(db, closure, token);
        }, token);

    private static async Task<ClosureReopening> CalculateClosureReopeningAsync(BusinessDb db, CalendarClosure closure, CancellationToken token)
    {
        var impact = await CalculateClosureImpactAsync(db, closure.From, closure.To.AddDays(-1), closure, token);
        var ids = impact.Rows.Select(r => r.SessionId).ToArray();
        var sessions = await db.Set<ClassSession>().AsNoTracking().Where(s => ids.Contains(s.Id))
            .Select(s => new { s.Id, s.CancelledAt, s.StartsAt, s.CancellationReason }).ToDictionaryAsync(s => s.Id, token);
        var overlapping = await db.Set<CalendarException>().AsNoTracking().Where(c => c.Id != closure.Id && !c.IsCancelled &&
            c.StartDate < closure.To && c.EndDate > closure.From).OrderBy(c => c.Id)
            .Select(c => new { c.Id, c.StartDate, c.EndDate }).ToListAsync(token);
        var corrections = await db.Set<CancellationCorrection>().AsNoTracking()
            .Where(c => ids.Contains(c.Cancellation.SessionId) && c.Cancellation.RestoredAt == null)
            .OrderBy(c => c.Id).Select(c => new
            {
                c.Id, c.Cancellation.SessionId, c.CancellationId, c.Kind, c.Amount, c.LinkedAdjustmentId, c.SourceCharge.Year, c.SourceCharge.Month,
                Applications = c.Applications.OrderBy(a => a.Id).Select(a => new
                    { a.Id, a.Amount, a.ReversedAt, a.RefundMethod }).ToList()
            }).ToListAsync(token);
        var bySession = corrections.ToLookup(c => c.SessionId);
        var today = DateOnly.FromDateTime(await AcademyLocalTimeAsync(db, token));
        var closedMonths = (await db.Set<FinancialPeriod>().Where(p => p.IsClosed).Select(p => p.Month).ToListAsync(token)).ToHashSet();
        var effectiveClosed = closedMonths.Contains(MonthRange(today).From);
        var rows = new List<ClosureReopeningRow>();
        foreach (var row in impact.Rows)
        {
            var recorded = sessions[row.SessionId];
            var activeElsewhere = overlapping.Any(c => c.StartDate <= row.Date && row.Date < c.EndDate);
            var state = activeElsewhere ? ClosureReopeningState.OtherClosure
                : row.Started ? ClosureReopeningState.Historical
                : row.Status == ClassSessionStatus.Scheduled ? ClosureReopeningState.Scheduled
                : row.ExplicitCancellation ? ClosureReopeningState.IndividualReview
                : ClosureReopeningState.AgendaPending;
            var lines = bySession[row.SessionId].ToList();
            var applications = lines.SelectMany(l => l.Applications).Where(a => a.ReversedAt == null).ToList();
            var refunds = applications.Where(a => a.RefundMethod != null).Sum(a => a.Amount);
            var applied = applications.Where(a => a.RefundMethod == null).Sum(a => a.Amount);
            var blocker = row.Blocker;
            if (state is ClosureReopeningState.IndividualReview or ClosureReopeningState.AgendaPending)
            {
                if (state == ClosureReopeningState.IndividualReview && (effectiveClosed ||
                    lines.Any(l => closedMonths.Contains(new DateOnly(l.Year, l.Month, 1)))))
                    blocker ??= "El periodo económico de la cuota o del registro está cerrado.";
                if (state == ClosureReopeningState.IndividualReview && recorded.CancelledAt is DateTimeOffset at &&
                    at.UtcDateTime >= recorded.StartsAt) blocker ??= "No se restaura una corrección retrospectiva.";
                if (applications.Count > 0) blocker ??= "Hay compensaciones aplicadas o devueltas. Requiere revisión económica.";
            }
            rows.Add(new(row.SessionId, row.Date, row.Start, row.End, row.Group, row.Teacher, state,
                recorded.CancelledAt, recorded.CancellationReason, row.RecordedNotHeld, row.Status == ClassSessionStatus.Cancelled, blocker,
                lines.Where(l => l.Kind is CancellationCorrectionKind.DebtAdjustment or CancellationCorrectionKind.LinkedAdjustment).Sum(l => l.Amount),
                lines.Where(l => l.Kind == CancellationCorrectionKind.Compensation && l.Applications.All(a => a.ReversedAt != null)).Sum(l => l.Amount),
                lines.Where(l => l.Kind == CancellationCorrectionKind.Review).Sum(l => l.Amount), applied, refunds));
        }

        // The current billing projection is read-only. Supplement candidates appear after the class is
        // actually scheduled, never while a closure is active or merely because it was annulled.
        var supplements = new List<ClosureSupplementRow>();
        var unverified = new List<ClosureSupplementRow>();
        if (closure.Cancelled)
        {
            foreach (var month in impact.Rows.Where(r => r.Status == ClassSessionStatus.Scheduled)
                .Select(r => MonthRange(r.Date).From).Distinct().Order())
            {
                var billing = await CalculateBillingPreviewAsync(db, month, token);
                var issued = await db.Set<MonthlyCharge>().AsNoTracking().Include(c => c.Lines)
                    .Where(c => c.Year == month.Year && c.Month == month.Month && c.Status == MonthlyChargeStatus.Issued)
                    .ToDictionaryAsync(c => c.StudentId, token);
                foreach (var student in billing.Students)
                {
                    if (!issued.TryGetValue(student.StudentId, out var charge)) continue;
                    var periodLines = student.Lines.Where(l => l.Date >= closure.From && l.Date < closure.To).ToArray();
                    var candidates = await EligibleSupplementalLinesAsync(db, charge, periodLines, token);
                    var lines = candidates.Where(l => l.ReopenedClosureId == closure.Id).ToArray();
                    if (lines.Length > 0) supplements.Add(new(charge.Id, student.Student, month, lines.Length,
                        lines.All(l => l.Amount.HasValue) ? lines.Sum(l => l.Amount!.Value) : null));
                    // A missing line by itself does not prove that the holiday was its cause.
                    // Expose unresolved legacy/changed-roster cases without offering a speculative charge.
                    var accounted = charge.Lines.Select(l => l.ClassSessionId).Concat(candidates.Select(l => l.SessionId)).ToHashSet();
                    var unknown = periodLines.Where(l => !accounted.Contains(l.SessionId)).ToArray();
                    if (unknown.Length > 0) unverified.Add(new(charge.Id, student.Student, month, unknown.Length, null));
                }
            }
        }
        var version = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            impact.Version, Rows = rows, Corrections = corrections, Overlapping = overlapping, Supplements = supplements, Unverified = unverified, effectiveClosed
        })));
        return new(closure, impact.Currency, version, rows, supplements, unverified, impact.Unmaterialized, impact.BeyondHorizon);
    }

    public Task<bool> RestoreClosureSessionAsync(string actor, Guid academy, Guid closureId, Guid sessionId,
        DateTimeOffset expectedCancellation, string version, string reason, CancellationToken token) =>
        WithTenantAccessAsync(actor, academy, AcademyRoles.Manage, true, async db =>
        {
            reason = RequiredCorrectionReason(reason);
            var closure = await RequireCalendarClosureAsync(db, closureId, token);
            if (!closure.Cancelled) throw new SessionCancellationException("Anula el cierre antes de revisar su restauración.");
            var session = await db.Set<ClassSession>().AsNoTracking().SingleOrDefaultAsync(s => s.Id == sessionId, token)
                ?? throw new UnauthorizedAccessException();
            if (session.OriginDate < closure.From || session.OriginDate >= closure.To) throw new UnauthorizedAccessException();
            // The core's replay check preserves the original restoration; the old preview cannot cause a second write.
            var replay = await db.Set<ClassCancellationEvent>().AnyAsync(e => e.SessionId == sessionId &&
                e.CreatedAt == expectedCancellation && e.RestoredAt != null && e.RestoredBy == actor &&
                e.RestorationReason == reason, token);
            if (replay) return false;
            var review = await CalculateClosureReopeningAsync(db, closure, token);
            if (review.Version != version) throw new ClosureImpactChangedException();
            var row = review.Rows.SingleOrDefault(r => r.SessionId == sessionId)
                ?? throw new UnauthorizedAccessException();
            if (!row.CanReview || row.CancelledAt != expectedCancellation)
                throw new SessionCancellationException(row.Blocker ?? "Esta clase no admite restauración individual.");
            var changed = await RestoreCancelledSessionCoreAsync(db, actor, academy, sessionId, expectedCancellation, reason, token);
            if (changed)
            {
                await AddGroupAuditAsync(db, actor, closureId, "calendar_exception.session_restoration_reviewed", token);
                await db.SaveChangesAsync(token);
            }
            return changed;
        }, token);
}
