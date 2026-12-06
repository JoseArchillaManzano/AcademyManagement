using Academy.Application.Academies;
using Academy.Domain.Billing;
using Microsoft.EntityFrameworkCore;

namespace Academy.Infrastructure.Persistence;

public sealed record RecurringExpenseInput(Guid CategoryId, string Description, decimal Amount, int DayOfMonth, DateOnly EffectiveFrom);
public sealed record RecurringExpenseView(DateOnly Today, List<RecurringExpense> Rules);
public sealed record RecurringExpenseGeneration(int Added, List<DateOnly> ClosedMonths);

public sealed partial class AcademyStore
{
    public Task<RecurringExpenseView> RecurringExpensesAsync(string actor, Guid academy, CancellationToken token) =>
        WithTenantAccessAsync(actor, academy, AcademyRoles.Manage, false, async db =>
            new RecurringExpenseView(await ExpenseLocalDateAsync(db, token),
                await db.Set<RecurringExpense>().Include(r => r.Versions.OrderByDescending(v => v.EffectiveFrom)
                    .ThenByDescending(v => v.Revision)).OrderBy(r => r.EndsOn != null).ThenBy(r => r.Id).ToListAsync(token)), token);

    public Task<Guid> AddRecurringExpenseAsync(string actor, Guid academy, Guid operation, RecurringExpenseInput input,
        CancellationToken token) =>
        WithTenantAccessAsync(actor, academy, AcademyRoles.Manage, true, async db =>
        {
            ValidateExpenseOperation(operation);
            input = ValidateRecurringInput(input);
            var prior = await db.Set<RecurringExpenseVersion>().SingleOrDefaultAsync(v => v.OperationId == operation, token);
            if (prior is not null)
            {
                if (prior.Revision == 1 && MatchesRuleInput(prior, input)) return prior.RuleId;
                throw new DbUpdateConcurrencyException();
            }
            var rule = new RecurringExpense { AcademyId = academy, CreationOperationId = operation };
            var initial = await NewExpenseRuleVersion(db, rule.Id, operation, input, 1, token);
            var today = await ExpenseLocalDateAsync(db, token);
            var first = new DateOnly(initial.EffectiveFrom.Year, initial.EffectiveFrom.Month, 1);
            for (var month = first; month <= today; month = month.AddMonths(1))
            {
                if (initial.OccurrenceDate(month) <= today)
                    await RequireOpenFinancialPeriodAsync(db, month, token);
            }
            rule.Versions.Add(initial);
            db.Add(rule);
            await AddGroupAuditAsync(db, actor, rule.Id, "expense.rule_created", token);
            await db.SaveChangesAsync(token);
            return rule.Id;
        }, token);

    public Task<bool> ChangeRecurringExpenseAsync(string actor, Guid academy, Guid id, Guid expectedVersion, Guid operation,
        RecurringExpenseInput input, CancellationToken token) =>
        WithTenantAccessAsync(actor, academy, AcademyRoles.Manage, true, async db =>
        {
            ValidateExpenseOperation(operation);
            input = ValidateRecurringInput(input);
            var prior = await db.Set<RecurringExpenseVersion>().SingleOrDefaultAsync(v => v.OperationId == operation, token);
            if (prior is not null)
            {
                if (prior.RuleId == id && prior.Revision > 1 && MatchesRuleInput(prior, input)) return false;
                throw new DbUpdateConcurrencyException();
            }
            var rule = await GetExpenseRuleAsync(db, id, token);
            if (rule.Version != expectedVersion) throw new DbUpdateConcurrencyException();
            var today = await ExpenseLocalDateAsync(db, token);
            if (input.EffectiveFrom <= today || input.EffectiveFrom < rule.Versions.Min(v => v.EffectiveFrom) ||
                rule.EndsOn is DateOnly end && input.EffectiveFrom >= end)
                throw new ExpenseValidationException("La nueva versión requiere una fecha futura dentro de la vigencia de la regla.");
            var revision = rule.Versions.Max(v => v.Revision) + 1;
            var next = await NewExpenseRuleVersion(db, id, operation, input, revision, token);
            db.Add(next);
            rule.Version = Guid.NewGuid();
            await AddGroupAuditAsync(db, actor, next.Id, "expense.rule_version_created", token);
            await db.SaveChangesAsync(token);
            return true;
        }, token);

    public Task<bool> EndRecurringExpenseAsync(string actor, Guid academy, Guid id, Guid expectedVersion,
        DateOnly endExclusive, CancellationToken token) =>
        WithTenantAccessAsync(actor, academy, AcademyRoles.Manage, true, async db =>
        {
            var rule = await GetExpenseRuleAsync(db, id, token);
            if (rule.EndsOn == endExclusive) return false;
            if (rule.Version != expectedVersion) throw new DbUpdateConcurrencyException();
            if (rule.EndsOn is not null || endExclusive < await ExpenseLocalDateAsync(db, token))
                throw new ExpenseValidationException("Solo puedes finalizar una regla vigente con fecha de hoy o posterior.");
            rule.EndsOn = endExclusive;
            rule.Version = Guid.NewGuid();
            await AddGroupAuditAsync(db, actor, rule.Id, "expense.rule_ended", token);
            await db.SaveChangesAsync(token);
            return true;
        }, token);

    public async Task<int> GenerateDueExpensesAsync(string actor, Guid academy, CancellationToken token) =>
        (await GenerateDueExpensesReportAsync(actor, academy, token)).Added;

