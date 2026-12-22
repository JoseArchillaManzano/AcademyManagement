using System.Diagnostics;
using Academy.Infrastructure.Persistence;
using Academy.Testing;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit;

namespace Academy.EndToEndTests;

public sealed class HangfireRecoveryTests
{
    [Fact]
    public async Task RestartRecoversMissedSessionsDraftsAndRecurringExpenses()
    {
        await using var postgres = new PostgresFixture();
        await postgres.StartAsync();
        const string email = "automation@example.invalid";
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDbContextFactory<DirectoryDb>(options => options.UseNpgsql(postgres.ConnectionString));
        services.AddIdentityCore<ApplicationUser>().AddEntityFrameworkStores<DirectoryDb>();
        services.AddScoped<Provisioning>();
        services.AddScoped<AcademyStore>();
        await using var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        var directory = scope.ServiceProvider.GetRequiredService<DirectoryDb>();
        await directory.Database.MigrateAsync();
        await using (var schema = AcademyStore.ForTenant(directory, Guid.Empty))
            await schema.Database.MigrateAsync();
        await scope.ServiceProvider.GetRequiredService<Provisioning>().BootstrapAsync(
            "jobs", "Academia sintética", email, Guid.NewGuid().ToString("N") + "aA!", default);
        var academy = await directory.Organizations.SingleAsync();
        var actor = (await directory.Users.SingleAsync()).Id;

        var today = TimeZoneInfo.ConvertTimeBySystemTimeZoneId(DateTime.UtcNow, academy.TimeZone);
        var current = new DateOnly(today.Year, today.Month, 1);
        var missed = current.AddMonths(-1);
        var next = current.AddMonths(1);
        await using var storage = new NpgsqlConnection(postgres.ConnectionString);
        await storage.OpenAsync();

        await RunUntilCompleteAsync(postgres.ConnectionString, academy.Id, email, storage, current, next);

        var store = scope.ServiceProvider.GetRequiredService<AcademyStore>();
        var closedMonth = missed.AddMonths(-1);
        var closeReview = await store.FinancialPeriodAsync(actor, academy.Id, closedMonth, default);
        await store.CloseFinancialPeriodAsync(actor, academy.Id, closedMonth, closeReview.Version, Guid.NewGuid(), "Cierre sintético", default);

        // Replay a closed month before continuing with obligations in the open months.
        await using (var rewind = new NpgsqlCommand("""
            UPDATE hangfire.hash SET value = @closedMonth
            WHERE (key = @sessions AND field = 'month') OR (key = @drafts AND field = 'nextMonth')
            """, storage))
        {
            rewind.Parameters.AddWithValue("closedMonth", $"{closedMonth:yyyy-MM-dd}");
            rewind.Parameters.AddWithValue("sessions", $"academy:sessions:{academy.Id:N}");
            rewind.Parameters.AddWithValue("drafts", $"academy:drafts:{academy.Id:N}");
            Assert.Equal(2, await rewind.ExecuteNonQueryAsync());
        }

        var category = await store.SaveExpenseCategoryAsync(actor, academy.Id, null, null, "Alquiler", true, default);
        await store.AddRecurringExpenseAsync(actor, academy.Id, Guid.NewGuid(), new(category, "Alquiler mensual", 200m, 1, missed), default);
        Assert.Empty((await store.ExpensesAsync(actor, academy.Id, missed, current, category, ExpenseDateBasis.Accrual, default)).Rows);
        var service = await store.AddServiceAsync(actor, academy.Id, "Servicio sintético", "", default);
        await store.AddServiceRateAsync(actor, academy.Id, service, 12m, missed, null, default);
        var group = await store.AddGroupAsync(actor, academy.Id, "Grupo sintético", service, [], [], default);
        var teacher = await store.CreateTeacherAsync(actor, academy.Id, "Docente sintético", "", "", true, "", null, default);
        var slot = await store.AddScheduleAsync(actor, academy.Id,
            new ScheduleInput(group, teacher, null, missed.DayOfWeek, new(12, 0), new(13, 0), 5, missed, missed.AddDays(1)), default);
        await store.RegisterStudentAsync(actor, academy.Id, "Alumno", "sintético", missed, "", default);
        var student = Assert.Single(await store.StudentsAsync(actor, academy.Id, "", default));
        await store.RegisterEnrollmentAsync(actor, academy.Id, student.Id, group, missed, missed.AddDays(1), [slot], default);
        Assert.Empty((await store.SessionsAsync(actor, academy.Id, missed, default)).Sessions);
        Assert.Empty((await store.PreviewBillingAsync(actor, academy.Id, missed, default)).Drafts);

        var future = next.AddDays(1);
        await store.AddScheduleAsync(actor, academy.Id,
            new ScheduleInput(group, teacher, null, future.DayOfWeek, new(12, 0), new(13, 0), 5, future, future.AddDays(1)), default);
        Assert.Single(await store.AgendaUpdatesAsync(actor, academy.Id, default));
        await RunUntilCompleteAsync(postgres.ConnectionString, academy.Id, email, storage, current, next, expectedExpenses: 2);
        Assert.Empty(await store.AgendaUpdatesAsync(actor, academy.Id, default));
        Assert.Single((await store.SessionsAsync(actor, academy.Id, future, default)).Sessions);
        var expenses = await store.ExpensesAsync(actor, academy.Id, missed, current, category, ExpenseDateBasis.Accrual, default);
        Assert.Equal(new[] { missed, current }, expenses.Rows.Select(e => e.AccrualDate).Order());
        Assert.All(expenses.Rows, expense => Assert.False(expense.IsPaid));
        Assert.Equal(0, await store.GenerateDueExpensesAsync(actor, academy.Id, default));

        var previousClose = await store.FinancialPeriodAsync(actor, academy.Id, closedMonth, default);
        Assert.True(previousClose.IsClosed);
        Assert.Single(previousClose.History);
        Assert.Empty((await store.PreviewBillingAsync(actor, academy.Id, closedMonth, default)).Drafts);

        var session = Assert.Single((await store.SessionsAsync(actor, academy.Id, missed, default)).Sessions);
        Assert.Equal(1, session.Participants);
        var preview = await store.PreviewBillingAsync(actor, academy.Id, missed, default);
        Assert.Equal(12m, Assert.Single(preview.Drafts).Total);
        Assert.Empty(preview.Issued);
    }

