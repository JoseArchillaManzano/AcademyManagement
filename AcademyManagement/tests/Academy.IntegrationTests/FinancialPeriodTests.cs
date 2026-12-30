using Academy.Domain.Academic;
using Academy.Domain.Billing;
using Academy.Domain.Students;
using Academy.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;
using Scenario = Academy.IntegrationTests.OwnerDashboardTests.Scenario;

namespace Academy.IntegrationTests;

public sealed class FinancialPeriodTests
{
    [Fact]
    public async Task EarlierObligationsCanBePaidAndReversalsRequireOpeningTheOriginalCashMonth()
    {
        await using var scenario = await Scenario.CreateAsync();
        var store = scenario.Store;
        var owner = scenario.Owner;
        var academy = scenario.Academy;
        var origin = scenario.Month;
        var cashMonth = origin.AddMonths(1);
        var paidOn = cashMonth.AddDays(2);
        var student = new Student(academy, "Lucía", "Sintética", origin);
        var charge = scenario.Charge(student, origin, 100m, out var adjustment);
        await using (var data = scenario.Data())
        {
            data.AddRange(student, charge, adjustment);
            await data.SaveChangesAsync();
        }

        var category = await store.SaveExpenseCategoryAsync(owner, academy, null, null, "Material", true, default);
        var expense = await store.AddExpenseAsync(owner, academy, Guid.NewGuid(), category, "Material", 20m, origin, default);
        await scenario.AddSessionAsync(origin.AddDays(2));
        await store.GenerateTeacherSettlementDraftsAsync(owner, academy, origin, default);
        var settlement = Assert.Single((await store.TeacherSettlementsAsync(owner, academy, origin, default)).Rows);
        var details = await store.TeacherSettlementAsync(owner, academy, settlement.Id, default);
        await store.ApproveTeacherSettlementAsync(owner, academy, settlement.Id, details.Version, Guid.NewGuid(), default);

        var originBefore = await Read(scenario, origin);
        Assert.False(originBefore.Issues.BlocksClosing);
        Assert.True(await store.CloseFinancialPeriodAsync(owner, academy, origin, originBefore.Version, Guid.NewGuid(), "Cierre", default));
        var originClosed = await Read(scenario, origin);
        var frozen = Assert.Single(Assert.Single(originClosed.History).Snapshot!.Amounts);
        Assert.Equal(100m, frozen.Totals.Outstanding);
        Assert.Equal(20m, frozen.UnpaidGeneralExpenses);
        Assert.Equal(40m, frozen.UnpaidTeacherSettlements);
        Assert.Equal(40m, frozen.Totals.RecordedOperatingResult);
        Assert.Equal(0m, frozen.Totals.CashFlow);
        await Assert.ThrowsAsync<FinancialPeriodClosedException>(() =>
            store.GenerateMonthlyDraftsAsync(owner, academy, origin, default));
        await Assert.ThrowsAsync<FinancialPeriodClosedException>(() =>
            store.AddExpenseAsync(owner, academy, Guid.NewGuid(), category, "Fuera de periodo", 20m, origin, default));
        await Assert.ThrowsAsync<FinancialPeriodClosedException>(() =>
            store.AddChargeAdjustmentAsync(owner, academy, charge.Id, Guid.NewGuid(), 5m, "Ajuste", default));
        await Assert.ThrowsAsync<FinancialPeriodClosedException>(() =>
            store.AddRecurringExpenseAsync(owner, academy, Guid.NewGuid(), new(category, "Regla retroactiva", 20m, 1, origin), default));
        await Assert.ThrowsAsync<FinancialPeriodClosedException>(() =>
            store.RecordFullPaymentAsync(owner, academy, charge.Id, Guid.NewGuid(), PaymentMethod.Bizum, origin, 100m, default));
        await Assert.ThrowsAsync<FinancialPeriodClosedException>(() =>
            store.RegisterExpensePaymentAsync(owner, academy, expense, Guid.NewGuid(), 20m, origin, PaymentMethod.Cash, default));
        await Assert.ThrowsAsync<FinancialPeriodClosedException>(() =>
            store.RecordTeacherPaymentAsync(owner, academy, settlement.Id, Guid.NewGuid(), PaymentMethod.BankTransfer, origin, 40m, default));

        Assert.True(await store.RecordFullPaymentAsync(owner, academy, charge.Id, Guid.NewGuid(), PaymentMethod.Bizum, paidOn, 100m, default));
        Assert.True(await store.RegisterExpensePaymentAsync(owner, academy, expense, Guid.NewGuid(), 20m, paidOn, PaymentMethod.Cash, default));
        Assert.True(await store.RecordTeacherPaymentAsync(owner, academy, settlement.Id, Guid.NewGuid(), PaymentMethod.BankTransfer, paidOn, 40m, default));
        var current = await Read(scenario, origin);
        Assert.Equal(originClosed.Version, current.Version);
        Assert.Equal(frozen, Assert.Single(Assert.Single(current.History).Snapshot!.Amounts));
        var live = Assert.Single(current.Current.Amounts);
        Assert.Equal(0m, live.Totals.Outstanding);
        Assert.Equal(0m, live.UnpaidGeneralExpenses);
        Assert.Equal(0m, live.UnpaidTeacherSettlements);
        Assert.Equal(40m, live.Totals.RecordedOperatingResult);

        var cash = await Read(scenario, cashMonth);
        Assert.Equal(40m, Assert.Single(cash.Current.Amounts).Totals.CashFlow);
        Assert.True(await store.CloseFinancialPeriodAsync(owner, academy, cashMonth, cash.Version, Guid.NewGuid(), "Cierre de caja", default));
        cash = await Read(scenario, cashMonth);
        var receipt = Assert.Single((await store.CashReceiptsAsync(owner, academy, paidOn, paidOn, default)).Receipts);
        var supplier = Assert.Single(Assert.Single((await store.ExpensesAsync(owner, academy, origin, origin,
            category, ExpenseDateBasis.Accrual, default)).Rows).Payments);
        var teacher = Assert.Single((await store.TeacherSettlementAsync(owner, academy, settlement.Id, default)).Payments);
        Task<bool> ReverseReceipt() => store.ReversePaymentAsync(owner, academy, charge.Id, receipt.Id, Guid.NewGuid(), "Error", default);
        Task<bool> ReverseSupplier() => store.VoidExpensePaymentAsync(owner, academy, expense, supplier.Id, Guid.NewGuid(), "Error", default);
        Task<bool> ReverseTeacher() => store.VoidTeacherPaymentAsync(owner, academy, settlement.Id, teacher.Id, Guid.NewGuid(), "Error", default);
        await Assert.ThrowsAsync<FinancialPeriodClosedException>(ReverseReceipt);
        await Assert.ThrowsAsync<FinancialPeriodClosedException>(ReverseSupplier);
        await Assert.ThrowsAsync<FinancialPeriodClosedException>(ReverseTeacher);

        Assert.True(await store.ReopenFinancialPeriodAsync(owner, academy, cashMonth, cash.Version, Guid.NewGuid(), "Corregir los tres pagos", default));
        Assert.True(await ReverseReceipt());
        Assert.True(await ReverseSupplier());
        Assert.True(await ReverseTeacher());
        var reopened = await Read(scenario, cashMonth);
        Assert.False(reopened.IsClosed);
        Assert.Equal(0m, Assert.Single(reopened.Current.Amounts).Totals.CashFlow);
        Assert.Equal(40m, Assert.Single(Assert.Single(reopened.History, h => h.Closed).Snapshot!.Amounts).Totals.CashFlow);
        Assert.Equal(frozen, Assert.Single((await Read(scenario, origin)).Current.Amounts));

        Assert.True(await store.CloseFinancialPeriodAsync(owner, academy, cashMonth, reopened.Version,
            Guid.NewGuid(), "Cierre corregido", default));
        var reclosed = await Read(scenario, cashMonth);
        Assert.Equal(new[] { 2, 1, 1 }, reclosed.History.Select(h => h.Number));
        Assert.Equal(new[] { 0m, 40m }, reclosed.History.Where(h => h.Closed)
            .Select(h => Assert.Single(h.Snapshot!.Amounts).Totals.CashFlow));
        Assert.Equal("Corregir los tres pagos", Assert.Single(reclosed.History, h => !h.Closed).Reason);
        await using var db = scenario.Data();
        await Assert.ThrowsAsync<PostgresException>(() =>
            db.Database.ExecuteSqlInterpolatedAsync($"UPDATE \"FinancialPeriodEvent\" SET \"Reason\" = 'Cambio' WHERE \"AcademyId\" = {academy}"));
    }

