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
}
