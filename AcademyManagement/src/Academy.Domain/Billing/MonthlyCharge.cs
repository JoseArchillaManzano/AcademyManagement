using Academy.Domain.Students;

namespace Academy.Domain.Billing;

public enum MonthlyChargeStatus { Draft = 0, Issued = 1, Voided = 2 }

public sealed class MonthlyCharge
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid AcademyId { get; set; }
    public Guid StudentId { get; set; }
    public int Year { get; set; }
    public int Month { get; set; }
    public MonthlyChargeStatus Status { get; set; }
    public bool RequiresReview { get; set; }
    public DateOnly? IssueDate { get; set; }
    public DateTimeOffset? IssuedAt { get; set; }
    public DateOnly? DueDate { get; set; }
    public Student Student { get; set; } = null!;
    public List<ChargeLine> Lines { get; set; } = [];
    public List<ChargeAdjustment> Adjustments { get; set; } = [];
    public List<PaymentAllocation> Payments { get; set; } = [];
    public List<CancellationCorrection> CancellationCorrections { get; } = [];
    public List<CompensationApplication> Compensations { get; } = [];
}

public sealed class ChargeLine
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid AcademyId { get; set; }
    public Guid MonthlyChargeId { get; set; }
    public Guid ClassGroupId { get; set; }
    public Guid TeachingServiceId { get; set; }
    public Guid EnrollmentId { get; set; }
    public Guid ClassSessionId { get; set; }
    public DateOnly SessionDate { get; set; }
    public DateTimeOffset? SupplementalAt { get; set; }
    public int BillableMinutes { get; set; }
    public decimal HourlyRate { get; set; }
    public decimal Amount { get; set; }
    public required string Description { get; set; }
}
