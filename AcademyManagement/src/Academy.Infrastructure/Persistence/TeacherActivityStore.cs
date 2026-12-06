using Academy.Application.Academies;
using Academy.Domain.Academic;
using Academy.Domain.Teachers;
using Microsoft.EntityFrameworkCore;

namespace Academy.Infrastructure.Persistence;

public sealed record TeacherSessionView(Guid Id, DateTime Start, DateTime End, string Group, string? Room,
    ClassSessionStatus Status, int Students, int Minutes);
public sealed record TeacherAgendaView(string? Teacher, DateOnly Today, DateOnly From, List<TeacherSessionView> Sessions);
public sealed record AssignedStudentView(Guid Id, string Name, string Group, string? Level);
public sealed record TeacherStudentsView(bool HasTeacher, List<AssignedStudentView> Students);

public sealed partial class AcademyStore
{
    public Task<TeacherAgendaView> TeacherAgendaAsync(string actor, Guid academy, DateOnly? date, bool week,
        CancellationToken token) =>
        WithTenantAccessAsync(actor, academy, AcademyRoles.ReadTeaching, false, async db =>
        {
            var profile = await LinkedTeacher(db, actor, token);
            var zone = await SessionTimeZoneAsync(db, token);
            var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, zone));
            var selected = date ?? today;
            var from = week ? selected.AddDays(-((int)selected.DayOfWeek + 6) % 7) : selected;
            var to = from.AddDays(week ? 7 : 1);
            if (profile is null) return new TeacherAgendaView(null, today, from, []);

            // A wider UTC search keeps the index usable across offset changes. Local dates select the exact period below.
            var lower = from.AddDays(-1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
            var upper = to.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
            var rows = await db.Set<ClassSession>()
                .Where(x => x.TeacherId == profile.Id && x.Status != ClassSessionStatus.Withdrawn &&
                    x.StartsAt >= lower && x.StartsAt < upper)
                .OrderBy(x => x.StartsAt).ThenBy(x => x.Id)
                .Select(x => new
                {
                    x.Id, x.StartsAt, x.EndsAt, Group = x.Group.Name,
                    Room = x.Classroom == null ? null : x.Classroom.Name, x.Status,
                    Students = db.Set<SessionParticipant>().Count(p => p.ClassSessionId == x.Id && p.IsActive && !p.ReleasedForRecovery)
                }).ToListAsync(token);
            return new TeacherAgendaView(profile.Name, today, from, rows.Select(x =>
                new TeacherSessionView(x.Id, TimeZoneInfo.ConvertTimeFromUtc(x.StartsAt, zone),
                    TimeZoneInfo.ConvertTimeFromUtc(x.EndsAt, zone), x.Group, x.Room, x.Status, x.Students,
                    (int)(x.EndsAt - x.StartsAt).TotalMinutes))
                .Where(x => DateOnly.FromDateTime(x.Start) >= from && DateOnly.FromDateTime(x.Start) < to).ToList());
        }, token);

    public Task<TeacherStudentsView> AssignedStudentsAsync(string actor, Guid academy, CancellationToken token) =>
        WithTenantAccessAsync(actor, academy, AcademyRoles.ReadTeaching, false, async db =>
        {
            var profile = await LinkedTeacher(db, actor, token);
            if (profile is null) return new TeacherStudentsView(false, []);
            var today = DateOnly.FromDateTime(await AcademyLocalTimeAsync(db, token));
            var roster = await TeacherStudentAssignments(db, profile.Id, today)
                .Select(link => new
                {
                    link.Enrollment.StudentId, link.ClassGroupId, link.Enrollment.Student.FirstName,
                    link.Enrollment.Student.LastName, Group = link.Enrollment.Group.Name
                }).Distinct()
                .OrderBy(x => x.LastName).ThenBy(x => x.FirstName).ThenBy(x => x.Group).ThenBy(x => x.StudentId)
                .Select(x => new AssignedStudentView(x.StudentId, x.FirstName + " " + x.LastName, x.Group,
                    db.Set<StudentAcademicRecord>().Where(record => record.StudentId == x.StudentId &&
                        record.AcademicYear.StartDate <= today && today < record.AcademicYear.EndDate)
                        .OrderByDescending(record => record.AcademicYear.StartDate).ThenBy(record => record.AcademicYearId)
                        .Select(record => record.EducationLevel.Name).FirstOrDefault()))
                .ToListAsync(token);
            return new TeacherStudentsView(true, roster);
        }, token);

    private static IQueryable<EnrollmentSchedule> TeacherStudentAssignments(BusinessDb db, Guid teacherId, DateOnly today) =>
        db.Set<EnrollmentSchedule>()
                .Where(link => link.Schedule.TeacherId == teacherId &&
                    link.Schedule.ValidFrom <= today && (link.Schedule.ValidTo == null || today < link.Schedule.ValidTo) &&
                    link.ValidFrom <= today && (link.ValidTo == null || today < link.ValidTo) &&
                    !link.Enrollment.IsCancelled && link.Enrollment.StartDate <= today &&
                    (link.Enrollment.EndDate == null || today < link.Enrollment.EndDate) &&
                    link.Enrollment.Student.JoinedOn <= today &&
                    (link.Enrollment.Student.LeftOn == null || today < link.Enrollment.Student.LeftOn));

    private sealed record LinkedTeacherProfile(Guid Id, string Name);

    private static Task<LinkedTeacherProfile?> LinkedTeacher(BusinessDb db, string actor, CancellationToken token) =>
        db.Set<Teacher>().Where(teacher => teacher.UserId == actor && teacher.IsActive)
            .Select(teacher => new LinkedTeacherProfile(teacher.Id, teacher.Name)).SingleOrDefaultAsync(token);
}
