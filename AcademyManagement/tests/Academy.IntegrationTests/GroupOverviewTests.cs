using Academy.Domain.Academic;
using Academy.Domain.Students;
using Academy.Domain.Teachers;
using Xunit;

namespace Academy.IntegrationTests;

public sealed class GroupOverviewTests
{
    [Fact]
    public async Task CurrentGroupSummaryUsesLocalValidityAndUniqueEnrollments()
    {
        await using var scenario = await OwnerDashboardTests.Scenario.CreateAsync();
        var academy = scenario.Academy;
        var today = scenario.Today;
        await using var data = scenario.Data();
        var secondTeacher = new Teacher { AcademyId = academy, Name = "Segunda docente" };
        var firstStudent = new Student(academy, "Ana", "Sintética", today.AddDays(-30));
        var secondStudent = new Student(academy, "Luis", "Sintético", today.AddDays(-30));
        data.AddRange(secondTeacher, firstStudent, secondStudent);
        data.AddRange(
            Slot(DayOfWeek.Monday, scenario.Teacher, today, null, 6),
            Slot(DayOfWeek.Wednesday, secondTeacher.Id, today.AddDays(-7), null, 8),
            Slot(DayOfWeek.Thursday, secondTeacher.Id, today.AddDays(-14), today, 10),
            Slot(DayOfWeek.Friday, secondTeacher.Id, today.AddDays(1), null, 10));
        data.AddRange(
            EnrollmentFor(firstStudent.Id, today.AddDays(-7), null),
            EnrollmentFor(secondStudent.Id, today, null),
            EnrollmentFor(secondStudent.Id, today.AddDays(-14), today),
            EnrollmentFor(secondStudent.Id, today.AddDays(14), null),
            EnrollmentFor(firstStudent.Id, today.AddDays(-15), null, true));
        await data.SaveChangesAsync();

        var summary = Assert.Single((await scenario.Store.GroupsAsync(scenario.Owner, academy, default)).Groups);
        Assert.Equal(2, summary.EnrolledStudents);
        Assert.Collection(summary.WeeklySchedule,
            slot =>
            {
                Assert.Equal(DayOfWeek.Monday, slot.Day);
                Assert.Equal("Docente", slot.Teacher);
            },
            slot =>
            {
                Assert.Equal(DayOfWeek.Wednesday, slot.Day);
                Assert.Equal("Segunda docente", slot.Teacher);
            });
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            scenario.Store.GroupsAsync(scenario.ForeignOwner, academy, default));
        Assert.Empty((await scenario.Store.GroupsAsync(scenario.ForeignOwner, scenario.ForeignAcademy, default)).Groups);

        ClassSchedule Slot(DayOfWeek day, Guid teacher, DateOnly from, DateOnly? to, int capacity) =>
            new() { AcademyId = academy, ClassGroupId = scenario.Group, TeacherId = teacher, DayOfWeek = day,
                StartTime = new(16, 0), EndTime = new(17, 0), Capacity = capacity, ValidFrom = from, ValidTo = to };

        Enrollment EnrollmentFor(Guid student, DateOnly from, DateOnly? to, bool cancelled = false) =>
            new() { AcademyId = academy, ClassGroupId = scenario.Group, StudentId = student,
                StartDate = from, EndDate = to, IsCancelled = cancelled };
    }
}
