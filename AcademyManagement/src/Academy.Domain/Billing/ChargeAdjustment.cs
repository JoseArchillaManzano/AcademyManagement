namespace Academy.Domain.Billing;

public sealed class ChargeAdjustment
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid AcademyId { get; set; }
    public Guid MonthlyChargeId { get; set; }
    public Guid OperationId { get; set; }
    public decimal Amount { get; set; }
    public required string Reason { get; set; }
    public required string CreatedBy { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}
