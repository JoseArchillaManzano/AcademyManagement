using Academy.Domain.Students;
using Academy.Domain.Teachers;

namespace Academy.Domain.Academic;

public enum ClassSessionStatus { Scheduled = 0, Cancelled = 1, Withdrawn = 2 }

public sealed class ClassSession
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid AcademyId { get; set; }
    public Guid ClassGroupId { get; set; }
    public Guid ClassScheduleId { get; set; }
    public Guid TeachingServiceId { get; set; }
    public DateOnly OriginDate { get; set; }
    public Guid TeacherId { get; set; }
    public Guid? ClassroomId { get; set; }
    public DateTime StartsAt { get; set; }
    public DateTime EndsAt { get; set; }
    public int Capacity { get; set; }
    public ClassSessionStatus Status { get; set; }
    public bool IsBillable { get; set; }
    public bool? IsTeacherPayable { get; set; }
    public string? CancellationReason { get; set; }
    public string? CancelledBy { get; set; }
    public DateTimeOffset? CancelledAt { get; set; }
    public ClassGroup Group { get; set; } = null!;
    public Teacher Teacher { get; set; } = null!;
    public Classroom? Classroom { get; set; }
}

public sealed class SessionParticipant
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid AcademyId { get; set; }
    public Guid ClassGroupId { get; set; }
    public Guid ClassSessionId { get; set; }
    public Guid StudentId { get; set; }
    public Guid? EnrollmentId { get; set; }
    public bool ReleasedForRecovery { get; set; }
    public ClassSession Session { get; set; } = null!;
    public bool IsActive { get; set; } = true;
}
