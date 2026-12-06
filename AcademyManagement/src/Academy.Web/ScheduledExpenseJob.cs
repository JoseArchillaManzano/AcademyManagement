using Academy.Infrastructure.Persistence;
using Hangfire;
using Hangfire.Storage;
using Microsoft.AspNetCore.Identity;

namespace Academy.Web;

public sealed class ScheduledExpenseJob(SessionAutomationOptions settings, JobStorage storage, AcademyStore store,
    UserManager<ApplicationUser> users, ILogger<ScheduledExpenseJob> logger)
{
    internal const string Prefix = "academy-expenses-";

    [AutomaticRetry(Attempts = 2)]
    public async Task RunAsync(Guid academyId, CancellationToken token)
    {
        var academy = settings.Academies.SingleOrDefault(x => x.AcademyId == academyId);
        if (!settings.Enabled || academy?.ExpensesEnabled != true) return;
        var owner = await users.FindByEmailAsync(academy.OwnerEmail.Trim())
            ?? throw new InvalidOperationException("The configured expense owner account was not found.");
        using var connection = storage.GetConnection();
        using var executionLock = connection.AcquireDistributedLock($"academy:expenses:{academyId:N}", TimeSpan.FromMinutes(1));
        var result = await store.GenerateDueExpensesReportAsync(owner.Id, academyId, token);
        logger.LogInformation("Recurring expense run for academy {AcademyId}: {Generated} expenses generated, {ClosedMonths} closed months skipped",
            academyId, result.Added, result.ClosedMonths.Count);
    }
}
