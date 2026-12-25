using Academy.Domain.Billing;
using Academy.Domain.Teachers;
using Academy.Infrastructure.Persistence;
using Academy.Testing;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit;

namespace Academy.IntegrationTests;

public sealed class ExpenseTests
{
    [Fact]
    public async Task MonthlyGenerationClampsShortMonthsAndIsIdempotentAcrossConcurrentRuns()
    {
        await using var scenario = await Scenario.CreateAsync(new DateOnly(2027, 3, 31));
        var input = new RecurringExpenseInput(scenario.Category, "Alquiler", 100m, 31, new DateOnly(2027, 1, 1));
        var operation = Guid.NewGuid();
        var rule = await scenario.Store.AddRecurringExpenseAsync(scenario.Owner, scenario.Academy, operation, input, default);
        Assert.Equal(rule, await scenario.Store.AddRecurringExpenseAsync(scenario.Owner, scenario.Academy, operation, input, default));

        var generated = await Task.WhenAll(scenario.GenerateAsync(), scenario.GenerateAsync());
        Assert.Equal(new[] { 0, 3 }, generated.Order());
        var rows = (await scenario.ReadAsync(new DateOnly(2027, 1, 1), new DateOnly(2027, 3, 31))).Rows;
        Assert.Equal(new[] { new DateOnly(2027, 1, 31), new DateOnly(2027, 2, 28), new DateOnly(2027, 3, 31) },
            rows.OrderBy(r => r.AccrualDate).Select(r => r.AccrualDate));
        Assert.All(rows, row =>
        {
            Assert.True(row.Recurring);
            Assert.False(row.IsPaid);
            Assert.Empty(row.Payments);
        });
        Assert.Equal(0, await scenario.GenerateAsync());
        var saved = Assert.Single((await scenario.Store.RecurringExpensesAsync(scenario.Owner, scenario.Academy, default)).Rules);
        Assert.Equal(31, Assert.Single(saved.Versions).DayOfMonth);
        Assert.Equal(3, await scenario.AuditCountAsync("expense.recurring_generated"));
    }

    [Fact]
    public async Task FutureVersionUsesItsEffectiveDateForTheUnissuedMonthAndKeepsExistingOccurrences()
    {
        await using var scenario = await Scenario.CreateAsync(new DateOnly(2027, 2, 5));
        var start = new DateOnly(2027, 2, 1);
        var later = await scenario.AddRuleAsync("Pendiente de emitir", 28, start);
        var already = await scenario.AddRuleAsync("Emitido", 1, start);
        Assert.Equal(1, await scenario.GenerateAsync());

        var effective = new DateOnly(2027, 2, 15);
        var laterRule = await scenario.GetRuleAsync(later);
        await Assert.ThrowsAsync<ExpenseValidationException>(() => scenario.Store.ChangeRecurringExpenseAsync(
            scenario.Owner, scenario.Academy, later, laterRule.Version, Guid.NewGuid(),
            new(scenario.Category, "Fecha inválida", 30m, 3, new DateOnly(2027, 2, 5)), default));
        var change = Guid.NewGuid();
        var revision = new RecurringExpenseInput(scenario.Category, "Versión nueva", 30m, 3, effective);
        Assert.True(await scenario.Store.ChangeRecurringExpenseAsync(
            scenario.Owner, scenario.Academy, later, laterRule.Version, change, revision, default));
        Assert.False(await scenario.Store.ChangeRecurringExpenseAsync(
            scenario.Owner, scenario.Academy, later, laterRule.Version, change, revision, default));
        var alreadyRule = await scenario.GetRuleAsync(already);
        await scenario.Store.ChangeRecurringExpenseAsync(scenario.Owner, scenario.Academy, already, alreadyRule.Version,
            Guid.NewGuid(), new(scenario.Category, "Emitido actualizado", 60m, 3, effective), default);

        scenario.Clock.Today = effective.AddDays(-1);
        Assert.Equal(0, await scenario.GenerateAsync());
        scenario.Clock.Today = effective;
        Assert.Equal(1, await scenario.GenerateAsync());
        var rows = (await scenario.ReadAsync(start, effective)).Rows;
        var unchanged = Assert.Single(rows, r => r.Description == "Emitido");
        Assert.Equal(start, unchanged.AccrualDate);
        Assert.Equal(20m, unchanged.Amount);
        var changed = Assert.Single(rows, r => r.Description == "Versión nueva");
        Assert.Equal(effective, changed.AccrualDate);
        Assert.Equal(30m, changed.Amount);
        Assert.Equal(2, (await scenario.GetRuleAsync(later)).Versions.Count);

        scenario.Clock.Today = new DateOnly(2027, 3, 3);
        Assert.Equal(2, await scenario.GenerateAsync());
        Assert.All((await scenario.ReadAsync(scenario.Clock.Today, scenario.Clock.Today)).Rows,
            row => Assert.Equal(scenario.Clock.Today, row.AccrualDate));
        var latestRule = await scenario.GetRuleAsync(later);
        var ends = new DateOnly(2027, 4, 1);
        Assert.True(await scenario.Store.EndRecurringExpenseAsync(scenario.Owner, scenario.Academy, later, latestRule.Version, ends, default));
        Assert.False(await scenario.Store.EndRecurringExpenseAsync(scenario.Owner, scenario.Academy, later, latestRule.Version, ends, default));
        scenario.Clock.Today = new DateOnly(2027, 5, 5);
        Assert.Equal(2, await scenario.GenerateAsync());
        Assert.All((await scenario.ReadAsync(ends, scenario.Clock.Today)).Rows, row => Assert.Equal("Emitido actualizado", row.Description));
        Assert.Equal(1, await scenario.AuditCountAsync("expense.rule_ended"));
        Assert.Equal(2, await scenario.AuditCountAsync("expense.rule_version_created"));
    }

