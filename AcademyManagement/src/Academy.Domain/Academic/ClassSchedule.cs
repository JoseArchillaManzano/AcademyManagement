using Academy.Domain.Teachers;

namespace Academy.Domain.Academic;

public sealed class ClassSchedule
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid AcademyId { get; set; }
    public Guid? PreviousScheduleId { get; set; }
    public Guid ClassGroupId { get; set; }
    public Guid TeacherId { get; set; }
    public Guid? ClassroomId { get; set; }
    public DayOfWeek DayOfWeek { get; set; }
    public TimeOnly StartTime { get; set; }
    public TimeOnly EndTime { get; set; }
    public int Capacity { get; set; }
    public DateOnly ValidFrom { get; set; }
    public DateOnly? ValidTo { get; set; }
    public ClassGroup Group { get; set; } = null!;
    public Teacher Teacher { get; set; } = null!;
    public Classroom? Classroom { get; set; }

    public static bool OccursWithin(DayOfWeek day, DateOnly from, DateOnly? to)
    {
        var offset = ((int)day - (int)from.DayOfWeek + 7) % 7;
        var firstOccurrence = from.DayNumber + offset;
        return firstOccurrence <= DateOnly.MaxValue.DayNumber && (to == null || firstOccurrence < to.Value.DayNumber);
    }
}
