using Academy.Domain.Billing;
using Microsoft.EntityFrameworkCore;

namespace Academy.Infrastructure.Persistence;

public sealed record DraftForIssue(Guid Id, uint Version);
public sealed record MonthlyIssueResult(int Issued, int RequiresReview, int AlreadyIssued, DateOnly IssueDate, DateOnly DueDate);

public sealed partial class AcademyStore
{
    public Task<MonthlyIssueResult> IssueMonthlyDraftsAsync(string actor, Guid academy, DateOnly month, DateOnly dueDate,
        IReadOnlyCollection<DraftForIssue> reviewed, CancellationToken token) =>
        WithTenantAccessAsync(actor, academy, ManageCharges, true, async db =>
        {
            var (period, _) = MonthRange(month);
            var issuedAt = db.Clock.GetUtcNow();
            var zone = await SessionTimeZoneAsync(db, token);
            var issueDate = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(issuedAt, zone).DateTime);
            if (dueDate < issueDate) throw new ChargeDueDateException();

            var versions = reviewed.GroupBy(x => x.Id).ToDictionary(x => x.Key, x => x.First().Version);
            if (versions.Count == 0) return new MonthlyIssueResult(0, 0, 0, issueDate, dueDate);
            var ids = versions.Keys.ToArray();
            var drafts = await db.Set<MonthlyCharge>()
                .Where(x => x.Year == period.Year && x.Month == period.Month && ids.Contains(x.Id))
                .Include(x => x.Lines).OrderBy(x => x.Id).ToListAsync(token);
            var alreadyIssued = drafts.Count(x => x.Status == MonthlyChargeStatus.Issued);
            var eligible = drafts.Where(x => x.Status == MonthlyChargeStatus.Draft && !x.RequiresReview &&
                db.Entry(x).Property<uint>("Version").CurrentValue == versions[x.Id]).ToList();
            var requiresReview = ids.Length - alreadyIssued - eligible.Count;
            if (eligible.Count == 0) return new MonthlyIssueResult(0, requiresReview, alreadyIssued, issueDate, dueDate);

            await RequireOpenFinancialPeriodAsync(db, period, token);
            await SynchronizeSessionsCoreAsync(db, academy, period, false, actor, token);
            await SynchronizeSessionsCoreAsync(db, academy, period, true, actor, token);
            var preview = await CalculateBillingPreviewAsync(db, period, token);
            var current = preview.Students.ToDictionary(x => x.StudentId);
            var profileId = await db.Profiles.Select(x => x.Id).SingleAsync(token);
            var issued = 0;
            foreach (var draft in eligible)
            {
                // Reconciliation can refresh or remove a previously reviewed draft.
                // Never issue a new version that the owner has not reviewed.
                var entry = db.Entry(draft);
                if (entry.State == EntityState.Detached || draft.RequiresReview ||
                    entry.Property<uint>("Version").CurrentValue != versions[draft.Id])
                {
                    requiresReview++;
                    continue;
                }
                if (!current.TryGetValue(draft.StudentId, out var calculated) || !MatchesDraft(draft.Lines, calculated))
                {
                    draft.RequiresReview = true;
                    requiresReview++;
                    continue;
                }

                draft.Status = MonthlyChargeStatus.Issued;
                draft.IssueDate = issueDate;
                draft.IssuedAt = issuedAt;
                draft.DueDate = dueDate;
                db.Audit.Add(new()
                {
                    AcademyId = academy, ProfileId = profileId, ActorId = actor,
                    SubjectId = draft.Id.ToString(), Action = "monthly_charge.issued"
                });
                issued++;
            }

            if (db.ChangeTracker.HasChanges()) await db.SaveChangesAsync(token);
            return new MonthlyIssueResult(issued, requiresReview, alreadyIssued, issueDate, dueDate);
        }, token);

    private static bool MatchesDraft(IReadOnlyCollection<ChargeLine> lines, StudentMonthlyPreview calculated)
    {
        if (calculated.Total == null || lines.Count == 0 || lines.Count != calculated.Lines.Count) return false;
        var expected = calculated.Lines.ToDictionary(x => (x.EnrollmentId, x.SessionId));
        return lines.All(saved =>
            expected.TryGetValue((saved.EnrollmentId, saved.ClassSessionId), out var line) &&
            MatchesLine(saved, line, LineDescription(line)));
    }
}

public sealed class ChargeDueDateException() : ArgumentException("Due date must be on or after the issue date.");
