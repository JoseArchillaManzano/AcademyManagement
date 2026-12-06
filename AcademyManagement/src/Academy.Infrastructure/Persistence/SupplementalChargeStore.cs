using Academy.Domain.Academic;
using Academy.Domain.Billing;
using Microsoft.EntityFrameworkCore;

namespace Academy.Infrastructure.Persistence;

public sealed record SupplementalChargePreview(string Student, DateOnly Month, DateOnly DueOn, string Currency,
    List<MonthlyPreviewLine> Lines, decimal? Total);
public sealed record SupplementalChargeResult(int Lines, decimal Amount);

public sealed partial class AcademyStore
{
    public Task<SupplementalChargePreview> PrepareSupplementalChargesAsync(string actor, Guid academy, Guid chargeId,
        CancellationToken token) =>
        WithTenantAccessAsync(actor, academy, ManageCharges, true, async db =>
        {
            var charge = await LoadSupplementalChargeAsync(db, chargeId, token);
            return await CalculateSupplementalChargesAsync(db, academy, actor, charge, token);
        }, token);

    public Task<SupplementalChargeResult> IssueSupplementalChargesAsync(string actor, Guid academy, Guid chargeId,
        IReadOnlyCollection<MonthlyPreviewLine> reviewed, CancellationToken token) =>
        WithTenantAccessAsync(actor, academy, ManageCharges, true, async db =>
        {
            if (reviewed.Count == 0) throw new ArgumentException("At least one supplemental line is required.");
            var charge = await LoadSupplementalChargeAsync(db, chargeId, token);
            var prior = charge.Lines.ToDictionary(x => (x.EnrollmentId, x.ClassSessionId));
            if (reviewed.All(line => prior.TryGetValue((line.EnrollmentId, line.SessionId), out var saved) &&
                saved.SupplementalAt.HasValue && MatchesLine(saved, line, LineDescription(line))))
                return new SupplementalChargeResult(0, 0);

            await RequireOpenFinancialPeriodAsync(db, new DateOnly(charge.Year, charge.Month, 1), token);
            var current = await CalculateSupplementalChargesAsync(db, academy, actor, charge, token);
            if (!current.Total.HasValue || current.Lines.Count == 0 || !current.Lines.SequenceEqual(reviewed))
                throw new DbUpdateConcurrencyException("Supplemental charges changed since review.");

            var occurredAt = DateTimeOffset.UtcNow;
            db.AddRange(current.Lines.Select(line => new ChargeLine
            {
                AcademyId = academy, MonthlyChargeId = charge.Id, ClassGroupId = line.GroupId,
                EnrollmentId = line.EnrollmentId, ClassSessionId = line.SessionId, SessionDate = line.Date, TeachingServiceId = line.ServiceId,
                BillableMinutes = line.Minutes!.Value, HourlyRate = line.HourlyRate!.Value, Amount = line.Amount!.Value,
                Description = LineDescription(line), SupplementalAt = occurredAt
            }));
            await AddGroupAuditAsync(db, actor, charge.Id, "monthly_charge.supplement_added", token);
            await db.SaveChangesAsync(token);
            return new SupplementalChargeResult(current.Lines.Count, current.Total.Value);
        }, token);

    private static async Task<MonthlyCharge> LoadSupplementalChargeAsync(BusinessDb db, Guid id, CancellationToken token) =>
        await db.Set<MonthlyCharge>().Include(x => x.Lines).Include(x => x.Student)
            .SingleOrDefaultAsync(x => x.Id == id && x.Status == MonthlyChargeStatus.Issued, token)
            ?? throw new UnauthorizedAccessException();

    private static async Task<SupplementalChargePreview> CalculateSupplementalChargesAsync(BusinessDb db, Guid academy, string actor,
        MonthlyCharge charge, CancellationToken token)
    {
        var period = new DateOnly(charge.Year, charge.Month, 1);
        await SynchronizeSessionsCoreAsync(db, academy, period, false, actor, token);
        await SynchronizeSessionsCoreAsync(db, academy, period, true, actor, token);
        var preview = await CalculateBillingPreviewAsync(db, period, token);
        var student = preview.Students.SingleOrDefault(x => x.StudentId == charge.StudentId);
        var lines = await EligibleSupplementalLinesAsync(db, charge, student?.Lines ?? [], token);
        return new SupplementalChargePreview(charge.Student.FirstName + " " + charge.Student.LastName,
            period, charge.DueDate!.Value, preview.Currency, lines,
            lines.All(x => x.Amount.HasValue) ? lines.Sum(x => x.Amount!.Value) : null);
    }

    private static async Task<List<MonthlyPreviewLine>> EligibleSupplementalLinesAsync(BusinessDb db, MonthlyCharge charge,
        IReadOnlyCollection<MonthlyPreviewLine> studentLines, CancellationToken token)
    {
        if (studentLines.Count == 0) return [];
        var alreadyCharged = charge.Lines.Select(x => x.ClassSessionId).ToHashSet();
        var candidates = studentLines.Where(x => !alreadyCharged.Contains(x.SessionId)).ToList();
        if (candidates.Count == 0) return [];

        var enrollmentIds = candidates.Select(x => x.EnrollmentId).Distinct().ToArray();
        var sessionIds = candidates.Select(x => x.SessionId).Distinct().ToArray();
        var registrations = await db.Set<Enrollment>().Where(x => enrollmentIds.Contains(x.Id) &&
            x.StudentId == charge.StudentId && !x.IsCancelled && x.RegisteredAt != null)
            .ToDictionaryAsync(x => x.Id, x => x.RegisteredAt!.Value, token);
        var starts = await db.Set<ClassSession>().Where(x => sessionIds.Contains(x.Id))
            .ToDictionaryAsync(x => x.Id, x => x.StartsAt, token);
        var zone = await SessionTimeZoneAsync(db, token);
        return candidates.Where(line => registrations.TryGetValue(line.EnrollmentId, out var registeredAt) &&
            starts[line.SessionId] >= registeredAt.UtcDateTime &&
            (charge.IssuedAt is DateTimeOffset issuedAt ? registeredAt > issuedAt
                : DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(registeredAt, zone).DateTime) >= charge.IssueDate!.Value)).ToList();
    }

    private static string LineDescription(MonthlyPreviewLine line) => $"{line.Group} · {line.Service}";
}
