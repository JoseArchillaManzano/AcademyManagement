using Academy.Domain.Academic;
using Academy.Infrastructure.Persistence;
using Xunit;

namespace Academy.IntegrationTests;

public sealed class SchedulePlannerTests
{
    [Fact]
    public async Task MultiDayCreationRollsBackOnConflictAndEnforcesAcademyAccess()
    {
        await using var scenario = await OwnerDashboardTests.Scenario.CreateAsync();
        var store = scenario.Store;
        var owner = scenario.Owner;
        var academy = scenario.Academy;
        var template = new ScheduleInput(scenario.Group, scenario.Teacher, null, DayOfWeek.Wednesday,
            new(16, 0), new(17, 0), 6, scenario.Today.AddDays(14), null);
        var original = await store.AddScheduleAsync(owner, academy, template, default);

        var conflict = await Assert.ThrowsAsync<ScheduleConflictException>(() =>
            store.AddSchedulesAsync(owner, academy, template, [DayOfWeek.Monday, DayOfWeek.Wednesday], default));
        Assert.True(conflict.TeacherConflict);
        Assert.Equal(DayOfWeek.Wednesday, conflict.Day);
        Assert.Equal(original, Assert.Single((await store.SchedulesAsync(owner, academy, default)).Schedules).Id);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            store.AddSchedulesAsync(scenario.ForeignOwner, academy, template, [DayOfWeek.Monday], default));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            store.AddSchedulesAsync(scenario.ForeignOwner, scenario.ForeignAcademy, template, [DayOfWeek.Monday], default));
        Assert.Empty((await store.SchedulesAsync(scenario.ForeignOwner, scenario.ForeignAcademy, default)).Schedules);

        var created = await store.AddSchedulesAsync(owner, academy, template, [DayOfWeek.Thursday, DayOfWeek.Tuesday], default);
        var rows = (await store.SchedulesAsync(owner, academy, default)).Schedules;
        Assert.Equal(3, rows.Count);
        Assert.Equal(new[] { DayOfWeek.Tuesday, DayOfWeek.Thursday },
            created.Select(id => rows.Single(row => row.Id == id).Day));
        Assert.All(rows, row =>
        {
            Assert.Equal(template.Start, row.Start);
            Assert.Equal(template.End, row.End);
            Assert.Equal(template.From, row.From);
            Assert.Equal(template.Capacity, row.Capacity);
        });
    }

    [Fact]
    public async Task OccupancyUsesEffectiveEnrollmentLinksAndEnforcesAcademyAccess()
    {
        await using var scenario = await OwnerDashboardTests.Scenario.CreateAsync();
        var store = scenario.Store;
        var date = scenario.Today.AddDays(10);
        var end = date.AddDays(7);
        var slot = await store.AddScheduleAsync(scenario.Owner, scenario.Academy,
            new(scenario.Group, scenario.Teacher, null, date.DayOfWeek, new(16, 0), new(17, 0), 1, date, end.AddDays(7)), default);
        var student = new Academy.Domain.Students.Student(scenario.Academy, "Alumno", "Sintético", scenario.Today);
        await using (var data = scenario.Data())
        {
            data.Add(student);
            await data.SaveChangesAsync();
        }

        Task<ScheduleOccupancy?> At(DateOnly day) =>
            store.ScheduleOccupancyAsync(scenario.Owner, scenario.Academy, slot, day, default);

        Assert.Null(await At(date.AddDays(-1)));
        Assert.True((await At(date))!.CanEnroll);
        await store.RegisterEnrollmentAsync(scenario.Owner, scenario.Academy, student.Id, scenario.Group, date, end, [slot], default);
        var full = (await At(date))!;
        Assert.Equal(1, full.Capacity);
        Assert.Equal(student.Id, Assert.Single(full.Students).Id);
        Assert.False(full.CanEnroll);
        Assert.Empty((await At(end))!.Students);
        Assert.Null(await At(end.AddDays(7)));
        Assert.Null(await store.ScheduleOccupancyAsync(scenario.ForeignOwner, scenario.ForeignAcademy, slot, date, default));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            store.ScheduleOccupancyAsync(scenario.ForeignOwner, scenario.Academy, slot, date, default));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            store.ScheduleOccupancyAsync(scenario.TeacherActor, scenario.Academy, slot, date, default));
    }

    [Fact]
    public async Task AgendaWeekSpansMonthsAndClosureHistorySurvivesAnnulment()
    {
        await using var scenario = await OwnerDashboardTests.Scenario.CreateAsync();
        var store = scenario.Store;
        var next = scenario.Today.AddMonths(2);
        var boundary = new DateOnly(next.Year, next.Month, 1);
        while (boundary.DayOfWeek == DayOfWeek.Monday) boundary = boundary.AddMonths(1);
        var before = boundary.AddDays(-1);
        await scenario.AddSessionAsync(before);
        var affected = await scenario.AddSessionAsync(boundary);
        var closure = await store.AddCalendarClosureAsync(scenario.Owner, scenario.Academy, boundary,
            boundary, CalendarExceptionType.Holiday, "Festivo sintético", default);

        var week = await store.SessionsAsync(scenario.Owner, scenario.Academy, boundary, default, week: true);
        Assert.Equal(new[] { before, boundary }, week.Sessions.Select(row => row.Date));
        Assert.Single((await store.SessionsAsync(scenario.Owner, scenario.Academy, boundary, default)).Sessions);
        await store.ReconcileSessionsAsync(scenario.Owner, scenario.Academy, boundary, default);
        var closed = Assert.Single((await store.SessionsAsync(scenario.Owner, scenario.Academy, boundary, default)).Sessions);
        Assert.Equal(affected.Id, closed.Id);
        Assert.Equal(ClassSessionStatus.Cancelled, closed.Status);
        Assert.False(closed.Billable);
        Assert.Null(closed.TeacherPayable);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            store.CalendarClosuresAsync(scenario.ForeignOwner, scenario.Academy, before, boundary.AddDays(1), default));
        Assert.True(await store.CancelCalendarClosureAsync(scenario.Owner, scenario.Academy, closure, default));
        Assert.Empty(await store.CalendarClosuresAsync(scenario.Owner, scenario.Academy, before, boundary.AddDays(1), default));
        var history = await store.CalendarClosuresAsync(scenario.Owner, scenario.Academy, before, boundary.AddDays(1),
            default, includeCancelled: true);
        Assert.True(Assert.Single(history).Cancelled);
        await store.ReconcileSessionsAsync(scenario.Owner, scenario.Academy, boundary, default);
        var reopened = Assert.Single((await store.SessionsAsync(scenario.Owner, scenario.Academy, boundary, default)).Sessions);
        Assert.Equal(affected.Id, reopened.Id);
        Assert.Equal(ClassSessionStatus.Scheduled, reopened.Status);
    }

    [Fact]
    public async Task AgendaQueueCoalescesWritesAndReconcilesWithoutLosingConcurrentChanges()
    {
        await using var scenario = await OwnerDashboardTests.Scenario.CreateAsync();
        var store = scenario.Store;
        var next = scenario.Today.AddMonths(1);
        var day = new DateOnly(next.Year, next.Month, 2);

        Task<Guid> Add(DateOnly date) => store.AddScheduleAsync(scenario.Owner, scenario.Academy,
            new(scenario.Group, scenario.Teacher, null, date.DayOfWeek, new(16, 0), new(17, 0), 6, date, date.AddDays(1)), default);
        Task Process() => store.ProcessAgendaUpdatesAsync(scenario.Owner, scenario.Academy, default);
        Task<List<AgendaUpdate>> Read() => store.AgendaUpdatesAsync(scenario.Owner, scenario.Academy, default);

        await Add(day);
        await Add(day.AddDays(1));
        Assert.Null(Assert.Single(await Read()).Issue);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            store.ProcessAgendaUpdatesAsync(scenario.ForeignOwner, scenario.Academy, default));

        await Task.WhenAll(Process(), Add(day.AddDays(2)));
        await Process();
        await Process();
        Assert.Empty(await Read());
        Assert.Equal(3, (await store.SessionsAsync(scenario.Owner, scenario.Academy, day, default)).Sessions.Count);

        await Assert.ThrowsAsync<ScheduleConflictException>(() => Add(day));
        Assert.Empty(await Read());

        var horizon = scenario.Today.AddDays(60);
        await Add(new DateOnly(horizon.Year, horizon.Month, 1).AddMonths(1));
        Assert.Empty(await Read());
    }

    [Fact]
    public async Task AutomatedCatchUpLeavesReopenedHistoryForExplicitReview()
    {
        await using var scenario = await OwnerDashboardTests.Scenario.CreateAsync();
        var store = scenario.Store;
        var earlier = scenario.Today.AddMonths(-2);
        var day = new DateOnly(earlier.Year, earlier.Month, 2);
        var review = await store.FinancialPeriodAsync(scenario.Owner, scenario.Academy, day, default);
        await store.CloseFinancialPeriodAsync(scenario.Owner, scenario.Academy, day, review.Version, Guid.NewGuid(), "Cierre sintético", default);
        var closed = await store.FinancialPeriodAsync(scenario.Owner, scenario.Academy, day, default);
        await store.ReopenFinancialPeriodAsync(scenario.Owner, scenario.Academy, day, closed.Version, Guid.NewGuid(), "Revisión sintética", default);
        await store.AddScheduleAsync(scenario.Owner, scenario.Academy,
            new(scenario.Group, scenario.Teacher, null, day.DayOfWeek, new(16, 0), new(17, 0), 6, day, day.AddDays(1)), default);

        await store.CatchUpSessionsAsync(scenario.Owner, scenario.Academy, day, default, automatic: true);
        Assert.Empty((await store.SessionsAsync(scenario.Owner, scenario.Academy, day, default)).Sessions);
        var issue = Assert.Single(await store.AgendaUpdatesAsync(scenario.Owner, scenario.Academy, default));
        Assert.Equal("review", issue.Issue);
        await Assert.ThrowsAsync<AcademyStore.AgendaManualReviewException>(() =>
            store.GenerateMonthlyDraftsAsync(scenario.Owner, scenario.Academy, day, default, automatic: true));

        var checkpoint = await store.CurrentSessionMonthAsync(scenario.Owner, scenario.Academy, default);
        await store.CatchUpSessionsAsync(scenario.Owner, scenario.Academy, checkpoint, default, automatic: true);
        Assert.Equal("review", Assert.Single(await store.AgendaUpdatesAsync(scenario.Owner, scenario.Academy, default)).Issue);

        await store.GenerateSessionsAsync(scenario.Owner, scenario.Academy, day, default);
        Assert.Single((await store.SessionsAsync(scenario.Owner, scenario.Academy, day, default)).Sessions);
        Assert.Equal("historical-finance", Assert.Single(await store.AgendaUpdatesAsync(scenario.Owner, scenario.Academy, default)).Issue);
        Assert.False(await store.CompleteHistoricAgendaReviewAsync(scenario.Owner, scenario.Academy, day, default));
        Assert.False(await store.CompleteHistoricAgendaReviewAsync(scenario.Owner, scenario.Academy, day, default));

        await store.GenerateTeacherSettlementDraftsAsync(scenario.Owner, scenario.Academy, day, default);
        var settlement = Assert.Single((await store.TeacherSettlementsAsync(scenario.Owner, scenario.Academy, day, default)).Rows);
        var details = await store.TeacherSettlementAsync(scenario.Owner, scenario.Academy, settlement.Id, default);
        await store.ApproveTeacherSettlementAsync(scenario.Owner, scenario.Academy, settlement.Id, details.Version, Guid.NewGuid(), default);
        Assert.True(await store.CompleteHistoricAgendaReviewAsync(scenario.Owner, scenario.Academy, day, default));
        Assert.Empty(await store.AgendaUpdatesAsync(scenario.Owner, scenario.Academy, default));
    }

    [Fact]
    public async Task AutomatedReconciliationReportsClosuresThatAffectIssuedCharges()
    {
        await using var scenario = await OwnerDashboardTests.Scenario.CreateAsync();
        var store = scenario.Store;
        var next = scenario.Today.AddMonths(1);
        var day = new DateOnly(next.Year, next.Month, 2);
        var student = new Academy.Domain.Students.Student(scenario.Academy, "Alumno", "Sintético", scenario.Today);
        await using (var data = scenario.Data())
        {
            data.Add(student);
            await data.SaveChangesAsync();
        }
        var slot = await store.AddScheduleAsync(scenario.Owner, scenario.Academy,
            new(scenario.Group, scenario.Teacher, null, day.DayOfWeek, new(16, 0), new(17, 0), 6, day, day.AddDays(1)), default);
        await store.AddServiceRateAsync(scenario.Owner, scenario.Academy, scenario.Service, 12m, day, null, default);
        await store.RegisterEnrollmentAsync(scenario.Owner, scenario.Academy, student.Id, scenario.Group, day, day.AddDays(1), [slot], default);
        await store.GenerateMonthlyDraftsAsync(scenario.Owner, scenario.Academy, day, default);
        var draft = Assert.Single((await store.PreviewBillingAsync(scenario.Owner, scenario.Academy, day, default)).Drafts);
        var issue = await store.IssueMonthlyDraftsAsync(scenario.Owner, scenario.Academy, day, day,
            [new(draft.Id, draft.Version)], default);
        Assert.Equal(1, issue.Issued);
        var closure = await store.AddCalendarClosureAsync(scenario.Owner, scenario.Academy, day, day,
            CalendarExceptionType.Holiday, "Festivo sintético", default);

        await store.ProcessAgendaUpdatesAsync(scenario.Owner, scenario.Academy, default);
        Assert.Equal("billing", Assert.Single(await store.AgendaUpdatesAsync(scenario.Owner, scenario.Academy, default)).Issue);
        var unchanged = Assert.Single((await store.SessionsAsync(scenario.Owner, scenario.Academy, day, default)).Sessions);
        Assert.Equal(ClassSessionStatus.Scheduled, unchanged.Status);
        Assert.Equal(12m, Assert.Single((await store.PreviewBillingAsync(scenario.Owner, scenario.Academy, day, default)).Issued).Total);

        await store.CancelCalendarClosureAsync(scenario.Owner, scenario.Academy, closure, default);
        await store.ProcessAgendaUpdatesAsync(scenario.Owner, scenario.Academy, default);
        Assert.Empty(await store.AgendaUpdatesAsync(scenario.Owner, scenario.Academy, default));
    }
}
