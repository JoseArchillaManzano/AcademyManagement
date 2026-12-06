namespace Academy.Application.Academies;

public static class AcademyRoles
{
    public const string Owner = "Owner";
    public const string Teacher = "Teacher";
    public const string Manage = "academy.manage";
    public const string ManageUsers = "users.manage";
    public const string CorrectPayments = "payments.correct";

    public const string ReadTeaching = "teaching.read";
    public const string ManageAttendance = "attendance.manage";
    public const string ReadOwnSettlements = "settlements.read-own";

    public static bool Grants(string role, string permission) =>
        role == Teacher && permission is ReadTeaching or ManageAttendance or ReadOwnSettlements ||
        role == Owner && permission is Manage or ManageUsers or "students.manage" or "catalog.manage" or "teachers.manage" or "groups.manage" or "schedules.manage" or "enrollments.manage" or "charges.adjust" or "payments.read" or "payments.manage" or CorrectPayments or ManageAttendance or ReadOwnSettlements;
}

public sealed record AcademyOption(Guid Id, string Slug);
public sealed record ProfileView(Guid Id, string Name, Guid Version, bool CanManage, bool CanTeach, bool CanReadOwnSettlements);

public interface IAcademyAccess
{
    Task<List<AcademyOption>> ListAsync(string userId, CancellationToken token);
    Task<bool> IsAllowedAsync(string userId, Guid academyId, string? permission, CancellationToken token);
    Task<ProfileView> ReadAsync(string userId, Guid academyId, CancellationToken token);
    Task RenameAsync(string userId, Guid academyId, Guid profileId, Guid version, string name, CancellationToken token);
}
