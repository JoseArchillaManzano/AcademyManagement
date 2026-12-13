using System.Globalization;
using System.Linq.Expressions;
using Academy.Infrastructure.Persistence;
using Hangfire;
using Hangfire.PostgreSql;
using Hangfire.Storage;
using Microsoft.AspNetCore.Identity;

namespace Academy.Web;

public sealed class SessionAutomationOptions
{
    public bool Enabled { get; set; }
    public List<ScheduledAcademy> Academies { get; set; } = [];
}

public sealed class ScheduledAcademy
{
    public Guid AcademyId { get; set; }
    public string OwnerEmail { get; set; } = "";
    public int? DraftDay { get; set; }
    public bool ExpensesEnabled { get; set; }
}

internal static class SessionAutomation
{
    internal static void AddSessionAutomation(this WebApplicationBuilder builder, string connection)
    {
        var settings = builder.Configuration.GetSection("SessionAutomation").Get<SessionAutomationOptions>() ?? new();
        if (!settings.Enabled) return;
        if (settings.Academies.Any(x => x.AcademyId == Guid.Empty || string.IsNullOrWhiteSpace(x.OwnerEmail)) ||
            settings.Academies.Select(x => x.AcademyId).Distinct().Count() != settings.Academies.Count)
            throw new InvalidOperationException("Configure a unique academy ID and owner email for each scheduled academy.");

        if (settings.Academies.Any(x => x.DraftDay is < 1 or > 28))
            throw new InvalidOperationException("DraftDay must be between 1 and 28.");

        builder.Services.AddSingleton(settings);
        builder.Services.AddHangfire(configuration => configuration
            .SetDataCompatibilityLevel(CompatibilityLevel.Version_180)
            .UseSimpleAssemblyNameTypeSerializer()
            .UseRecommendedSerializerSettings()
            .UsePostgreSqlStorage(options => options.UseNpgsqlConnection(connection),
                new PostgreSqlStorageOptions { SchemaName = "hangfire" }));
        builder.Services.AddScoped<ScheduledSessionJob>();
        builder.Services.AddScoped<ScheduledDraftJob>();
        builder.Services.AddScoped<ScheduledExpenseJob>();
        builder.Services.AddHostedService<SessionScheduleRegistration>();
        builder.Services.AddHangfireServer(options => options.Queues = [ScheduledSessionJob.Queue]);
    }
}

internal sealed class SessionScheduleRegistration(SessionAutomationOptions settings, JobStorage storage,
    IRecurringJobManager recurring, IBackgroundJobClient jobs) : IHostedService
{
    private const string Prefix = "academy-sessions-";
    private const string AgendaPrefix = "academy-agenda-";

    public Task StartAsync(CancellationToken cancellationToken)
    {
        var requested = new HashSet<string>();
        foreach (var academy in settings.Academies)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var id = academy.AcademyId;
            requested.Add(Register<ScheduledSessionJob>(Prefix, id, job => job.RunAsync(id, CancellationToken.None)));
            var agendaJob = AgendaPrefix + id.ToString("N");
            recurring.AddOrUpdate<ScheduledSessionJob>(agendaJob, ScheduledSessionJob.Queue,
                job => job.ReconcileAsync(id, CancellationToken.None), Cron.Minutely(),
                new RecurringJobOptions { TimeZone = TimeZoneInfo.Utc });
            requested.Add(agendaJob);
            jobs.Enqueue<ScheduledSessionJob>(ScheduledSessionJob.Queue, job => job.ReconcileAsync(id, CancellationToken.None));
            if (academy.ExpensesEnabled)
            {
                requested.Add(Register<ScheduledExpenseJob>(ScheduledExpenseJob.Prefix, id,
                    job => job.RunAsync(id, CancellationToken.None)));
            }
            if (academy.DraftDay.HasValue)
            {
                requested.Add(Register<ScheduledDraftJob>(ScheduledDraftJob.Prefix, id,
                    job => job.RunAsync(id, CancellationToken.None)));
            }
        }

        using var connection = storage.GetConnection();
        foreach (var old in connection.GetRecurringJobs().Where(x => IsManaged(x.Id) && !requested.Contains(x.Id)))
        {
            cancellationToken.ThrowIfCancellationRequested();
            recurring.RemoveIfExists(old.Id);
        }
        return Task.CompletedTask;
    }

    private string Register<TJob>(string prefix, Guid academy, Expression<Func<TJob, Task>> run)
    {
        var id = prefix + academy.ToString("N");
        recurring.AddOrUpdate(id, ScheduledSessionJob.Queue, run, Cron.Daily(2),
            new RecurringJobOptions { TimeZone = TimeZoneInfo.Utc });
        jobs.Enqueue(ScheduledSessionJob.Queue, run);
        return id;
    }

    private static bool IsManaged(string id) => id.StartsWith(Prefix, StringComparison.Ordinal)
        || id.StartsWith(AgendaPrefix, StringComparison.Ordinal)
        || id.StartsWith(ScheduledDraftJob.Prefix, StringComparison.Ordinal)
        || id.StartsWith(ScheduledExpenseJob.Prefix, StringComparison.Ordinal);

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}

