namespace Academy.Domain.Billing;

public sealed class FinancialPeriod
{
    public Guid AcademyId { get; set; }
    public DateOnly Month { get; set; }
    public bool IsClosed { get; set; }
    public Guid? Version { get; set; }
}

public sealed class FinancialPeriodEvent
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid AcademyId { get; set; }
    public DateOnly Month { get; set; }
    public Guid OperationId { get; set; }
    public Guid? ExpectedVersion { get; set; }
    public bool Closed { get; set; }
    public int ClosingNumber { get; set; }
    public required string Reason { get; set; }
    public required string Actor { get; set; }
    public DateTimeOffset OccurredAt { get; set; }
    public string? Snapshot { get; set; }
}
