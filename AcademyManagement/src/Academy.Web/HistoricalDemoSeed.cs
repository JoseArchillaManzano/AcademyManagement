using Academy.Domain.Academic;
using Academy.Domain.Billing;
using Academy.Infrastructure.Persistence;

namespace Academy.Web;

internal sealed class HistoricalDemoClock : TimeProvider
{
    private DateTimeOffset _utcNow = TimeProvider.System.GetUtcNow();

    public override DateTimeOffset GetUtcNow() => _utcNow;

    internal void MoveTo(DateOnly date, string zone, TimeOnly? time = null)
    {
        var local = date.ToDateTime(time ?? new TimeOnly(9, 0));
        _utcNow = new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(local, TimeZoneInfo.FindSystemTimeZoneById(zone)));
    }
}

internal static class HistoricalDemoSeed
{
    internal static async Task GenerateAsync(AcademyStore store, string owner, Guid academy, string zone,
        HistoricalDemoClock clock, DateOnly first, DateOnly current, DateOnly today, CancellationToken token)
    {
        var categories = new Dictionary<string, Guid>();
        foreach (var name in new[] { "Alquiler", "Electricidad", "Internet", "Limpieza", "Material escolar", "Mantenimiento" })
            categories.Add(name, await store.SaveExpenseCategoryAsync(owner, academy, null, null, name, true, token));

        foreach (var (name, amount) in new[] { ("Alquiler", 520m), ("Internet", 39m), ("Limpieza", 95m) })
            await store.AddRecurringExpenseAsync(owner, academy, Guid.NewGuid(), new(categories[name], name, amount, 1, first), token);

        var holidays = new HashSet<DateOnly>();
        for (var month = first; month < current; month = month.AddMonths(1))
        {
            if (month.Month is 7 or 8)
            {
                await store.AddCalendarClosureAsync(owner, academy, month.AddDays(7), month.AddDays(23),
                    CalendarExceptionType.Vacation, "Vacaciones de verano", token);
            }
            else if (month.Month is 4 or 12)
            {
                var holiday = month.AddDays(8);
                while (holiday.DayOfWeek != DayOfWeek.Monday) holiday = holiday.AddDays(1);
                await store.AddCalendarClosureAsync(owner, academy, holiday, holiday, CalendarExceptionType.Holiday, "Festivo del curso", token);
            }
        }

        var deferred = new List<Guid>();
        Guid? deferredExpense = null;
        var reservations = new Dictionary<Guid, bool>();
        var closedMonths = 0;
        var last = current.AddMonths(-1);
        for (var month = first; month <= current; month = month.AddMonths(1))
        {
            clock.MoveTo(month, zone);
            if (month > first)
            {
                var previous = month.AddMonths(-1);
                await store.GenerateTeacherSettlementDraftsAsync(owner, academy, previous, token);
                var settlements = await store.TeacherSettlementsAsync(owner, academy, previous, token);
                var index = 0;
                foreach (var row in settlements.Rows.OrderBy(x => x.Teacher))
                {
                    if (row.Total is not decimal total || (previous == last && index++ == 0)) continue;
                    var detail = await store.TeacherSettlementAsync(owner, academy, row.Id, token);
                    if (previous == first && row.Teacher.EndsWith("06") && total > 0)
                    {
                        await store.AdjustTeacherSettlementAsync(owner, academy, row.Id, detail.Version, Guid.NewGuid(),
                            -total, "Regularización docente de demostración", token);
                        detail = await store.TeacherSettlementAsync(owner, academy, row.Id, token);
                        total = 0;
                    }
                    await store.ApproveTeacherSettlementAsync(owner, academy, row.Id, detail.Version, Guid.NewGuid(), token);
                    if (total <= 0 || !row.Teacher.EndsWith("02") && !row.Teacher.EndsWith("04")) continue;
                    await store.RecordTeacherPaymentAsync(owner, academy, row.Id, Guid.NewGuid(), PaymentMethod.BankTransfer, month, total, token);
                    if (month == first.AddMonths(2) && row.Teacher.EndsWith("02"))
                    {
                        detail = await store.TeacherSettlementAsync(owner, academy, row.Id, token);
                        await store.VoidTeacherPaymentAsync(owner, academy, row.Id, detail.Payments.Single().Id,
                            Guid.NewGuid(), "Registro duplicado de demostración", token);
                    }
                }
                var period = await store.FinancialPeriodAsync(owner, academy, previous, token);
                if (previous < current.AddMonths(-2))
                {
                    if (period.Issues.BlocksClosing)
                        throw new InvalidOperationException($"Cierre histórico bloqueado en {previous:yyyy-MM}: {period.Issues}");
                    await store.CloseFinancialPeriodAsync(owner, academy, previous, period.Version, Guid.NewGuid(), "Cierre histórico de demostración", token);
                    closedMonths++;
                }
            }

            await store.GenerateSessionsAsync(owner, academy, month, token);
            await store.GenerateDueExpensesAsync(owner, academy, token);
            await store.GenerateMonthlyDraftsAsync(owner, academy, month, token);
            if (month == current)
            {
                var upcoming = current.AddMonths(1);
                await store.GenerateSessionsAsync(owner, academy, upcoming, token);
                await store.GenerateMonthlyDraftsAsync(owner, academy, upcoming, token);
                var enrollment = (await store.EnrollmentsAsync(owner, academy, token)).Enrollments
                    .First(x => x.Student.Contains("Demo 080") && x.To is null);
                await store.EndEnrollmentAsync(owner, academy, enrollment.Id, enrollment.Version, upcoming.AddDays(13), token);
                var undecided = (await store.SessionsAsync(owner, academy, current, token)).Sessions
                    .First(x => x.Status == ClassSessionStatus.Scheduled && !x.Started && x.Participants > 0);
                await store.CancelSessionAsync(owner, academy, await store.PreviewSessionCancellationAsync(owner, academy, undecided.Id, token),
                    "Pendiente de decisión docente", null, token);
                await store.GenerateTeacherSettlementDraftsAsync(owner, academy, current, token);
                break;
            }

            var billing = await store.PreviewBillingAsync(owner, academy, month, token);
            var drafts = billing.Drafts.Where(d => d.Ready).OrderBy(d => d.Student).ToArray();
            var issued = await store.IssueMonthlyDraftsAsync(owner, academy, month, month.AddDays(9),
                drafts.Select(d => new DraftForIssue(d.Id, d.Version)).ToArray(), token);
            if (issued.Issued != drafts.Length)
                throw new InvalidOperationException($"No se emitieron todas las cuotas de {month:yyyy-MM}.");

            var expenses = await store.ExpensesAsync(owner, academy, month, month.AddMonths(1).AddDays(-1), null, ExpenseDateBasis.Accrual, token);
            foreach (var rent in expenses.Rows.Where(x => x.CategoryId == categories["Alquiler"] && !x.IsPaid))
                await store.RegisterExpensePaymentAsync(owner, academy, rent.Id, Guid.NewGuid(), rent.Amount, month, PaymentMethod.BankTransfer, token);
            var materials = await store.AddExpenseAsync(owner, academy, Guid.NewGuid(), categories["Material escolar"],
                "Material del mes", 48m + 3m * month.Month, month, token);
            if (month == first)
                await store.CorrectExpenseAsync(owner, academy, materials, 0, Guid.NewGuid(),
                    new(categories["Material escolar"], "Material del mes corregido", 70m, month), "Importe rectificado", token);
            var maintenance = await store.AddExpenseAsync(owner, academy, Guid.NewGuid(), categories["Mantenimiento"],
                "Mantenimiento", month.Month is 7 or 8 ? 850m : 65m, month, token);
            if (month == first)
                await store.VoidExpenseAsync(owner, academy, maintenance, 0, Guid.NewGuid(), "Duplicado sintético", token);
            var electricity = await store.AddExpenseAsync(owner, academy, Guid.NewGuid(), categories["Electricidad"], "Electricidad del mes",
                month.Month is 7 or 8 ? 45m : 95m + 4m * month.Month, month, token);
            if (month == first) deferredExpense = electricity;
            if (month == first.AddMonths(1) && deferredExpense is Guid historicExpense)
                await store.RegisterExpensePaymentAsync(owner, academy, historicExpense, Guid.NewGuid(), 95m + 4m * first.Month,
                    month, PaymentMethod.BankTransfer, token);

            var sessions = (await store.SessionsAsync(owner, academy, month, token)).Sessions;
            foreach (var session in sessions.Where(x => x.Status == ClassSessionStatus.Cancelled && x.TeacherPayable == null))
                await store.DecideTeacherSessionPayAsync(owner, academy, session.Id, null, false, "Festivo de demostración", token);

            if (month == first.AddMonths(3))
            {
                var compensation = (await store.CancellationCompensationsAsync(owner, academy, null, token))
                    .Where(x => x.Kind == CancellationCorrectionKind.Compensation && x.Applications.Count == 0)
                    .OrderBy(x => x.Student).First(x => x.EligibleCharges.Any(charge => charge.Month == month));
                var laterCharge = compensation.EligibleCharges.First(x => x.Month == month);
                await store.ApplyCancellationCompensationAsync(owner, academy, compensation.Id, laterCharge.Id, Guid.NewGuid(), token);
            }

            var charges = (await store.PreviewBillingAsync(owner, academy, month, token)).Issued.OrderBy(x => x.Student).ToArray();
            var latePayments = new List<Guid>();
            for (var i = 0; i < charges.Length; i++)
            {
                var charge = charges[i];
                if (charge.Balance <= 0) continue;
                if (i % 5 == 4)
                {
                    if (i % 10 == 4) deferred.Add(charge.Id);
                    continue;
                }
                if (i % 11 == 3)
                {
                    latePayments.Add(charge.Id);
                    continue;
                }
                await store.RecordFullPaymentAsync(owner, academy, charge.Id, Guid.NewGuid(), (PaymentMethod)(i % 3), month, charge.Balance, token);
                if (month == first && i == 2)
                {
                    var history = await store.ChargePaymentsAsync(owner, academy, charge.Id, token);
                    await store.ReversePaymentAsync(owner, academy, charge.Id, history.Payments.Single().Id, Guid.NewGuid(),
                        "Cobro erróneo de demostración", token);
                }
            }
            if (month == first.AddMonths(1))
            {
                var earlier = (await store.PreviewBillingAsync(owner, academy, first, token)).Issued;
                foreach (var charge in earlier.Where(x => deferred.Contains(x.Id) && x.Balance > 0).Take(4))
                    await store.RecordFullPaymentAsync(owner, academy, charge.Id, Guid.NewGuid(), PaymentMethod.Bizum, month, charge.Balance, token);
            }
            if (month == first.AddMonths(2))
            {
                var target = sessions.First(s => s.Participants >= 5 && s.Status == ClassSessionStatus.Scheduled && !s.Started);
                var impact = await store.PreviewSessionCancellationAsync(owner, academy, target.Id, token);
                await store.CancelSessionAsync(owner, academy, impact, "Cancelación puntual de demostración", false, token);
                sessions = (await store.SessionsAsync(owner, academy, month, token)).Sessions;
                var compensation = (await store.CancellationCompensationsAsync(owner, academy, null, token))
                    .Where(x => x.Kind == CancellationCorrectionKind.Compensation).OrderBy(x => x.Student).First();
                await store.RegisterExternalCompensationRefundAsync(owner, academy, compensation.Id, Guid.NewGuid(), month,
                    PaymentMethod.Bizum, "HIST-DEV-01", "Devolución externa de demostración", token);
            }
            foreach (var day in sessions.Where(x => x.Status == ClassSessionStatus.Scheduled)
                .GroupBy(x => x.Date).OrderBy(x => x.Key))
            {
                clock.MoveTo(day.Key, zone, new TimeOnly(21, 0));
                var number = 0;
                foreach (var session in day)
                {
                    if (!reservations.ContainsKey(session.Id) && (session.Participants == 0 || number++ % 4 == 3)) continue;
                    var attendance = await store.SessionAttendanceAsync(owner, academy, session.Id, token);
                    var changes = attendance.Participants.Where(p => p.Active).Select((p, index) =>
                        new AttendanceChange(p.Id, p.Revision, p.IsRecovery
                            ? (reservations.GetValueOrDefault(session.Id) ? AttendanceStatus.Absent : AttendanceStatus.Present)
                            : (index + number + day.Key.Day) % 17 == 0 ? AttendanceStatus.Excused
                            : (index + month.Month) % 13 == 0 ? AttendanceStatus.Absent : AttendanceStatus.Present)).ToArray();
                    if (changes.Length > 0) await store.SaveAttendanceAsync(owner, academy, session.Id, changes, token);
                    if (month != first || reservations.Count >= 2) continue;
                    var rights = await store.RecoveryRightsAsync(owner, academy, token);
                    foreach (var right in rights.Where(x => x.OriginSessionId == session.Id && x.Bookings.Count == 0))
                    {
                        var options = await store.RecoveryOptionsAsync(owner, academy, right.Id, null, token);
                        var option = options.FirstOrDefault(x => x.Start.Month == month.Month && !reservations.ContainsKey(x.Id));
                        if (option is null) continue;
                        await store.ReserveRecoveryAsync(owner, academy, right.Id, option.Id, Guid.NewGuid(), null, token);
                        reservations.Add(option.Id, reservations.Count == 1);
                        break;
                    }
                }
            }
            var lastDay = month.AddMonths(1).AddDays(-1);
            clock.MoveTo(lastDay, zone, new TimeOnly(23, 0));
            var endOfMonth = (await store.PreviewBillingAsync(owner, academy, month, token)).Issued.ToDictionary(x => x.Id);
            foreach (var charge in latePayments)
                if (endOfMonth[charge].Balance > 0)
                    await store.RecordFullPaymentAsync(owner, academy, charge, Guid.NewGuid(), PaymentMethod.Cash,
                        lastDay, endOfMonth[charge].Balance, token);
        }

        clock.MoveTo(today, zone, new TimeOnly(23, 0));
        foreach (var right in (await store.RecoveryRightsAsync(owner, academy, token))
            .Where(x => !x.Revoked && x.Bookings.Count == 0).OrderBy(x => x.Student).Take(25))
        {
            var options = await store.RecoveryOptionsAsync(owner, academy, right.Id, null, token);
            if (options.FirstOrDefault() is not { } target) continue;
            await store.ReserveRecoveryAsync(owner, academy, right.Id, target.Id, Guid.NewGuid(), null, token);
            break;
        }

        var statistics = await store.AcademyStatisticsAsync(owner, academy, first, last, token);
        foreach (var month in statistics.Months)
        {
            var finance = month.Finance.Single();
            var period = await store.FinancialPeriodAsync(owner, academy, month.Month, token);
            var rows = await store.PreviewBillingAsync(owner, academy, month.Month, token);
            Console.WriteLine($"{month.Month:yyyy-MM} | alumnos {month.Activity.ActiveStudents} | cuotas {rows.Issued.Count} / {finance.IssuedCharges:F2} | pendiente {finance.Outstanding:F2} | cobros {finance.Receipts:F2} | compensaciones {finance.PendingCompensations:F2} | devoluciones {finance.ExternalRefunds:F2} | docentes {finance.ApprovedTeacherCost:F2} | gastos {finance.GeneralExpenses:F2} | resultado {finance.RecordedOperatingResult:F2} | caja {finance.CashFlow:F2} | ocupación {month.Activity.OccupancyRate:F1}% | asistencia {month.Activity.AttendanceRate:F1}% | {(period.IsClosed ? "cerrado" : period.Issues.BlocksClosing ? "con incidencias" : "listo para cerrar")}");
        }
        Console.WriteLine($"Demo histórica {first:yyyy-MM}–{last:yyyy-MM}. {closedMonths} cierres. Propietario: demo-owner@example.invalid.");
    }
}
