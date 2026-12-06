namespace Academy.Domain.Academic;

public enum CalendarExceptionType { Holiday, Vacation, Closure }

public sealed class CalendarException
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid AcademyId { get; set; }
    public DateOnly StartDate { get; set; }
    public DateOnly EndDate { get; set; }
    public required string Reason { get; set; }
    public CalendarExceptionType Type { get; set; }
    public bool? IsTeacherPayable { get; set; }
    public bool IsCancelled { get; set; }
}
