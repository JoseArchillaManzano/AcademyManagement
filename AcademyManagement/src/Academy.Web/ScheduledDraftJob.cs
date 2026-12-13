using System.Globalization;
using Academy.Infrastructure.Persistence;
using Hangfire;
using Hangfire.Storage;
using Microsoft.AspNetCore.Identity;

namespace Academy.Web;

public sealed class ScheduledDraftJob(SessionAutomationOptions settings, JobStorage storage, AcademyStore store,
    UserManager<ApplicationUser> users, ILogger<ScheduledDraftJob> logger)
{
    internal const string Prefix = "academy-drafts-";

    [AutomaticRetry(Attempts = 2)]
    public async Task RunAsync(Guid academyId, CancellationToken token)
    {
        var academy = settings.Academies.SingleOrDefault(x => x.AcademyId == academyId);
        if (!settings.Enabled || academy?.DraftDay is not int day) return;

        var owner = await users.FindByEmailAsync(academy.OwnerEmail.Trim());
        if (owner is null) throw new InvalidOperationException("The configured draft owner account was not found.");

        var checkpoint = $"academy:drafts:{academyId:N}";
        using var connection = storage.GetConnection();
        using var executionLock = connection.AcquireDistributedLock(checkpoint, TimeSpan.FromMinutes(1));

        var today = await store.DraftLocalDateAsync(owner.Id, academyId, token);
        var current = new DateOnly(today.Year, today.Month, 1);
        var state = connection.GetAllEntriesFromHash(checkpoint);
        var next = current;
        if (state is null || !state.TryGetValue("nextMonth", out var value))
        {
            SaveNextMonth(connection, checkpoint, current);
        }
        else if (!DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out next))
        {
            throw new InvalidOperationException("The saved monthly draft checkpoint is invalid.");
        }

        for (var month = next; month.AddDays(day - 1) <= today; month = month.AddMonths(1))
        {
            token.ThrowIfCancellationRequested();
            try
            {
                var result = await store.GenerateMonthlyDraftsAsync(owner.Id, academyId, month, token, automatic: true);
                logger.LogInformation("Monthly draft run for academy {AcademyId}, month {Month}: {Ready} ready, {RequiresReview} require review",
                    academyId, month, result.Ready, result.RequiresReview);
            }
            catch (FinancialPeriodClosedException ex) when (ex.Month == month)
            {
                logger.LogInformation("Skipped drafts for closed month {Month} in academy {AcademyId}", month, academyId);
            }
            catch (AcademyStore.AgendaManualReviewException)
            {
                logger.LogInformation("Skipped automatic drafts for reopened month {Month} in academy {AcademyId}", month, academyId);
            }
            catch (AcademyStore.AgendaIssuedChargeException)
            {
                logger.LogWarning("Drafts for month {Month} in academy {AcademyId} require review of issued charges", month, academyId);
                throw;
            }
            SaveNextMonth(connection, checkpoint, month.AddMonths(1));
        }
    }

    private static void SaveNextMonth(IStorageConnection connection, string checkpoint, DateOnly month)
    {
        using var transaction = connection.CreateWriteTransaction();
        transaction.SetRangeInHash(checkpoint,
            [new KeyValuePair<string, string>("nextMonth", month.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))]);
        transaction.Commit();
    }
}