    [Fact]
    public async Task RecoveringAnOverdueOccurrenceKeepsTheVersionThatWasInForceWhenItFellDue()
    {
        var due = new DateOnly(2027, 2, 5);
        var effective = due.AddDays(10);
        await using var scenario = await Scenario.CreateAsync(due.AddDays(1));
        var id = await scenario.AddRuleAsync("Obligación original", due.Day, due.AddDays(-4));
        var rule = await scenario.GetRuleAsync(id);
        await scenario.Store.ChangeRecurringExpenseAsync(scenario.Owner, scenario.Academy, id, rule.Version,
            Guid.NewGuid(), new(scenario.Category, "Obligación nueva", 75m, 2, effective), default);

        scenario.Clock.Today = effective.AddDays(3);
        Assert.Equal(1, await scenario.GenerateAsync());
        var recovered = Assert.Single((await scenario.ReadAsync(due, scenario.Clock.Today)).Rows);
        Assert.Equal(due, recovered.AccrualDate);
        Assert.Equal("Obligación original", recovered.Description);
        Assert.Equal(20m, recovered.Amount);
        Assert.Equal(0, await scenario.GenerateAsync());

        scenario.Clock.Today = new DateOnly(2027, 3, 2);
        Assert.Equal(1, await scenario.GenerateAsync());
        var following = Assert.Single((await scenario.ReadAsync(scenario.Clock.Today, scenario.Clock.Today)).Rows);
        Assert.Equal(75m, following.Amount);
    }

