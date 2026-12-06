namespace Academy.Domain.Billing;

public sealed class ExpenseCategory
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid AcademyId { get; set; }
    public required string Name { get; set; }
    public required string NormalizedName { get; set; }
    public bool IsActive { get; set; } = true;
    public Guid Version { get; set; } = Guid.NewGuid();
}

public sealed class Expense
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid AcademyId { get; set; }
    public Guid CategoryId { get; set; }
    public required string CategoryName { get; set; }
    public required string Description { get; set; }
    public required string Currency { get; set; }
    public decimal Amount { get; set; }
    public DateOnly AccrualDate { get; set; }
    public Guid? OperationId { get; set; }
    public Guid? RecurringExpenseId { get; set; }
    public Guid? RecurringExpenseVersionId { get; set; }
    public DateOnly? OccurrenceMonth { get; set; }
    public int Revision { get; set; }
    public bool IsVoided { get; set; }
    public List<ExpensePayment> Payments { get; } = [];
    public List<ExpenseChange> Changes { get; } = [];
}

public sealed class ExpenseChange
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid AcademyId { get; set; }
    public Guid ExpenseId { get; set; }
    public Guid OperationId { get; set; }
    public int Number { get; set; }
    public required string Before { get; set; }
    public string? After { get; set; }
    public required string Reason { get; set; }
    public required string Actor { get; set; }
    public DateTimeOffset OccurredAt { get; set; }
}

public sealed class ExpensePayment
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid AcademyId { get; set; }
    public Guid ExpenseId { get; set; }
    public Guid OperationId { get; set; }
    public DateOnly PaymentDate { get; set; }
    public decimal Amount { get; set; }
    public required string RecordedBy { get; set; }
    public PaymentMethod Method { get; set; }
    public PaymentStatus Status { get; set; }
    public ExpensePaymentReversal? Reversal { get; set; }
}

public sealed class ExpensePaymentReversal
{
    public Guid AcademyId { get; set; }
    public Guid PaymentId { get; set; }
    public Guid OperationId { get; set; }
    public required string ReversedBy { get; set; }
    public required string Reason { get; set; }
    public DateTimeOffset ReversedAt { get; set; }
}

public sealed class RecurringExpense
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid AcademyId { get; set; }
    public Guid CreationOperationId { get; set; }
    public Guid Version { get; set; } = Guid.NewGuid();
    public DateOnly? EndsOn { get; set; }
    public List<RecurringExpenseVersion> Versions { get; } = [];
}

public sealed class RecurringExpenseVersion
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid AcademyId { get; set; }
    public Guid RuleId { get; set; }
    public Guid OperationId { get; set; }
    public int Revision { get; set; }
    public DateOnly EffectiveFrom { get; set; }
    public int DayOfMonth { get; set; }
    public Guid CategoryId { get; set; }
    public required string CategoryName { get; set; }
    public required string Description { get; set; }
    public required string Currency { get; set; }
    public decimal Amount { get; set; }

    public DateOnly OccurrenceDate(DateOnly month)
    {
        var day = Math.Min(DayOfMonth, DateTime.DaysInMonth(month.Year, month.Month));
        var configured = new DateOnly(month.Year, month.Month, day);
        return configured < EffectiveFrom ? EffectiveFrom : configured;
    }
}
