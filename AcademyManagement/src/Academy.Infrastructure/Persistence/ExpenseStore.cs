using Academy.Application.Academies;
using Academy.Domain.Billing;
using Microsoft.EntityFrameworkCore;

namespace Academy.Infrastructure.Persistence;

public enum ExpenseDateBasis { Accrual, Payment }

public sealed record ExpensePaymentView(Guid Id, DateOnly Date, decimal Amount, PaymentMethod Method, PaymentStatus Status,
    string? ReversalReason);
public sealed record ExpenseRow(Guid Id, string Category, string Description, DateOnly AccrualDate, decimal Amount, string Currency,
    bool Recurring, bool IsVoided, int Revision, List<ExpensePaymentView> Payments, List<ExpenseChangeView> Changes)
{
    public Guid CategoryId { get; init; }
    public bool IsPaid => Payments.Any(p => p.Status == PaymentStatus.Posted);
}
public sealed record ExpensePeriodTotal(string Currency, decimal Accrued, decimal Paid);
public sealed record ExpensePeriod(DateOnly From, DateOnly Through, DateOnly Today, List<ExpenseRow> Rows, List<ExpensePeriodTotal> Totals);

public sealed partial class AcademyStore
{
    public Task<List<ExpenseCategory>> ExpenseCategoriesAsync(string actor, Guid academy, CancellationToken token) =>
        WithTenantAccessAsync(actor, academy, AcademyRoles.Manage, false,
            db => db.Set<ExpenseCategory>().OrderByDescending(c => c.IsActive).ThenBy(c => c.Name).ToListAsync(token), token);

    public Task<Guid> SaveExpenseCategoryAsync(string actor, Guid academy, Guid? id, Guid? version, string name, bool active,
        CancellationToken token) =>
        WithTenantAccessAsync(actor, academy, AcademyRoles.Manage, true, async db =>
        {
            name = ExpenseText(name, 120, "Escribe un nombre de categoría de hasta 120 caracteres.");
            var normalized = name.ToUpperInvariant();
            if (await db.Set<ExpenseCategory>().AnyAsync(c => c.Id != id && c.NormalizedName == normalized, token))
                throw new ExpenseValidationException("Ya existe una categoría con ese nombre.");

            var category = id is Guid key
                ? await db.Set<ExpenseCategory>().SingleOrDefaultAsync(c => c.Id == key, token) ?? throw new UnauthorizedAccessException()
                : new ExpenseCategory { AcademyId = academy, Name = name, NormalizedName = normalized };
            if (id is null)
                db.Add(category);
            else if (category.Version != version)
                throw new DbUpdateConcurrencyException();
            else if (category.Name == name && category.IsActive == active)
                return category.Id;

            category.Name = name;
            category.NormalizedName = normalized;
            category.IsActive = active;
            category.Version = Guid.NewGuid();
            await AddGroupAuditAsync(db, actor, category.Id, id is null ? "expense.category_created" : "expense.category_updated", token);
            await db.SaveChangesAsync(token);
            return category.Id;
        }, token);

