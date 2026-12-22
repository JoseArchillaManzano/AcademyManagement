using Academy.Application.Academies;
using Academy.Domain.Students;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Academy.Infrastructure.Persistence;

public sealed record StudentRow(Guid Id, string FirstName, string LastName, DateOnly JoinedOn, DateOnly? LeftOn, uint Version, List<string> Guardians);

public sealed record GuardianOption(Guid Id, string Name, List<string> Students);

public sealed partial class AcademyStore
{
    public async Task<List<StudentRow>> StudentsAsync(string actor, Guid academy, string search, CancellationToken token)
    {
        await using var directory = await directoryFactory.CreateDbContextAsync(token);
        await using var tx = await directory.Database.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead, token);
        if (!await HasAccess(directory, actor, academy, "students.manage", token)) throw new UnauthorizedAccessException();
        await using var db = ForTenant(directory, academy, Clock);
        await db.Database.UseTransactionAsync(tx.GetDbTransaction(), token);
        var term = search.Trim().ToLowerInvariant();
        return await ProjectStudents(db.Set<Student>().Where(s => (s.FirstName + " " + s.LastName).ToLower().Contains(term))
            .OrderBy(s => s.LastName).ThenBy(s => s.FirstName).ThenBy(s => s.Id), db).ToListAsync(token);
    }

    public Task<StudentRow> StudentAsync(string actor, Guid academy, Guid id, CancellationToken token) =>
        WithTenantAccessAsync(actor, academy, ManageStudents, false, async db =>
            await ProjectStudents(db.Set<Student>().Where(s => s.Id == id), db).SingleOrDefaultAsync(token)
            ?? throw new UnauthorizedAccessException(), token);

    private static IQueryable<StudentRow> ProjectStudents(IQueryable<Student> students, BusinessDb db) =>
        students.Select(s => new StudentRow(s.Id, s.FirstName, s.LastName, s.JoinedOn, s.LeftOn, EF.Property<uint>(s, "Version"),
            db.Set<StudentGuardian>().Where(l => l.StudentId == s.Id).OrderBy(l => l.Guardian.Name)
                .Select(l => l.Guardian.Name).ToList()));

    public async Task RegisterStudentAsync(string actor, Guid academy, string first, string last, DateOnly joined,
        string guardianName, CancellationToken token)
    {
        await using var directory = await directoryFactory.CreateDbContextAsync(token);
        await using var tx = await directory.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, token);
        if (!await HasAccess(directory, actor, academy, "students.manage", token)) throw new UnauthorizedAccessException();
        await using var db = ForTenant(directory, academy, Clock);
        await db.Database.UseTransactionAsync(tx.GetDbTransaction(), token);
        var student = new Student(academy, first, last, joined);
        db.Add(student);
        if (!string.IsNullOrWhiteSpace(guardianName))
        {
            var guardian = new Guardian { AcademyId = academy, Name = guardianName.Trim() };
            db.Add(guardian);
            db.Add(new StudentGuardian { AcademyId = academy, StudentId = student.Id, GuardianId = guardian.Id });
        }
        await AuditStudentAsync(db, actor, student.Id, "student.registered", token);
        await db.SaveChangesAsync(token);
        await tx.CommitAsync(token);
    }

    public Task RenameStudentAsync(string actor, Guid academy, Guid id, uint version, string first, string last,
        CancellationToken token) =>
        ChangeStudentAsync(actor, academy, id, version, student => student.Rename(first, last), "student.renamed", token);

    public Task EndStudentAsync(string actor, Guid academy, Guid id, uint version, DateOnly date, CancellationToken token) =>
        ChangeStudentAsync(actor, academy, id, version, student => student.EndOn(date), "student.left", token);

    private async Task ChangeStudentAsync(string actor, Guid academy, Guid id, uint version,
        Action<Student> change, string action, CancellationToken token)
    {
        await using var directory = await directoryFactory.CreateDbContextAsync(token);
        await using var tx = await directory.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, token);
        if (!await HasAccess(directory, actor, academy, "students.manage", token)) throw new UnauthorizedAccessException();
        await using var db = ForTenant(directory, academy, Clock);
        await db.Database.UseTransactionAsync(tx.GetDbTransaction(), token);

        var student = await db.Set<Student>().SingleOrDefaultAsync(s => s.Id == id, token)
            ?? throw new UnauthorizedAccessException();
        if (db.Entry(student).Property<uint>("Version").CurrentValue != version)
            throw new DbUpdateConcurrencyException("Student record has changed.");

        var previousEnd = student.LeftOn;
        change(student);
        if (student.LeftOn is DateOnly left && student.LeftOn != previousEnd &&
            await db.Set<Academy.Domain.Academic.Enrollment>().AnyAsync(x => x.StudentId == id && !x.IsCancelled &&
                (x.EndDate == null || x.EndDate > left), token))
            throw new EnrollmentValidationException("La fecha de baja deja matrículas fuera del periodo de alta del alumno.");
        if (!db.ChangeTracker.HasChanges()) return;
        await AuditStudentAsync(db, actor, student.Id, action, token);
        await db.SaveChangesAsync(token);
        await tx.CommitAsync(token);
    }

    public async Task<List<GuardianOption>> AvailableGuardiansAsync(string actor, Guid academy, Guid studentId,
        CancellationToken token)
    {
        await using var directory = await directoryFactory.CreateDbContextAsync(token);
        await using var tx = await directory.Database.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead, token);
        if (!await HasAccess(directory, actor, academy, "students.manage", token)) throw new UnauthorizedAccessException();
        await using var db = ForTenant(directory, academy, Clock);
        await db.Database.UseTransactionAsync(tx.GetDbTransaction(), token);
        if (!await db.Set<Student>().AnyAsync(s => s.Id == studentId, token)) throw new UnauthorizedAccessException();

        var links = db.Set<StudentGuardian>();
        return await db.Set<Guardian>().Where(g => !links.Any(l => l.GuardianId == g.Id && l.StudentId == studentId))
            .OrderBy(g => g.Name).ThenBy(g => g.Id)
            .Select(g => new GuardianOption(g.Id, g.Name,
                (from link in links
                 join student in db.Set<Student>() on link.StudentId equals student.Id
                 where link.GuardianId == g.Id
                 orderby student.LastName, student.FirstName
                 select student.FirstName + " " + student.LastName).ToList()))
            .ToListAsync(token);
    }

    public async Task LinkGuardianAsync(string actor, Guid academy, Guid studentId, Guid guardianId,
        CancellationToken token)
    {
        await using var directory = await directoryFactory.CreateDbContextAsync(token);
        await using var tx = await directory.Database.BeginTransactionAsync(token);
        if (!await HasAccess(directory, actor, academy, "students.manage", token)) throw new UnauthorizedAccessException();
        await using var db = ForTenant(directory, academy, Clock);
        await db.Database.UseTransactionAsync(tx.GetDbTransaction(), token);
        if (!await db.Set<Student>().AnyAsync(s => s.Id == studentId, token) ||
            !await db.Set<Guardian>().AnyAsync(g => g.Id == guardianId, token))
            throw new UnauthorizedAccessException();

        // The composite primary key makes repeated and concurrent requests safe.
        var inserted = await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "StudentGuardian" ("AcademyId", "StudentId", "GuardianId")
            VALUES ({academy}, {studentId}, {guardianId})
            ON CONFLICT ("AcademyId", "StudentId", "GuardianId") DO NOTHING
            """, token);
        if (inserted > 0)
        {
            await AuditStudentAsync(db, actor, studentId, "student.guardian_linked", token);
            await db.SaveChangesAsync(token);
        }
        await tx.CommitAsync(token);
    }

    private static async Task AuditStudentAsync(BusinessDb db, string actor, Guid id, string action, CancellationToken token)
    {
        var profile = await db.Profiles.Select(p => p.Id).SingleAsync(token);
        db.Audit.Add(new() { AcademyId = db.TenantId, ProfileId = profile, ActorId = actor,
            SubjectId = id.ToString(), Action = action });
    }
}
