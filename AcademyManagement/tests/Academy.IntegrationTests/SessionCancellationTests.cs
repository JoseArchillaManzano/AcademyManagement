using Academy.Domain.Academic;
using Academy.Domain.Billing;
using Academy.Domain.Students;
using Academy.Domain.Teachers;
using Academy.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Academy.IntegrationTests;

public sealed class SessionCancellationTests
{
    [Fact]
    public async Task SessionCancellationRecalculatesDraftsAndSurvivesReconciliation()
    {
        await using var scenario = await OwnerDashboardTests.Scenario.CreateAsync();
        var store = scenario.Store;
        var (day, slot) = await PrepareMonthAsync(scenario);
        await store.GenerateTeacherSettlementDraftsAsync(scenario.Owner, scenario.Academy, day, default);
        var sessions = await store.SessionsAsync(scenario.Owner, scenario.Academy, day, default);
        var session = Assert.Single(sessions.Sessions, s => s.Date == day);
        var impact = await store.PreviewSessionCancellationAsync(scenario.Owner, scenario.Academy, session.Id, default);
        Assert.Equal(1, impact.RegularParticipants);
        await Assert.ThrowsAsync<SessionCancellationException>(() =>
            store.CancelSessionAsync(scenario.Owner, scenario.Academy, impact, " ", false, default));

        var changes = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ =>
            store.CancelSessionAsync(scenario.Owner, scenario.Academy, impact, "  Clase suspendida  ", false, default)));
        Assert.Single(changes, x => x);

        await store.ProcessAgendaUpdatesAsync(scenario.Owner, scenario.Academy, default);
        await store.ReconcileSessionsAsync(scenario.Owner, scenario.Academy, day, default);
        var final = await store.SessionsAsync(scenario.Owner, scenario.Academy, day, default);
        var cancelled = Assert.Single(final.Sessions, s => s.Id == session.Id);
        Assert.Equal(ClassSessionStatus.Cancelled, cancelled.Status);
        Assert.False(cancelled.Billable);
        Assert.False(cancelled.TeacherPayable);
        Assert.Equal("Clase suspendida", cancelled.CancellationReason);
        Assert.Equal(ClassSessionStatus.Scheduled, Assert.Single(final.Sessions, s => s.Date == day.AddDays(7)).Status);

        var charge = Assert.Single((await store.PreviewBillingAsync(scenario.Owner, scenario.Academy, day, default)).Drafts);
        Assert.Equal(12m, charge.Total);
        await using var db = scenario.Data();
        Assert.Equal(scenario.Owner, (await db.Set<ClassSession>().SingleAsync(s => s.Id == session.Id)).CancelledBy);
        var line = await db.Set<TeacherSettlementLine>().SingleAsync(l => l.ClassSessionId == session.Id);
        Assert.Equal(ClassSessionStatus.Cancelled, line.SessionStatus);
        Assert.Equal(0m, line.Amount);
        Assert.Single(await db.Set<TeacherSessionPayDecision>().ToListAsync());
        Assert.Single(await db.Audit.Where(a => a.Action == "session.cancelled").ToListAsync());
        Assert.True(await db.Set<EnrollmentSchedule>().AnyAsync(e => e.ClassScheduleId == slot));
        Assert.False(await db.Set<RecoveryCredit>().AnyAsync());
    }

    [Fact]
    public async Task SessionCancellationAdjustsIssuedDebtAndRespectsClosedPeriodsAndApprovedSettlements()
    {
        await using var scenario = await OwnerDashboardTests.Scenario.CreateAsync();
        var store = scenario.Store;
        var (day, _) = await PrepareMonthAsync(scenario);
        var draft = Assert.Single((await store.PreviewBillingAsync(scenario.Owner, scenario.Academy, day, default)).Drafts);
        var rows = (await store.SessionsAsync(scenario.Owner, scenario.Academy, day, default)).Sessions;
        var session = Assert.Single(rows, s => s.Date == day);
        var impact = await store.PreviewSessionCancellationAsync(scenario.Owner, scenario.Academy, session.Id, default);
        Assert.Null(impact.Blocker);

        await using var db = scenario.Data();
        var month = new DateOnly(day.Year, day.Month, 1);
        await db.Set<FinancialPeriod>().Where(p => p.Month == month)
            .ExecuteUpdateAsync(setters => setters.SetProperty(p => p.IsClosed, true));
        await Assert.ThrowsAsync<FinancialPeriodClosedException>(() =>
            store.CancelSessionAsync(scenario.Owner, scenario.Academy, impact, "Motivo", null, default));
        await db.Set<FinancialPeriod>().Where(p => p.Month == month)
            .ExecuteUpdateAsync(setters => setters.SetProperty(p => p.IsClosed, false));

        await store.GenerateTeacherSettlementDraftsAsync(scenario.Owner, scenario.Academy, day, default);
        await db.Set<TeacherSettlement>().Where(s => s.Year == day.Year && s.Month == day.Month)
            .ExecuteUpdateAsync(setters => setters.SetProperty(s => s.ApprovedAt, DateTimeOffset.UtcNow)
                .SetProperty(s => s.ApprovedBy, scenario.Owner));
        var settled = await store.PreviewSessionCancellationAsync(scenario.Owner, scenario.Academy, session.Id, default);
        Assert.Contains("liquidación aprobada", settled.Blocker);
        await Assert.ThrowsAsync<SessionCancellationException>(() =>
            store.CancelSessionAsync(scenario.Owner, scenario.Academy, impact, "Motivo", null, default));
        await db.Set<TeacherSettlement>().Where(s => s.Year == day.Year && s.Month == day.Month)
            .ExecuteUpdateAsync(setters => setters.SetProperty(s => s.ApprovedAt, (DateTimeOffset?)null)
                .SetProperty(s => s.ApprovedBy, (string?)null));

        Assert.Equal(1, (await store.IssueMonthlyDraftsAsync(scenario.Owner, scenario.Academy, day, day,
            [new(draft.Id, draft.Version)], default)).Issued);
        var issued = await store.PreviewSessionCancellationAsync(scenario.Owner, scenario.Academy, session.Id, default);
        Assert.Null(issued.Blocker);
        Assert.Equal(12m, issued.IssuedAmount);
        Assert.True(await store.CancelSessionAsync(scenario.Owner, scenario.Academy, issued, "Motivo", null, default));
        var charge = Assert.Single((await store.PreviewBillingAsync(scenario.Owner, scenario.Academy, day, default)).Issued);
        Assert.Equal(24m, charge.Total);
        Assert.Equal(12m, charge.Balance);
        Assert.Equal(day, Assert.Single(charge.Lines, line => line.HasActiveCancellation).Date);
        var cancelled = Assert.Single((await store.SessionsAsync(scenario.Owner, scenario.Academy, day, default)).Sessions, x => x.Id == session.Id);
        Assert.True(await store.RestoreCancelledSessionAsync(scenario.Owner, scenario.Academy, session.Id, cancelled.CancelledAt!.Value, "Error", default));
        Assert.False(await store.RestoreCancelledSessionAsync(scenario.Owner, scenario.Academy, session.Id, cancelled.CancelledAt.Value, "Error", default));
        Assert.Equal(24m, (await store.ChargePaymentsAsync(scenario.Owner, scenario.Academy, draft.Id, default)).Balance);
        Assert.All(Assert.Single((await store.PreviewBillingAsync(scenario.Owner, scenario.Academy, day, default)).Issued).Lines,
            line => Assert.False(line.HasActiveCancellation));
    }

    [Fact]
    public async Task PaidCancellationsSettleLaterDebtWithoutCashAndCanBeReversed()
    {
        await using var scenario = await OwnerDashboardTests.Scenario.CreateAsync();
        var store = scenario.Store;
        var (day, _) = await PrepareMonthAsync(scenario);
        var draft = Assert.Single((await store.PreviewBillingAsync(scenario.Owner, scenario.Academy, day, default)).Drafts);
        Assert.Equal(1, (await store.IssueMonthlyDraftsAsync(scenario.Owner, scenario.Academy, day, day,
            [new(draft.Id, draft.Version)], default)).Issued);
        await store.RecordFullPaymentAsync(scenario.Owner, scenario.Academy, draft.Id, Guid.NewGuid(), PaymentMethod.Cash, scenario.Today, 24m, default);
        var next = day.AddMonths(1);
        Guid targetId;
        await using (var db = scenario.Data())
        {
            var student = await db.Set<Student>().SingleAsync();
            var issuedTarget = scenario.Charge(student, next, 24m, out var adjustment);
            issuedTarget.IssueDate = scenario.Today;
            issuedTarget.IssuedAt = DateTimeOffset.UtcNow;
            targetId = issuedTarget.Id;
            db.AddRange(issuedTarget, adjustment);
            await db.SaveChangesAsync();
        }

        var sessions = (await store.SessionsAsync(scenario.Owner, scenario.Academy, day, default)).Sessions;
        foreach (var session in sessions)
        {
            var impact = await store.PreviewSessionCancellationAsync(scenario.Owner, scenario.Academy, session.Id, default);
            var operation = Guid.NewGuid();
            Assert.True(await store.CancelSessionAsync(scenario.Owner, scenario.Academy, impact, "Cancelación", false, default, operation));
            Assert.False(await store.CancelSessionAsync(scenario.Owner, scenario.Academy, impact, "Cancelación", false, default, operation));
        }
        var rows = await store.CancellationCompensationsAsync(scenario.Owner, scenario.Academy, draft.StudentId, default);
        Assert.Equal(2, rows.Count);
        Assert.All(rows, row => Assert.Equal(CancellationCorrectionKind.Compensation, row.Kind));
        var date = new DateOnly(scenario.Today.Year, scenario.Today.Month, 1);
        var accrual = Assert.Single((await scenario.ReadAsync(date)).Finance.Currencies);
        Assert.Equal(-24m, accrual.IssuedCharges);
        Assert.Equal(24m, accrual.PendingCompensations);
        Assert.Equal(0, (await store.FinancialPeriodAsync(scenario.Owner, scenario.Academy, date, default)).Issues.CancellationReviews);

        var operations = rows.Select(row => (row.Id, Operation: Guid.NewGuid())).ToArray();
        var attempts = await Task.WhenAll(operations.Select(x =>
            store.ApplyCancellationCompensationAsync(scenario.Owner, scenario.Academy, x.Id, targetId, x.Operation, default)));
        Assert.All(attempts, value => Assert.True(value));
        Assert.False(await store.ApplyCancellationCompensationAsync(scenario.Owner, scenario.Academy, operations[0].Id, targetId, operations[0].Operation, default));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            store.ApplyCancellationCompensationAsync(scenario.ForeignOwner, scenario.Academy, operations[0].Id, targetId, Guid.NewGuid(), default));
        var target = await store.ChargePaymentsAsync(scenario.Owner, scenario.Academy, targetId, default);
        Assert.Equal(0m, target.Balance);
        Assert.Equal(0m, target.Paid);
        Assert.Equal(24m, target.Compensated);
        Assert.Empty(target.Payments);
        Assert.Equal(24m, Assert.Single((await store.PreviewBillingAsync(scenario.Owner, scenario.Academy, next, default)).Issued).AdjustedTotal);
        var original = Assert.Single((await store.ChargePaymentsAsync(scenario.Owner, scenario.Academy, draft.Id, default)).Payments);
        Assert.Equal(PaymentStatus.Posted, original.Status);
        Assert.Equal(24m, (await store.PaymentReceiptAsync(scenario.Owner, scenario.Academy, original.Id, default)).Amount);
        Assert.Equal(24m, Assert.Single((await scenario.ReadAsync(date)).Finance.Currencies).CashFlow);

        var cancelled = (await store.SessionsAsync(scenario.Owner, scenario.Academy, day, default)).Sessions;
        await Assert.ThrowsAsync<SessionCancellationException>(() => store.RestoreCancelledSessionAsync(scenario.Owner, scenario.Academy,
            cancelled[0].Id, cancelled[0].CancelledAt!.Value, "Error", default));

        var reversal = Guid.NewGuid();
        Assert.True(await store.ReverseCancellationApplicationAsync(scenario.Owner, scenario.Academy, operations[0].Operation, reversal, "Error", default));
        Assert.False(await store.ReverseCancellationApplicationAsync(scenario.Owner, scenario.Academy, operations[0].Operation, reversal, "Error", default));
        Assert.Equal(12m, (await store.ChargePaymentsAsync(scenario.Owner, scenario.Academy, targetId, default)).Balance);
        Assert.Equal(12m, Assert.Single((await scenario.ReadAsync(date)).Finance.Currencies).PendingCompensations);

        var historical = date.AddMonths(-1);
        await using (var db = scenario.Data())
            await db.Set<ClassCancellationEvent>().ExecuteUpdateAsync(setters => setters.SetProperty(e => e.Date, historical));
        var review = await store.FinancialPeriodAsync(scenario.Owner, scenario.Academy, historical, default);
        Assert.Equal(0, review.Issues.CancellationReviews);
        Assert.True(await store.CloseFinancialPeriodAsync(scenario.Owner, scenario.Academy, historical, review.Version,
            Guid.NewGuid(), "Cierre con compensación pendiente", default));
        var closed = await store.FinancialPeriodAsync(scenario.Owner, scenario.Academy, historical, default);
        Assert.Equal(12m, Assert.Single(Assert.Single(closed.History).Snapshot!.Amounts).Totals.PendingCompensations);

        var competing = await Task.WhenAll(
            Resolve(() => store.ApplyCancellationCompensationAsync(scenario.Owner, scenario.Academy, operations[0].Id, targetId, Guid.NewGuid(), default)),
            Resolve(() => store.RegisterExternalCompensationRefundAsync(scenario.Owner, scenario.Academy,
                operations[0].Id, Guid.NewGuid(), scenario.Today, PaymentMethod.BankTransfer, null, "Reembolso", default)));
        Assert.Single(competing, success => success);
        var resolved = Assert.Single(await store.CancellationCompensationsAsync(scenario.Owner, scenario.Academy, draft.StudentId, default),
            row => row.Id == operations[0].Id);
        Assert.Single(resolved.Applications, a => !a.Reversed);

        static async Task<bool> Resolve(Func<Task<bool>> run)
        {
            try { return await run(); }
            catch (SessionCancellationException) { return false; }
        }
    }

    [Fact]
    public async Task ConcurrentCompensationsCannotOverApplyASingleRemainingBalance()
    {
        await using var scenario = await OwnerDashboardTests.Scenario.CreateAsync();
        var store = scenario.Store;
        var (day, _) = await PrepareMonthAsync(scenario);
        var draft = Assert.Single((await store.PreviewBillingAsync(scenario.Owner, scenario.Academy, day, default)).Drafts);
        await store.IssueMonthlyDraftsAsync(scenario.Owner, scenario.Academy, day, day, [new(draft.Id, draft.Version)], default);
        await store.RecordFullPaymentAsync(scenario.Owner, scenario.Academy, draft.Id, Guid.NewGuid(), PaymentMethod.Cash, scenario.Today, 24m, default);
        await using var db = scenario.Data();
        var student = await db.Set<Student>().SingleAsync();
        var target = scenario.Charge(student, day.AddMonths(1), 12m, out var adjustment);
        target.IssueDate = scenario.Today;
        db.AddRange(target, adjustment);
        await db.SaveChangesAsync();

        foreach (var session in (await store.SessionsAsync(scenario.Owner, scenario.Academy, day, default)).Sessions)
        {
            var impact = await store.PreviewSessionCancellationAsync(scenario.Owner, scenario.Academy, session.Id, default);
            await store.CancelSessionAsync(scenario.Owner, scenario.Academy, impact, "Cancelación", null, default);
        }

        var rows = await store.CancellationCompensationsAsync(scenario.Owner, scenario.Academy, student.Id, default);
        var outcomes = await Task.WhenAll(rows.Select(row => Apply(row.Id)));
        Assert.Single(outcomes, applied => applied);
        Assert.Equal(0m, (await store.ChargePaymentsAsync(scenario.Owner, scenario.Academy, target.Id, default)).Balance);
        Assert.Single(await db.Set<CompensationApplication>().AsNoTracking().ToListAsync());

        async Task<bool> Apply(Guid correction)
        {
            try { return await store.ApplyCancellationCompensationAsync(scenario.Owner, scenario.Academy, correction, target.Id, Guid.NewGuid(), default); }
            catch (SessionCancellationException) { return false; }
        }
    }

    [Fact]
    public async Task PriorAdjustmentRequiresExplicitLinkAndOnlyUnresolvedReviewBlocksClosing()
    {
        await using var scenario = await OwnerDashboardTests.Scenario.CreateAsync();
        var store = scenario.Store;
        var (day, _) = await PrepareMonthAsync(scenario);
        var draft = Assert.Single((await store.PreviewBillingAsync(scenario.Owner, scenario.Academy, day, default)).Drafts);
        Assert.Equal(1, (await store.IssueMonthlyDraftsAsync(scenario.Owner, scenario.Academy, day, day,
            [new(draft.Id, draft.Version)], default)).Issued);
        await store.AddChargeAdjustmentAsync(scenario.Owner, scenario.Academy, draft.Id, Guid.NewGuid(), -12m, "Abono anterior", default);
        var session = Assert.Single((await store.SessionsAsync(scenario.Owner, scenario.Academy, day, default)).Sessions, s => s.Date == day);
        var impact = await store.PreviewSessionCancellationAsync(scenario.Owner, scenario.Academy, session.Id, default);
        Assert.True(await store.CancelSessionAsync(scenario.Owner, scenario.Academy, impact, "Cancelación", false, default));
        var row = Assert.Single(await store.CancellationCompensationsAsync(scenario.Owner, scenario.Academy, null, default));
        Assert.Equal(CancellationCorrectionKind.Review, row.Kind);
        var past = new DateOnly(scenario.Today.Year, scenario.Today.Month, 1).AddMonths(-1);
        var sourcePeriod = past.AddMonths(1);
        await using (var db = scenario.Data())
        {
            await db.Set<ClassCancellationEvent>().ExecuteUpdateAsync(setters => setters.SetProperty(e => e.Date, past));
            await db.Set<MonthlyCharge>().Where(c => c.Id == draft.Id).ExecuteUpdateAsync(setters =>
                setters.SetProperty(c => c.Year, sourcePeriod.Year).SetProperty(c => c.Month, sourcePeriod.Month));
        }

        var closing = await store.FinancialPeriodAsync(scenario.Owner, scenario.Academy, past, default);
        Assert.Equal(1, closing.Issues.CancellationReviews);
        Assert.Equal(1, (await store.FinancialPeriodAsync(scenario.Owner, scenario.Academy, sourcePeriod, default)).Issues.CancellationReviews);
        await Assert.ThrowsAsync<FinancialPeriodValidationException>(() =>
            store.CloseFinancialPeriodAsync(scenario.Owner, scenario.Academy, past, closing.Version, Guid.NewGuid(), "Cierre", default));
        var prior = Assert.Single(row.PreviousAdjustments).Id;
        Assert.True(await store.ReviewCancellationCorrectionAsync(scenario.Owner, scenario.Academy, row.Id, prior, "Confirmado", default));
        Assert.False(await store.ReviewCancellationCorrectionAsync(scenario.Owner, scenario.Academy, row.Id, prior, "Confirmado", default));
        Assert.Equal(12m, (await store.ChargePaymentsAsync(scenario.Owner, scenario.Academy, draft.Id, default)).Balance);
        closing = await store.FinancialPeriodAsync(scenario.Owner, scenario.Academy, past, default);
        Assert.Equal(0, closing.Issues.CancellationReviews);
        Assert.True(await store.CloseFinancialPeriodAsync(scenario.Owner, scenario.Academy, past, closing.Version, Guid.NewGuid(), "Cierre", default));
    }

    [Fact]
    public async Task ExternalRefundUsesEffectiveCashDateAndIsAuditedWithoutChangingAccrual()
    {
        await using var scenario = await OwnerDashboardTests.Scenario.CreateAsync();
        var store = scenario.Store;
        var (day, _) = await PrepareMonthAsync(scenario);
        var draft = Assert.Single((await store.PreviewBillingAsync(scenario.Owner, scenario.Academy, day, default)).Drafts);
        await store.IssueMonthlyDraftsAsync(scenario.Owner, scenario.Academy, day, day, [new(draft.Id, draft.Version)], default);
        await store.RecordFullPaymentAsync(scenario.Owner, scenario.Academy, draft.Id, Guid.NewGuid(), PaymentMethod.Cash, scenario.Today, 24m, default);
        var session = Assert.Single((await store.SessionsAsync(scenario.Owner, scenario.Academy, day, default)).Sessions, s => s.Date == day);
        var impact = await store.PreviewSessionCancellationAsync(scenario.Owner, scenario.Academy, session.Id, default);
        await store.CancelSessionAsync(scenario.Owner, scenario.Academy, impact, "Cancelación", null, default);
        var correction = Assert.Single(await store.CancellationCompensationsAsync(scenario.Owner, scenario.Academy, null, default));
        var op = Guid.NewGuid();
        Task<bool> Refund(string actor, DateOnly date, Guid id) =>
            store.RegisterExternalCompensationRefundAsync(actor, scenario.Academy, correction.Id, id, date,
                PaymentMethod.Bizum, "Referencia", "Devuelto externamente", default);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => Refund(scenario.TeacherActor, scenario.Today, op));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => Refund(scenario.ForeignOwner, scenario.Today, op));
        await Assert.ThrowsAsync<SessionCancellationException>(() => Refund(scenario.Owner, scenario.Today.AddDays(1), op));

        var results = await Task.WhenAll(Refund(scenario.Owner, scenario.Today, op), Refund(scenario.Owner, scenario.Today, op));
        Assert.Single(results, x => x);
        await Assert.ThrowsAsync<SessionCancellationException>(() => Refund(scenario.Owner, scenario.Today, Guid.NewGuid()));
        await Assert.ThrowsAsync<SessionCancellationException>(() => store.ApplyCancellationCompensationAsync(scenario.Owner,
            scenario.Academy, correction.Id, Guid.NewGuid(), Guid.NewGuid(), default));
        var cash = await store.CashReceiptsAsync(scenario.Owner, scenario.Academy, scenario.Today, scenario.Today, default);
        Assert.Equal(scenario.Today, cash.Today);
        Assert.Equal(24m, cash.Received);
        Assert.Equal(12m, cash.Returned);
        Assert.Equal(12m, cash.Net);
        Assert.Equal(24m, cash.NetFor(PaymentMethod.Cash));
        Assert.Equal(-12m, cash.NetFor(PaymentMethod.Bizum));
        Assert.Equal(0m, cash.NetFor(PaymentMethod.BankTransfer));
        Assert.Equal(cash.Net, Enum.GetValues<PaymentMethod>().Sum(m => cash.NetFor(m)));
        var refund = Assert.Single(cash.Refunds);
        Assert.Equal(PaymentMethod.Bizum, refund.Method);
        Assert.Equal(12m, refund.Amount);
        Assert.Equal("Referencia", refund.Reference);
        Assert.Equal(24m, Assert.Single(cash.Receipts).Amount);
        var current = new DateOnly(scenario.Today.Year, scenario.Today.Month, 1);
        var totals = Assert.Single((await scenario.ReadAsync(current)).Finance.Currencies);
        Assert.Equal(-12m, totals.IssuedCharges);
        Assert.Equal(12m, totals.CashFlow);
        Assert.Equal(0m, totals.PendingCompensations);
        var cancelled = Assert.Single((await store.SessionsAsync(scenario.Owner, scenario.Academy, day, default)).Sessions, s => s.Id == session.Id);
        var conflict = await Assert.ThrowsAsync<SessionCancellationException>(() => store.RestoreCancelledSessionAsync(
            scenario.Owner, scenario.Academy, session.Id, cancelled.CancelledAt!.Value, "Error", default));
        Assert.Contains("revisión económica", conflict.Message);

        await using var db = scenario.Data();
        await db.Set<FinancialPeriod>().Where(p => p.Month == current)
            .ExecuteUpdateAsync(setters => setters.SetProperty(p => p.IsClosed, true));
        var reversal = Guid.NewGuid();
        Task<bool> Reverse() => store.ReverseCancellationApplicationAsync(scenario.Owner, scenario.Academy, op, reversal, "Registro erróneo", default);
        await Assert.ThrowsAsync<FinancialPeriodClosedException>(Reverse);
        await db.Set<FinancialPeriod>().Where(p => p.Month == current)
            .ExecuteUpdateAsync(setters => setters.SetProperty(p => p.IsClosed, false));

        Assert.True(await Reverse());
        Assert.False(await Reverse());
        var correctedCash = await store.CashReceiptsAsync(scenario.Owner, scenario.Academy, scenario.Today, scenario.Today, default);
        Assert.Equal(0m, correctedCash.Returned);
        Assert.Equal(24m, correctedCash.Net);
        Assert.Equal(0m, correctedCash.NetFor(PaymentMethod.Bizum));
        var reversed = Assert.Single(correctedCash.Refunds);
        Assert.True(reversed.Reversed);
        Assert.Equal("Registro erróneo", reversed.ReversalReason);
        totals = Assert.Single((await scenario.ReadAsync(current)).Finance.Currencies);
        Assert.Equal(-12m, totals.IssuedCharges);
        Assert.Equal(24m, totals.CashFlow);
        Assert.Equal(12m, totals.PendingCompensations);
        Assert.Equal(2, await db.Audit.CountAsync(a => a.SubjectId == op.ToString()));
        Assert.True(await store.RestoreCancelledSessionAsync(scenario.Owner, scenario.Academy, session.Id,
            cancelled.CancelledAt!.Value, "Error", default));
        await Assert.ThrowsAsync<SessionCancellationException>(() => Refund(scenario.Owner, scenario.Today, Guid.NewGuid()));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ClosureImpactBatchPreservesIssuedChargesAndDecidesTeacherPay(bool paid)
    {
        await using var scenario = await OwnerDashboardTests.Scenario.CreateAsync();
        var store = scenario.Store;
        var (day, _) = await PrepareMonthAsync(scenario);
        await store.GenerateTeacherSettlementDraftsAsync(scenario.Owner, scenario.Academy, day, default);
        await using var db = scenario.Data();
        var audits = await db.Audit.CountAsync();
        var preview = await store.PreviewCalendarClosureAsync(scenario.Owner, scenario.Academy, day, day.AddDays(7), default);
        Assert.Equal(2, preview.Rows.Count);
        Assert.Equal(24m, preview.Rows.Sum(r => r.DraftAmount));
        Assert.Equal(24m, preview.Rows.Sum(r => r.UnissuedEstimate));
        Assert.Equal(80m, preview.Rows.Sum(r => r.PotentialTeacherCost ?? 0m));
        Assert.Equal(preview.Version, (await store.PreviewCalendarClosureAsync(scenario.Owner, scenario.Academy, day, day.AddDays(7), default)).Version);
        Assert.Equal(audits, await db.Audit.CountAsync());
        var draft = Assert.Single((await store.PreviewBillingAsync(scenario.Owner, scenario.Academy, day, default)).Drafts);
        Assert.Equal(1, (await store.IssueMonthlyDraftsAsync(scenario.Owner, scenario.Academy, day, day,
            [new(draft.Id, draft.Version)], default)).Issued);
        await Assert.ThrowsAsync<ClosureImpactChangedException>(() =>
            store.AddCalendarClosureAsync(scenario.Owner, scenario.Academy, day, day.AddDays(7),
                CalendarExceptionType.Holiday, "Festivo", default, impactVersion: preview.Version));
        if (paid)
            await store.RecordFullPaymentAsync(scenario.Owner, scenario.Academy, draft.Id, Guid.NewGuid(), PaymentMethod.Cash, scenario.Today, 24m, default);
        preview = await store.PreviewCalendarClosureAsync(scenario.Owner, scenario.Academy, day, day.AddDays(7), default);
        Assert.Equal(24m, preview.Rows.Sum(r => r.IssuedAmount));
        Assert.Equal(0m, preview.Rows.Sum(r => r.UnissuedEstimate));
        Assert.Equal(paid ? 0m : 24m, preview.Rows.Sum(r => r.DebtEstimate));
        Assert.Equal(paid ? 24m : 0m, preview.Rows.Sum(r => r.CompensationEstimate));
        var closure = await store.AddCalendarClosureAsync(scenario.Owner, scenario.Academy, day, day.AddDays(7),
            CalendarExceptionType.Holiday, "Festivo", default, impactVersion: preview.Version);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            store.CalendarClosureImpactAsync(scenario.ForeignOwner, scenario.Academy, closure, default));
        await Assert.ThrowsAsync<AcademyStore.AgendaIssuedChargeException>(() =>
            store.ReconcileSessionsAsync(scenario.Owner, scenario.Academy, day, default));
        var impact = await store.CalendarClosureImpactAsync(scenario.Owner, scenario.Academy, closure, default);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            store.CancelClosureIssuedSessionsAsync(scenario.ForeignOwner, scenario.Academy, closure, impact.Version, default));
        await Assert.ThrowsAsync<ClosureImpactChangedException>(() =>
            store.CancelClosureIssuedSessionsAsync(scenario.Owner, scenario.Academy, closure, "stale", default));
        Assert.Equal(2, await store.CancelClosureIssuedSessionsAsync(scenario.Owner, scenario.Academy, closure, impact.Version, default));
        await Assert.ThrowsAsync<ClosureImpactChangedException>(() =>
            store.CancelClosureIssuedSessionsAsync(scenario.Owner, scenario.Academy, closure, impact.Version, default));
        impact = await store.CalendarClosureImpactAsync(scenario.Owner, scenario.Academy, closure, default);
        Assert.All(impact.Rows, r =>
        {
            Assert.True(r.ExplicitCancellation);
            Assert.Equal(ClassSessionStatus.Cancelled, r.Status);
            Assert.Null(r.Payable);
        });
        Assert.Equal(0, await store.CancelClosureIssuedSessionsAsync(scenario.Owner, scenario.Academy, closure, impact.Version, default));
        var corrections = await db.Set<CancellationCorrection>().AsNoTracking().ToListAsync();
        Assert.Equal(2, corrections.Count);
        Assert.All(corrections, c => Assert.Equal(paid ? CancellationCorrectionKind.Compensation : CancellationCorrectionKind.DebtAdjustment, c.Kind));
        Assert.Equal(24m, corrections.Sum(c => c.Amount));
        Assert.Equal(24m, Assert.Single((await store.PreviewBillingAsync(scenario.Owner, scenario.Academy, day, default)).Issued).Total);
        var choices = new[] { new ClosurePayChoice(impact.Rows[0].SessionId, true), new ClosurePayChoice(impact.Rows[1].SessionId, false) };
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            store.DecideClosureTeacherPayAsync(scenario.ForeignOwner, scenario.Academy, closure, impact.Version, choices, "Motivo", default));
        await Assert.ThrowsAsync<TeacherSettlementException>(() =>
            store.DecideClosureTeacherPayAsync(scenario.Owner, scenario.Academy, closure, impact.Version, [new(Guid.NewGuid(), true)], "Motivo", default));
        Assert.Equal(2, await store.DecideClosureTeacherPayAsync(scenario.Owner, scenario.Academy, closure, impact.Version, choices, "Motivo", default));
        Assert.Equal(2, await db.Set<TeacherSessionPayDecision>().CountAsync());
        Assert.Equal(40m, await db.Set<TeacherSettlementLine>().SumAsync(l => l.Amount));
        Assert.Empty(await db.Set<TeacherPayment>().ToListAsync());
        Assert.True(await store.CancelCalendarClosureAsync(scenario.Owner, scenario.Academy, closure, default));
        await store.ReconcileSessionsAsync(scenario.Owner, scenario.Academy, day, default);
        Assert.All((await store.CalendarClosureImpactAsync(scenario.Owner, scenario.Academy, closure, default)).Rows,
            r => Assert.Equal(ClassSessionStatus.Cancelled, r.Status));
    }

    [Fact]
    public async Task OrdinaryClosureRefreshesDraftsAndRequiresReviewBeforeIssuing()
    {
        await using var scenario = await OwnerDashboardTests.Scenario.CreateAsync();
        var store = scenario.Store;
        var (day, _) = await PrepareMonthAsync(scenario);
        var draft = Assert.Single((await store.PreviewBillingAsync(scenario.Owner, scenario.Academy, day, default)).Drafts);
        await store.GenerateTeacherSettlementDraftsAsync(scenario.Owner, scenario.Academy, day, default);
        var preview = await store.PreviewCalendarClosureAsync(scenario.Owner, scenario.Academy, day, day, default);
        Assert.Equal(12m, Assert.Single(preview.Rows).DraftAmount);
        var closure = await store.AddCalendarClosureAsync(scenario.Owner, scenario.Academy, day, day,
            CalendarExceptionType.Holiday, "Festivo", default, impactVersion: preview.Version);
        var issue = await store.IssueMonthlyDraftsAsync(scenario.Owner, scenario.Academy, day, day,
            [new(draft.Id, draft.Version)], default);
        Assert.Equal(0, issue.Issued);
        Assert.Equal(1, issue.RequiresReview);
        var revised = Assert.Single((await store.PreviewBillingAsync(scenario.Owner, scenario.Academy, day, default)).Drafts);
        Assert.Equal(12m, revised.Total);
        Assert.False(revised.Outdated);
        var impact = await store.CalendarClosureImpactAsync(scenario.Owner, scenario.Academy, closure, default);
        var cancelled = Assert.Single(impact.Rows);
        Assert.True(cancelled.CanDecide);
        Assert.Null(cancelled.Payable);
        Assert.Equal(1, await store.DecideClosureTeacherPayAsync(scenario.Owner, scenario.Academy, closure, impact.Version,
            [new(cancelled.SessionId, false)], "Festivo", default));
        Assert.True(await store.CancelCalendarClosureAsync(scenario.Owner, scenario.Academy, closure, default));
        await store.ReconcileSessionsAsync(scenario.Owner, scenario.Academy, day, default);
        Assert.Equal(24m, Assert.Single((await store.PreviewBillingAsync(scenario.Owner, scenario.Academy, day, default)).Drafts).Total);
        Assert.Equal(ClassSessionStatus.Scheduled, Assert.Single((await store.CalendarClosureImpactAsync(scenario.Owner, scenario.Academy, closure, default)).Rows).Status);
    }

    [Theory]
    [InlineData(0)] // borrador
    [InlineData(1)] // cuota emitida, deuda
    [InlineData(2)] // cuota emitida y cobrada
    public async Task HistoricalClosureCorrectionPreservesOriginalAmountsAndIsIdempotent(int billingState)
    {
        await using var scenario = await OwnerDashboardTests.Scenario.CreateAsync();
        var originalStore = scenario.Store;
        var (day, _) = await PrepareMonthAsync(scenario);
        await originalStore.GenerateTeacherSettlementDraftsAsync(scenario.Owner, scenario.Academy, day, default);
        var draft = Assert.Single((await originalStore.PreviewBillingAsync(scenario.Owner, scenario.Academy, day, default)).Drafts);
        if (billingState > 0)
            Assert.Equal(1, (await originalStore.IssueMonthlyDraftsAsync(scenario.Owner, scenario.Academy,
                day, day, [new(draft.Id, draft.Version)], default)).Issued);
        if (billingState == 2)
            await originalStore.RecordFullPaymentAsync(scenario.Owner, scenario.Academy, draft.Id, Guid.NewGuid(),
                PaymentMethod.Cash, scenario.Today, 24m, default);
        await using var db = scenario.Data();
        var session = await db.Set<ClassSession>().AsNoTracking().SingleAsync(s => s.OriginDate == day);
        var store = scenario.StoreWithClock(new FixedClock(new DateTimeOffset(session.StartsAt.AddMinutes(10))));
        var preview = await store.PreviewCalendarClosureAsync(scenario.Owner, scenario.Academy, day, day, default);
        var candidate = Assert.Single(preview.Rows);
        Assert.True(candidate.CanRecordNotHeld);
        Assert.False(candidate.RequiresIssuedCancellation);
        Assert.Equal(billingState == 1 ? 12m : 0m, candidate.DebtEstimate);
        Assert.Equal(billingState == 2 ? 12m : 0m, candidate.CompensationEstimate);
        var closure = await store.AddCalendarClosureAsync(scenario.Owner, scenario.Academy, day, day,
            CalendarExceptionType.Holiday, "Festivo omitido", default, impactVersion: preview.Version);
        var impact = await store.CalendarClosureImpactAsync(scenario.Owner, scenario.Academy, closure, default);
        var ordinary = await store.PreviewSessionCancellationAsync(scenario.Owner, scenario.Academy, session.Id, default);
        Assert.NotNull(ordinary.Blocker);
        await Assert.ThrowsAsync<SessionCancellationException>(() =>
            store.CancelSessionAsync(scenario.Owner, scenario.Academy, ordinary, "No celebrada", null, default));
        Assert.Equal(0, await store.CancelClosureIssuedSessionsAsync(scenario.Owner, scenario.Academy, closure, impact.Version, default));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            store.RecordClosureClassNotHeldAsync(scenario.TeacherActor, scenario.Academy, closure, impact.Version, session.Id, "No celebrada", false, Guid.NewGuid(), default));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            store.RecordClosureClassNotHeldAsync(scenario.ForeignOwner, scenario.Academy, closure, impact.Version, session.Id, "No celebrada", false, Guid.NewGuid(), default));
        var futureSession = await db.Set<ClassSession>().AsNoTracking().SingleAsync(s => s.OriginDate == day.AddDays(7));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            store.RecordClosureClassNotHeldAsync(scenario.Owner, scenario.Academy, closure, impact.Version, futureSession.Id, "No celebrada", false, Guid.NewGuid(), default));

        var operation = Guid.NewGuid();
        var results = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ =>
            store.RecordClosureClassNotHeldAsync(scenario.Owner, scenario.Academy, closure, impact.Version, session.Id,
                "La academia no abrió", false, operation, default)));
        Assert.Single(results, changed => changed);
        var recorded = await db.Set<ClassSession>().AsNoTracking().SingleAsync(s => s.Id == session.Id);
        Assert.Equal(ClassSessionStatus.Cancelled, recorded.Status);
        Assert.False(recorded.IsBillable);
        Assert.Null(recorded.IsTeacherPayable);
        Assert.Equal(session.StartsAt, recorded.StartsAt);
        Assert.Equal(session.EndsAt, recorded.EndsAt);
        var evt = Assert.Single(await db.Set<ClassCancellationEvent>().AsNoTracking().ToListAsync());
        Assert.Equal(operation, evt.Id);
        Assert.Equal(day, evt.Date);
        Assert.Equal("La academia no abrió", evt.Reason);
        Assert.Equal(1, await db.Audit.CountAsync(a => a.Action == "session.not_held_recorded"));
        Assert.Equal(1, await db.Audit.CountAsync(a => a.Action == "calendar_exception.class_not_held_recorded"));

        var billing = await store.PreviewBillingAsync(scenario.Owner, scenario.Academy, day, default);
        if (billingState == 0)
        {
            Assert.Equal(12m, Assert.Single(billing.Drafts).Total);
            Assert.Empty(await db.Set<CancellationCorrection>().ToListAsync());
        }
        else
        {
            var issued = Assert.Single(billing.Issued);
            Assert.Equal(24m, issued.Total);
            Assert.Single(issued.Lines, l => l.HasActiveCancellation);
            var correction = Assert.Single(await db.Set<CancellationCorrection>().ToListAsync());
            Assert.Equal(12m, correction.Amount);
            Assert.Equal(billingState == 1 ? CancellationCorrectionKind.DebtAdjustment : CancellationCorrectionKind.Compensation, correction.Kind);
            var paymentView = await store.ChargePaymentsAsync(scenario.Owner, scenario.Academy, draft.Id, default);
            Assert.Equal(billingState == 1 ? 12m : 0m, paymentView.Balance);
            if (billingState == 2)
            {
                var payment = Assert.Single(paymentView.Payments);
                Assert.Equal(PaymentStatus.Posted, payment.Status);
                Assert.Equal(24m, (await store.PaymentReceiptAsync(scenario.Owner, scenario.Academy, payment.Id, default)).Amount);
            }
            else Assert.Empty(paymentView.Payments);
        }
        Assert.Empty(await db.Set<CompensationApplication>().ToListAsync());
        var revised = await store.CalendarClosureImpactAsync(scenario.Owner, scenario.Academy, closure, default);
        Assert.True(Assert.Single(revised.Rows).CanDecide);
        Assert.True(Assert.Single(revised.Rows).RecordedNotHeld);
        Assert.Equal(1, await store.DecideClosureTeacherPayAsync(scenario.Owner, scenario.Academy, closure, revised.Version,
            [new(session.Id, false)], "No trabajó", default));
        Assert.Equal(0m, (await db.Set<TeacherSettlementLine>().AsNoTracking().SingleAsync(l => l.ClassSessionId == session.Id)).Amount);
        Assert.Empty(await db.Set<TeacherPayment>().ToListAsync());
        await store.ReconcileSessionsAsync(scenario.Owner, scenario.Academy, day, default);
        Assert.Equal(ClassSessionStatus.Cancelled, (await db.Set<ClassSession>().AsNoTracking().SingleAsync(s => s.Id == session.Id)).Status);
        Assert.True(await store.CancelCalendarClosureAsync(scenario.Owner, scenario.Academy, closure, default));
        await Assert.ThrowsAsync<SessionCancellationException>(() => store.RestoreCancelledSessionAsync(scenario.Owner,
            scenario.Academy, session.Id, evt.CreatedAt, "Restaurar", default));
        Assert.Equal(ClassSessionStatus.Cancelled, (await db.Set<ClassSession>().AsNoTracking().SingleAsync(s => s.Id == session.Id)).Status);
    }

    [Fact]
    public async Task HistoricalClosureCorrectionRejectsStaleAttendanceClosedPeriodsAndApprovedSettlements()
    {
        await using var scenario = await OwnerDashboardTests.Scenario.CreateAsync();
        var (day, _) = await PrepareMonthAsync(scenario);
        await scenario.Store.GenerateTeacherSettlementDraftsAsync(scenario.Owner, scenario.Academy, day, default);
        await using var db = scenario.Data();
        var session = await db.Set<ClassSession>().AsNoTracking().SingleAsync(s => s.OriginDate == day);
        var store = scenario.StoreWithClock(new FixedClock(new DateTimeOffset(session.StartsAt.AddMinutes(10))));
        var closure = await store.AddCalendarClosureAsync(scenario.Owner, scenario.Academy, day, day,
            CalendarExceptionType.Holiday, "Cierre", default);
        var impact = await store.CalendarClosureImpactAsync(scenario.Owner, scenario.Academy, closure, default);
        var participant = Assert.Single((await store.SessionAttendanceAsync(scenario.Owner, scenario.Academy, session.Id, default)).Participants);
        await store.SaveAttendanceAsync(scenario.Owner, scenario.Academy, session.Id, [new(participant.Id, 0, AttendanceStatus.Present)], default);
        await Assert.ThrowsAsync<ClosureImpactChangedException>(() =>
            store.RecordClosureClassNotHeldAsync(scenario.Owner, scenario.Academy, closure, impact.Version, session.Id, "No celebrada", false, Guid.NewGuid(), default));
        var marked = await store.CalendarClosureImpactAsync(scenario.Owner, scenario.Academy, closure, default);
        var row = Assert.Single(marked.Rows);
        Assert.False(row.CanRecordNotHeld);
        Assert.Equal(1, row.RecordedAttendance);
        Assert.Contains("asistencias registradas", row.Blocker);
        await Assert.ThrowsAsync<SessionCancellationException>(() =>
            store.RecordClosureClassNotHeldAsync(scenario.Owner, scenario.Academy, closure, marked.Version, session.Id, "No celebrada", false, Guid.NewGuid(), default));
        Assert.Empty(await db.Set<ClassCancellationEvent>().ToListAsync());

        await store.SaveAttendanceAsync(scenario.Owner, scenario.Academy, session.Id, [new(participant.Id, 1, AttendanceStatus.Unrecorded)], default);
        var corrected = await store.CalendarClosureImpactAsync(scenario.Owner, scenario.Academy, closure, default);
        Assert.True(Assert.Single(corrected.Rows).CanRecordNotHeld);
        Assert.NotEqual(impact.Version, corrected.Version); // same current mark, distinct audit history
        var month = new DateOnly(day.Year, day.Month, 1);
        await db.Set<FinancialPeriod>().Where(period => period.Month == month)
            .ExecuteUpdateAsync(setters => setters.SetProperty(period => period.IsClosed, true));
        var closed = await store.CalendarClosureImpactAsync(scenario.Owner, scenario.Academy, closure, default);
        Assert.Contains("Periodo económico cerrado", Assert.Single(closed.Rows).Blocker);
        await Assert.ThrowsAsync<SessionCancellationException>(() =>
            store.RecordClosureClassNotHeldAsync(scenario.Owner, scenario.Academy, closure, closed.Version, session.Id, "No celebrada", false, Guid.NewGuid(), default));
        await db.Set<FinancialPeriod>().Where(period => period.Month == month)
            .ExecuteUpdateAsync(setters => setters.SetProperty(period => period.IsClosed, false));

        var laterStore = scenario.StoreWithClock(new FixedClock(new DateTimeOffset(session.StartsAt.AddMonths(1))));
        var laterDate = day.AddMonths(1);
        var laterMonth = new DateOnly(laterDate.Year, laterDate.Month, 1);
        if (!await db.Set<FinancialPeriod>().AnyAsync(period => period.Month == laterMonth))
        {
            db.Add(new FinancialPeriod { AcademyId = scenario.Academy, Month = laterMonth, IsClosed = true, Version = Guid.NewGuid() });
            await db.SaveChangesAsync();
        }
        else await db.Set<FinancialPeriod>().Where(period => period.Month == laterMonth)
            .ExecuteUpdateAsync(setters => setters.SetProperty(period => period.IsClosed, true));
        var effectiveClosed = await laterStore.CalendarClosureImpactAsync(scenario.Owner, scenario.Academy, closure, default);
        Assert.Contains("cancelación cerrado", Assert.Single(effectiveClosed.Rows).Blocker);
        await Assert.ThrowsAsync<SessionCancellationException>(() =>
            laterStore.RecordClosureClassNotHeldAsync(scenario.Owner, scenario.Academy, closure, effectiveClosed.Version, session.Id, "No celebrada", false, Guid.NewGuid(), default));
        await db.Set<FinancialPeriod>().Where(period => period.Month == laterMonth)
            .ExecuteUpdateAsync(setters => setters.SetProperty(period => period.IsClosed, false));

        await db.Set<TeacherSettlement>().Where(s => s.Year == day.Year && s.Month == day.Month)
            .ExecuteUpdateAsync(setters => setters.SetProperty(s => s.ApprovedAt, DateTimeOffset.UtcNow)
                .SetProperty(s => s.ApprovedBy, scenario.Owner));
        var approved = await store.CalendarClosureImpactAsync(scenario.Owner, scenario.Academy, closure, default);
        Assert.Contains("Liquidación docente aprobada", Assert.Single(approved.Rows).Blocker);
        await Assert.ThrowsAsync<SessionCancellationException>(() =>
            store.RecordClosureClassNotHeldAsync(scenario.Owner, scenario.Academy, closure, approved.Version, session.Id, "No celebrada", false, Guid.NewGuid(), default));
        Assert.Equal(2, await db.Set<AttendanceMark>().CountAsync());
        Assert.Empty(await db.Set<ClassCancellationEvent>().ToListAsync());
        Assert.Empty(await db.Set<CancellationCorrection>().ToListAsync());
        Assert.True(await store.CancelCalendarClosureAsync(scenario.Owner, scenario.Academy, closure, default));
        await Assert.ThrowsAsync<SessionCancellationException>(() =>
            store.RecordClosureClassNotHeldAsync(scenario.Owner, scenario.Academy, closure, approved.Version, session.Id, "No celebrada", false, Guid.NewGuid(), default));
    }

    [Fact]
    public async Task ReopeningRestoresDebtWithoutChangingPaymentAndRequiresIndividualReview()
    {
        await using var scenario = await OwnerDashboardTests.Scenario.CreateAsync();
        var store = scenario.Store;
        var (day, _) = await PrepareMonthAsync(scenario);
        var draft = Assert.Single((await store.PreviewBillingAsync(scenario.Owner, scenario.Academy, day, default)).Drafts);
        Assert.Equal(1, (await store.IssueMonthlyDraftsAsync(scenario.Owner, scenario.Academy, day, day,
            [new(draft.Id, draft.Version)], default)).Issued);
        var closure = await store.AddCalendarClosureAsync(scenario.Owner, scenario.Academy, day, day,
            CalendarExceptionType.Holiday, "Festivo", default);
        var impact = await store.CalendarClosureImpactAsync(scenario.Owner, scenario.Academy, closure, default);
        Assert.Equal(1, await store.CancelClosureIssuedSessionsAsync(scenario.Owner, scenario.Academy, closure, impact.Version, default));
        await store.RecordFullPaymentAsync(scenario.Owner, scenario.Academy, draft.Id, Guid.NewGuid(), PaymentMethod.Cash, scenario.Today, 12m, default);
        var pre = await store.PreviewClosureReopeningAsync(scenario.Owner, scenario.Academy, closure, default);
        var candidate = Assert.Single(pre.Rows);
        Assert.Equal(12m, candidate.DebtToRestore);
        Assert.Equal(ClosureReopeningState.IndividualReview, candidate.State);
        await Assert.ThrowsAsync<SessionCancellationException>(() => store.RestoreClosureSessionAsync(scenario.Owner,
            scenario.Academy, closure, candidate.SessionId, candidate.CancelledAt!.Value, pre.Version, "Error", default));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => store.PreviewClosureReopeningAsync(scenario.TeacherActor,
            scenario.Academy, closure, default));
        Assert.True(await store.CancelCalendarClosureAsync(scenario.Owner, scenario.Academy, closure, default, pre.Version));
        Assert.Equal(0m, (await store.ChargePaymentsAsync(scenario.Owner, scenario.Academy, draft.Id, default)).Balance);

        var overlap = await store.AddCalendarClosureAsync(scenario.Owner, scenario.Academy, day, day,
            CalendarExceptionType.Closure, "Cierre independiente", default);
        var blocked = await store.PreviewClosureReopeningAsync(scenario.Owner, scenario.Academy, closure, default);
        Assert.Equal(ClosureReopeningState.OtherClosure, Assert.Single(blocked.Rows).State);
        await Assert.ThrowsAsync<SessionCancellationException>(() => store.RestoreClosureSessionAsync(scenario.Owner,
            scenario.Academy, closure, candidate.SessionId, candidate.CancelledAt!.Value, blocked.Version, "Error", default));
        Assert.True(await store.CancelCalendarClosureAsync(scenario.Owner, scenario.Academy, overlap, default));
        var review = await store.PreviewClosureReopeningAsync(scenario.Owner, scenario.Academy, closure, default);
        Assert.True(Assert.Single(review.Rows).CanReview);
        await Assert.ThrowsAsync<ClosureImpactChangedException>(() => store.RestoreClosureSessionAsync(scenario.Owner,
            scenario.Academy, closure, candidate.SessionId, candidate.CancelledAt!.Value, pre.Version, "Error", default));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => store.RestoreClosureSessionAsync(scenario.ForeignOwner,
            scenario.Academy, closure, candidate.SessionId, candidate.CancelledAt!.Value, review.Version, "Error", default));
        Assert.True(await store.RestoreClosureSessionAsync(scenario.Owner, scenario.Academy,
            closure, candidate.SessionId, candidate.CancelledAt!.Value, review.Version, "Se impartirá", default));
        Assert.False(await store.RestoreClosureSessionAsync(scenario.Owner, scenario.Academy,
            closure, candidate.SessionId, candidate.CancelledAt!.Value, review.Version, "Se impartirá", default));
        var paymentView = await store.ChargePaymentsAsync(scenario.Owner, scenario.Academy, draft.Id, default);
        Assert.Equal(12m, paymentView.Balance);
        var payment = Assert.Single(paymentView.Payments);
        Assert.Equal(PaymentStatus.Posted, payment.Status);
        Assert.Equal(12m, (await store.PaymentReceiptAsync(scenario.Owner, scenario.Academy, payment.Id, default)).Amount);
        var bill = Assert.Single((await store.PreviewBillingAsync(scenario.Owner, scenario.Academy, day, default)).Issued);
        Assert.Equal(24m, bill.Total);
        Assert.Equal(24m, bill.AdjustedTotal);
        Assert.Equal(0, bill.PendingClosureLines);
        Assert.Empty((await store.PrepareSupplementalChargesAsync(scenario.Owner, scenario.Academy, draft.Id, default)).Lines);
        await using var db = scenario.Data();
        Assert.NotNull((await db.Set<ClassCancellationEvent>().SingleAsync()).RestoredAt);
        Assert.Equal(1, await db.Audit.CountAsync(a => a.Action == "calendar_exception.session_restoration_reviewed"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReopenedClassOmittedBeforeIssueRequiresSupplementWithoutDuplicatingCharge(bool paid)
    {
        await using var scenario = await OwnerDashboardTests.Scenario.CreateAsync();
        var store = scenario.Store;
        var (day, _) = await PrepareMonthAsync(scenario);
        var closure = await store.AddCalendarClosureAsync(scenario.Owner, scenario.Academy, day, day,
            CalendarExceptionType.Holiday, "Festivo registrado a tiempo", default);
        await store.ReconcileSessionsAsync(scenario.Owner, scenario.Academy, day, default);
        var draft = Assert.Single((await store.PreviewBillingAsync(scenario.Owner, scenario.Academy, day, default)).Drafts);
        Assert.Equal(12m, draft.Total);
        Assert.Equal(1, (await store.IssueMonthlyDraftsAsync(scenario.Owner, scenario.Academy, day, day,
            [new(draft.Id, draft.Version)], default)).Issued);
        if (paid)
            await store.RecordFullPaymentAsync(scenario.Owner, scenario.Academy, draft.Id, Guid.NewGuid(), PaymentMethod.Cash, scenario.Today, 12m, default);
        var before = await store.PreviewClosureReopeningAsync(scenario.Owner, scenario.Academy, closure, default);
        Assert.Equal(ClosureReopeningState.AgendaPending, Assert.Single(before.Rows).State);
        Assert.True(await store.CancelCalendarClosureAsync(scenario.Owner, scenario.Academy, closure, default, before.Version));
        var pending = await store.PreviewClosureReopeningAsync(scenario.Owner, scenario.Academy, closure, default);
        Assert.Empty(pending.Supplements); // merely annulling the entry does not bill anything
        await store.ReconcileSessionsAsync(scenario.Owner, scenario.Academy, day, default);
        var after = await store.PreviewClosureReopeningAsync(scenario.Owner, scenario.Academy, closure, default);
        Assert.Equal(ClosureReopeningState.Scheduled, Assert.Single(after.Rows).State);
        Assert.Equal(12m, Assert.Single(after.Supplements).Amount);
        var preview = await store.PreviewBillingAsync(scenario.Owner, scenario.Academy, day, default);
        var original = Assert.Single(preview.Issued);
        Assert.Equal(12m, original.Total);
        Assert.Equal(12m, original.AdjustedTotal);
        Assert.Equal(1, original.PendingClosureLines);
        var proposed = await store.PrepareSupplementalChargesAsync(scenario.Owner, scenario.Academy, draft.Id, default);
        var line = Assert.Single(proposed.Lines);
        Assert.Equal(closure, line.ReopenedClosureId);
        Assert.Equal(12m, proposed.Total);
        await using var clockDb = scenario.Data();
        var starts = await clockDb.Set<ClassSession>().Where(s => s.OriginDate == day).Select(s => s.StartsAt).SingleAsync();
        var inMonth = scenario.StoreWithClock(new FixedClock(new DateTimeOffset(starts.AddMinutes(10))));
        Assert.Equal(1, (await inMonth.FinancialPeriodAsync(scenario.Owner, scenario.Academy, day, default)).Issues.PendingSupplementalCharges);

        // A newly active closure must invalidate the review (no economic write).
        var another = await store.AddCalendarClosureAsync(scenario.Owner, scenario.Academy, day, day,
            CalendarExceptionType.Closure, "Otro cierre", default);
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => store.IssueSupplementalChargesAsync(scenario.Owner,
            scenario.Academy, draft.Id, proposed.Lines, default));
        Assert.True(await store.CancelCalendarClosureAsync(scenario.Owner, scenario.Academy, another, default));
        await store.ReconcileSessionsAsync(scenario.Owner, scenario.Academy, day, default);
        var recalculated = await store.PrepareSupplementalChargesAsync(scenario.Owner, scenario.Academy, draft.Id, default);
        Assert.Equal(closure, Assert.Single(recalculated.Lines).ReopenedClosureId);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => store.IssueSupplementalChargesAsync(scenario.ForeignOwner,
            scenario.Academy, draft.Id, recalculated.Lines, default));
        var operations = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => store.IssueSupplementalChargesAsync(scenario.Owner,
            scenario.Academy, draft.Id, recalculated.Lines, default)));
        Assert.Single(operations, o => o.Lines > 0);
        Assert.Equal(12m, operations.Sum(o => o.Amount));
        var final = Assert.Single((await store.PreviewBillingAsync(scenario.Owner, scenario.Academy, day, default)).Issued);
        Assert.Equal(12m, final.Total);
        Assert.Equal(12m, final.AdditionalTotal);
        Assert.Equal(24m, final.AdjustedTotal);
        Assert.Equal(paid ? 12m : 24m, final.Balance);
        Assert.Equal(0, final.PendingClosureLines);
        Assert.Contains("Clase reincorporada tras cierre", Assert.Single(final.Lines, l => l.SupplementalAt.HasValue).Description);
        Assert.Empty((await store.PreviewClosureReopeningAsync(scenario.Owner, scenario.Academy, closure, default)).Supplements);
        Assert.Empty((await store.PrepareSupplementalChargesAsync(scenario.Owner, scenario.Academy, draft.Id, default)).Lines);
        await using var db = scenario.Data();
        Assert.Empty(await db.Set<CancellationCorrection>().ToListAsync());
        Assert.Equal(paid ? 1 : 0, await db.Set<Payment>().CountAsync());
        Assert.Equal(1, await db.Audit.CountAsync(a => a.Action == "calendar_exception.supplement_added"));
        Assert.Single(await db.Audit.Where(a => a.Action == "calendar_exception.supplement_line").ToListAsync());
        Assert.Equal(0, (await inMonth.FinancialPeriodAsync(scenario.Owner, scenario.Academy, day, default)).Issues.PendingSupplementalCharges);
    }

    [Fact]
    public async Task ClosureAnnulledAfterClassStartDoesNotGenerateHistoricalSupplement()
    {
        await using var scenario = await OwnerDashboardTests.Scenario.CreateAsync();
        var (day, _) = await PrepareMonthAsync(scenario);
        var store = scenario.Store;
        var closure = await store.AddCalendarClosureAsync(scenario.Owner, scenario.Academy, day, day,
            CalendarExceptionType.Holiday, "Festivo", default);
        await store.ReconcileSessionsAsync(scenario.Owner, scenario.Academy, day, default);
        var draft = Assert.Single((await store.PreviewBillingAsync(scenario.Owner, scenario.Academy, day, default)).Drafts);
        Assert.Equal(1, (await store.IssueMonthlyDraftsAsync(scenario.Owner, scenario.Academy, day, day,
            [new(draft.Id, draft.Version)], default)).Issued);
        await using var db = scenario.Data();
        var session = await db.Set<ClassSession>().AsNoTracking().SingleAsync(s => s.OriginDate == day);
        var later = scenario.StoreWithClock(new FixedClock(new DateTimeOffset(session.StartsAt.AddMinutes(10))));
        var before = await later.PreviewClosureReopeningAsync(scenario.Owner, scenario.Academy, closure, default);
        Assert.Equal(ClosureReopeningState.Historical, Assert.Single(before.Rows).State);
        Assert.True(await later.CancelCalendarClosureAsync(scenario.Owner, scenario.Academy, closure, default, before.Version));
        await later.ReconcileSessionsAsync(scenario.Owner, scenario.Academy, day, default);
        Assert.Empty((await later.PrepareSupplementalChargesAsync(scenario.Owner, scenario.Academy, draft.Id, default)).Lines);
        Assert.Equal(ClassSessionStatus.Cancelled, (await db.Set<ClassSession>().AsNoTracking().SingleAsync(s => s.Id == session.Id)).Status);
        Assert.Equal(12m, Assert.Single((await later.PreviewBillingAsync(scenario.Owner, scenario.Academy, day, default)).Issued).AdjustedTotal);
    }

    [Fact]
    public async Task ReopeningWithRefundStaysBlockedAndStaleReviewCannotRestore()
    {
        await using var scenario = await OwnerDashboardTests.Scenario.CreateAsync();
        var store = scenario.Store;
        var (day, _) = await PrepareMonthAsync(scenario);
        var draft = Assert.Single((await store.PreviewBillingAsync(scenario.Owner, scenario.Academy, day, default)).Drafts);
        Assert.Equal(1, (await store.IssueMonthlyDraftsAsync(scenario.Owner, scenario.Academy, day, day,
            [new(draft.Id, draft.Version)], default)).Issued);
        await store.RecordFullPaymentAsync(scenario.Owner, scenario.Academy, draft.Id, Guid.NewGuid(), PaymentMethod.Cash, scenario.Today, 24m, default);
        var closure = await store.AddCalendarClosureAsync(scenario.Owner, scenario.Academy, day, day,
            CalendarExceptionType.Holiday, "Festivo", default);
        var impact = await store.CalendarClosureImpactAsync(scenario.Owner, scenario.Academy, closure, default);
        Assert.Equal(1, await store.CancelClosureIssuedSessionsAsync(scenario.Owner, scenario.Academy, closure, impact.Version, default));
        Assert.True(await store.CancelCalendarClosureAsync(scenario.Owner, scenario.Academy, closure, default));
        var review = await store.PreviewClosureReopeningAsync(scenario.Owner, scenario.Academy, closure, default);
        var row = Assert.Single(review.Rows);
        Assert.True(row.CanReview);
        Assert.Equal(12m, row.CompensationToWithdraw);
        await using var db = scenario.Data();
        var credit = await db.Set<CancellationCorrection>().AsNoTracking().SingleAsync();
        Assert.True(await store.RegisterExternalCompensationRefundAsync(scenario.Owner, scenario.Academy,
            credit.Id, Guid.NewGuid(), scenario.Today, PaymentMethod.Cash, null, "Devolución realizada", default));
        await Assert.ThrowsAsync<ClosureImpactChangedException>(() => store.RestoreClosureSessionAsync(scenario.Owner,
            scenario.Academy, closure, row.SessionId, row.CancelledAt!.Value, review.Version, "Se impartirá", default));
        var blocked = await store.PreviewClosureReopeningAsync(scenario.Owner, scenario.Academy, closure, default);
        Assert.False(Assert.Single(blocked.Rows).CanReview);
        Assert.Equal(12m, Assert.Single(blocked.Rows).ActiveRefunds);
        await Assert.ThrowsAsync<SessionCancellationException>(() => store.RestoreClosureSessionAsync(scenario.Owner,
            scenario.Academy, closure, row.SessionId, row.CancelledAt!.Value, blocked.Version, "Se impartirá", default));
        Assert.Null((await db.Set<ClassCancellationEvent>().AsNoTracking().SingleAsync()).RestoredAt);
        Assert.Single(await db.Set<CompensationApplication>().ToListAsync());
    }

    [Fact]
    public async Task LegacyClosureWithoutCreationAuditIsVisibleButNotCharged()
    {
        await using var scenario = await OwnerDashboardTests.Scenario.CreateAsync();
        var store = scenario.Store;
        var (day, _) = await PrepareMonthAsync(scenario);
        await using var db = scenario.Data();
        var closure = new CalendarException { AcademyId = scenario.Academy, StartDate = day, EndDate = day.AddDays(1),
            Type = CalendarExceptionType.Holiday, Reason = "Cierre antiguo sin auditoría de creación" };
        db.Add(closure);
        await db.SaveChangesAsync();
        await store.ReconcileSessionsAsync(scenario.Owner, scenario.Academy, day, default);
        var draft = Assert.Single((await store.PreviewBillingAsync(scenario.Owner, scenario.Academy, day, default)).Drafts);
        Assert.Equal(12m, draft.Total);
        Assert.Equal(1, (await store.IssueMonthlyDraftsAsync(scenario.Owner, scenario.Academy, day, day,
            [new(draft.Id, draft.Version)], default)).Issued);
        Assert.True(await store.CancelCalendarClosureAsync(scenario.Owner, scenario.Academy, closure.Id, default));
        await store.ReconcileSessionsAsync(scenario.Owner, scenario.Academy, day, default);
        var review = await store.PreviewClosureReopeningAsync(scenario.Owner, scenario.Academy, closure.Id, default);
        Assert.Empty(review.Supplements);
        Assert.Equal(draft.Id, Assert.Single(review.Unverified).ChargeId);
        Assert.Empty((await store.PrepareSupplementalChargesAsync(scenario.Owner, scenario.Academy, draft.Id, default)).Lines);
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private static async Task<(DateOnly Day, Guid Slot)> PrepareMonthAsync(OwnerDashboardTests.Scenario scenario)
    {
        var store = scenario.Store;
        var next = scenario.Today.AddMonths(1);
        var day = new DateOnly(next.Year, next.Month, 2);
        var student = new Student(scenario.Academy, "Alumno", "Sintético", scenario.Today);
        await using (var data = scenario.Data())
        {
            data.Add(student);
            await data.SaveChangesAsync();
        }
        var slot = await store.AddScheduleAsync(scenario.Owner, scenario.Academy,
            new(scenario.Group, scenario.Teacher, null, day.DayOfWeek, new(16, 0), new(17, 0), 6, day, day.AddDays(8)), default);
        await store.AddServiceRateAsync(scenario.Owner, scenario.Academy, scenario.Service, 12m, day, null, default);
        await store.RegisterEnrollmentAsync(scenario.Owner, scenario.Academy, student.Id, scenario.Group, day, day.AddDays(8), [slot], default);
        await store.GenerateMonthlyDraftsAsync(scenario.Owner, scenario.Academy, day, default);
        return (day, slot);
    }
}
