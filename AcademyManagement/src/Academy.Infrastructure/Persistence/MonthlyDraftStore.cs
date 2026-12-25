using Academy.Domain.Billing;
using Microsoft.EntityFrameworkCore;

namespace Academy.Infrastructure.Persistence;

public sealed partial class AcademyStore
{
    public Task<DateOnly> DraftLocalDateAsync(string actor, Guid academy, CancellationToken token) =>
        WithTenantAccessAsync(actor, academy, ManageCharges, false,
            async db => DateOnly.FromDateTime(await AcademyLocalTimeAsync(db, token)), token);

    public Task<DraftGeneration> GenerateMonthlyDraftsAsync(string actor, Guid academy, DateOnly month, CancellationToken token, bool automatic = false) =>
        WithTenantAccessAsync(actor, academy, ManageCharges, true, async db =>
        {
            if (automatic) await RequireAutomaticAgendaPeriodAsync(db, MonthRange(month).From, token, updateVersion: true);
            else await RequireOpenFinancialPeriodAsync(db, month, token);
            await SynchronizeSessionsCoreAsync(db, academy, month, false, actor, token);
            await SynchronizeSessionsCoreAsync(db, academy, month, true, actor, token, automatic: automatic);
            return await RefreshMonthlyDraftsAsync(db, academy, month, token);
        }, token);

    private static async Task<DraftGeneration> RefreshMonthlyDraftsAsync(BusinessDb db, Guid academy, DateOnly month,
        CancellationToken token, Guid[]? affectedStudents = null)
    {
        var preview = await CalculateBillingPreviewAsync(db, month, token);
        var existing = await db.Set<MonthlyCharge>().Where(x => x.Year == preview.Month.Year && x.Month == preview.Month.Month)
            .Where(x => affectedStudents == null || affectedStudents.Contains(x.StudentId))
            .Include(x => x.Lines).ToDictionaryAsync(x => x.StudentId, token);
        var expectedStudents = preview.Students.Select(x => x.StudentId).ToHashSet();
        var ready = 0;
        var requiresReview = 0;
        var removed = 0;
        foreach (var student in preview.Students)
        {
            if (!existing.TryGetValue(student.StudentId, out var draft))
            {
                if (affectedStudents is not null) continue;
                draft = new MonthlyCharge
                {
                    AcademyId = academy, StudentId = student.StudentId,
                    Year = preview.Month.Year, Month = preview.Month.Month, Status = MonthlyChargeStatus.Draft
                };
                db.Add(draft);
            }
            if (draft.Status != MonthlyChargeStatus.Draft) continue;

            draft.RequiresReview = student.Total == null;
            if (draft.RequiresReview) requiresReview++;
            else ready++;

            var validLines = student.Lines.Where(x => x.Amount.HasValue)
                .ToDictionary(x => (x.EnrollmentId, x.SessionId));
            var savedLines = draft.Lines.ToDictionary(x => (x.EnrollmentId, x.ClassSessionId));
            var obsoleteLines = savedLines.Where(x => !validLines.ContainsKey(x.Key)).Select(x => x.Value).ToList();
            var linesChanged = obsoleteLines.Count > 0;
            db.RemoveRange(obsoleteLines);
            foreach (var (key, line) in validLines)
            {
                var description = LineDescription(line);
                if (!savedLines.TryGetValue(key, out var saved))
                {
                    saved = new ChargeLine
                    {
                        AcademyId = academy, MonthlyChargeId = draft.Id, ClassGroupId = line.GroupId,
                        EnrollmentId = line.EnrollmentId, ClassSessionId = line.SessionId, Description = ""
                    };
                    db.Add(saved);
                    linesChanged = true;
                }
                linesChanged |= !MatchesLine(saved, line, description);
                saved.SessionDate = line.Date;
                saved.TeachingServiceId = line.ServiceId;
                saved.BillableMinutes = line.Minutes!.Value;
                saved.HourlyRate = line.HourlyRate!.Value;
                saved.Amount = line.Amount!.Value;
                saved.Description = description;
            }
            if (linesChanged && db.Entry(draft).State != EntityState.Added)
                db.Entry(draft).Property(x => x.RequiresReview).IsModified = true;
        }

        foreach (var obsolete in existing.Values.Where(x => x.Status == MonthlyChargeStatus.Draft &&
            !expectedStudents.Contains(x.StudentId)))
        {
            db.RemoveRange(obsolete.Lines);
            db.Remove(obsolete);
            removed++;
        }

        if (db.ChangeTracker.HasChanges()) await db.SaveChangesAsync(token);
        return new DraftGeneration(ready, requiresReview, removed);
    }

    private static bool MatchesLine(ChargeLine saved, MonthlyPreviewLine line, string description) =>
        saved.SessionDate == line.Date && saved.ClassGroupId == line.GroupId && saved.TeachingServiceId == line.ServiceId && saved.BillableMinutes == line.Minutes &&
        saved.HourlyRate == line.HourlyRate && saved.Amount == line.Amount && saved.Description == description;
}
