using Academy.Domain.Academic;
using Academy.Domain.Billing;
using Academy.Domain.Students;
using Academy.Infrastructure.Persistence;
using Academy.Testing;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Academy.IntegrationTests;

public sealed class OwnerDashboardTests
{
    [Fact]
    public async Task ReconcilesAccrualAndCashWhenAnOlderChargeAndCostsArePaidTheFollowingMonth()
    {
        await using var scenario = await Scenario.CreateAsync();
        var month = scenario.Month;
        var payDate = month.AddMonths(1).AddDays(2);
        var student = new Student(scenario.Academy, "Lucía", "Sintética", month);
        var debtor = new Student(scenario.Academy, "Otro", "Alumno", month);
        var paidCharge = scenario.Charge(student, month, 100m, out var paidAdjustment);
        var unpaidCharge = scenario.Charge(debtor, month, 30m, out var unpaidAdjustment);
        await using (var data = scenario.Data())
        {
            data.AddRange(student, debtor, paidCharge, paidAdjustment, unpaidCharge, unpaidAdjustment);
            await data.SaveChangesAsync();
        }

        await scenario.Store.RecordFullPaymentAsync(scenario.Owner, scenario.Academy, paidCharge.Id, Guid.NewGuid(),
            PaymentMethod.BankTransfer, payDate, 100m, default);
        var category = await scenario.Store.SaveExpenseCategoryAsync(scenario.Owner, scenario.Academy, null, null, "Material", true, default);
        var expense = await scenario.Store.AddExpenseAsync(scenario.Owner, scenario.Academy, Guid.NewGuid(), category,
            "Material", 20m, month.AddDays(1), default);
        await scenario.Store.RegisterExpensePaymentAsync(scenario.Owner, scenario.Academy, expense, Guid.NewGuid(),
            20m, payDate, PaymentMethod.Cash, default);
        await scenario.AddSessionAsync(month.AddDays(3));
        await scenario.Store.GenerateTeacherSettlementDraftsAsync(scenario.Owner, scenario.Academy, month, default);
        var settlement = Assert.Single((await scenario.Store.TeacherSettlementsAsync(scenario.Owner, scenario.Academy, month, default)).Rows);
        var details = await scenario.Store.TeacherSettlementAsync(scenario.Owner, scenario.Academy, settlement.Id, default);
        await scenario.Store.ApproveTeacherSettlementAsync(scenario.Owner, scenario.Academy, settlement.Id, details.Version, Guid.NewGuid(), default);
        await scenario.Store.RecordTeacherPaymentAsync(scenario.Owner, scenario.Academy, settlement.Id, Guid.NewGuid(),
            PaymentMethod.BankTransfer, payDate, 40m, default);

        var accrual = await scenario.ReadAsync(month);
        var totals = Assert.Single(accrual.Finance.Currencies);
        Assert.Equal(130m, totals.IssuedCharges);
        Assert.Equal(100m, totals.AppliedReceipts);
        Assert.Equal(30m, totals.Outstanding);
        Assert.Equal(1, accrual.Finance.Debtors);
        Assert.Equal(20m, totals.GeneralExpenses);
        Assert.Equal(40m, totals.ApprovedTeacherCost);
        Assert.Equal(70m, totals.RecordedOperatingResult);
        Assert.Equal(0m, totals.CashFlow);

        var cashMonth = payDate.AddDays(1 - payDate.Day);
        var cash = Assert.Single((await scenario.ReadAsync(cashMonth)).Finance.Currencies);
        Assert.Equal(0m, cash.IssuedCharges);
        Assert.Equal(0m, cash.RecordedOperatingResult);
        Assert.Equal(100m, cash.Receipts);
        Assert.Equal(20m, cash.GeneralPayments);
        Assert.Equal(40m, cash.TeacherPayments);
        Assert.Equal(40m, cash.CashFlow);
        var receipts = await scenario.Store.CashReceiptsAsync(scenario.Owner, scenario.Academy, cashMonth, cashMonth.AddMonths(1).AddDays(-1), default);
        var expenseRead = await scenario.Store.ExpensesAsync(scenario.Owner, scenario.Academy, payDate, payDate, null, ExpenseDateBasis.Payment, default);
        Assert.Equal(receipts.Receipts.Sum(p => p.Amount), cash.Receipts);
        Assert.Equal(Assert.Single(expenseRead.Totals).Paid, cash.GeneralPayments);

        var payment = Assert.Single(receipts.Receipts);
        await scenario.Store.ReversePaymentAsync(scenario.Owner, scenario.Academy, paidCharge.Id, payment.Id,
            Guid.NewGuid(), "Registro incorrecto", default);
        var revised = Assert.Single((await scenario.ReadAsync(month)).Finance.Currencies);
        Assert.Equal(130m, revised.Outstanding);
        Assert.Equal(70m, revised.RecordedOperatingResult);
        Assert.Equal(-60m, Assert.Single((await scenario.ReadAsync(cashMonth)).Finance.Currencies).CashFlow);
    }