public sealed class ScheduledSessionJob(SessionAutomationOptions settings, JobStorage storage, AcademyStore store,
    UserManager<ApplicationUser> users, ILogger<ScheduledSessionJob> logger)
{
    internal const string Queue = "session-maintenance";

    [AutomaticRetry(Attempts = 2)]
    public async Task RunAsync(Guid academyId, CancellationToken token)
    {
        var academy = settings.Academies.SingleOrDefault(x => x.AcademyId == academyId);
        if (!settings.Enabled || academy is null) return;

        var actor = await users.FindByEmailAsync(academy.OwnerEmail.Trim());
        if (actor is null) throw new InvalidOperationException("The configured schedule owner account was not found.");

        var checkpoint = $"academy:sessions:{academyId:N}";
        using var connection = storage.GetConnection();
        using var executionLock = connection.AcquireDistributedLock(checkpoint, TimeSpan.FromMinutes(1));
        var state = connection.GetAllEntriesFromHash(checkpoint);
        var lastRun = state is not null && state.TryGetValue("month", out var value) ? value : null;
        var from = DateOnly.TryParseExact(lastRun, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var saved)
            ? (DateOnly?)saved : null;

        var current = await store.CurrentSessionMonthAsync(actor.Id, academyId, token);
        var results = await store.CatchUpSessionsAsync(actor.Id, academyId, from, token, automatic: true);
        using var transaction = connection.CreateWriteTransaction();
        transaction.SetRangeInHash(checkpoint,
            [new KeyValuePair<string, string>("month", current.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))]);
        transaction.Commit();

        logger.LogInformation("Session maintenance completed for academy {AcademyId}: {Months} months, {Created} sessions created, {Updated} updated, {ClosedMonths} closed months skipped",
            academyId, results.Count, results.Sum(x => x.Changes.Sessions), results.Sum(x => x.Changes.Updated), results.Count(x => x.Closed));
    }

    [AutomaticRetry(Attempts = 2)]
    public async Task ReconcileAsync(Guid academyId, CancellationToken token)
    {
        var academy = settings.Academies.SingleOrDefault(x => x.AcademyId == academyId);
        if (!settings.Enabled || academy is null) return;
        var actor = await users.FindByEmailAsync(academy.OwnerEmail.Trim())
            ?? throw new InvalidOperationException("The configured schedule owner account was not found.");
        using var connection = storage.GetConnection();
        using var executionLock = connection.AcquireDistributedLock($"academy:sessions:{academyId:N}", TimeSpan.FromMinutes(1));
        await store.ProcessAgendaUpdatesAsync(actor.Id, academyId, token);
    }
}