    public Task<ExpensePeriod> ExpensesAsync(string actor, Guid academy, DateOnly? from, DateOnly? through,
        Guid? categoryId, ExpenseDateBasis basis, CancellationToken token, bool fullMonth = false) =>
        WithTenantAccessAsync(actor, academy, AcademyRoles.Manage, false, async (directory, db) =>
        {
            var today = await ExpenseLocalDateAsync(db, token);
            var first = from ?? new DateOnly(today.Year, today.Month, 1);
            var last = through ?? (fullMonth ? new DateOnly(first.Year, first.Month, DateTime.DaysInMonth(first.Year, first.Month)) : today);
            if (first > last || !Enum.IsDefined(basis)) throw new ExpenseValidationException("Indica un periodo y un tipo de fecha válidos.");
            if (categoryId is Guid id && !await db.Set<ExpenseCategory>().AnyAsync(c => c.Id == id, token))
                throw new UnauthorizedAccessException();

            var expenses = db.Set<Expense>().Where(e => categoryId == null || e.CategoryId == categoryId);
            var accrued = expenses.Where(e => e.AccrualDate >= first && e.AccrualDate <= last);
            var paid = from expense in expenses
                       from payment in expense.Payments
                       where payment.Status == PaymentStatus.Posted && payment.PaymentDate >= first && payment.PaymentDate <= last
                       select new { expense.Currency, payment.Amount };
            var accrualTotals = await accrued.Where(e => !e.IsVoided).GroupBy(e => e.Currency)
                .ToDictionaryAsync(g => g.Key, g => g.Sum(e => e.Amount), token);
            var paymentTotals = await paid.GroupBy(e => e.Currency)
                .ToDictionaryAsync(g => g.Key, g => g.Sum(e => e.Amount), token);
            var totals = accrualTotals.Keys.Union(paymentTotals.Keys).Order()
                .Select(currency => new ExpensePeriodTotal(currency, accrualTotals.GetValueOrDefault(currency),
                    paymentTotals.GetValueOrDefault(currency))).ToList();

            var selected = basis == ExpenseDateBasis.Accrual ? accrued :
                expenses.Where(e => e.Payments.Any(p => p.PaymentDate >= first && p.PaymentDate <= last));
            var records = await selected.OrderByDescending(e => e.AccrualDate).ThenBy(e => e.Description).ThenBy(e => e.Id)
                .Select(e => new
                {
                    e.Id, e.CategoryId, e.CategoryName, e.Description, e.AccrualDate, e.Amount, e.Currency, e.RecurringExpenseId,
                    e.IsVoided, e.Revision,
                    Changes = e.Changes.OrderByDescending(c => c.Number).ToList(),
                    Payments = e.Payments.OrderByDescending(p => p.PaymentDate).ThenByDescending(p => p.Id)
                        .Select(p => new ExpensePaymentView(p.Id, p.PaymentDate, p.Amount, p.Method, p.Status,
                            p.Reversal == null ? null : p.Reversal.Reason)).ToList()
                }).AsSplitQuery().ToListAsync(token);
            var actorIds = records.SelectMany(e => e.Changes).Select(c => c.Actor).Distinct().ToArray();
            var actors = await directory.Users.Where(u => actorIds.Contains(u.Id))
                .ToDictionaryAsync(u => u.Id, u => u.Name == "" ? u.Email : u.Name, token);
            var zone = await SessionTimeZoneAsync(db, token);
            var rows = records.Select(e => new ExpenseRow(e.Id, e.CategoryName, e.Description, e.AccrualDate, e.Amount,
                e.Currency, e.RecurringExpenseId != null, e.IsVoided, e.Revision, e.Payments, e.Changes.Select(c =>
                    new ExpenseChangeView(c.Number, c.Reason, actors.GetValueOrDefault(c.Actor) ?? c.Actor,
                        TimeZoneInfo.ConvertTime(c.OccurredAt, zone), ExpenseValues.Read(c.Before),
                        c.After is null ? null : ExpenseValues.Read(c.After))).ToList()) { CategoryId = e.CategoryId }).ToList();
            return new ExpensePeriod(first, last, today, rows, totals);
        }, token);

    public Task<Guid> AddExpenseAsync(string actor, Guid academy, Guid operation, Guid categoryId, string description, decimal amount,
        DateOnly accrualDate, CancellationToken token) =>
        WithTenantAccessAsync(actor, academy, AcademyRoles.Manage, true, async db =>
        {
            ValidateExpenseOperation(operation);
            description = ValidateExpenseDetails(description, amount, accrualDate);
            var existing = await db.Set<Expense>().SingleOrDefaultAsync(e => e.OperationId == operation, token);
            if (existing is not null)
            {
                var firstChange = await db.Set<ExpenseChange>().Where(c => c.ExpenseId == existing.Id)
                    .OrderBy(c => c.Number).Select(c => c.Before).FirstOrDefaultAsync(token);
                var original = firstChange is null ? ExpenseValues.From(existing) : ExpenseValues.Read(firstChange);
                if (original.Matches(new ExpenseCorrection(categoryId, description, amount, accrualDate))) return existing.Id;
                throw new DbUpdateConcurrencyException();
            }

            var category = await ExpenseCategoryForNewRecord(db, categoryId, token);
            await RequireOpenFinancialPeriodAsync(db, accrualDate, token);
            var expense = new Expense { AcademyId = academy, OperationId = operation, CategoryId = category.Id,
                CategoryName = category.Name, Description = description, Currency = await BillingCurrencyAsync(db, token),
                Amount = amount, AccrualDate = accrualDate };
            db.Add(expense);
            await AddGroupAuditAsync(db, actor, expense.Id, "expense.created", token);
            await db.SaveChangesAsync(token);
            return expense.Id;
        }, token);

