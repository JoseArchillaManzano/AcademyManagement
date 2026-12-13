using Academy.Domain.Academic;
using Academy.Domain.Students;
using Academy.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Academy.IntegrationTests;

public sealed class EnrollmentAgendaTests
{
    [Fact]
    public async Task MaterializedRostersFollowRegistrationChangesAndEndingInTheSameTransaction()
    {
        await using var scenario = await OwnerDashboardTests.Scenario.CreateAsync();
        var store = scenario.Store;
        var day = scenario.Today.AddDays(1);
        var (student, first) = await SeedAsync(scenario, day);
        var second = await store.AddScheduleAsync(scenario.Owner, scenario.Academy,
            new(scenario.Group, scenario.Teacher, null, day.DayOfWeek, new(18, 0), new(19, 0), 6, day, day.AddDays(1)), default);
        await store.GenerateSessionsAsync(scenario.Owner, scenario.Academy, day, default);
        var rows = (await store.SessionsAsync(scenario.Owner, scenario.Academy, day, default)).Sessions;
        var morning = Assert.Single(rows, row => row.Date == day && row.LocalStart.Hour == 16);
        var evening = Assert.Single(rows, row => row.Date == day && row.LocalStart.Hour == 18);
        var id = await store.RegisterEnrollmentAsync(scenario.Owner, scenario.Academy, student, scenario.Group, day, day.AddDays(1), [first], default);
        Assert.Equal(1, await RosterCount(morning.Id));
        Assert.Equal(0, await RosterCount(evening.Id));

        var enrollment = await ReadEnrollment();
        await store.ChangeEnrollmentSlotsAsync(scenario.Owner, scenario.Academy, id, enrollment.Version, day, [second], default);
        Assert.Equal(0, await RosterCount(morning.Id));
        Assert.Equal(1, await RosterCount(evening.Id));

        enrollment = await ReadEnrollment();
        await store.EndEnrollmentAsync(scenario.Owner, scenario.Academy, id, enrollment.Version, day, default);
        Assert.Equal(0, await RosterCount(evening.Id));

        async Task<EnrollmentRow> ReadEnrollment() =>
            Assert.Single((await store.EnrollmentsAsync(scenario.Owner, scenario.Academy, default)).Enrollments);
        async Task<int> RosterCount(Guid session) =>
            (await store.SessionAttendanceAsync(scenario.Owner, scenario.Academy, session, default)).Participants.Count;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AgendaWorkerKeepsTheParticipantOrSignalsReviewWhenTheClassStarts(bool beforeStart)
    {
        await using var scenario = await OwnerDashboardTests.Scenario.CreateAsync();
        var store = scenario.Store;
        var day = scenario.Today;
        var (student, slot) = await SeedAsync(scenario, day);
        await store.GenerateSessionsAsync(scenario.Owner, scenario.Academy, day, default);
        await using var db = scenario.Data();
        var session = Assert.Single(await db.Set<ClassSession>().AsNoTracking().ToListAsync());
        var started = DateTime.UtcNow.AddMinutes(-2);
        await ShiftAsync(beforeStart ? DateTime.UtcNow.AddMinutes(2) : started);
        await store.RegisterEnrollmentAsync(scenario.Owner, scenario.Academy, student, scenario.Group, day, day.AddDays(1), [slot], default);
        await ShiftAsync(started);
        await store.ProcessAgendaUpdatesAsync(scenario.Owner, scenario.Academy, default);
        await store.ReconcileSessionsAsync(scenario.Owner, scenario.Academy, day, default);
        var roster = (await store.SessionAttendanceAsync(scenario.Owner, scenario.Academy, session.Id, default)).Participants;
        var queue = await store.AgendaUpdatesAsync(scenario.Owner, scenario.Academy, default);
        if (beforeStart)
        {
            Assert.Single(roster);
            Assert.Empty(queue);
        }
        else
        {
            Assert.Empty(roster);
            Assert.True(Assert.Single(queue).RosterReview);
            Assert.Equal("roster", Assert.Single(queue).Issue);
            var pending = await db.Set<AgendaReconciliation>().AsNoTracking().SingleAsync();
            Assert.Equal(session.Id, Assert.Single(pending.RosterSessionIds));
            var enrollment = Assert.Single((await store.EnrollmentsAsync(scenario.Owner, scenario.Academy, default)).Enrollments);
            db.Add(new SessionParticipant { AcademyId = scenario.Academy, ClassGroupId = scenario.Group,
                ClassSessionId = session.Id, StudentId = student, EnrollmentId = enrollment.Id });
            await db.SaveChangesAsync();
            await store.ReconcileSessionsAsync(scenario.Owner, scenario.Academy, day, default);
            Assert.Empty(await store.AgendaUpdatesAsync(scenario.Owner, scenario.Academy, default));
        }

        Task<int> ShiftAsync(DateTime start) => db.Set<ClassSession>().Where(s => s.Id == session.Id)
            .ExecuteUpdateAsync(setters => setters.SetProperty(s => s.StartsAt, start).SetProperty(s => s.EndsAt, start.AddHours(1)));
    }

    private static async Task<(Guid Student, Guid Slot)> SeedAsync(OwnerDashboardTests.Scenario scenario, DateOnly day)
    {
        var student = new Student(scenario.Academy, "Alumno", "Sintético", day);
        await using var db = scenario.Data();
        db.Add(student);
        await db.SaveChangesAsync();
        var slot = await scenario.Store.AddScheduleAsync(scenario.Owner, scenario.Academy,
            new(scenario.Group, scenario.Teacher, null, day.DayOfWeek, new(16, 0), new(17, 0), 6, day, day.AddDays(1)), default);
        return (student.Id, slot);
    }
}
