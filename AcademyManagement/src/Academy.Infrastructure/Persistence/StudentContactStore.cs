using System.ComponentModel.DataAnnotations;
using Academy.Domain.Students;
using Microsoft.EntityFrameworkCore;

namespace Academy.Infrastructure.Persistence;

public sealed record StudentContact(Guid Id, string Name, string? Email, string? Phone, uint Version);
public sealed record StudentContactsView(StudentContact Student, List<StudentContact> Guardians);

public sealed partial class AcademyStore
{
    private const string ManageStudents = "students.manage";

    public Task<StudentContactsView> StudentContactsAsync(string actor, Guid academy, Guid studentId, CancellationToken token) =>
        WithTenantAccessAsync(actor, academy, ManageStudents, false, async db =>
        {
            var student = await db.Set<Student>().Where(x => x.Id == studentId)
                .Select(x => new StudentContact(x.Id, x.FirstName + " " + x.LastName, x.Email, x.Phone, EF.Property<uint>(x, "Version")))
                .SingleOrDefaultAsync(token) ?? throw new UnauthorizedAccessException();
            var guardians = await db.Set<StudentGuardian>().Where(x => x.StudentId == studentId)
                .OrderBy(x => x.Guardian.Name)
                .Select(x => new StudentContact(x.GuardianId, x.Guardian.Name, x.Guardian.Email, x.Guardian.Phone,
                    EF.Property<uint>(x.Guardian, "Version"))).ToListAsync(token);
            return new StudentContactsView(student, guardians);
        }, token);

    public Task<Guid> AddGuardianAsync(string actor, Guid academy, Guid studentId, string name, CancellationToken token) =>
        WithTenantAccessAsync(actor, academy, ManageStudents, true, async db =>
        {
            if (!await db.Set<Student>().AnyAsync(x => x.Id == studentId, token)) throw new UnauthorizedAccessException();
            var guardian = new Guardian { AcademyId = academy, Name = AcademicName(name) };
            db.Add(guardian);
            db.Add(new StudentGuardian { AcademyId = academy, StudentId = studentId, GuardianId = guardian.Id });
            await AddGroupAuditAsync(db, actor, guardian.Id, "guardian.created", token);
            await db.SaveChangesAsync(token);
            return guardian.Id;
        }, token);

    public Task<bool> UpdateStudentContactAsync(string actor, Guid academy, Guid studentId, uint version, string email,
        string phone, CancellationToken token) =>
        ChangeStudentContactAsync(actor, academy, studentId, null, version, null, email, phone, token);

    public Task<bool> UpdateGuardianContactAsync(string actor, Guid academy, Guid studentId, Guid guardianId, uint version,
        string name, string email, string phone, CancellationToken token) =>
        ChangeStudentContactAsync(actor, academy, studentId, guardianId, version, name, email, phone, token);

    private Task<bool> ChangeStudentContactAsync(string actor, Guid academy, Guid studentId, Guid? guardianId,
        uint version, string? name, string email, string phone, CancellationToken token) =>
        WithTenantAccessAsync(actor, academy, ManageStudents, true, async db =>
        {
            email = email.Trim();
            phone = phone.Trim();
            if (email.Length > 256 || !Academy.Domain.ContactPhone.IsValid(phone) ||
                (email.Length != 0 && !new EmailAddressAttribute().IsValid(email)))
                throw new ArgumentException("Invalid contact details.");
            var savedEmail = email.Length == 0 ? null : email;
            var savedPhone = phone.Length == 0 ? null : phone;

            if (guardianId is Guid id)
            {
                var guardian = await db.Set<StudentGuardian>().Where(x => x.StudentId == studentId && x.GuardianId == id)
                    .Select(x => x.Guardian).SingleOrDefaultAsync(token) ?? throw new UnauthorizedAccessException();
                if (db.Entry(guardian).Property<uint>("Version").CurrentValue != version) throw new DbUpdateConcurrencyException();
                guardian.Name = AcademicName(name ?? "");
                guardian.Email = savedEmail;
                guardian.Phone = savedPhone;
            }
            else
            {
                var student = await db.Set<Student>().SingleOrDefaultAsync(x => x.Id == studentId, token)
                    ?? throw new UnauthorizedAccessException();
                if (db.Entry(student).Property<uint>("Version").CurrentValue != version) throw new DbUpdateConcurrencyException();
                student.Email = savedEmail;
                student.Phone = savedPhone;
            }

            if (!db.ChangeTracker.HasChanges()) return false;
            await AddGroupAuditAsync(db, actor, guardianId ?? studentId,
                guardianId == null ? "student.contact_updated" : "guardian.contact_updated", token);
            await db.SaveChangesAsync(token);
            return true;
        }, token);
}
