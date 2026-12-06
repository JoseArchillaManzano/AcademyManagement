namespace Academy.Domain.Academic;

public sealed class AcademicYear
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid AcademyId { get; set; }
    public required string Name { get; set; }
    public DateOnly StartDate { get; set; }
    public DateOnly EndDate { get; set; }
    public bool IsActive { get; set; } = true;
}

public enum LevelCategory { School, Language, Other }

public sealed class EducationLevel
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid AcademyId { get; set; }
    public required string Name { get; set; }
    public LevelCategory Category { get; set; }
    public int SortOrder { get; set; }
    public bool IsActive { get; set; } = true;
}

public sealed class StudentAcademicRecord
{
    public Guid AcademyId { get; set; }
    public Guid StudentId { get; set; }
    public Guid AcademicYearId { get; set; }
    public Guid EducationLevelId { get; set; }
    public AcademicYear AcademicYear { get; set; } = null!;
    public EducationLevel EducationLevel { get; set; } = null!;
}
