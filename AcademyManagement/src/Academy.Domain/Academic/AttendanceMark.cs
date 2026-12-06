namespace Academy.Domain.Academic;

public enum AttendanceStatus { Unrecorded = 0, Present = 1, Absent = 2, Excused = 3 }

public sealed class AttendanceMark
{
    public Guid AcademyId { get; set; }
    public Guid ParticipantId { get; set; }
    public int Revision { get; set; }
    public AttendanceStatus Status { get; set; }
    public required string RecordedBy { get; set; }
    public DateTimeOffset RecordedAt { get; set; }
}
