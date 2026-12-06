using Academy.Domain.Students;

namespace Academy.Domain.Billing;

public enum PaymentMethod { Cash = 0, BankTransfer = 1, Bizum = 2 }
public enum PaymentStatus { Posted = 0, Voided = 1 }

public sealed class Payment
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid AcademyId { get; set; }
    public Guid StudentId { get; set; }
    public Guid OperationId { get; set; }
    public DateOnly PaymentDate { get; set; }
    public decimal Amount { get; set; }
    public PaymentMethod Method { get; set; }
    public PaymentStatus Status { get; set; }
    public required string RecordedBy { get; set; }
    public Student Student { get; set; } = null!;
    public PaymentReversal? Reversal { get; set; }
}

public sealed class PaymentAllocation
{
    public Guid AcademyId { get; set; }
    public Guid StudentId { get; set; }
    public Guid PaymentId { get; set; }
    public Guid MonthlyChargeId { get; set; }
    public decimal Amount { get; set; }
    public Payment Payment { get; set; } = null!;
}
