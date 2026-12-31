using Academy.Domain.Academic;
using Academy.Domain.Billing;
using Academy.Domain.Students;
using Microsoft.EntityFrameworkCore;

namespace Academy.Infrastructure.Persistence;

public enum PreviewRateSource { Missing, Service, Enrollment, Overlapping, InvalidDuration }
public sealed record MonthlyPreviewLine(DateOnly Date, string Group, string Service, int? Minutes, decimal? HourlyRate,
    decimal? Amount, PreviewRateSource Source, Guid SessionId, Guid EnrollmentId, Guid GroupId, Guid ServiceId)
{
    // Set only by the server for a reviewed supplemental candidate.
    public Guid? ReopenedClosureId { get; init; }
}
public sealed record StudentMonthlyPreview(Guid StudentId, string Student, List<MonthlyPreviewLine> Lines, decimal? Total);
public sealed record SavedMonthlyDraft(Guid StudentId, string Student, bool RequiresReview, decimal? Total, Guid Id, uint Version)
{
    public bool Outdated { get; init; }
    public bool Ready => !Outdated && !RequiresReview && Total.HasValue;
}
public sealed record IssuedChargeLine(DateOnly Date, string Description, int Minutes, decimal HourlyRate, decimal Amount, DateTimeOffset? SupplementalAt, bool HasActiveCancellation);
public sealed record IssuedMonthlyCharge(string Student, DateOnly IssuedOn, DateOnly DueOn, decimal Total,
    List<IssuedChargeLine> Lines, Guid Id, decimal AdjustedTotal, decimal AdditionalTotal, decimal Paid, decimal Compensated = 0m)
{
    public Guid StudentId { get; init; }
    public int PendingClosureLines { get; init; }
    public decimal Balance => AdjustedTotal - Paid - Compensated;
}
public sealed record MonthlyBillingPreview(DateOnly Month, string Currency, List<StudentMonthlyPreview> Students, List<SavedMonthlyDraft> Drafts, List<IssuedMonthlyCharge> Issued, DateOnly Today)
{
    public int OpenCorrections { get; init; }
}
public sealed record DraftGeneration(int Ready, int RequiresReview, int Removed);
public sealed record EnrollmentRateRow(decimal Price, DateOnly From, DateOnly? To, string Reason);
public sealed record EnrollmentRateView(string Student, string Group, string Currency, DateOnly From, DateOnly? To,
    bool Cancelled, List<EnrollmentRateRow> Rates);

public sealed partial class AcademyStore
{
    private const string ManageCharges = "charges.adjust";

    public Task<MonthlyBillingPreview> PreviewBillingAsync(string actor, Guid academy, DateOnly? date, CancellationToken token) =>
        WithTenantAccessAsync(actor, academy, ManageCharges, false, db => CalculateBillingPreviewAsync(db, date, token, checkLines: true), token);

