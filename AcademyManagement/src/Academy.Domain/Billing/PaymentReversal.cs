namespace Academy.Domain.Billing;

public sealed class PaymentReversal
{
    public Guid AcademyId { get; set; }
    public Guid StudentId { get; set; }
    public Guid PaymentId { get; set; }
    public Guid OperationId { get; set; }
    public required string Reason { get; set; }
    public required string ReversedBy { get; set; }
    public DateTimeOffset ReversedAt { get; set; }
    public DateOnly ReversedOn { get; set; }
}
