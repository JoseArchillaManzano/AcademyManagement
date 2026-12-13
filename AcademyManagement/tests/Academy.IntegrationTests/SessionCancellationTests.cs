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
    public async Task SessionCancellationBlocksIssuedChargesClosedPeriodsAndApprovedSettlements()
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
        Assert.Contains("cuotas emitidas", issued.Blocker);
        await Assert.ThrowsAsync<SessionCancellationException>(() =>
            store.CancelSessionAsync(scenario.Owner, scenario.Academy, impact, "Motivo", null, default));
        Assert.Equal(24m, Assert.Single((await store.PreviewBillingAsync(scenario.Owner, scenario.Academy, day, default)).Issued).Total);
        Assert.False(await db.Audit.AnyAsync(a => a.Action == "session.cancelled"));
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
