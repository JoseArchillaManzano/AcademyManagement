namespace Academy.Domain.Students;

public sealed class Guardian
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid AcademyId { get; set; }
    public required string Name { get; set; }
    public string? Email { get; set; }
    public string? Phone { get; set; }
}

public sealed class StudentGuardian
{
    public Guid AcademyId { get; set; }
    public Guid StudentId { get; set; }
    public Guid GuardianId { get; set; }
    public Guardian Guardian { get; set; } = null!;
}
