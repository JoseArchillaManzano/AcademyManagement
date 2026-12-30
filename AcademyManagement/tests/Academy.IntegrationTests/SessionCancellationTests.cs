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