    private static async Task<MonthlyBillingPreview> CalculateBillingPreviewAsync(BusinessDb db, DateOnly? date,
        CancellationToken token, bool checkLines = false)
    {
        var (monthStart, monthEnd) = MonthRange(date ?? DateOnly.FromDateTime(await AcademyLocalTimeAsync(db, token)));
        var currency = await BillingCurrencyAsync(db, token);
        var candidates = await (
            from participant in db.Set<SessionParticipant>()
            join session in db.Set<ClassSession>() on participant.ClassSessionId equals session.Id
            join student in db.Set<Student>() on participant.StudentId equals student.Id
            join service in db.Set<TeachingService>() on session.TeachingServiceId equals service.Id
            where participant.IsActive && participant.EnrollmentId != null && session.IsBillable && session.Status == ClassSessionStatus.Scheduled &&
                session.OriginDate >= monthStart && session.OriginDate < monthEnd
            orderby student.LastName, student.FirstName, student.Id, session.OriginDate, session.StartsAt, session.Id
            select new
            {
                StudentId = student.Id, Student = student.FirstName + " " + student.LastName,
                EnrollmentId = participant.EnrollmentId!.Value, SessionId = session.Id, session.ClassGroupId, session.OriginDate, session.StartsAt, session.EndsAt,
                session.TeachingServiceId, Service = service.Name, Group = session.Group.Name
            }).ToListAsync(token);
        var serviceIds = candidates.Select(x => x.TeachingServiceId).Distinct().ToArray();
        var enrollmentIds = candidates.Select(x => x.EnrollmentId).Distinct().ToArray();
        var serviceRates = (await db.Set<HourlyRate>().Where(x => !x.IsArchived && serviceIds.Contains(x.TeachingServiceId) &&
            x.ValidFrom < monthEnd && (x.ValidTo == null || x.ValidTo > monthStart)).ToListAsync(token))
            .ToLookup(x => x.TeachingServiceId);
        var enrollmentRates = (await db.Set<EnrollmentRateOverride>().Where(x => enrollmentIds.Contains(x.EnrollmentId) &&
            x.ValidFrom < monthEnd && (x.ValidTo == null || x.ValidTo > monthStart)).ToListAsync(token))
            .ToLookup(x => x.EnrollmentId);

        var students = new List<StudentMonthlyPreview>();
        foreach (var group in candidates.GroupBy(x => new { x.StudentId, x.Student }))
        {
            var lines = new List<MonthlyPreviewLine>();
            foreach (var entry in group)
            {
                var elapsed = entry.EndsAt - entry.StartsAt;
                if (elapsed.Ticks <= 0 || elapsed.Ticks % TimeSpan.TicksPerMinute != 0)
                {
                    lines.Add(new(entry.OriginDate, entry.Group, entry.Service, null, null, null, PreviewRateSource.InvalidDuration,
                        entry.SessionId, entry.EnrollmentId, entry.ClassGroupId, entry.TeachingServiceId));
                    continue;
                }
                var minutes = checked((int)(elapsed.Ticks / TimeSpan.TicksPerMinute));
                var custom = enrollmentRates[entry.EnrollmentId].Where(x =>
                    x.ValidFrom <= entry.OriginDate && (x.ValidTo == null || entry.OriginDate < x.ValidTo))
                    .Select(x => x.PricePerHour).Take(2).ToList();
                var rates = custom.Count > 0 ? custom : serviceRates[entry.TeachingServiceId].Where(x =>
                    x.ValidFrom <= entry.OriginDate && (x.ValidTo == null || entry.OriginDate < x.ValidTo))
                    .Select(x => x.PricePerHour).Take(2).ToList();
                var source = rates.Count switch
                {
                    0 => PreviewRateSource.Missing,
                    1 when custom.Count == 1 => PreviewRateSource.Enrollment,
                    1 => PreviewRateSource.Service,
                    _ => PreviewRateSource.Overlapping
                };
                decimal? price = rates.Count == 1 ? rates[0] : null;
                lines.Add(new(entry.OriginDate, entry.Group, entry.Service, minutes, price,
                    price is decimal hourly ? ChargePreview.Calculate(minutes, hourly) : null, source,
                    entry.SessionId, entry.EnrollmentId, entry.ClassGroupId, entry.TeachingServiceId));
            }
            var total = lines.All(x => x.Amount.HasValue) ? lines.Sum(x => x.Amount) : null;
            students.Add(new(group.Key.StudentId, group.Key.Student, lines, total));
        }
        var draftQuery = db.Set<MonthlyCharge>()
            .Where(x => x.Year == monthStart.Year && x.Month == monthStart.Month && x.Status == MonthlyChargeStatus.Draft)
            .OrderBy(x => x.Student.LastName).ThenBy(x => x.Student.FirstName).ThenBy(x => x.Id);
        List<SavedMonthlyDraft> drafts;
        if (checkLines)
        {
            var current = students.ToDictionary(x => x.StudentId);
            var saved = await draftQuery.AsNoTracking()
                .Select(x => new
                {
                    x.Id, x.StudentId, Name = x.Student.FirstName + " " + x.Student.LastName,
                    x.RequiresReview, Version = EF.Property<uint>(x, "Version"), Lines = x.Lines.ToList()
                }).ToListAsync(token);
            drafts = saved.Select(x => new SavedMonthlyDraft(x.StudentId, x.Name, x.RequiresReview,
                x.RequiresReview ? null : x.Lines.Sum(l => l.Amount), x.Id, x.Version)
            {
                Outdated = !current.TryGetValue(x.StudentId, out var calculated) || !MatchesDraft(x.Lines, calculated)
            }).ToList();
        }
        else
        {
            drafts = await draftQuery.Select(x => new SavedMonthlyDraft(x.StudentId, x.Student.FirstName + " " + x.Student.LastName,
                x.RequiresReview, x.RequiresReview ? null : x.Lines.Sum(l => (decimal?)l.Amount), x.Id,
                EF.Property<uint>(x, "Version"))).ToListAsync(token);
        }
        var issued = await db.Set<MonthlyCharge>()
            .Where(x => x.Year == monthStart.Year && x.Month == monthStart.Month && x.Status == MonthlyChargeStatus.Issued)
            .OrderBy(x => x.Student.LastName).ThenBy(x => x.Student.FirstName).ThenBy(x => x.Id)
            .Select(x => new IssuedMonthlyCharge(x.Student.FirstName + " " + x.Student.LastName, x.IssueDate!.Value,
                x.DueDate!.Value, x.Lines.Where(l => l.SupplementalAt == null).Sum(l => l.Amount), x.Lines.OrderBy(l => l.SessionDate).ThenBy(l => l.Description)
                    .Select(l => new IssuedChargeLine(l.SessionDate, l.Description, l.BillableMinutes, l.HourlyRate, l.Amount, l.SupplementalAt,
                        x.CancellationCorrections.Any(c => c.LineId == l.Id && c.Cancellation.RestoredAt == null)))
                    .ToList(), x.Id, x.Lines.Sum(l => l.Amount) + x.Adjustments.Sum(a => a.Amount)
                        - x.CancellationCorrections.Where(c => c.Kind == CancellationCorrectionKind.DebtAdjustment && c.Cancellation.RestoredAt == null).Sum(c => c.Amount)
                        + x.CancellationCorrections.Where(c => c.Kind == CancellationCorrectionKind.LinkedAdjustment && c.Cancellation.RestoredAt != null).Sum(c => c.Amount),
                    x.Lines.Where(l => l.SupplementalAt != null).Sum(l => l.Amount),
                    x.Payments.Where(p => p.Payment.Status == PaymentStatus.Posted).Sum(p => p.Amount),
                    x.Compensations.Where(a => a.ReversedAt == null).Sum(a => a.Amount)) { StudentId = x.StudentId }).ToListAsync(token);
        var today = DateOnly.FromDateTime(await AcademyLocalTimeAsync(db, token));
        var result = new MonthlyBillingPreview(monthStart, currency, students, drafts, issued, today);
        if (!checkLines) return result;

        // Avoid supplementary projections for months without any annulled calendar entry.
        if (issued.Count > 0 && await db.Set<CalendarException>().AnyAsync(c => c.IsCancelled &&
            c.StartDate < monthEnd && c.EndDate > monthStart, token))
        {
            var chargeEntities = await db.Set<MonthlyCharge>().AsNoTracking().Include(c => c.Lines)
                .Where(c => c.Year == monthStart.Year && c.Month == monthStart.Month && c.Status == MonthlyChargeStatus.Issued)
                .ToDictionaryAsync(c => c.StudentId, token);
            var calculatedStudents = students.ToDictionary(s => s.StudentId);
            for (var index = 0; index < issued.Count; index++)
            {
                var row = issued[index];
                if (!calculatedStudents.TryGetValue(row.StudentId, out var student)) continue;
                var extra = await EligibleSupplementalLinesAsync(db, chargeEntities[row.StudentId], student.Lines, token);
                issued[index] = row with { PendingClosureLines = extra.Count(l => l.ReopenedClosureId.HasValue) };
            }
        }
        var pending = await db.Set<CancellationCorrection>().CountAsync(c => c.Cancellation.RestoredAt == null &&
            (c.Kind == CancellationCorrectionKind.Review || (c.Kind == CancellationCorrectionKind.Compensation &&
                !c.Applications.Any(a => a.ReversedAt == null))), token);
        return result with { OpenCorrections = pending };
    }

