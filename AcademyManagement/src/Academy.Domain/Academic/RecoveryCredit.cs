namespace Academy.Domain.Academic;

public enum RecoveryGrantPolicy { Manual = 0, AutomaticForExcused = 1, AutomaticForAllAbsences = 2 }

public sealed class RecoveryCredit
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid AcademyId { get; set; }
    public Guid OriginParticipantId { get; set; }
    public int? OriginRevision { get; set; }
    public int Minutes { get; set; }
    public bool AdvanceNotice { get; set; }
    public SessionParticipant Origin { get; set; } = null!;
    public required string GrantedBy { get; set; }
    public DateTimeOffset GrantedAt { get; set; }
    public bool ManuallyGranted { get; set; }
    public bool IsRevoked { get; set; }
    public DateTimeOffset? WithdrawnAt { get; set; }
    public string? WithdrawalReason { get; set; }

    public static bool IsAbsence(AttendanceStatus status) => status is AttendanceStatus.Excused or AttendanceStatus.Absent;

    public static bool GrantsAutomatically(RecoveryGrantPolicy policy, AttendanceStatus status) =>
        policy == RecoveryGrantPolicy.AutomaticForAllAbsences && IsAbsence(status) ||
        policy == RecoveryGrantPolicy.AutomaticForExcused && status == AttendanceStatus.Excused;
}