    public Task<RecurringExpenseGeneration> GenerateDueExpensesReportAsync(string actor, Guid academy, CancellationToken token) =>
        WithTenantAccessAsync(actor, academy, AcademyRoles.Manage, true, async db =>
        {
            var today = await ExpenseLocalDateAsync(db, token);
            var due = await PendingRecurringRowsAsync(db, today, null, token);
            if (due.Count == 0) return new RecurringExpenseGeneration(0, []);

            var profileId = await db.Profiles.Select(p => p.Id).SingleAsync(token);
            var skipped = new List<DateOnly>();
            var added = 0;
            foreach (var group in due.GroupBy(e => e.OccurrenceMonth!.Value).OrderBy(g => g.Key))
            {
                var period = await LockFinancialPeriodAsync(db, group.Key, Guid.NewGuid(), token);
                if (period.Closed)
                {
                    skipped.Add(group.Key);
                    continue;
                }
                foreach (var expense in group)
                {
                    db.Add(expense);
                    db.Audit.Add(new AuditEntry { AcademyId = academy, ProfileId = profileId, ActorId = actor,
                        SubjectId = expense.Id.ToString(), Action = "expense.recurring_generated" });
                    added++;
                }
            }

            if (added > 0) await db.SaveChangesAsync(token);
            return new RecurringExpenseGeneration(added, skipped);
        }, token);

    private static async Task<List<Expense>> PendingRecurringRowsAsync(BusinessDb db, DateOnly today, DateOnly? onlyMonth,
        CancellationToken token)
    {
        var rules = await db.Set<RecurringExpense>().Include(r => r.Versions)
                .OrderBy(r => r.Id).ToListAsync(token);
        // A voided occurrence still occupies the rule/month key and must never be recreated.
        var occurrences = (await db.Set<Expense>().Where(e => e.RecurringExpenseId != null && (onlyMonth == null || e.OccurrenceMonth == onlyMonth))
            .Select(e => new { e.RecurringExpenseId, e.OccurrenceMonth }).ToListAsync(token))
            .ToLookup(e => e.RecurringExpenseId!.Value, e => e.OccurrenceMonth!.Value);
        var due = new List<Expense>();
        foreach (var rule in rules)
        {
            var versions = rule.Versions.GroupBy(v => v.EffectiveFrom).OrderBy(g => g.Key)
                .Select(g => g.MaxBy(v => v.Revision)!).ToArray();
            var first = versions[0].EffectiveFrom;
            if (rule.EndsOn <= first || first > today) continue;
            var cutoff = rule.EndsOn is DateOnly end && end <= today ? end.AddDays(-1) : today;
            var lastMonth = new DateOnly(cutoff.Year, cutoff.Month, 1);
            var firstMonth = new DateOnly(first.Year, first.Month, 1);
            var existing = occurrences[rule.Id].ToHashSet();
            for (var month = onlyMonth ?? firstMonth; month <= lastMonth && (onlyMonth == null || month == onlyMonth); month = month.AddMonths(1))
            {
                token.ThrowIfCancellationRequested();
                if (month < firstMonth || existing.Contains(month)) continue;
                var monthCutoff = month == lastMonth ? cutoff : month.AddMonths(1).AddDays(-1);
                for (var index = 0; index < versions.Length && versions[index].EffectiveFrom <= monthCutoff; index++)
                {
                    var current = versions[index];
                    var date = current.OccurrenceDate(month);
                    // An occurrence that already fell due belongs to the version active on that date.
                    if (index + 1 < versions.Length && date >= versions[index + 1].EffectiveFrom) continue;
                    if (date > monthCutoff) break;

                    due.Add(new Expense { AcademyId = db.TenantId, CategoryId = current.CategoryId,
                        CategoryName = current.CategoryName, Description = current.Description, Currency = current.Currency,
                        Amount = current.Amount, AccrualDate = date, RecurringExpenseId = rule.Id,
                        RecurringExpenseVersionId = current.Id, OccurrenceMonth = month });
                    break;
                }
            }
        }
        return due;
    }

    private static async Task<RecurringExpense> GetExpenseRuleAsync(BusinessDb db, Guid id, CancellationToken token) =>
        await db.Set<RecurringExpense>().Include(r => r.Versions).SingleOrDefaultAsync(r => r.Id == id, token)
            ?? throw new UnauthorizedAccessException();

    private static RecurringExpenseInput ValidateRecurringInput(RecurringExpenseInput input)
    {
        if (input.DayOfMonth is < 1 or > 31) throw new ExpenseValidationException("Indica un día mensual entre 1 y 31.");
        return input with { Description = ValidateExpenseDetails(input.Description, input.Amount, input.EffectiveFrom) };
    }

    private static bool MatchesRuleInput(RecurringExpenseVersion version, RecurringExpenseInput input) =>
        version.CategoryId == input.CategoryId && version.Description == input.Description && version.Amount == input.Amount &&
        version.DayOfMonth == input.DayOfMonth && version.EffectiveFrom == input.EffectiveFrom;

    private static async Task<RecurringExpenseVersion> NewExpenseRuleVersion(BusinessDb db, Guid rule, Guid operation,
        RecurringExpenseInput input, int revision, CancellationToken token)
    {
        var category = await ExpenseCategoryForNewRecord(db, input.CategoryId, token);
        return new RecurringExpenseVersion { AcademyId = db.TenantId, RuleId = rule, OperationId = operation,
            Revision = revision, EffectiveFrom = input.EffectiveFrom, DayOfMonth = input.DayOfMonth,
            CategoryId = input.CategoryId, CategoryName = category.Name, Description = input.Description,
            Currency = await BillingCurrencyAsync(db, token), Amount = input.Amount };
    }
}
