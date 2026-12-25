namespace Academy.Domain.Billing;

public enum CancellationCorrectionKind { Review, DebtAdjustment, Compensation, LinkedAdjustment }

public sealed class ClassCancellationEvent
{
    public Guid Id { get; set; }
    public Guid AcademyId { get; set; }
    public Guid SessionId { get; set; }
    public Guid GroupId { get; set; }
    public DateOnly Date { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public required string CreatedBy { get; set; }
    public required string Reason { get; set; }
    public DateTimeOffset? RestoredAt { get; set; }
    public DateOnly? RestoredOn { get; set; }
    public string? RestoredBy { get; set; }
    public string? RestorationReason { get; set; }
}

public sealed class CancellationCorrection
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid AcademyId { get; set; }
    public Guid CancellationId { get; set; }
    public Guid LineId { get; set; }
    public Guid SourceChargeId { get; set; }
    public Guid StudentId { get; set; }
    public decimal Amount { get; set; }
    public CancellationCorrectionKind Kind { get; set; }
    public Guid? LinkedAdjustmentId { get; set; }
    public DateTimeOffset? ReviewedAt { get; set; }
    public string? ReviewedBy { get; set; }
    public string? ReviewReason { get; set; }
    public ClassCancellationEvent Cancellation { get; set; } = null!;
    public MonthlyCharge SourceCharge { get; set; } = null!;
    public ChargeLine Line { get; set; } = null!;
    public List<CompensationApplication> Applications { get; } = [];
}

public sealed class CompensationApplication
{
    public Guid Id { get; set; }
    public Guid AcademyId { get; set; }
    public Guid CorrectionId { get; set; }
    public Guid StudentId { get; set; }
    public Guid? ChargeId { get; set; }
    public PaymentMethod? RefundMethod { get; set; }
    public string? RefundReference { get; set; }
    public string? RefundReason { get; set; }
    public decimal Amount { get; set; }
    public DateOnly Date { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public required string CreatedBy { get; set; }
    public Guid? ReversalId { get; set; }
    public DateTimeOffset? ReversedAt { get; set; }
    public string? ReversedBy { get; set; }
    public string? ReversalReason { get; set; }
    public CancellationCorrection Correction { get; set; } = null!;
    public MonthlyCharge? Charge { get; set; }
}
