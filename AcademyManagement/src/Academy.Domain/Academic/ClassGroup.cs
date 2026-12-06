namespace Academy.Domain.Academic;

public sealed class ClassGroup
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid AcademyId { get; set; }
    public Guid TeachingServiceId { get; set; }
    public TeachingService Service { get; set; } = null!;
    public required string Name { get; set; }
    public bool IsActive { get; set; } = true;
}

public sealed class ClassGroupSubject
{
    public Guid AcademyId { get; set; }
    public Guid ClassGroupId { get; set; }
    public Guid SubjectId { get; set; }
    public Subject Subject { get; set; } = null!;
}

public sealed class ClassGroupEducationLevel
{
    public Guid AcademyId { get; set; }
    public Guid ClassGroupId { get; set; }
    public Guid EducationLevelId { get; set; }
    public EducationLevel Level { get; set; } = null!;
}

public sealed class Classroom
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid AcademyId { get; set; }
    public required string Name { get; set; }
    public int Capacity { get; set; }
    public bool IsActive { get; set; } = true;
}
