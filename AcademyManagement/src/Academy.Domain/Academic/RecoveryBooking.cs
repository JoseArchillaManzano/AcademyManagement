namespace Academy.Domain.Academic;

public enum RecoveryBookingStatus
{
    Reserved = 0,
    Completed = 1,
    Cancelled = 2,
    NeedsReview = 3,
    ReleasedAfterReview = 4,
    DeniedAfterReview = 5
}

public sealed class RecoveryBooking
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid AcademyId { get; set; }
    public Guid CreditId { get; set; }
    public Guid TargetParticipantId { get; set; }
    public Guid OperationId { get; set; }
    public required string BookedBy { get; set; }
    public DateTimeOffset BookedAt { get; set; }
    public int Minutes { get; set; }
    public RecoveryBookingStatus Status { get; set; }
    public string? DenialReason { get; set; }
    public RecoveryCredit Credit { get; set; } = null!;
    public SessionParticipant Target { get; set; } = null!;
}

public static class RecoveryBookingRules
{
    public static bool HoldsRight(RecoveryBookingStatus status) =>
        status is RecoveryBookingStatus.Reserved or RecoveryBookingStatus.Completed or RecoveryBookingStatus.NeedsReview or RecoveryBookingStatus.DeniedAfterReview;

    public static int Minutes(DateTime start, DateTime end)
    {
        var ticks = (end - start).Ticks;
        return ticks > 0 && ticks % TimeSpan.TicksPerMinute == 0 ? checked((int)(ticks / TimeSpan.TicksPerMinute)) : 0;
    }
}
