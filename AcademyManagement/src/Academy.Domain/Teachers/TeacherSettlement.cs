using Academy.Domain.Academic;
using Academy.Domain.Billing;

namespace Academy.Domain.Teachers;

public enum TeacherSettlementIssue { None, PendingDecision, InvalidDuration, MissingRate, OverlappingRates }

public sealed class TeacherSettlement
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid AcademyId { get; set; }
    public Guid TeacherId { get; set; }
    public int Year { get; set; }
    public int Month { get; set; }
    public Guid Version { get; set; } = Guid.NewGuid();
    public required string Currency { get; set; }
    public DateTimeOffset? ApprovedAt { get; set; }
    public string? ApprovedBy { get; set; }
    public List<TeacherSettlementLine> Lines { get; } = [];
    public List<TeacherPayment> Payments { get; } = [];
    public List<TeacherSettlementAdjustment> Adjustments { get; } = [];
    public List<TeacherSettlementEvent> Events { get; } = [];
}

public sealed class TeacherSettlementLine
{
    public Guid AcademyId { get; set; }
    public Guid SettlementId { get; set; }
    public Guid ClassGroupId { get; set; }
    public Guid TeachingServiceId { get; set; }
    public Guid ClassSessionId { get; set; }
    public DateOnly SessionDate { get; set; }
    public required string GroupName { get; set; }
    public int Minutes { get; set; }
    public bool? Payable { get; set; }
    public ClassSessionStatus SessionStatus { get; set; }
    public decimal? HourlyRate { get; set; }
    public decimal? Amount { get; set; }
    public TeacherSettlementIssue Issue { get; set; }
}

public sealed class TeacherSettlementAdjustment
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid AcademyId { get; set; }
    public Guid SettlementId { get; set; }
    public Guid OperationId { get; set; }
    public decimal Amount { get; set; }
    public required string Reason { get; set; }
    public required string Actor { get; set; }
    public DateTimeOffset OccurredAt { get; set; }
}

public sealed class TeacherSettlementEvent
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid AcademyId { get; set; }
    public Guid SettlementId { get; set; }
    public Guid OperationId { get; set; }
    public Guid ExpectedVersion { get; set; }
    public bool Approved { get; set; }
    public string? Snapshot { get; set; }
    public string? Reason { get; set; }
    public required string Actor { get; set; }
    public DateTimeOffset OccurredAt { get; set; }
}

public sealed class TeacherPayment
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid AcademyId { get; set; }
    public Guid SettlementId { get; set; }
    public Guid OperationId { get; set; }
    public DateOnly PaymentDate { get; set; }
    public decimal Amount { get; set; }
    public PaymentMethod Method { get; set; }
    public PaymentStatus Status { get; set; }
    public required string RecordedBy { get; set; }
    public TeacherPaymentReversal? Reversal { get; set; }
}

public sealed class TeacherPaymentReversal
{
    public Guid AcademyId { get; set; }
    public Guid PaymentId { get; set; }
    public Guid OperationId { get; set; }
    public required string ReversedBy { get; set; }
    public required string Reason { get; set; }
    public DateTimeOffset ReversedAt { get; set; }
}

public sealed class TeacherSessionPayDecision
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid AcademyId { get; set; }
    public Guid ClassGroupId { get; set; }
    public Guid ClassSessionId { get; set; }
    public bool Payable { get; set; }
    public required string Reason { get; set; }
    public required string DecidedBy { get; set; }
    public DateTimeOffset DecidedAt { get; set; }
}
