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
}
