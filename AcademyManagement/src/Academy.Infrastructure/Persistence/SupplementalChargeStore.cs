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

            var occurredAt = db.Clock.GetUtcNow();
            var newLines = current.Lines.Select(line => new ChargeLine
            {
                AcademyId = academy, MonthlyChargeId = charge.Id, ClassGroupId = line.GroupId,
                EnrollmentId = line.EnrollmentId, ClassSessionId = line.SessionId, SessionDate = line.Date, TeachingServiceId = line.ServiceId,
                BillableMinutes = line.Minutes!.Value, HourlyRate = line.HourlyRate!.Value, Amount = line.Amount!.Value,
                Description = LineDescription(line), SupplementalAt = occurredAt
            }).ToArray();
            db.AddRange(newLines);
            var reopenedLines = current.Lines.Select((line, index) => (line.ReopenedClosureId, LineId: newLines[index].Id))
                .Where(l => l.ReopenedClosureId.HasValue).ToList();
            if (reopenedLines.Count > 0)
            {
                var profile = await db.Profiles.Select(p => p.Id).SingleAsync(token);
                foreach (var line in reopenedLines)
                    // Explicit, immutable link between the new charge line and the reviewed closure, without a schema change.
                    db.Audit.Add(new AuditEntry { AcademyId = academy, ProfileId = profile, ActorId = actor,
                        Action = "calendar_exception.supplement_line", SubjectId = $"{line.ReopenedClosureId!.Value:D}:{line.LineId:D}" });
                foreach (var closure in reopenedLines.Select(l => l.ReopenedClosureId!.Value).Distinct())
                    await AddGroupAuditAsync(db, actor, closure, "calendar_exception.supplement_added", token);
            }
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
        var lateEnrollments = candidates.Where(line => registrations.TryGetValue(line.EnrollmentId, out var registeredAt) &&
            starts[line.SessionId] >= registeredAt.UtcDateTime &&
            (charge.IssuedAt is DateTimeOffset issuedAt ? registeredAt > issuedAt
                : DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(registeredAt, zone).DateTime) >= charge.IssueDate!.Value)).ToHashSet();
        var reopened = await ReopenedClosureLinesAsync(db, charge, candidates.Where(l => !lateEnrollments.Contains(l)).ToList(),
            registrations, token);
        // Keep the original calculation ordering; the existing issue operation compares exact reviewed lines.
        return candidates.Where(l => lateEnrollments.Contains(l) || reopened.ContainsKey(l.SessionId))
            .Select(l => reopened.TryGetValue(l.SessionId, out var closure) && !lateEnrollments.Contains(l)
                ? l with { ReopenedClosureId = closure } : l).ToList();
    }

    // No blanket "missing line" charge. Require the issued instant to fall within the audited lifetime
    // of an annulled closure, an enrolment already registered then, and an actual currently billable session.
    // The annulment must have occurred before the class began. Legacy records without enough evidence
    // stay outside this flow; do not infer a past class was held simply from an annulled calendar entry.
    private static async Task<Dictionary<Guid, Guid>> ReopenedClosureLinesAsync(BusinessDb db, MonthlyCharge charge,
        List<MonthlyPreviewLine> candidates, Dictionary<Guid, DateTimeOffset> registrations, CancellationToken token)
    {
        if (charge.IssuedAt is not DateTimeOffset issued || candidates.Count == 0) return [];
        candidates = candidates.Where(l => registrations.TryGetValue(l.EnrollmentId, out var registered) && registered <= issued).ToList();
        if (candidates.Count == 0) return [];
        var from = candidates.Min(l => l.Date);
        var through = candidates.Max(l => l.Date);
        var closures = await db.Set<CalendarException>().AsNoTracking().Where(c => c.StartDate <= through && c.EndDate > from)
            .OrderBy(c => c.Id).ToListAsync(token);
        if (!closures.Any(c => c.IsCancelled)) return [];
        var closureKeys = closures.Where(c => c.IsCancelled).Select(c => c.Id.ToString()).ToArray();
        var lifecycle = await db.Audit.Where(a => a.SubjectId != null && closureKeys.Contains(a.SubjectId) &&
            (a.Action == "calendar_exception.created" || a.Action == "calendar_exception.cancelled"))
            .Select(a => new { a.SubjectId, a.Action, a.OccurredAt }).ToListAsync(token);
        var windows = closures.Where(c => c.IsCancelled).Select(c => new
        {
            Closure = c,
            Created = lifecycle.Where(a => a.SubjectId == c.Id.ToString() && a.Action == "calendar_exception.created")
                .Select(a => (DateTimeOffset?)a.OccurredAt).Min(),
            Annulled = lifecycle.Where(a => a.SubjectId == c.Id.ToString() && a.Action == "calendar_exception.cancelled")
                .Select(a => (DateTimeOffset?)a.OccurredAt).Min()
        }).Where(x => x.Created.HasValue && x.Annulled.HasValue && x.Created.Value <= issued &&
            issued <= x.Annulled.Value && x.Created.Value <= x.Annulled.Value).ToList();
        if (windows.Count == 0) return [];

        var ids = candidates.Select(l => l.SessionId).Distinct().ToArray();
        var sessions = await db.Set<ClassSession>().AsNoTracking().Where(s => ids.Contains(s.Id) &&
            s.Status == ClassSessionStatus.Scheduled && s.IsBillable && s.CancelledAt == null)
            .Select(s => new { s.Id, s.StartsAt, s.ClassScheduleId }).ToDictionaryAsync(s => s.Id, token);
        var subjectKeys = sessions.Values.Select(s => s.ClassScheduleId.ToString())
            .Concat(candidates.Select(l => l.EnrollmentId.ToString())).Distinct().ToArray();
        // Do not attribute a new or altered schedule/enrolment to an older holiday.
        var laterChanges = (await db.Audit.Where(a => a.SubjectId != null && subjectKeys.Contains(a.SubjectId) &&
            a.OccurredAt > issued && (a.Action == "class_schedule.created" || a.Action == "class_schedule.replacement_created" ||
                a.Action == "class_schedule.updated" || a.Action == "class_schedule.superseded" ||
                a.Action == "enrollment.schedule_changed" || a.Action == "enrollment.ended" || a.Action == "enrollment.cancelled"))
            .Select(a => a.SubjectId!).ToListAsync(token)).ToHashSet();
        var result = new Dictionary<Guid, Guid>();
        foreach (var line in candidates)
        {
            if (!sessions.TryGetValue(line.SessionId, out var session) || session.StartsAt <= issued.UtcDateTime ||
                laterChanges.Contains(session.ClassScheduleId.ToString()) || laterChanges.Contains(line.EnrollmentId.ToString()) ||
                closures.Any(c => !c.IsCancelled && c.StartDate <= line.Date && line.Date < c.EndDate)) continue;
            var reopening = windows.Where(x => x.Closure.StartDate <= line.Date && line.Date < x.Closure.EndDate &&
                x.Annulled!.Value.UtcDateTime < session.StartsAt)
                .OrderByDescending(x => x.Annulled).ThenBy(x => x.Closure.Id).FirstOrDefault();
            if (reopening is not null) result[line.SessionId] = reopening.Closure.Id;
        }
        return result;
    }

    private static string LineDescription(MonthlyPreviewLine line)
    {
        var description = $"{line.Group} · {line.Service}";
        if (!line.ReopenedClosureId.HasValue) return description;
        const string suffix = " · Clase reincorporada tras cierre";
        // ChargeLine.Description is limited to 250 characters. The original IDs and exact
        // closure linkage are preserved regardless of the display description's length.
        var length = Math.Min(description.Length, 250 - suffix.Length);
        if (length > 0 && char.IsHighSurrogate(description[length - 1])) length--;
        return description[..length] + suffix;
    }
}