    [Fact]
    public async Task ExpensePaymentUsesItsOwnDateAndCanBeVoidedOnceWithoutChangingAccrual()
    {
        await using var scenario = await Scenario.CreateAsync(new DateOnly(2027, 3, 5));
        var accrual = new DateOnly(2027, 2, 28);
        var paymentDate = new DateOnly(2027, 3, 2);
        var operation = Guid.NewGuid();
        var expense = await scenario.Store.AddExpenseAsync(scenario.Owner, scenario.Academy, operation,
            scenario.Category, "Material de aula", 120.25m, accrual, default);
        Assert.Equal(expense, await scenario.Store.AddExpenseAsync(scenario.Owner, scenario.Academy, operation,
            scenario.Category, "Material de aula", 120.25m, accrual, default));

        await Assert.ThrowsAsync<ExpenseValidationException>(() => scenario.Store.RegisterExpensePaymentAsync(
            scenario.Owner, scenario.Academy, expense, Guid.NewGuid(), 20m, paymentDate, PaymentMethod.Bizum, default));
        var payOperation = Guid.NewGuid();
        var payments = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => scenario.Store.RegisterExpensePaymentAsync(
            scenario.Owner, scenario.Academy, expense, payOperation, 120.25m, paymentDate, PaymentMethod.Bizum, default)));
        Assert.Single(payments, changed => changed);
        await Assert.ThrowsAsync<ExpenseValidationException>(() => scenario.Store.RegisterExpensePaymentAsync(
            scenario.Owner, scenario.Academy, expense, Guid.NewGuid(), 120.25m, paymentDate, PaymentMethod.Cash, default));

        var february = await scenario.ReadAsync(accrual, accrual);
        Assert.Equal(120.25m, Assert.Single(february.Totals).Accrued);
        Assert.Equal(0m, Assert.Single(february.Totals).Paid);
        var march = await scenario.ReadAsync(paymentDate, paymentDate, ExpenseDateBasis.Payment);
        Assert.Equal(0m, Assert.Single(march.Totals).Accrued);
        Assert.Equal(120.25m, Assert.Single(march.Totals).Paid);
        var payment = Assert.Single(Assert.Single(march.Rows).Payments);

        var correction = Guid.NewGuid();
        var reversals = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => scenario.Store.VoidExpensePaymentAsync(
            scenario.Owner, scenario.Academy, expense, payment.Id, correction, "Registro erróneo", default)));
        Assert.Single(reversals, changed => changed);
        var corrected = await scenario.ReadAsync(paymentDate, paymentDate, ExpenseDateBasis.Payment);
        Assert.Empty(corrected.Totals);
        var correctedExpense = Assert.Single(corrected.Rows);
        Assert.False(correctedExpense.IsPaid);
        Assert.Equal(accrual, correctedExpense.AccrualDate);
        var historical = Assert.Single(correctedExpense.Payments);
        Assert.Equal(paymentDate, historical.Date);
        Assert.Equal(120.25m, historical.Amount);
        Assert.Equal(PaymentStatus.Voided, historical.Status);
        Assert.Equal("Registro erróneo", historical.ReversalReason);
        Assert.Equal(120.25m, Assert.Single((await scenario.ReadAsync(accrual, accrual)).Totals).Accrued);
        Assert.Equal(1, await scenario.AuditCountAsync("expense.payment_recorded"));
        Assert.Equal(1, await scenario.AuditCountAsync("expense.payment_voided"));
        await scenario.CheckEconomicSourcesAreSeparateAsync();
    }

    [Fact]
    public async Task CorrectsAndVoidsAnUnpaidExpenseWithAuditedHistoryAndOpenAccrualMonths()
    {
        var now = DateTime.UtcNow;
        var source = new DateOnly(now.Year, now.Month, 1).AddMonths(-2);
        var target = source.AddMonths(1);
        await using var scenario = await Scenario.CreateAsync(target.AddDays(10));
        var store = scenario.Store;
        var owner = scenario.Owner;
        var academy = scenario.Academy;
        var creation = Guid.NewGuid();
        var id = await store.AddExpenseAsync(owner, academy, creation, scenario.Category, "Original", 40m, source, default);
        var correction = new ExpenseCorrection(scenario.Category, "Corregido", 25m, target);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            store.CorrectExpenseAsync(scenario.ForeignOwner, scenario.ForeignAcademy, id, 0, Guid.NewGuid(), correction, "Error", default));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            store.VoidExpenseAsync(scenario.Teacher, academy, id, 0, Guid.NewGuid(), "Error", default));

        var old = await store.FinancialPeriodAsync(owner, academy, source, default);
        await store.CloseFinancialPeriodAsync(owner, academy, source, old.Version, Guid.NewGuid(), "Cierre origen", default);
        await Assert.ThrowsAsync<FinancialPeriodClosedException>(() =>
            store.VoidExpenseAsync(owner, academy, id, 0, Guid.NewGuid(), "Error", default));
        await Assert.ThrowsAsync<FinancialPeriodClosedException>(() =>
            store.CorrectExpenseAsync(owner, academy, id, 0, Guid.NewGuid(), correction, "Error", default));
        var closed = await store.FinancialPeriodAsync(owner, academy, source, default);
        await store.ReopenFinancialPeriodAsync(owner, academy, source, closed.Version, Guid.NewGuid(), "Revisión", default);

        var openTarget = await store.FinancialPeriodAsync(owner, academy, target, default);
        await Assert.ThrowsAsync<FinancialPeriodValidationException>(() =>
            store.CloseFinancialPeriodAsync(owner, academy, target, openTarget.Version, Guid.NewGuid(), "Cierre anticipado", default));
        scenario.Clock.Today = target.AddMonths(1);

        var destination = await store.FinancialPeriodAsync(owner, academy, target, default);
        await store.CloseFinancialPeriodAsync(owner, academy, target, destination.Version, Guid.NewGuid(), "Cierre destino", default);
        await Assert.ThrowsAsync<FinancialPeriodClosedException>(() =>
            store.CorrectExpenseAsync(owner, academy, id, 0, Guid.NewGuid(), correction, "Error", default));
        destination = await store.FinancialPeriodAsync(owner, academy, target, default);
        await store.ReopenFinancialPeriodAsync(owner, academy, target, destination.Version, Guid.NewGuid(), "Revisión", default);

        var operation = Guid.NewGuid();
        Task<bool> Correct() => store.CorrectExpenseAsync(owner, academy, id, 0, operation, correction, "Fecha y precio incorrectos", default);
        Assert.Equal(new[] { false, true }, (await Task.WhenAll(Correct(), Correct())).Order());
        Assert.Equal(id, await store.AddExpenseAsync(owner, academy, creation, scenario.Category, "Original", 40m, source, default));
        Assert.Empty((await scenario.ReadAsync(source, source)).Totals);
        var changed = Assert.Single((await scenario.ReadAsync(target, target)).Rows);
        Assert.Equal("Original", Assert.Single(changed.Changes).Before.Description);
        Assert.Equal(25m, changed.Amount);
        Assert.Equal(25m, Assert.Single((await store.FinancialPeriodAsync(owner, academy, target, default)).Current.Amounts).UnpaidGeneralExpenses);
        var historic = Assert.Single((await store.FinancialPeriodAsync(owner, academy, source, default)).History, e => e.Closed);
        Assert.Equal(40m, Assert.Single(historic.Snapshot!.Amounts).Totals.GeneralExpenses);

        await store.RegisterExpensePaymentAsync(owner, academy, id, Guid.NewGuid(), 25m, target, PaymentMethod.Cash, default);
        await Assert.ThrowsAsync<ExpenseValidationException>(() =>
            store.VoidExpenseAsync(owner, academy, id, changed.Revision, Guid.NewGuid(), "Duplicado", default));
        await Assert.ThrowsAsync<ExpenseValidationException>(() => store.CorrectExpenseAsync(owner, academy, id, changed.Revision,
            Guid.NewGuid(), correction with { Amount = 24m }, "Error", default));
        var payment = Assert.Single(Assert.Single((await scenario.ReadAsync(target, target)).Rows).Payments);
        await store.VoidExpensePaymentAsync(owner, academy, id, payment.Id, Guid.NewGuid(), "Pago registrado por error", default);
        var voidOperation = Guid.NewGuid();
        Assert.True(await store.VoidExpenseAsync(owner, academy, id, changed.Revision, voidOperation, "Duplicado", default));
        Assert.False(await store.VoidExpenseAsync(owner, academy, id, changed.Revision, voidOperation, "Duplicado", default));
        await Assert.ThrowsAsync<ExpenseValidationException>(() =>
            store.RegisterExpensePaymentAsync(owner, academy, id, Guid.NewGuid(), 25m, target, PaymentMethod.Cash, default));
        var period = await scenario.ReadAsync(target, target);
        Assert.Empty(period.Totals);
        var cancelled = Assert.Single(period.Rows);
        Assert.True(cancelled.IsVoided);
        Assert.Equal(2, cancelled.Changes.Count);
        Assert.Equal("Duplicado", cancelled.Changes[0].Reason);
        Assert.Equal(25m, cancelled.Changes[0].Before.Amount);
        Assert.Null(cancelled.Changes[0].After);
        Assert.Equal(PaymentStatus.Voided, Assert.Single(cancelled.Payments).Status);
        var totals = Assert.Single((await store.FinancialPeriodAsync(owner, academy, target, default)).Current.Amounts);
        Assert.Equal(0m, totals.Totals.GeneralExpenses);
        Assert.Equal(0m, totals.UnpaidGeneralExpenses);
        var statistics = await store.AcademyStatisticsAsync(owner, academy, source, target, default);
        Assert.All(statistics.Months, month => Assert.Equal(0m, Assert.Single(month.Finance).GeneralExpenses));
        await using var data = scenario.Data();
        await Assert.ThrowsAsync<PostgresException>(() =>
            data.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM \"ExpenseChange\" WHERE \"ExpenseId\" = {id}"));
        Assert.Equal(1, await scenario.AuditCountAsync("expense.corrected"));
        Assert.Equal(1, await scenario.AuditCountAsync("expense.voided"));
    }

    [Fact]
    public async Task VoidedRecurringOccurrenceIsNeverRecreatedAndOtherMonthsRemainDue()
    {
        var month = new DateOnly(2027, 2, 1);
        await using var scenario = await Scenario.CreateAsync(month);
        await scenario.AddRuleAsync("Suministro mensual", 1, month);
        Assert.Equal(1, await scenario.GenerateAsync());
        var row = Assert.Single((await scenario.ReadAsync(month, month)).Rows);
        await Assert.ThrowsAsync<ExpenseValidationException>(() => scenario.Store.CorrectExpenseAsync(
            scenario.Owner, scenario.Academy, row.Id, row.Revision, Guid.NewGuid(),
            new ExpenseCorrection(scenario.Category, row.Description, row.Amount, month.AddMonths(1)), "Mes distinto", default));
        Assert.True(await scenario.Store.VoidExpenseAsync(scenario.Owner, scenario.Academy, row.Id, row.Revision,
            Guid.NewGuid(), "Ocurrencia duplicada", default));
        Assert.Equal(0, await scenario.GenerateAsync());
        scenario.Clock.Today = month.AddMonths(1);
        Assert.Equal(1, await scenario.GenerateAsync());
        var period = await scenario.ReadAsync(month, scenario.Clock.Today);
        Assert.Equal(2, period.Rows.Count);
        Assert.True(Assert.Single(period.Rows, e => e.Id == row.Id).IsVoided);
        Assert.Equal(20m, Assert.Single(period.Totals).Accrued);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task AConcurrentPaymentCannotCommitAlongsideVoidingTheSameExpense(int cashMonthOffset)
    {
        var date = new DateOnly(2027, 2, 3);
        var paymentDate = date.AddMonths(cashMonthOffset);
        await using var scenario = await Scenario.CreateAsync(paymentDate);
        var store = scenario.Store;
        var owner = scenario.Owner;
        var academy = scenario.Academy;
        var id = await store.AddExpenseAsync(owner, academy, Guid.NewGuid(), scenario.Category, "Material", 20m, date, default);

        var results = await Task.WhenAll(
            Attempt(() => store.VoidExpenseAsync(owner, academy, id, 0, Guid.NewGuid(), "Duplicado", default)),
            Attempt(() => store.RegisterExpensePaymentAsync(owner, academy, id, Guid.NewGuid(), 20m, paymentDate, PaymentMethod.Bizum, default, 0)));
        Assert.Single(results, applied => applied);
        var row = Assert.Single((await scenario.ReadAsync(date, date)).Rows);
        Assert.NotEqual(row.IsPaid, row.IsVoided);

        static async Task<bool> Attempt(Func<Task<bool>> action)
        {
            try { return await action(); }
            catch (Exception ex) when (ex is ExpenseValidationException or DbUpdateConcurrencyException) { return false; }
        }
    }

    [Fact]
    public async Task ApplyingTheExpenseCorrectionsMigrationPreservesExistingExpensesAndPayments()
    {
        var date = new DateOnly(2027, 2, 3);
        await using var scenario = await Scenario.CreateAsync(date);
        var id = await scenario.Store.AddExpenseAsync(scenario.Owner, scenario.Academy, Guid.NewGuid(),
            scenario.Category, "Gasto previo", 20m, date, default);
        await scenario.Store.RegisterExpensePaymentAsync(scenario.Owner, scenario.Academy, id, Guid.NewGuid(),
            20m, date, PaymentMethod.Bizum, default);
        await using (var data = scenario.Data())
        {
            await data.GetService<IMigrator>().MigrateAsync("20261206213041_FinancialPeriodClosing");
            await data.Database.MigrateAsync();
        }

        var row = Assert.Single((await scenario.ReadAsync(date, date)).Rows);
        Assert.Equal(id, row.Id);
        Assert.Equal(0, row.Revision);
        Assert.False(row.IsVoided);
        Assert.Empty(row.Changes);
        Assert.True(row.IsPaid);
        Assert.Equal(20m, Assert.Single(row.Payments).Amount);
    }

    [Fact]
    public async Task OwnerPermissionsAndTenantFiltersProtectCategoriesRulesAndPayments()
    {
        await using var scenario = await Scenario.CreateAsync(new DateOnly(2027, 2, 5));
        var date = scenario.Clock.Today;
        var category = Assert.Single(await scenario.Store.ExpenseCategoriesAsync(scenario.Owner, scenario.Academy, default));
        await Assert.ThrowsAsync<ExpenseValidationException>(() => scenario.Store.SaveExpenseCategoryAsync(
            scenario.Owner, scenario.Academy, null, null, "   Material ", true, default));
        var expense = await scenario.Store.AddExpenseAsync(scenario.Owner, scenario.Academy, Guid.NewGuid(), scenario.Category, "Material", 20m, date, default);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => scenario.Store.ExpenseCategoriesAsync(
            scenario.Teacher, scenario.Academy, default));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => scenario.Store.GenerateDueExpensesAsync(
            scenario.Teacher, scenario.Academy, default));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => scenario.Store.RegisterExpensePaymentAsync(
            scenario.Teacher, scenario.Academy, expense, Guid.NewGuid(), 20m, date, PaymentMethod.Cash, default));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => scenario.Store.AddExpenseAsync(
            scenario.ForeignOwner, scenario.ForeignAcademy, Guid.NewGuid(), scenario.Category, "Cruce", 20m, date, default));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => scenario.Store.RegisterExpensePaymentAsync(
            scenario.ForeignOwner, scenario.ForeignAcademy, expense, Guid.NewGuid(), 20m, date, PaymentMethod.Cash, default));
        await scenario.Store.SaveExpenseCategoryAsync(scenario.Owner, scenario.Academy, category.Id, category.Version, "Material renovado", false, default);
        Assert.Equal("Material", Assert.Single((await scenario.ReadAsync(date, date)).Rows).Category);
        await Assert.ThrowsAsync<ExpenseValidationException>(() => scenario.Store.AddExpenseAsync(
            scenario.Owner, scenario.Academy, Guid.NewGuid(), scenario.Category, "Categoría inactiva", 20m, date, default));
    }

    [Theory]
    [InlineData(1, 23)]
    [InlineData(7, 22)]
    public async Task EconomicDateUsesAcademyMidnightWithTheSeasonalOffset(int month, int utcHour)
    {
        await using var scenario = await Scenario.CreateAsync(new DateOnly(2026, month, 5));
        var midnight = new DateTimeOffset(2026, month, 5, utcHour, 0, 0, TimeSpan.Zero);
        scenario.Clock.Instant = midnight.AddMinutes(-1);
        Assert.Equal(new DateOnly(2026, month, 5),
            await scenario.Store.DraftLocalDateAsync(scenario.Owner, scenario.Academy, default));

        scenario.Clock.Instant = midnight;
        Assert.Equal(new DateOnly(2026, month, 6),
            await scenario.Store.DraftLocalDateAsync(scenario.Owner, scenario.Academy, default));
    }

    private sealed class CalendarClock(DateOnly today) : TimeProvider
    {
        public DateOnly Today { get; set; } = today;
        public DateTimeOffset? Instant { get; set; }
        public override DateTimeOffset GetUtcNow() => Instant ?? new(Today.ToDateTime(new TimeOnly(12, 0), DateTimeKind.Utc));
    }

    private sealed class Scenario(DateOnly today) : IAsyncDisposable
    {
        private readonly PostgresFixture postgres = new();
        private ServiceProvider services = null!;
        private DirectoryDb directory = null!;
        public CalendarClock Clock { get; } = new(today);
        public AcademyStore Store { get; private set; } = null!;
        public Guid Academy { get; private set; }
        public Guid ForeignAcademy { get; private set; }
        public Guid Category { get; private set; }
        public string Owner { get; private set; } = "";
        public string ForeignOwner { get; private set; } = "";
        public string Teacher { get; private set; } = "";

        public static async Task<Scenario> CreateAsync(DateOnly today)
        {
            var scenario = new Scenario(today);
            try { await scenario.InitializeAsync(); return scenario; }
            catch { await scenario.DisposeAsync(); throw; }
        }

        private async Task InitializeAsync()
        {
            await postgres.StartAsync();
            var collection = new ServiceCollection();
            collection.AddLogging();
            collection.AddSingleton<TimeProvider>(Clock);
            collection.AddDbContextFactory<DirectoryDb>(options => options.UseNpgsql(postgres.ConnectionString));
            collection.AddIdentityCore<ApplicationUser>().AddEntityFrameworkStores<DirectoryDb>();
            collection.AddTransient<Provisioning>();
            collection.AddTransient<AcademyStore>();
            services = collection.BuildServiceProvider();
            directory = services.GetRequiredService<DirectoryDb>();
            Store = services.GetRequiredService<AcademyStore>();
            await directory.Database.MigrateAsync();
            await using (var schema = AcademyStore.ForTenant(directory, Guid.Empty)) await schema.Database.MigrateAsync();
            var provision = services.GetRequiredService<Provisioning>();
            var password = Guid.NewGuid().ToString("N") + "aA!";
            const string address = "expense-owner@example.invalid";
            const string otherAddress = "expense-foreign@example.invalid";
            const string teacherAddress = "expense-teacher@example.invalid";
            await provision.BootstrapAsync("expense", "Academia sintética", address, password, default);
            await provision.BootstrapAsync("expense-foreign", "Otra academia", otherAddress, password, default);
            Academy = await directory.Organizations.Where(o => o.Slug == "expense").Select(o => o.Id).SingleAsync();
            ForeignAcademy = await directory.Organizations.Where(o => o.Slug == "expense-foreign").Select(o => o.Id).SingleAsync();
            Owner = (await directory.Users.SingleAsync(u => u.Email == address)).Id;
            ForeignOwner = (await directory.Users.SingleAsync(u => u.Email == otherAddress)).Id;
            await Store.CreateTeacherAsync(Owner, Academy, "Docente", "", "", true, teacherAddress, null, default);
            Teacher = (await directory.Users.SingleAsync(u => u.Email == teacherAddress)).Id;
            Category = await Store.SaveExpenseCategoryAsync(Owner, Academy, null, null, "Material", true, default);
        }

        public Task<Guid> AddRuleAsync(string description, int day, DateOnly start) =>
            Store.AddRecurringExpenseAsync(Owner, Academy, Guid.NewGuid(), new(Category, description, 20m, day, start), default);

        public async Task<RecurringExpense> GetRuleAsync(Guid id) =>
            Assert.Single((await Store.RecurringExpensesAsync(Owner, Academy, default)).Rules, r => r.Id == id);

        public Task<int> GenerateAsync() => Store.GenerateDueExpensesAsync(Owner, Academy, default);

        public Task<ExpensePeriod> ReadAsync(DateOnly from, DateOnly through, ExpenseDateBasis basis = ExpenseDateBasis.Accrual) =>
            Store.ExpensesAsync(Owner, Academy, from, through, null, basis, default);

        public BusinessDb Data() => AcademyStore.ForTenant(directory, Academy);

        public async Task<int> AuditCountAsync(string action)
        {
            await using var data = AcademyStore.ForTenant(directory, Academy);
            return await data.Audit.CountAsync(row => row.Action == action && row.ActorId == Owner);
        }

        public async Task CheckEconomicSourcesAreSeparateAsync()
        {
            await using var data = AcademyStore.ForTenant(directory, Academy);
            Assert.False(await data.Set<Payment>().AnyAsync());
            Assert.False(await data.Set<TeacherPayment>().AnyAsync());
        }

        public async ValueTask DisposeAsync()
        {
            if (services is not null) await services.DisposeAsync();
            await postgres.DisposeAsync();
        }
    }
}