    [Fact]
    public async Task OnlyTheOwnerCanChangeAnEndedMonthAndConcurrentReplaysAreIdempotent()
    {
        await using var scenario = await Scenario.CreateAsync();
        var store = scenario.Store;
        var owner = scenario.Owner;
        var academy = scenario.Academy;
        var month = scenario.Month;
        var initial = await Read(scenario, month);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => store.FinancialPeriodAsync(scenario.ForeignOwner, academy, month, default));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => store.FinancialPeriodAsync(scenario.TeacherActor, academy, month, default));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            store.CloseFinancialPeriodAsync(scenario.TeacherActor, academy, month, initial.Version, Guid.NewGuid(), "Motivo", default));
        await Assert.ThrowsAsync<FinancialPeriodValidationException>(() =>
            store.CloseFinancialPeriodAsync(owner, academy, scenario.Today, null, Guid.NewGuid(), "Motivo", default));

        var operation = Guid.NewGuid();
        Task<bool> Close() => store.CloseFinancialPeriodAsync(owner, academy, month, initial.Version, operation, "  ", default);
        await Assert.ThrowsAsync<FinancialPeriodValidationException>(() =>
            store.CloseFinancialPeriodAsync(owner, academy, month, initial.Version, Guid.NewGuid(), new string('x', 501), default));
        Assert.Equal(new[] { false, true }, (await Task.WhenAll(Close(), Close())).Order());
        var closed = await Read(scenario, month);
        Assert.True(closed.IsClosed);
        Assert.Equal("Cierre mensual (sin observaciones)", Assert.Single(closed.History).Reason);
        Assert.False(await store.CloseFinancialPeriodAsync(owner, academy, month, initial.Version, operation, "", default));
        Assert.False((await store.FinancialPeriodAsync(scenario.ForeignOwner, scenario.ForeignAcademy, month, default)).IsClosed);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            store.ReopenFinancialPeriodAsync(scenario.TeacherActor, academy, month, closed.Version, Guid.NewGuid(), "Motivo", default));
        await Assert.ThrowsAsync<FinancialPeriodValidationException>(() =>
            store.ReopenFinancialPeriodAsync(owner, academy, month, closed.Version, Guid.NewGuid(), "  ", default));

        var reopen = Guid.NewGuid();
        Assert.True(await store.ReopenFinancialPeriodAsync(owner, academy, month, closed.Version, reopen, "Revisión", default));
        Assert.False(await store.ReopenFinancialPeriodAsync(owner, academy, month, closed.Version, reopen, "Revisión", default));
        Assert.False(await Close());
        var opened = await Read(scenario, month);
        Assert.False(opened.IsClosed);
        Assert.Equal(2, opened.History.Count);
    }

    [Fact]
    public async Task DetectsOutstandingObligationsBeforeTheirDraftsOrRecurringExpensesExist()
    {
        await using var scenario = await Scenario.CreateAsync();
        var store = scenario.Store;
        var owner = scenario.Owner;
        var academy = scenario.Academy;
        var month = scenario.Month;
        var day = month.AddDays(2);
        var teacher = await store.CreateTeacherAsync(owner, academy, "Sin tarifa", "", "", true, "", null, default);
        var slot = await store.AddScheduleAsync(owner, academy, new(scenario.Group, teacher, null,
            day.DayOfWeek, new(13, 0), new(14, 0), 5, day, day.AddDays(1)), default);
        await store.RegisterStudentAsync(owner, academy, "Alumno", "Sintético", day, "", default);
        var student = Assert.Single(await store.StudentsAsync(owner, academy, "", default));
        await store.RegisterEnrollmentAsync(owner, academy, student.Id, scenario.Group, day, day.AddDays(1), [slot], default);
        await scenario.AddSessionAsync(day.AddDays(1), status: ClassSessionStatus.Cancelled);
        var category = await store.SaveExpenseCategoryAsync(owner, academy, null, null, "Servicios", true, default);
        await store.AddRecurringExpenseAsync(owner, academy, Guid.NewGuid(), new(category, "Internet", 24m, 1, month), default);

        Assert.Equal(1, (await Read(scenario, month)).Issues.MissingSessions);
        await store.GenerateSessionsAsync(owner, academy, month, default);
        Assert.Empty((await store.PreviewBillingAsync(owner, academy, month, default)).Drafts);
        Assert.Empty((await store.TeacherSettlementsAsync(owner, academy, month, default)).Rows);
        var data = await Read(scenario, month);
        Assert.Equal(new FinancialPeriodIssues(0, 1, 0, 1, 2, 1, 1, 1), data.Issues);
        Assert.Equal(1, data.UnrecordedAttendance);
        await Assert.ThrowsAsync<FinancialPeriodValidationException>(() =>
            store.CloseFinancialPeriodAsync(owner, academy, month, data.Version, Guid.NewGuid(), "Cierre", default));
        Assert.Empty((await Read(scenario, month)).History);
        Assert.True(await store.GenerateDueExpensesAsync(owner, academy, default) > 0);
        Assert.Equal(0, (await Read(scenario, month)).Issues.RecurringExpenses);
    }

    [Fact]
    public async Task ClosingFlagsEconomicDriftInASessionAlreadyIncludedInAnApprovedSettlement()
    {
        await using var scenario = await Scenario.CreateAsync();
        var store = scenario.Store;
        var owner = scenario.Owner;
        var academy = scenario.Academy;
        var month = scenario.Month;
        var session = await scenario.AddSessionAsync(month.AddDays(2));
        await store.GenerateTeacherSettlementDraftsAsync(owner, academy, month, default);
        var row = Assert.Single((await store.TeacherSettlementsAsync(owner, academy, month, default)).Rows);
        var draft = await store.TeacherSettlementAsync(owner, academy, row.Id, default);
        await store.ApproveTeacherSettlementAsync(owner, academy, row.Id, draft.Version, Guid.NewGuid(), default);
        Assert.False((await Read(scenario, month)).Issues.BlocksClosing);
        await using (var data = scenario.Data())
            await data.Set<ClassSession>().Where(s => s.Id == session.Id).ExecuteUpdateAsync(setters => setters
                .SetProperty(s => s.EndsAt, session.EndsAt.AddMinutes(30))
                .SetProperty(s => s.Status, ClassSessionStatus.Cancelled)
                .SetProperty(s => s.IsTeacherPayable, false));

        var changed = await Read(scenario, month);
        Assert.True(changed.Issues.BlocksClosing);
        Assert.Equal(1, changed.Issues.InconsistentApprovedSessions);
        await Assert.ThrowsAsync<TeacherSettlementException>(() =>
            store.DecideTeacherSessionPayAsync(owner, academy, session.Id, false, true, "Cambio incompatible", default));
        await Assert.ThrowsAsync<FinancialPeriodValidationException>(() =>
            store.CloseFinancialPeriodAsync(owner, academy, month, changed.Version, Guid.NewGuid(), "Cierre", default));
    }

    [Fact]
    public async Task ClosingAndExpenseCreationCannotBothCommitAgainstTheSameReview()
    {
        await using var scenario = await Scenario.CreateAsync();
        var month = scenario.Month;
        var owner = scenario.Owner;
        var academy = scenario.Academy;
        var store = scenario.Store;
        var category = await store.SaveExpenseCategoryAsync(owner, academy, null, null, "Material", true, default);
        var before = await Read(scenario, month);
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var close = Close();
        var expense = CreateExpense();
        start.SetResult();
        await Task.WhenAll(close, expense);

        Assert.NotEqual(await close, await expense);
        var after = await Read(scenario, month);
        Assert.Equal(await close, after.IsClosed);
        Assert.Equal(await expense ? 20m : 0m, Assert.Single(after.Current.Amounts).Totals.GeneralExpenses);
        if (!after.IsClosed)
            Assert.True(await store.CloseFinancialPeriodAsync(owner, academy, month, after.Version, Guid.NewGuid(), "Importes revisados", default));

        async Task<bool> Close()
        {
            await start.Task;
            try { return await store.CloseFinancialPeriodAsync(owner, academy, month, before.Version, Guid.NewGuid(), "Cierre", default); }
            catch (DbUpdateConcurrencyException) { return false; }
        }

        async Task<bool> CreateExpense()
        {
            await start.Task;
            try
            {
                await store.AddExpenseAsync(owner, academy, Guid.NewGuid(), category, "Material", 20m, month, default);
                return true;
            }
            catch (FinancialPeriodClosedException) { return false; }
        }
    }

    private static Task<FinancialPeriodView> Read(Scenario scenario, DateOnly month) =>
        scenario.Store.FinancialPeriodAsync(scenario.Owner, scenario.Academy, month, default);
}
