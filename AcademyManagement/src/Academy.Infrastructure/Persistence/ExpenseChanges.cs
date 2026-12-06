using System.Text.Json;
using Academy.Application.Academies;
using Academy.Domain.Billing;
using Microsoft.EntityFrameworkCore;

namespace Academy.Infrastructure.Persistence;

public sealed record ExpenseCorrection(Guid CategoryId, string Description, decimal Amount, DateOnly AccrualDate);
public sealed record ExpenseValues(Guid CategoryId, string Category, string Description, decimal Amount, DateOnly AccrualDate)
{
    internal static ExpenseValues From(Expense expense) =>
        new(expense.CategoryId, expense.CategoryName, expense.Description, expense.Amount, expense.AccrualDate);

    internal static ExpenseValues Read(string snapshot) => JsonSerializer.Deserialize<ExpenseValues>(snapshot)
        ?? throw new InvalidOperationException("The expense snapshot is invalid.");

    internal bool Matches(ExpenseCorrection correction) => CategoryId == correction.CategoryId &&
        Description == correction.Description && Amount == correction.Amount && AccrualDate == correction.AccrualDate;
}

public sealed record ExpenseChangeView(int Number, string Reason, string Actor, DateTimeOffset OccurredAt,
    ExpenseValues Before, ExpenseValues? After);

public sealed partial class AcademyStore
{
    public Task<bool> CorrectExpenseAsync(string actor, Guid academy, Guid id, int expectedRevision, Guid operation,
        ExpenseCorrection correction, string reason, CancellationToken token) =>
        ChangeExpenseAsync(actor, academy, id, expectedRevision, operation, correction, reason, token);

    public Task<bool> VoidExpenseAsync(string actor, Guid academy, Guid id, int expectedRevision, Guid operation,
        string reason, CancellationToken token) =>
        ChangeExpenseAsync(actor, academy, id, expectedRevision, operation, null, reason, token);

    private Task<bool> ChangeExpenseAsync(string actor, Guid academy, Guid id, int expectedRevision, Guid operation,
        ExpenseCorrection? correction, string reason, CancellationToken token) =>
        WithTenantAccessAsync(actor, academy, AcademyRoles.Manage, true, async db =>
        {
            ValidateExpenseOperation(operation);
            reason = ExpenseText(reason, 500, "Introduce un motivo de hasta 500 caracteres.");
            if (correction is not null)
                correction = correction with { Description = ValidateExpenseDetails(correction.Description, correction.Amount, correction.AccrualDate) };

            var replay = await db.Set<ExpenseChange>().SingleOrDefaultAsync(c => c.OperationId == operation, token);
            if (replay is not null)
            {
                if (replay.ExpenseId == id && replay.Number == expectedRevision + 1 && replay.Actor == actor &&
                    replay.Reason == reason && (replay.After is null ? correction is null :
                        correction is not null && ExpenseValues.Read(replay.After).Matches(correction))) return false;
                throw new DbUpdateConcurrencyException();
            }

            var expense = await db.Set<Expense>().Include(e => e.Payments).SingleOrDefaultAsync(e => e.Id == id, token)
                ?? throw new UnauthorizedAccessException();
            if (expense.Revision != expectedRevision) throw new DbUpdateConcurrencyException();
            if (expense.IsVoided || expense.Payments.Any(p => p.Status == PaymentStatus.Posted))
                throw new ExpenseValidationException("La operación requiere un gasto vigente sin pagos vigentes.");

            var before = ExpenseValues.From(expense);
            if (correction is not null && before.Matches(correction))
                throw new ExpenseValidationException("Modifica algún dato del gasto antes de confirmar la corrección.");

            var (originalMonth, _) = MonthRange(expense.AccrualDate);
            var (newMonth, _) = MonthRange(correction?.AccrualDate ?? expense.AccrualDate);
            if (expense.OccurrenceMonth is DateOnly occurrence && newMonth != occurrence)
                throw new ExpenseValidationException("La fecha de un gasto recurrente debe quedar dentro de su mes de origen.");

            foreach (var month in new[] { originalMonth, newMonth }.Distinct().Order())
                await RequireOpenFinancialPeriodAsync(db, month, token);

            if (correction is null)
                expense.IsVoided = true;
            else
            {
                if (correction.CategoryId != expense.CategoryId)
                {
                    var category = await ExpenseCategoryForNewRecord(db, correction.CategoryId, token);
                    expense.CategoryId = category.Id;
                    expense.CategoryName = category.Name;
                }

                expense.Description = correction.Description;
                expense.Amount = correction.Amount;
                expense.AccrualDate = correction.AccrualDate;
            }

            expense.Revision++;
            var change = new ExpenseChange { AcademyId = academy, ExpenseId = id, OperationId = operation,
                Number = expense.Revision, Reason = reason, Actor = actor, OccurredAt = DateTimeOffset.UtcNow,
                Before = JsonSerializer.Serialize(before),
                After = expense.IsVoided ? null : JsonSerializer.Serialize(ExpenseValues.From(expense)) };
            db.Add(change);
            await AddGroupAuditAsync(db, actor, id, expense.IsVoided ? "expense.voided" : "expense.corrected", token);
            await db.SaveChangesAsync(token);
            return true;
        }, token);
}
