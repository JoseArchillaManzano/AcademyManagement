using Academy.Domain.Students;

namespace Academy.Domain.Academic;

public sealed class Enrollment
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid AcademyId { get; set; }
    public Guid StudentId { get; set; }
    public Guid ClassGroupId { get; set; }
    public DateOnly StartDate { get; set; }
    public DateOnly? EndDate { get; set; }
    public bool IsCancelled { get; set; }
    public DateTimeOffset? RegisteredAt { get; set; }
    public Student Student { get; set; } = null!;
    public ClassGroup Group { get; set; } = null!;
}

public sealed class EnrollmentSchedule
{
    public Guid AcademyId { get; set; }
    public Guid EnrollmentId { get; set; }
    public Guid ClassGroupId { get; set; }
    public Guid ClassScheduleId { get; set; }
    public DateOnly ValidFrom { get; set; }
    public DateOnly? ValidTo { get; set; }
    public Enrollment Enrollment { get; set; } = null!;
    public ClassSchedule Schedule { get; set; } = null!;
}