    public Task<EnrollmentRateView> EnrollmentRatesAsync(string actor, Guid academy, Guid enrollmentId, CancellationToken token) =>
        WithTenantAccessAsync(actor, academy, ManageCharges, false, async db =>
        {
            var enrollment = await db.Set<Enrollment>().Where(x => x.Id == enrollmentId)
                .Select(x => new
                {
                    Student = x.Student.FirstName + " " + x.Student.LastName, Group = x.Group.Name,
                    x.StartDate, x.EndDate, x.IsCancelled
                }).SingleOrDefaultAsync(token) ?? throw new UnauthorizedAccessException();
            var rates = await db.Set<EnrollmentRateOverride>().Where(x => x.EnrollmentId == enrollmentId)
                .OrderByDescending(x => x.ValidFrom)
                .Select(x => new EnrollmentRateRow(x.PricePerHour, x.ValidFrom, x.ValidTo, x.Reason)).ToListAsync(token);
            return new EnrollmentRateView(enrollment.Student, enrollment.Group, await BillingCurrencyAsync(db, token),
                enrollment.StartDate, enrollment.EndDate, enrollment.IsCancelled, rates);
        }, token);

    public Task<bool> AddEnrollmentRateAsync(string actor, Guid academy, Guid enrollmentId, decimal price,
        DateOnly from, DateOnly? to, string reason, CancellationToken token) =>
        WithTenantAccessAsync(actor, academy, ManageCharges, true, async db =>
        {
            reason = reason.Trim();
            if (price < 0 || price > 99999999.9999m || decimal.Round(price, 4) != price || to <= from ||
                reason.Length is < 1 or > 200)
                throw new ArgumentException("Invalid enrollment rate.");
            var enrollment = await db.Set<Enrollment>().SingleOrDefaultAsync(x => x.Id == enrollmentId, token)
                ?? throw new UnauthorizedAccessException();
            if (enrollment.IsCancelled || from < enrollment.StartDate ||
                (enrollment.EndDate is DateOnly end && (to == null || to > end)))
                throw new ArgumentException("The rate must stay within the enrollment.");

            var overlaps = await db.Set<EnrollmentRateOverride>().Where(x => x.EnrollmentId == enrollmentId &&
                (x.ValidTo == null || x.ValidTo > from) && (to == null || x.ValidFrom < to)).ToListAsync(token);
            if (overlaps.Count == 1 && overlaps[0].ValidFrom == from && overlaps[0].ValidTo == to &&
                overlaps[0].PricePerHour == price && overlaps[0].Reason == reason) return false;
            if (overlaps.Count == 1 && overlaps[0].ValidTo == null && overlaps[0].ValidFrom < from)
                overlaps[0].ValidTo = from;
            else if (overlaps.Count > 0)
                throw new ArgumentException("Overlapping enrollment rate.");
            db.Add(new EnrollmentRateOverride
            {
                AcademyId = academy, ClassGroupId = enrollment.ClassGroupId, EnrollmentId = enrollmentId,
                PricePerHour = price, ValidFrom = from, ValidTo = to, Reason = reason
            });
            await AddGroupAuditAsync(db, actor, enrollmentId, "enrollment.rate_added", token);
            await db.SaveChangesAsync(token);
            return true;
        }, token);

    private static Task<string> BillingCurrencyAsync(BusinessDb db, CancellationToken token) =>
        db.Set<Organization>().Where(x => x.Id == db.TenantId).Select(x => x.Currency).SingleAsync(token);
}
