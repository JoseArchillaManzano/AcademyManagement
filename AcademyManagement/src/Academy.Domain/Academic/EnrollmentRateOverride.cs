namespace Academy.Domain.Academic;

public sealed class EnrollmentRateOverride
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid AcademyId { get; set; }
    public Guid ClassGroupId { get; set; }
    public Guid EnrollmentId { get; set; }
    public decimal PricePerHour { get; set; }
    public DateOnly ValidFrom { get; set; }
    public DateOnly? ValidTo { get; set; }
    public required string Reason { get; set; }
}