    [Fact]
    public async Task CountsEnrolledStudentsOnceAndUsesLatestAttendanceAndValidSessionCapacity()
    {
        await using var scenario = await Scenario.CreateAsync();
        var month = scenario.Month;
        var end = month.AddMonths(1).AddDays(-1);
        var regular = await scenario.AddSessionAsync(month.AddDays(3), 6);
        var untouched = await scenario.AddSessionAsync(month.AddDays(4), 2);
        var cancelled = await scenario.AddSessionAsync(month.AddDays(5), 10, ClassSessionStatus.Cancelled);
        var closed = await scenario.AddSessionAsync(month.AddDays(6), 10);
        var future = await scenario.AddSessionAsync(scenario.Today, 4, startsAt: DateTime.UtcNow.AddHours(1));
        var secondGroup = await scenario.Store.AddGroupAsync(scenario.Owner, scenario.Academy, "Segundo grupo", scenario.Service, [], [], default);
        var releasedParticipantId = Guid.Empty;

        await using (var data = scenario.Data())
        {
            var present = new Student(scenario.Academy, "Con varias", "Matrículas", month);
            var absent = new Student(scenario.Academy, "Baja", "Histórica", month.AddDays(-1));
            absent.EndOn(month.AddDays(10));
            var excused = new Student(scenario.Academy, "Con", "Justificación", month.AddDays(-3));
            var unrecorded = new Student(scenario.Academy, "Sin", "Registro", month.AddDays(-2));
            var released = new Student(scenario.Academy, "Con aviso", "Previo", month.AddDays(-1));
            var recovery = new Student(scenario.Academy, "En", "Recuperación", month.AddDays(-1));
            var noEnrollment = new Student(scenario.Academy, "Sin", "Matrícula", month.AddDays(3));
            data.AddRange(present, absent, excused, unrecorded, released, recovery, noEnrollment);

            Add(present, regular, AttendanceStatus.Absent, AttendanceStatus.Present);
            Add(absent, regular, AttendanceStatus.Absent, enrollmentEnd: month.AddDays(10));
            Add(excused, regular, AttendanceStatus.Excused);
            Add(released, regular, released: true);
            Add(recovery, regular, AttendanceStatus.Present, recovery: true);
            Add(unrecorded, untouched);
            Add(present, cancelled, AttendanceStatus.Present);
            Add(present, closed, AttendanceStatus.Present);
            Add(present, future, AttendanceStatus.Present);
            data.Add(new Enrollment { AcademyId = scenario.Academy, ClassGroupId = secondGroup, StudentId = present.Id, StartDate = month });
            data.Add(new CalendarException { AcademyId = scenario.Academy, Type = CalendarExceptionType.Holiday,
                StartDate = closed.OriginDate, EndDate = closed.OriginDate.AddDays(1), Reason = "Cierre sintético" });
            await data.SaveChangesAsync();

            void Add(Student student, ClassSession session, AttendanceStatus? mark = null, AttendanceStatus? revision = null,
                bool released = false, bool recovery = false, DateOnly? enrollmentEnd = null)
            {
                Guid? enrollmentId = null;
                if (!recovery)
                {
                    var existing = data.ChangeTracker.Entries<Enrollment>().Select(e => e.Entity)
                        .SingleOrDefault(e => e.StudentId == student.Id && e.ClassGroupId == session.ClassGroupId);
                    if (existing is null)
                    {
                        existing = new Enrollment { AcademyId = scenario.Academy, ClassGroupId = session.ClassGroupId,
                            StudentId = student.Id, StartDate = month, EndDate = enrollmentEnd };
                        data.Add(existing);
                    }
                    enrollmentId = existing.Id;
                }
                var participant = scenario.Participant(session, student, enrollmentId, released);
                data.Add(participant);
                if (released) releasedParticipantId = participant.Id;
                if (mark is AttendanceStatus initial) data.Add(scenario.Mark(participant, initial, 1));
                if (revision is AttendanceStatus corrected) data.Add(scenario.Mark(participant, corrected, 2));
            }
        }

        var history = await scenario.ReadAsync(month);
        Assert.Equal(end, history.Reference);
        Assert.Equal(4, history.Activity.ActiveStudents);
        Assert.Equal(2, history.Activity.Admissions);
        Assert.Equal(1, history.Activity.Departures);
        Assert.Equal(2, history.Activity.ScheduledSessions);
        Assert.Equal(1, history.Activity.CancelledSessions);
        Assert.Equal(5, history.Activity.AssignedSeats);
        Assert.Equal(8, history.Activity.Capacity);
        Assert.Equal(2, history.Activity.Present);
        Assert.Equal(1, history.Activity.Absent);
        Assert.Equal(1, history.Activity.Excused);
        Assert.Equal(1, history.Activity.Unrecorded);
        Assert.Equal(1, history.Activity.SessionsWithoutRegister);
        Assert.Equal(50m, history.Activity.AttendanceRate);
        Assert.Equal(80m, history.Activity.RegistrationCoverage);
        Assert.Equal(62.5m, history.Activity.OccupancyRate);

        await using (var data = scenario.Data())
        {
            var releasedParticipant = await data.Set<SessionParticipant>().SingleAsync(p => p.Id == releasedParticipantId);
            data.Add(scenario.Mark(releasedParticipant, AttendanceStatus.Present, 1));
            await data.SaveChangesAsync();
        }
        var corrected = (await scenario.ReadAsync(month)).Activity;
        Assert.Equal(60m, corrected.AttendanceRate);
        Assert.Equal(5m * 100m / 6m, corrected.RegistrationCoverage);
        Assert.Equal(62.5m, corrected.OccupancyRate);
        var stats = await scenario.Store.AcademyStatisticsAsync(scenario.Owner, scenario.Academy, month, month, default);
        Assert.Equal(corrected, Assert.Single(stats.Months).Activity);

        var current = await scenario.ReadAsync(scenario.Today);
        Assert.Equal(scenario.Today, current.Reference);
        Assert.Equal(1, current.Activity.AssignedSeats);
        Assert.Equal(0, current.Activity.AttendanceRecorded);
        Assert.Null(current.Activity.AttendanceRate);
        Assert.Null(current.Activity.RegistrationCoverage);
        Assert.Contains(current.Upcoming, row => row.Id == future.Id);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            scenario.Store.OwnerDashboardAsync(scenario.TeacherActor, scenario.Academy, month, default));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            scenario.Store.OwnerDashboardAsync(scenario.Owner, scenario.ForeignAcademy, month, default));
        var isolated = await scenario.Store.OwnerDashboardAsync(scenario.ForeignOwner, scenario.ForeignAcademy, month, default);
        Assert.Equal(0, isolated.Activity.ActiveStudents);
        Assert.Null(isolated.Activity.OccupancyRate);
        Assert.Empty(isolated.Upcoming);
        Assert.Equal(0m, Assert.Single(isolated.Finance.Currencies).IssuedCharges);
    }

    [Fact]
    public async Task HistoricalRecoveryBacklogKeepsOneStatusPerRightAcrossLaterReprogramming()
    {
        await using var scenario = await Scenario.CreateAsync();
        var month = scenario.Month;
        var next = month.AddMonths(1);
        var origin = await scenario.AddSessionAsync(month);
        var destination = await scenario.AddSessionAsync(month.AddDays(8));
        var reprogrammed = await scenario.AddSessionAsync(next.AddDays(8));
        await using (var data = scenario.Data())
        {
            var profile = await data.Profiles.SingleAsync();
            AddRight("Disponible");
            var reserved = AddRight("Reprogramado");
            var review = AddRight("En revisión");
            var completed = AddRight("Completado");
            var late = AddRight("Confirmación posterior");
            var revoked = AddRight("Revocado", revoked: true);
            var denied = AddRight("Denegado");
            var withdrawn = AddRight("Anulado", revoked: true);
            var withdrawnReserved = AddRight("Reserva anulada", revoked: true);
            foreach (var right in new[] { withdrawn, withdrawnReserved })
            {
                right.Credit.WithdrawnAt = Utc(next.AddDays(3));
                right.Credit.WithdrawalReason = "No procede";
                Log(right.Credit.Id, "recovery.credit_withdrawn", right.Credit.WithdrawnAt.Value);
            }
            var atNewLocalMonth = new DateTimeOffset(next.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc)).AddMinutes(-30);
            AddRight("Concesión del mes siguiente", grantedAt: atNewLocalMonth);

            var oldBooking = Book(reserved, destination, month.AddDays(3), RecoveryBookingStatus.Cancelled);
            Log(oldBooking.Id, "recovery.reprogrammed", Utc(next.AddDays(1)));
            var laterBooking = Book(reserved, reprogrammed, next.AddDays(1), RecoveryBookingStatus.Completed);
            Log(laterBooking.Id, "recovery.completed", Utc(next.AddDays(8)));
            var missing = Book(review, destination, month.AddDays(3), RecoveryBookingStatus.ReleasedAfterReview);
            Log(missing.Id, "recovery.missed", Utc(month.AddDays(8)));
            Log(missing.Id, "recovery.reopened_after_review", Utc(next.AddDays(2)));
            var consumed = Book(completed, destination, month.AddDays(3), RecoveryBookingStatus.Completed);
            Log(consumed.Id, "recovery.completed", Utc(month.AddDays(8)));
            var lateBooking = Book(late, destination, month.AddDays(3), RecoveryBookingStatus.Completed);
            Log(lateBooking.Id, "recovery.completed", Utc(next.AddDays(4)));
            Log(revoked.Credit.Id, "recovery.credit_revoked_after_attendance_change", Utc(month.AddDays(5)));
            var rejected = Book(denied, destination, month.AddDays(3), RecoveryBookingStatus.DeniedAfterReview);
            Log(rejected.Id, "recovery.missed", Utc(month.AddDays(8)));
            Log(rejected.Id, "recovery.denied_after_review", Utc(month.AddDays(9)));
            var withdrawnBooking = Book(withdrawnReserved, destination, month.AddDays(3), RecoveryBookingStatus.Cancelled);
            Log(withdrawnBooking.Id, "recovery.cancelled_after_withdrawal", Utc(next.AddDays(3)));
            await data.SaveChangesAsync();

            (Student Student, RecoveryCredit Credit) AddRight(string name, bool revoked = false, DateTimeOffset? grantedAt = null)
            {
                var student = new Student(scenario.Academy, name, "Sintético", month);
                var enrollment = new Enrollment { AcademyId = scenario.Academy, ClassGroupId = origin.ClassGroupId,
                    StudentId = student.Id, StartDate = month };
                var participant = scenario.Participant(origin, student, enrollment.Id);
                var credit = new RecoveryCredit { AcademyId = scenario.Academy, OriginParticipantId = participant.Id, Minutes = 60,
                    GrantedBy = scenario.Owner, GrantedAt = grantedAt ?? Utc(month.AddDays(1)), IsRevoked = revoked };
                data.AddRange(student, enrollment, participant, credit);
                Log(credit.Id, "recovery.credit_granted_manually", credit.GrantedAt);
                return (student, credit);
            }

            RecoveryBooking Book((Student Student, RecoveryCredit Credit) right, ClassSession target, DateOnly date, RecoveryBookingStatus status)
            {
                var participant = scenario.Participant(target, right.Student, null);
                participant.IsActive = status != RecoveryBookingStatus.Cancelled;
                data.Add(participant);
                var booking = new RecoveryBooking { AcademyId = scenario.Academy, CreditId = right.Credit.Id,
                    TargetParticipantId = participant.Id, OperationId = Guid.NewGuid(), BookedBy = scenario.Owner, Minutes = 60,
                    BookedAt = Utc(date), Status = status, DenialReason = status == RecoveryBookingStatus.DeniedAfterReview ? "Prueba" : null };
                data.Add(booking);
                Log(booking.Id, "recovery.reserved", booking.BookedAt);
                return booking;
            }

            void Log(Guid id, string action, DateTimeOffset date) => data.Audit.Add(new AuditEntry
            {
                AcademyId = scenario.Academy, ProfileId = profile.Id, SubjectId = id.ToString(),
                ActorId = scenario.Owner, Action = action, OccurredAt = date
            });
        }

        Assert.Equal(new DashboardRecoveries(2, 3, 1, 1), (await scenario.ReadAsync(month)).Recoveries);
        Assert.Equal(new DashboardRecoveries(3, 0, 0, 2), (await scenario.ReadAsync(next)).Recoveries);
        Assert.Equal(new DashboardRecoveries(3, 0, 0, 0), (await scenario.ReadAsync(scenario.Today)).Recoveries);
        var stats = await scenario.Store.AcademyStatisticsAsync(scenario.Owner, scenario.Academy, month, next, default);
        Assert.Equal(new[] { new DashboardRecoveries(2, 3, 1, 1), new DashboardRecoveries(3, 0, 0, 2) },
            stats.Months.Select(m => m.Recoveries));
    }

    [Fact]
    public async Task StatisticsReconcileIssuedLinesApprovedCostsAndPaymentsAcrossMonths()
    {
        await using var scenario = await Scenario.CreateAsync();
        var month = scenario.Month;
        var next = month.AddMonths(1);
        var empty = month.AddMonths(-1);
        var secondService = await scenario.Store.AddServiceAsync(scenario.Owner, scenario.Academy, "Segundo servicio", "", default);
        var secondGroup = await scenario.Store.AddGroupAsync(scenario.Owner, scenario.Academy, "Segundo grupo", scenario.Service, [], [], default);
        var thirdGroup = await scenario.Store.AddGroupAsync(scenario.Owner, scenario.Academy, "Tercer grupo", secondService, [], [], default);
        var firstSession = await scenario.AddSessionAsync(month.AddDays(2));
        var secondSession = await scenario.AddSessionAsync(month.AddDays(3), group: secondGroup);
        var thirdSession = await scenario.AddSessionAsync(month.AddDays(4), group: thirdGroup, service: secondService);
        var student = new Student(scenario.Academy, "Alumno", "Sintético", month);
        var charge = scenario.Charge(student, month, 10m, out var adjustment);
        await using (var data = scenario.Data())
        {
            data.AddRange(student, charge, adjustment);
            foreach (var (session, amount) in new[] { (firstSession, 80m), (secondSession, 20m), (thirdSession, 50m) })
            {
                var enrollment = new Enrollment { AcademyId = scenario.Academy, ClassGroupId = session.ClassGroupId,
                    StudentId = student.Id, StartDate = month };
                data.Add(enrollment);
                data.Add(new ChargeLine { AcademyId = scenario.Academy, MonthlyChargeId = charge.Id,
                    ClassGroupId = session.ClassGroupId, TeachingServiceId = session.TeachingServiceId, EnrollmentId = enrollment.Id,
                    ClassSessionId = session.Id, SessionDate = session.OriginDate, BillableMinutes = 60,
                    HourlyRate = amount, Amount = amount, Description = "Cuota sintética" });
            }
            await data.SaveChangesAsync();
        }

        await scenario.Store.GenerateTeacherSettlementDraftsAsync(scenario.Owner, scenario.Academy, month, default);
        var settlement = Assert.Single((await scenario.Store.TeacherSettlementsAsync(scenario.Owner, scenario.Academy, month, default)).Rows);
        var details = await scenario.Store.TeacherSettlementAsync(scenario.Owner, scenario.Academy, settlement.Id, default);
        await scenario.Store.AdjustTeacherSettlementAsync(scenario.Owner, scenario.Academy, settlement.Id, details.Version,
            Guid.NewGuid(), 5m, "Ajuste sin grupo", default);
        details = await scenario.Store.TeacherSettlementAsync(scenario.Owner, scenario.Academy, settlement.Id, default);
        await scenario.Store.ApproveTeacherSettlementAsync(scenario.Owner, scenario.Academy, settlement.Id, details.Version, Guid.NewGuid(), default);
        var payDate = next.AddDays(1);
        await scenario.Store.RecordTeacherPaymentAsync(scenario.Owner, scenario.Academy, settlement.Id, Guid.NewGuid(),
            PaymentMethod.BankTransfer, payDate, 125m, default);
        var category = await scenario.Store.SaveExpenseCategoryAsync(scenario.Owner, scenario.Academy, null, null, "Generales", true, default);
        var expense = await scenario.Store.AddExpenseAsync(scenario.Owner, scenario.Academy, Guid.NewGuid(), category, "Alquiler", 30m, month, default);
        await scenario.Store.RegisterExpensePaymentAsync(scenario.Owner, scenario.Academy, expense, Guid.NewGuid(), 30m,
            payDate, PaymentMethod.BankTransfer, default);
        await scenario.Store.RecordFullPaymentAsync(scenario.Owner, scenario.Academy, charge.Id, Guid.NewGuid(),
            PaymentMethod.BankTransfer, payDate, 160m, default);

        // Recover attribution for existing lines, then simulate a subsequent change of the session's service.
        await using (var schema = scenario.Data())
        {
            await schema.GetService<IMigrator>().MigrateAsync("20261206170147_Expenses");
            await schema.Database.MigrateAsync();
            Assert.Equal(scenario.Service, await schema.Set<ChargeLine>().Where(l => l.ClassSessionId == firstSession.Id)
                .Select(l => l.TeachingServiceId).SingleAsync());
            await schema.Set<ClassSession>().Where(s => s.Id == firstSession.Id)
                .ExecuteUpdateAsync(setters => setters.SetProperty(s => s.TeachingServiceId, secondService));
        }

        var statistics = await scenario.Store.AcademyStatisticsAsync(scenario.Owner, scenario.Academy, empty, next, default);
        Assert.Equal(new[] { empty, month, next }, statistics.Months.Select(m => m.Month));
        Assert.Null(statistics.Months[0].Activity.OccupancyRate);
        Assert.Equal(0m, Assert.Single(statistics.Months[0].Finance).IssuedCharges);
        Assert.Equal((await scenario.ReadAsync(month)).Finance.Currencies, statistics.Months[1].Finance);
        Assert.Equal((await scenario.ReadAsync(next)).Finance.Currencies, statistics.Months[2].Finance);
        Assert.Equal(5m, Assert.Single(statistics.Months[1].Finance).RecordedOperatingResult);
        Assert.Equal(0m, Assert.Single(statistics.Months[1].Finance).CashFlow);
        Assert.Equal(5m, Assert.Single(statistics.Months[2].Finance).CashFlow);
        Assert.Equal(40m, Assert.Single(statistics.Groups, g => g.Id == scenario.Group).Margin);
        Assert.Equal(-20m, Assert.Single(statistics.Groups, g => g.Id == secondGroup).Margin);
        Assert.Equal(10m, Assert.Single(statistics.Groups, g => g.Id == thirdGroup).Margin);
        Assert.Equal(20m, Assert.Single(statistics.Services, g => g.Id == scenario.Service).Margin);
        Assert.Equal(10m, Assert.Single(statistics.Services, g => g.Id == secondService).Margin);
        Assert.Equal(statistics.Groups.Sum(g => g.Margin), statistics.Services.Sum(s => s.Margin));
        var otherAmounts = Assert.Single(statistics.Reconciliation);
        Assert.Equal(10m, otherAmounts.ChargeAdjustments);
        Assert.Equal(5m, otherAmounts.TeacherAdjustments);
        Assert.Equal(30m, otherAmounts.GeneralExpenses);
        var teacher = Assert.Single(statistics.TeacherCosts);
        Assert.Equal(125m, teacher.ApprovedCost);
        Assert.Equal(125m, teacher.Paid);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            scenario.Store.AcademyStatisticsAsync(scenario.TeacherActor, scenario.Academy, month, month, default));
        var isolated = await scenario.Store.AcademyStatisticsAsync(scenario.ForeignOwner, scenario.ForeignAcademy, month, next, default);
        Assert.Empty(isolated.Groups);
        Assert.Empty(isolated.Services);
        Assert.Empty(isolated.TeacherCosts);
        Assert.All(isolated.Months, m => Assert.Equal(0m, Assert.Single(m.Finance).Receipts));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            scenario.Store.AcademyStatisticsAsync(scenario.Owner, scenario.Academy, next, month, default));
    }

    private static DateTimeOffset Utc(DateOnly date) => new(date.ToDateTime(new TimeOnly(12, 0), DateTimeKind.Utc));

    internal sealed class Scenario : IAsyncDisposable
    {
        private readonly PostgresFixture postgres = new();
        private ServiceProvider services = null!;
        private DirectoryDb directory = null!;
        public AcademyStore Store { get; private set; } = null!;
        public Guid Academy { get; private set; }
        public Guid ForeignAcademy { get; private set; }
        public Guid Service { get; private set; }
        public Guid Teacher { get; private set; }
        public Guid Group { get; private set; }
        public string Owner { get; private set; } = "";
        public string TeacherActor { get; private set; } = "";
        public string ForeignOwner { get; private set; } = "";
        public DateOnly Today { get; private set; }
        public DateOnly Month => new DateOnly(Today.Year, Today.Month, 1).AddMonths(-2);

        public static async Task<Scenario> CreateAsync()
        {
            var scenario = new Scenario();
            try { await scenario.InitializeAsync(); return scenario; }
            catch { await scenario.DisposeAsync(); throw; }
        }

        private async Task InitializeAsync()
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
            const string address = "dashboard-owner@example.invalid";
            const string other = "dashboard-other@example.invalid";
            const string teacher = "dashboard-teacher@example.invalid";
            await provision.BootstrapAsync("dashboard", "Academia sintética", address, password, default);
            await provision.BootstrapAsync("dashboard-other", "Otra academia", other, password, default);
            var org = await directory.Organizations.SingleAsync(o => o.Slug == "dashboard");
            Academy = org.Id;
            ForeignAcademy = await directory.Organizations.Where(o => o.Slug == "dashboard-other").Select(o => o.Id).SingleAsync();
            Owner = (await directory.Users.SingleAsync(u => u.Email == address)).Id;
            ForeignOwner = (await directory.Users.SingleAsync(u => u.Email == other)).Id;
            Today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeBySystemTimeZoneId(DateTime.UtcNow, org.TimeZone));
            Teacher = await Store.CreateTeacherAsync(Owner, Academy, "Docente", "", "", true, teacher, new TeacherRateRow(40m, Month, null), default);
            TeacherActor = (await directory.Users.SingleAsync(u => u.Email == teacher)).Id;
            Service = await Store.AddServiceAsync(Owner, Academy, "Servicio sintético", "", default);
            Group = await Store.AddGroupAsync(Owner, Academy, "Grupo sintético", Service, [], [], default);
        }

        public AcademyStore StoreWithClock(TimeProvider clock) => new(
            services.GetRequiredService<IDbContextFactory<DirectoryDb>>(),
            services.GetRequiredService<IServiceScopeFactory>(), clock);

        public BusinessDb Data() => AcademyStore.ForTenant(directory, Academy);
        public Task<OwnerDashboardView> ReadAsync(DateOnly month) => Store.OwnerDashboardAsync(Owner, Academy, month, default);

        public async Task<ClassSession> AddSessionAsync(DateOnly date, int capacity = 6,
            ClassSessionStatus status = ClassSessionStatus.Scheduled, DateTime? startsAt = null, Guid? group = null, Guid? service = null)
        {
            var slot = await Store.AddScheduleAsync(Owner, Academy,
                new ScheduleInput(group ?? Group, Teacher, null, date.DayOfWeek, new(12, 0), new(13, 0), capacity, date, date.AddDays(1)), default);
            await using var data = Data();
            var start = startsAt ?? Utc(date).UtcDateTime;
            var session = new ClassSession { AcademyId = Academy, ClassGroupId = group ?? Group, ClassScheduleId = slot,
                TeachingServiceId = service ?? Service, TeacherId = Teacher, OriginDate = date, StartsAt = start, EndsAt = start.AddHours(1),
                Capacity = capacity, Status = status, IsBillable = status == ClassSessionStatus.Scheduled,
                IsTeacherPayable = status == ClassSessionStatus.Scheduled ? true : null };
            data.Add(session);
            await data.SaveChangesAsync();
            return session;
        }

        public SessionParticipant Participant(ClassSession session, Student student, Guid? enrollment, bool released = false) =>
            new() { AcademyId = Academy, ClassGroupId = session.ClassGroupId, ClassSessionId = session.Id,
                StudentId = student.Id, EnrollmentId = enrollment, ReleasedForRecovery = released };

        public AttendanceMark Mark(SessionParticipant participant, AttendanceStatus status, int revision) =>
            new() { AcademyId = Academy, ParticipantId = participant.Id, Revision = revision, RecordedBy = Owner,
                RecordedAt = DateTimeOffset.UtcNow, Status = status };

        public MonthlyCharge Charge(Student student, DateOnly date, decimal amount, out ChargeAdjustment adjustment)
        {
            var charge = new MonthlyCharge { AcademyId = Academy, StudentId = student.Id, Year = date.Year, Month = date.Month,
                Status = MonthlyChargeStatus.Issued, IssueDate = date, DueDate = date.AddDays(10), IssuedAt = Utc(date) };
            adjustment = new ChargeAdjustment { AcademyId = Academy, MonthlyChargeId = charge.Id, OperationId = Guid.NewGuid(),
                Amount = amount, Reason = "Importe sintético", CreatedBy = Owner, CreatedAt = Utc(date) };
            return charge;
        }

        public async ValueTask DisposeAsync()
        {
            if (services is not null) await services.DisposeAsync();
            await postgres.DisposeAsync();
        }
    }
}
