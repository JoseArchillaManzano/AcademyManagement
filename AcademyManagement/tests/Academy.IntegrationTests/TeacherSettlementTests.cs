using System.Text.Json;
using Academy.Domain.Academic;
using Academy.Domain.Billing;
using Academy.Domain.Teachers;
using Academy.Infrastructure.Persistence;
using Academy.Testing;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Academy.IntegrationTests;

public sealed class TeacherSettlementTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task BatchesCanBeDraftedBeforeTheEndOfTheMonthButCannotBeApproved(int monthOffset)
    {
        await using var scenario = await Scenario.CreateAsync(monthOffset: monthOffset);
        await scenario.GenerateAsync();
        var draft = await scenario.ReadAsync();
        Assert.Equal(17.76m, draft.Summary.Total);
        Assert.True(draft.Month.AddMonths(1) > draft.Today);
        await Assert.ThrowsAsync<TeacherSettlementException>(() => scenario.Store.ApproveTeacherSettlementAsync(
            scenario.Owner, scenario.Academy, draft.Summary.Id, draft.Version, Guid.NewGuid(), default));
        Assert.Null((await scenario.ReadAsync()).Summary.ApprovedAt);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ReconciliationProtectsSessionsIncludedInALegacyApproval(bool cancel)
    {
        await using var scenario = await Scenario.CreateAsync(monthOffset: 1);
        await scenario.GenerateAsync();
        var draft = await scenario.ReadAsync();
        var line = Assert.Single(draft.Lines, l => l.Date == scenario.First);
        await scenario.SeedLegacyApprovalAsync(draft.Summary.Id);
        if (cancel)
        {
            await Assert.ThrowsAsync<TeacherSettlementException>(() => scenario.Store.AddCalendarClosureAsync(scenario.Owner,
                scenario.Academy, scenario.First, scenario.First, CalendarExceptionType.Holiday, "Festivo posterior a la aprobación", default));
            await scenario.SimulateCalendarChangeAsync();
        }
        else
        {
            await scenario.CheckScheduleChangeIsBlockedAsync(line.SessionId);
            await scenario.SimulateScheduleChangeAsync(line.SessionId);
        }

        await Assert.ThrowsAsync<TeacherSettlementException>(() =>
            scenario.Store.ReconcileSessionsAsync(scenario.Owner, scenario.Academy, scenario.First, default));
        var session = Assert.Single((await scenario.Store.SessionsAsync(scenario.Owner, scenario.Academy, scenario.First, default))
            .Sessions, s => s.Id == line.SessionId);
        Assert.Equal("Docente principal", session.Teacher);
        Assert.Equal(TimeSpan.FromMinutes(30), session.LocalEnd - session.LocalStart);
        Assert.Equal(ClassSessionStatus.Scheduled, session.Status);
        Assert.True(session.TeacherPayable);
    }

    [Fact]
    public async Task ApprovalRequiresAResolvedCancellationAndSnapshotsRoundedLinesAtTheirEffectiveRates()
    {
        await using var scenario = await Scenario.CreateAsync();
        await scenario.Store.AddCalendarClosureAsync(scenario.Owner, scenario.Academy, scenario.Second, scenario.Second,
            CalendarExceptionType.Holiday, "Festivo de prueba", default);
        await scenario.GenerateAsync();
        var pending = await scenario.ReadAsync();
        Assert.Null(pending.Summary.Total);
        Assert.Equal(30, Assert.Single(pending.Lines, l => l.Date == scenario.First).Minutes);
        var cancelled = Assert.Single(pending.Lines, l => l.Date == scenario.Second);
        Assert.Equal(TeacherSettlementIssue.PendingDecision, cancelled.Issue);
        Assert.Equal(60, pending.Summary.PlannedMinutes);
        Assert.Equal(30, pending.Summary.PayableMinutes);
        Assert.Equal(0, pending.Summary.NonPayableMinutes);
        Assert.Equal(30, pending.Summary.UndecidedMinutes);
        await Assert.ThrowsAsync<TeacherSettlementException>(() => scenario.Store.ApproveTeacherSettlementAsync(
            scenario.Owner, scenario.Academy, pending.Summary.Id, pending.Version, Guid.NewGuid(), default));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => scenario.Store.DecideTeacherSessionPayAsync(
            scenario.TeacherActor, scenario.Academy, cancelled.SessionId, null, true, "No autorizado", default));
        Assert.True(await scenario.Store.DecideTeacherSessionPayAsync(
            scenario.Owner, scenario.Academy, cancelled.SessionId, null, true, "Este festivo se remunera", default));
        Assert.False(await scenario.Store.DecideTeacherSessionPayAsync(
            scenario.Owner, scenario.Academy, cancelled.SessionId, null, true, "Este festivo se remunera", default));
        await Assert.ThrowsAsync<TeacherSettlementException>(() => scenario.Store.ApproveTeacherSettlementAsync(
            scenario.Owner, scenario.Academy, pending.Summary.Id, pending.Version, Guid.NewGuid(), default));
        await scenario.GenerateAsync();
        var draft = await scenario.ReadAsync();
        Assert.Equal(new decimal?[] { 15.25m, 20.2502m }, draft.Lines.Select(l => l.Rate));
        Assert.Equal(new decimal?[] { 7.63m, 10.13m }, draft.Lines.Select(l => l.Amount));
        Assert.Equal(17.76m, draft.Summary.Total);
        Assert.Equal("Este festivo se remunera", Assert.Single(draft.Decisions).Reason);
        Assert.True(await scenario.Store.ApproveTeacherSettlementAsync(scenario.Owner, scenario.Academy, draft.Summary.Id,
            draft.Version, Guid.NewGuid(), default));
        await scenario.GenerateAsync();
        var approved = await scenario.ReadAsync();
        var snapshot = JsonSerializer.Deserialize<TeacherSettlementApprovalSnapshot>(Assert.Single(approved.Events).Snapshot!);
        Assert.Equal(17.76m, snapshot!.Total);
        Assert.Equal(draft.Lines, snapshot.Lines);
        Assert.Equal(draft.Lines, approved.Lines);
    }

    [Fact]
    public async Task ConcurrentOperationsKeepOnePaymentAndAuditReversalsAndApprovalHistory()
    {
        await using var scenario = await Scenario.CreateAsync();
        await scenario.GenerateAsync();
        var draft = await scenario.ReadAsync();
        var id = draft.Summary.Id;
        var adjustment = Guid.NewGuid();
        await Assert.ThrowsAsync<TeacherSettlementException>(() => scenario.Store.AdjustTeacherSettlementAsync(
            scenario.Owner, scenario.Academy, id, draft.Version, Guid.NewGuid(), -100m, "Saldo inválido", default));
        Assert.True(await scenario.Store.AdjustTeacherSettlementAsync(
            scenario.Owner, scenario.Academy, id, draft.Version, adjustment, 2m, "Ajuste autorizado", default));
        Assert.False(await scenario.Store.AdjustTeacherSettlementAsync(
            scenario.Owner, scenario.Academy, id, draft.Version, adjustment, 2m, "Ajuste autorizado", default));
        var adjusted = await scenario.ReadAsync();
        Assert.True(await scenario.Store.AdjustTeacherSettlementAsync(
            scenario.Owner, scenario.Academy, id, adjusted.Version, Guid.NewGuid(), -1m, "Corrección de ajuste", default));
        var corrected = await scenario.ReadAsync();
        var version = corrected.Version;
        var approve = Guid.NewGuid();
        var approvals = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => scenario.Store.ApproveTeacherSettlementAsync(
            scenario.Owner, scenario.Academy, id, version, approve, default)));
        Assert.Single(approvals, changed => changed);
        var approved = await scenario.ReadAsync();
        var total = Assert.IsType<decimal>(approved.Summary.Total);
        Assert.Equal(18.76m, total);
        await Assert.ThrowsAsync<TeacherSettlementException>(() => scenario.Store.RecordTeacherPaymentAsync(
            scenario.Owner, scenario.Academy, id, Guid.NewGuid(), PaymentMethod.Bizum, approved.Today, total - 1, default));
        var paymentOperation = Guid.NewGuid();
        var payments = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => scenario.Store.RecordTeacherPaymentAsync(
            scenario.Owner, scenario.Academy, id, paymentOperation, PaymentMethod.Bizum, approved.Today, total, default)));
        Assert.Single(payments, changed => changed);

        var paid = await scenario.ReadAsync();
        var payment = Assert.Single(paid.Payments);
        Assert.Equal(total, paid.Summary.Paid);
        await Assert.ThrowsAsync<TeacherSettlementException>(() => scenario.Store.RevokeTeacherSettlementApprovalAsync(
            scenario.Owner, scenario.Academy, id, paid.Version, Guid.NewGuid(), "Pago vigente", default));
        await Assert.ThrowsAsync<TeacherSettlementException>(() => scenario.Store.AdjustTeacherSettlementAsync(
            scenario.Owner, scenario.Academy, id, paid.Version, Guid.NewGuid(), 1m, "Pago vigente", default));
        var voidOperation = Guid.NewGuid();
        var reversals = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => scenario.Store.VoidTeacherPaymentAsync(
            scenario.Owner, scenario.Academy, id, payment.Id, voidOperation, "Registro erróneo", default)));
        Assert.Single(reversals, changed => changed);
        var reopenedBalance = await scenario.ReadAsync();
        Assert.Equal(0m, reopenedBalance.Summary.Paid);
        var reversed = Assert.Single(reopenedBalance.Payments);
        Assert.Equal(PaymentStatus.Voided, reversed.Status);
        Assert.Equal(payment.Amount, reversed.Amount);
        Assert.Equal(payment.PaymentDate, reversed.PaymentDate);
        Assert.Equal("Registro erróneo", reversed.Reversal!.Reason);
        Assert.True(await scenario.Store.RevokeTeacherSettlementApprovalAsync(
            scenario.Owner, scenario.Academy, id, reopenedBalance.Version, Guid.NewGuid(), "Revisión autorizada", default));
        var revoked = await scenario.ReadAsync();
        Assert.Null(revoked.Summary.ApprovedAt);
        Assert.Equal(2, revoked.Adjustments.Count);
        Assert.Equal(2, revoked.Events.Count);
        Assert.Contains(revoked.Events, e => e.Approved && e.Snapshot is not null);
        Assert.Contains(revoked.Events, e => !e.Approved && e.Reason == "Revisión autorizada");
        var catalog = await scenario.Store.GroupsAsync(scenario.Owner, scenario.Academy, default);
        var group = Assert.Single(catalog.Groups);
        await scenario.Store.UpdateGroupAsync(scenario.Owner, scenario.Academy, group.Id, group.Version, "Grupo renombrado",
            group.ServiceId, group.SubjectIds, group.LevelIds, true, default);
        await scenario.GenerateAsync();
        var regenerated = await scenario.ReadAsync();
        Assert.All(regenerated.Lines, line => Assert.Equal("Grupo renombrado", line.Group));
        var archived = Assert.Single(regenerated.Events, e => e.Approved);
        Assert.All(JsonSerializer.Deserialize<TeacherSettlementApprovalSnapshot>(archived.Snapshot!)!.Lines,
            line => Assert.Equal("Grupo sintético", line.Group));
        await scenario.CheckAuditAsync(id, payment.Id);
    }

    [Fact]
    public async Task TeacherAccessIsOffByDefaultAndOnlyShowsOwnApprovedSettlements()
    {
        await using var scenario = await Scenario.CreateAsync();
        await scenario.GenerateAsync();
        var own = await scenario.ReadAsync();
        var month = await scenario.Store.TeacherSettlementsAsync(scenario.Owner, scenario.Academy, scenario.First, default);
        var other = Assert.Single(month.Rows, row => row.Id != own.Summary.Id);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => scenario.Store.TeacherSettlementsAsync(
            scenario.TeacherActor, scenario.Academy, scenario.First, default));
        var settings = await scenario.Store.TeacherSettlementVisibilityAsync(scenario.Owner, scenario.Academy, default);
        Assert.False(settings.Allowed);
        Assert.True(await scenario.Store.ChangeTeacherSettlementVisibilityAsync(
            scenario.Owner, scenario.Academy, settings.Version, true, default));
        Assert.Empty((await scenario.Store.TeacherSettlementsAsync(scenario.TeacherActor, scenario.Academy, scenario.First, default)).Rows);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => scenario.Store.TeacherSettlementAsync(
            scenario.TeacherActor, scenario.Academy, own.Summary.Id, default));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => scenario.Store.ApproveTeacherSettlementAsync(
            scenario.TeacherActor, scenario.Academy, own.Summary.Id, own.Version, Guid.NewGuid(), default));
        await scenario.Store.ApproveTeacherSettlementAsync(
            scenario.Owner, scenario.Academy, own.Summary.Id, own.Version, Guid.NewGuid(), default);
        var foreign = await scenario.Store.TeacherSettlementAsync(scenario.Owner, scenario.Academy, other.Id, default);
        await scenario.Store.ApproveTeacherSettlementAsync(
            scenario.Owner, scenario.Academy, other.Id, foreign.Version, Guid.NewGuid(), default);
        var visible = await scenario.Store.TeacherSettlementsAsync(scenario.TeacherActor, scenario.Academy, scenario.First, default);
        Assert.Equal(own.Summary.Id, Assert.Single(visible.Rows).Id);
        Assert.Equal(2, (await scenario.Store.TeacherSettlementAsync(
            scenario.TeacherActor, scenario.Academy, own.Summary.Id, default)).Lines.Length);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => scenario.Store.TeacherSettlementAsync(
            scenario.TeacherActor, scenario.Academy, other.Id, default));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => scenario.Store.TeacherSettlementAsync(
            scenario.ForeignOwner, scenario.ForeignAcademy, own.Summary.Id, default));
        settings = await scenario.Store.TeacherSettlementVisibilityAsync(scenario.Owner, scenario.Academy, default);
        await scenario.Store.ChangeTeacherSettlementVisibilityAsync(scenario.Owner, scenario.Academy, settings.Version, false, default);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => scenario.Store.TeacherSettlementAsync(
            scenario.TeacherActor, scenario.Academy, own.Summary.Id, default));
    }

    [Fact]
    public async Task MissingRateKeepsTheDraftOpenUntilItIsRefreshedWithTheEffectiveRate()
    {
        await using var scenario = await Scenario.CreateAsync(includeSecondRate: false);
        await scenario.GenerateAsync();
        var draft = await scenario.ReadAsync();
        Assert.Null(draft.Summary.Total);
        Assert.Equal(TeacherSettlementIssue.MissingRate, Assert.Single(draft.Lines, line => line.Date == scenario.Second).Issue);
        await Assert.ThrowsAsync<TeacherSettlementException>(() => scenario.Store.ApproveTeacherSettlementAsync(
            scenario.Owner, scenario.Academy, draft.Summary.Id, draft.Version, Guid.NewGuid(), default));
        await scenario.Store.AddTeacherRateAsync(scenario.Owner, scenario.Academy, scenario.TeacherId, 20.2502m, scenario.Second, null, default);
        await scenario.GenerateAsync();
        var ready = await scenario.ReadAsync();
        Assert.Equal(17.76m, ready.Summary.Total);
        Assert.NotEqual(draft.Version, ready.Version);
    }

    private sealed class Scenario : IAsyncDisposable
    {
        private readonly PostgresFixture postgres = new();
        private ServiceProvider services = null!;
        private DirectoryDb directory = null!;
        public AcademyStore Store { get; private set; } = null!;
        public Guid Academy { get; private set; }
        public Guid ForeignAcademy { get; private set; }
        public string Owner { get; private set; } = "";
        public string ForeignOwner { get; private set; } = "";
        public string TeacherActor { get; private set; } = "";
        public Guid TeacherId { get; private set; }
        public DateOnly First { get; private set; }
        public DateOnly Second => First.AddDays(1);

        public static async Task<Scenario> CreateAsync(bool includeSecondRate = true, int monthOffset = -1)
        {
            var scenario = new Scenario();
            try { await scenario.InitializeAsync(includeSecondRate, monthOffset); return scenario; }
            catch { await scenario.DisposeAsync(); throw; }
        }

        private async Task InitializeAsync(bool includeSecondRate, int monthOffset)
        {
            await postgres.StartAsync();
            var collection = new ServiceCollection();
            collection.AddLogging();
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
            const string address = "settlement-owner@example.invalid";
            const string otherAddress = "settlement-foreign@example.invalid";
            await provision.BootstrapAsync("settlement", "Academia sintética", address, password, default);
            await provision.BootstrapAsync("settlement-foreign", "Otra academia", otherAddress, password, default);
            var organization = await directory.Organizations.SingleAsync(o => o.Slug == "settlement");
            Academy = organization.Id;
            ForeignAcademy = await directory.Organizations.Where(o => o.Slug == "settlement-foreign").Select(o => o.Id).SingleAsync();
            Owner = (await directory.Users.SingleAsync(u => u.Email == address)).Id;
            ForeignOwner = (await directory.Users.SingleAsync(u => u.Email == otherAddress)).Id;
            var today = TimeZoneInfo.ConvertTimeBySystemTimeZoneId(DateTime.UtcNow, organization.TimeZone);
            First = new DateOnly(today.Year, today.Month, 1).AddMonths(monthOffset).AddDays(2);
            const string teacherEmail = "settlement-teacher@example.invalid";
            TeacherId = await Store.CreateTeacherAsync(Owner, Academy, "Docente principal", "", "", true,
                teacherEmail, new TeacherRateRow(15.25m, First, includeSecondRate ? null : Second), default);
            var other = await Store.CreateTeacherAsync(Owner, Academy, "Otro docente", "", "", true, "",
                new TeacherRateRow(12m, First, null), default);
            TeacherActor = (await directory.Users.SingleAsync(u => u.Email == teacherEmail)).Id;
            if (includeSecondRate) await Store.AddTeacherRateAsync(Owner, Academy, TeacherId, 20.2502m, Second, null, default);
            var service = await Store.AddServiceAsync(Owner, Academy, "Servicio sintético", "", default);
            var group = await Store.AddGroupAsync(Owner, Academy, "Grupo sintético", service, [], [], default);
            await AddSession(TeacherId, First, 12);
            await AddSession(TeacherId, Second, 12);
            await AddSession(other, First, 14);

            Task<Guid> AddSession(Guid teacherId, DateOnly day, int hour) => Store.AddScheduleAsync(Owner, Academy,
                new ScheduleInput(group, teacherId, null, day.DayOfWeek, new(hour, 0), new(hour, 30), 4, day, day.AddDays(1)), default);
        }

        public async Task SeedLegacyApprovalAsync(Guid settlement)
        {
            await using var data = AcademyStore.ForTenant(directory, Academy);
            await data.Set<TeacherSettlement>().Where(s => s.Id == settlement).ExecuteUpdateAsync(setters => setters
                .SetProperty(s => s.ApprovedAt, DateTimeOffset.UtcNow).SetProperty(s => s.ApprovedBy, Owner));
        }

        public async Task SimulateCalendarChangeAsync()
        {
            await using var data = AcademyStore.ForTenant(directory, Academy);
            data.Add(new CalendarException { AcademyId = Academy, StartDate = First, EndDate = First.AddDays(1),
                Type = CalendarExceptionType.Holiday, Reason = "Cierre sintético previo" });
            await data.SaveChangesAsync();
        }

        public async Task CheckScheduleChangeIsBlockedAsync(Guid session)
        {
            await using var data = AcademyStore.ForTenant(directory, Academy);
            var scheduleId = await data.Set<ClassSession>().Where(s => s.Id == session).Select(s => s.ClassScheduleId).SingleAsync();
            var schedules = await Store.SchedulesAsync(Owner, Academy, default);
            var row = Assert.Single(schedules.Schedules, s => s.Id == scheduleId);
            var other = Assert.Single(schedules.Teachers, t => t.Id != TeacherId);
            await Assert.ThrowsAsync<TeacherSettlementException>(() => Store.ChangeScheduleAsync(Owner, Academy, row.Id, row.Version,
                new ScheduleInput(row.GroupId, other.Id, null, row.Day, row.Start, row.End.AddHours(1), row.Capacity, row.From, row.To), default));
        }

        public async Task SimulateScheduleChangeAsync(Guid session)
        {
            await using var data = AcademyStore.ForTenant(directory, Academy);
            var schedule = await data.Set<ClassSession>().Where(s => s.Id == session).Select(s => s.ClassScheduleId).SingleAsync();
            var otherTeacher = await data.Set<Teacher>().Where(t => t.Id != TeacherId).Select(t => t.Id).SingleAsync();
            await data.Set<ClassSchedule>().Where(s => s.Id == schedule).ExecuteUpdateAsync(setters => setters
                .SetProperty(s => s.TeacherId, otherTeacher).SetProperty(s => s.EndTime, new TimeOnly(13, 30)));
        }

        public Task<int> GenerateAsync() => Store.GenerateTeacherSettlementDraftsAsync(Owner, Academy, First, default);

        public async Task<TeacherSettlementDetail> ReadAsync()
        {
            var month = await Store.TeacherSettlementsAsync(Owner, Academy, First, default);
            var row = Assert.Single(month.Rows, r => r.Teacher == "Docente principal");
            return await Store.TeacherSettlementAsync(Owner, Academy, row.Id, default);
        }

        public async Task CheckAuditAsync(Guid settlementId, Guid paymentId)
        {
            await using var data = AcademyStore.ForTenant(directory, Academy);
            Assert.Equal(1, await data.Audit.CountAsync(x => x.Action == "settlement.approved" && x.SubjectId == settlementId.ToString()));
            Assert.Equal(1, await data.Audit.CountAsync(x => x.Action == "settlement.approval_revoked" && x.SubjectId == settlementId.ToString()));
            Assert.Equal(1, await data.Audit.CountAsync(x => x.Action == "settlement.payment_recorded" && x.SubjectId == paymentId.ToString()));
            Assert.Equal(1, await data.Audit.CountAsync(x => x.Action == "settlement.payment_voided" && x.SubjectId == paymentId.ToString()));
            Assert.False(await data.Set<Payment>().AnyAsync());
        }

        public async ValueTask DisposeAsync()
        {
            if (services is not null) await services.DisposeAsync();
            await postgres.DisposeAsync();
        }
    }
}