    public Task<bool> RegisterExpensePaymentAsync(string actor, Guid academy, Guid expenseId, Guid operation,
        decimal expectedAmount, DateOnly date, PaymentMethod method, CancellationToken token, int? expectedRevision = null) =>
        WithTenantAccessAsync(actor, academy, AcademyRoles.Manage, true, async db =>
        {
            ValidateExpenseOperation(operation);
            if (date == default || !Enum.IsDefined(method) || date > await ExpenseLocalDateAsync(db, token))
                throw new ExpenseValidationException("Indica un método y una fecha efectiva de pago anterior o igual a hoy.");
            var existing = await db.Set<ExpensePayment>().SingleOrDefaultAsync(p => p.OperationId == operation, token);
            if (existing is not null)
            {
                if (existing.ExpenseId == expenseId && existing.RecordedBy == actor && existing.Amount == expectedAmount &&
                    existing.PaymentDate == date && existing.Method == method) return false;
                throw new DbUpdateConcurrencyException();
            }

            var expense = await db.Set<Expense>().Include(e => e.Payments).SingleOrDefaultAsync(e => e.Id == expenseId, token)
                ?? throw new UnauthorizedAccessException();
            if (expectedRevision is int revision && expense.Revision != revision) throw new DbUpdateConcurrencyException();
            if (expense.IsVoided || expense.Amount != expectedAmount || expense.Payments.Any(p => p.Status == PaymentStatus.Posted))
                throw new ExpenseValidationException("El pago debe cubrir todo el importe de un gasto pendiente.");
            await RequireOpenFinancialPeriodAsync(db, date, token);
            var payment = new ExpensePayment { AcademyId = academy, ExpenseId = expenseId, OperationId = operation,
                Amount = expense.Amount, PaymentDate = date, Method = method, RecordedBy = actor };
            db.Add(payment);
            await AddGroupAuditAsync(db, actor, payment.Id, "expense.payment_recorded", token);
            await db.SaveChangesAsync(token);
            return true;
        }, token);

    public Task<bool> VoidExpensePaymentAsync(string actor, Guid academy, Guid expenseId, Guid paymentId, Guid operation,
        string reason, CancellationToken token) =>
        WithTenantAccessAsync(actor, academy, AcademyRoles.Manage, true, async db =>
        {
            ValidateExpenseOperation(operation);
            reason = ExpenseText(reason, 500, "Introduce un motivo de anulación de hasta 500 caracteres.");
            var payment = await db.Set<ExpensePayment>().SingleOrDefaultAsync(p => p.Id == paymentId && p.ExpenseId == expenseId, token)
                ?? throw new UnauthorizedAccessException();
            var existing = await db.Set<ExpensePaymentReversal>().SingleOrDefaultAsync(r => r.OperationId == operation, token);
            if (existing is not null)
            {
                if (existing.PaymentId == paymentId && existing.ReversedBy == actor && existing.Reason == reason) return false;
                throw new DbUpdateConcurrencyException();
            }
            if (payment.Status != PaymentStatus.Posted) throw new ExpenseValidationException("El registro de pago ya está anulado.");
            await RequireOpenFinancialPeriodAsync(db, payment.PaymentDate, token);
            payment.Status = PaymentStatus.Voided;
            db.Add(new ExpensePaymentReversal { AcademyId = academy, PaymentId = paymentId, OperationId = operation,
                Reason = reason, ReversedBy = actor, ReversedAt = DateTimeOffset.UtcNow });
            await AddGroupAuditAsync(db, actor, paymentId, "expense.payment_voided", token);
            await db.SaveChangesAsync(token);
            return true;
        }, token);

    private static async Task<ExpenseCategory> ExpenseCategoryForNewRecord(BusinessDb db, Guid id, CancellationToken token)
    {
        var category = await db.Set<ExpenseCategory>().SingleOrDefaultAsync(c => c.Id == id, token)
            ?? throw new UnauthorizedAccessException();
        if (!category.IsActive) throw new ExpenseValidationException("Selecciona una categoría activa.");
        return category;
    }

    private static string ValidateExpenseDetails(string description, decimal amount, DateOnly date)
    {
        if (amount <= 0 || amount > 999999999999.99m || decimal.Round(amount, 2) != amount || date == default)
            throw new ExpenseValidationException("Indica una fecha y un importe positivo con un máximo de dos decimales.");
        return ExpenseText(description, 240, "Escribe un concepto de hasta 240 caracteres.");
    }

    private static string ExpenseText(string text, int limit, string error)
    {
        text = text.Trim();
        if (text.Length == 0 || text.Length > limit) throw new ExpenseValidationException(error);
        return text;
    }

    private async Task<DateOnly> ExpenseLocalDateAsync(BusinessDb db, CancellationToken token)
    {
        var zone = await SessionTimeZoneAsync(db, token);
        var now = (expenseClock ?? TimeProvider.System).GetUtcNow();
        return DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime);
    }

    private static void ValidateExpenseOperation(Guid operation)
    {
        if (operation == Guid.Empty) throw new ExpenseValidationException("La operación requiere un identificador válido.");
    }
}

public sealed class ExpenseValidationException(string message) : InvalidOperationException(message);