    private static async Task RunUntilCompleteAsync(string connectionString, Guid academy, string email,
        NpgsqlConnection storage, DateOnly current, DateOnly next, int expectedExpenses = 0)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "AcademyManagement.sln")))
            directory = directory.Parent;
        var web = Path.Combine(directory!.FullName, "src", "Academy.Web");
        var configuration = new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name;
        var info = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = web, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true
        };
        info.ArgumentList.Add(Environment.GetEnvironmentVariable("ACADEMY_TEST_WEB_DLL")
            ?? Path.Combine(web, "bin", configuration, "net10.0", "Academy.Web.dll"));
        info.ArgumentList.Add("--urls");
        info.ArgumentList.Add("http://127.0.0.1:0");
        info.Environment["ASPNETCORE_ENVIRONMENT"] = "Development";
        info.Environment["ConnectionStrings__Academy"] = connectionString;
        info.Environment["SessionAutomation__Enabled"] = "true";
        info.Environment["SessionAutomation__Academies__0__AcademyId"] = academy.ToString();
        info.Environment["SessionAutomation__Academies__0__OwnerEmail"] = email;
        info.Environment["SessionAutomation__Academies__0__DraftDay"] = "1";
        info.Environment["SessionAutomation__Academies__0__ExpensesEnabled"] = "true";

        using var server = Process.Start(info)!;
        var output = server.StandardOutput.ReadToEndAsync();
        var errors = server.StandardError.ReadToEndAsync();
        // Allow a Hangfire retry and the next storage poll after contention at startup.
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        var completed = false;
        try
        {
            await using var schema = new NpgsqlCommand("SELECT to_regclass('hangfire.hash')::text", storage);
            await using var progress = new NpgsqlCommand("""
                SELECT count(*) FROM hangfire.hash
                WHERE (key = @sessions AND field = 'month' AND value = @current)
                   OR (key = @drafts AND field = 'nextMonth' AND value = @next)
                """, storage);
            progress.Parameters.AddWithValue("sessions", $"academy:sessions:{academy:N}");
            progress.Parameters.AddWithValue("drafts", $"academy:drafts:{academy:N}");
            progress.Parameters.AddWithValue("current", $"{current:yyyy-MM-dd}");
            progress.Parameters.AddWithValue("next", $"{next:yyyy-MM-dd}");
            await using var expenses = new NpgsqlCommand("""SELECT count(*) FROM "Expense" WHERE "AcademyId" = @academy""", storage);
            expenses.Parameters.AddWithValue("academy", academy);
            await using var agenda = new NpgsqlCommand("""SELECT count(*) FROM "AgendaReconciliation" WHERE "AcademyId" = @academy""", storage);
            agenda.Parameters.AddWithValue("academy", academy);
            while (!server.HasExited)
            {
                if (await schema.ExecuteScalarAsync(timeout.Token) is string &&
                    Equals(2L, await progress.ExecuteScalarAsync(timeout.Token)) &&
                    Equals((long)expectedExpenses, await expenses.ExecuteScalarAsync(timeout.Token)) &&
                    Equals(0L, await agenda.ExecuteScalarAsync(timeout.Token)))
                {
                    completed = true;
                    break;
                }
                await Task.Delay(TimeSpan.FromMilliseconds(250), timeout.Token);
            }
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested) { }
        finally
        {
            if (!server.HasExited) server.Kill(entireProcessTree: true);
            await server.WaitForExitAsync();
        }
        Assert.True(completed, (await output) + (await errors));
    }
}
