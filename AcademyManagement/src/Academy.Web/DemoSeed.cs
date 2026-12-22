using Academy.Domain.Academic;
using Academy.Domain.Billing;
using Academy.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Academy.Web;

// Local operator command. No endpoint, no production data, no deletion.
internal static class DemoSeed
{
    internal static async Task RunAsync(IServiceProvider services, string connection, bool development,
        string? password, CancellationToken token, HistoricalDemoClock? historical = null)
    {
        var settings = new NpgsqlConnectionStringBuilder(connection);
        if (!development || (historical is not null && settings.Database != "academy_demo_historica") || settings.Host is not ("localhost" or "127.0.0.1" or "::1") ||
            !System.Text.RegularExpressions.Regex.IsMatch(settings.Database ?? "", "^academy_demo(_[a-z0-9]+)?$"))
            throw new InvalidOperationException("Usa Development y una base local academy_demo o academy_demo_<sufijo>.");
        if (string.IsNullOrWhiteSpace(password))
            throw new InvalidOperationException("Indica Bootstrap:Password mediante variable de entorno.");

        var lockSettings = new NpgsqlConnectionStringBuilder(connection) { Pooling = false };
        await using var seedLock = new NpgsqlConnection(lockSettings.ConnectionString);
        await seedLock.OpenAsync(token);
        await using var lockCommand = new NpgsqlCommand("SELECT pg_try_advisory_lock(483992103)", seedLock);
        if (await lockCommand.ExecuteScalarAsync(token) is not true)
            throw new InvalidOperationException("Ya hay una generación de demostración en curso.");

        var directory = services.GetRequiredService<DirectoryDb>();
        await using var organizationsTable = new NpgsqlCommand("""SELECT to_regclass('"Organizations"') IS NOT NULL""", seedLock);
        await using var usersTable = new NpgsqlCommand("""SELECT to_regclass('"AspNetUsers"') IS NOT NULL""", seedLock);
        if ((await organizationsTable.ExecuteScalarAsync(token) is true && await directory.Organizations.AnyAsync(token)) ||
            (await usersTable.ExecuteScalarAsync(token) is true && await directory.Users.AnyAsync(token)))
            throw new InvalidOperationException("La base ya contiene cuentas o academias. Usa una base de demostración nueva.");

        if (historical is not null) await EnsureHistoricalDatabaseEmptyAsync(seedLock, token);

        await directory.Database.MigrateAsync(token);
        await using (var schema = AcademyStore.ForTenant(directory, Guid.Empty))
            await schema.Database.MigrateAsync(token);

        const string email = "demo-owner@example.invalid";
        await services.GetRequiredService<Provisioning>().BootstrapAsync("demo", "Academia demostración", email, password, token);
        var organization = await directory.Organizations.AsNoTracking().SingleAsync(token);
        var academy = organization.Id;
        var owner = await directory.Users.Where(x => x.Email == email).Select(x => x.Id).SingleAsync(token);
        var store = services.GetRequiredService<AcademyStore>();
        var today = await store.DraftLocalDateAsync(owner, academy, token);
        var current = new DateOnly(today.Year, today.Month, 1);
        var first = current.AddMonths(historical is null ? -2 : -12);
        historical?.MoveTo(first, organization.TimeZone);
        var next = current.AddMonths(1);
        var later = next.AddMonths(1);

        var names = new[] { "Refuerzo general", "Ciencias 3º y 4º ESO", "Inglés" };
        var serviceIds = new Guid[3];
        for (var i = 0; i < names.Length; i++)
        {
            serviceIds[i] = await store.AddServiceAsync(owner, academy, names[i], "Servicio de demostración", token);
            await store.AddServiceRateAsync(owner, academy, serviceIds[i], new[] { 4.5m, 6m, 7m }[i], first, null, token);
        }
        var subjects = new Guid[3];
        var levels = new Guid[3];
        for (var i = 0; i < 3; i++)
        {
            subjects[i] = await store.AddSubjectAsync(owner, academy, new[] { "General", "Ciencias", "Inglés" }[i], token);
            levels[i] = await store.AddEducationLevelAsync(owner, academy, new[] { "2º ESO", "4º ESO", "Inglés B1" }[i],
                i == 2 ? LevelCategory.Language : LevelCategory.School, token);
        }
        var schoolYear = await store.AddAcademicYearAsync(owner, academy, "Curso de demostración", first, later.AddMonths(1), token);
        var teachers = new Guid[6];
        var rooms = new Guid[4];
        for (var i = 0; i < teachers.Length; i++)
            teachers[i] = await store.CreateTeacherAsync(owner, academy, $"Profesor demo {i + 1:00}", "", "", true, "",
                new TeacherRateRow(12m + i, first, null), token);
        for (var i = 0; i < rooms.Length; i++)
            rooms[i] = await store.AddClassroomAsync(owner, academy, $"Aula {i + 1}", 14, token);

        var groups = new Guid[12];
        var slots = new IReadOnlyList<Guid>[12];
        for (var g = 0; g < groups.Length; g++)
        {
            var service = g / 4;
            groups[g] = await store.AddGroupAsync(owner, academy, $"{names[service]} {g % 4 + 1}", serviceIds[service],
                [subjects[service]], [levels[service]], token);
            var hour = 16 + g / 4;
            var days = historical is not null && g % 4 == 3
                ? new[] { DayOfWeek.Tuesday, DayOfWeek.Thursday }
                : new[] { DayOfWeek.Monday, DayOfWeek.Wednesday };
            slots[g] = await store.AddSchedulesAsync(owner, academy,
                new ScheduleInput(groups[g], teachers[g % 6], rooms[g % 4], days[0],
                    new TimeOnly(hour, 0), new TimeOnly(hour + 1, 0), 14, first, null),
                days, token);
        }

        // Stable labels and distribute students over groups without overlapping slots.
        for (var i = 0; i < 80; i++)
            await store.RegisterStudentAsync(owner, academy, i == 0 ? "Ágata" : "Alumno", $"Demo {i + 1:000}",
                historical is not null ? (i >= 74 ? first.AddMonths(2 * (i - 74)).AddDays(14) : first) : i >= 76 ? current.AddDays(Math.Min(9, today.Day - 1)) : first, $"Responsable demo {i + 1:000}", token);
        var students = (await store.StudentsAsync(owner, academy, "", token)).OrderBy(x => x.LastName).ToArray();
        for (var i = 0; i < students.Length; i++)
        {
            var student = students[i];
            var group = historical is null ? i % 12 : i < 14 ? 0 : 1 + (i - 14) % 10;
            await store.SetAcademicLevelAsync(owner, academy, student.Id, schoolYear, levels[group / 4], null, token);
            DateOnly? end = i is 72 or 73 ? (historical is null ? current : first.AddMonths(i == 72 ? 5 : 8)) : null;
            await store.RegisterEnrollmentAsync(owner, academy, student.Id, groups[group], student.JoinedOn, end, slots[group], token);
            if (i < (historical is null ? 4 : 3))
                await store.RegisterEnrollmentAsync(owner, academy, student.Id, groups[8 + i], student.JoinedOn, null, slots[8 + i], token);
            if (end.HasValue)
            {
                var latest = await store.StudentAsync(owner, academy, student.Id, token);
                await store.EndStudentAsync(owner, academy, student.Id, latest.Version, end.Value, token);
            }
        }
        Console.WriteLine("Alumnos, grupos, profesores y matrículas creados.");

        // One fictional closure on a Monday of the oldest month.
        var holiday = first;
        while (holiday.DayOfWeek != DayOfWeek.Monday) holiday = holiday.AddDays(1);
        await store.AddCalendarClosureAsync(owner, academy, holiday, holiday, CalendarExceptionType.Holiday, "Festivo demo", token);

        if (historical is not null)
        {
            await HistoricalDemoSeed.GenerateAsync(store, owner, academy, organization.TimeZone, historical,
                first, current, today, token);
            return;
        }

        for (var month = first; month <= later; month = month.AddMonths(1))
        {
            await store.GenerateSessionsAsync(owner, academy, month, token);
            await store.GenerateMonthlyDraftsAsync(owner, academy, month, token);
            var preview = await store.PreviewBillingAsync(owner, academy, month, token);
            var drafts = preview.Drafts.Where(d => d.Ready).OrderBy(d => d.Student).ToArray();
            if (month == later) continue; // all drafts for a future compensation exercise
            var selected = month == next
                ? drafts.Where(d => students.Where((_, index) => index % 12 == 0).Any(s => s.Id == d.StudentId)).ToArray()
                : month == current ? drafts.Take(Math.Max(0, drafts.Length - 10)).ToArray() : drafts;
            // Real issue date is today, so historical charges cannot have artificial past cash dates.
            var result = await store.IssueMonthlyDraftsAsync(owner, academy, month, today, selected.Select(d => new DraftForIssue(d.Id, d.Version)).ToArray(), token);
            if (result.Issued != selected.Length)
                throw new InvalidOperationException($"Cuotas sin emitir en {month:yyyy-MM}. Revisa la muestra.");
            var issued = (await store.PreviewBillingAsync(owner, academy, month, token)).Issued.OrderBy(x => x.Student).ToArray();
            for (var i = 0; i < issued.Length; i++)
            {
                var charge = issued[i];
                if (i % 5 == 4 || charge.Balance <= 0) continue;
                await store.RecordFullPaymentAsync(owner, academy, charge.Id, Guid.NewGuid(), (PaymentMethod)(i % 3), today, charge.Balance, token);
                if (month == current && i == 2)
                {
                    var history = await store.ChargePaymentsAsync(owner, academy, charge.Id, token);
                    await store.ReversePaymentAsync(owner, academy, charge.Id, history.Payments.Single().Id, Guid.NewGuid(), "Cobro erróneo de demostración", token);
                }
            }
            Console.WriteLine($"Cuotas {month:yyyy-MM}: {issued.Length} emitidas.");
        }

        // A paid future session produces compensation; an unpaid one produces a linked adjustment.
        var target = (await store.SessionsAsync(owner, academy, next, token)).Sessions
            .First(s => s.GroupId == groups[0] && s.Status == ClassSessionStatus.Scheduled && !s.Started && s.Participants > 0);
        var impact = await store.PreviewSessionCancellationAsync(owner, academy, target.Id, token);
        await store.CancelSessionAsync(owner, academy, impact, "Cancelación demo", false, token);
        var corrections = (await store.CancellationCompensationsAsync(owner, academy, null, token))
            .Where(x => x.Kind == CancellationCorrectionKind.Compensation && !x.Restored).OrderBy(x => x.Student).ToList();
        if (corrections.Count > 0)
            await store.RegisterExternalCompensationRefundAsync(owner, academy, corrections[0].Id, Guid.NewGuid(), today,
                PaymentMethod.Bizum, "DEMO-REF-01", "Devolución sintética de una clase", token);

        // Attendance and recoverable justified absences; future sessions remain untouched.
        var past = (await store.SessionsAsync(owner, academy, current.AddMonths(-1), token)).Sessions
            .Where(s => s.Status == ClassSessionStatus.Scheduled && s.Ended).Take(12);
        foreach (var session in past)
        {
            var attendance = await store.SessionAttendanceAsync(owner, academy, session.Id, token);
            if (!attendance.CanEdit) continue;
            var changes = attendance.Participants.Where(p => p.Active).Select((p, index) =>
                new AttendanceChange(p.Id, 0, index % 7 == 0 ? AttendanceStatus.Excused :
                    index % 5 == 0 ? AttendanceStatus.Absent : AttendanceStatus.Present)).ToArray();
            if (changes.Length > 0) await store.SaveAttendanceAsync(owner, academy, session.Id, changes, token);
        }

        var rent = await store.SaveExpenseCategoryAsync(owner, academy, null, null, "Alquiler", true, token);
        var supplies = await store.SaveExpenseCategoryAsync(owner, academy, null, null, "Material", true, token);
        var utilities = await store.SaveExpenseCategoryAsync(owner, academy, null, null, "Suministros", true, token);
        await store.AddRecurringExpenseAsync(owner, academy, Guid.NewGuid(), new(rent, "Alquiler mensual demo", 480m, 1, first), token);
        await store.GenerateDueExpensesAsync(owner, academy, token);
        for (var month = first; month <= current; month = month.AddMonths(1))
        {
            await store.AddExpenseAsync(owner, academy, Guid.NewGuid(), supplies, $"Material {month:yyyy-MM}", 35m, month, token);
            await store.AddExpenseAsync(owner, academy, Guid.NewGuid(), utilities, $"Luz {month:yyyy-MM}", 85m, month, token);
            var expenses = await store.ExpensesAsync(owner, academy, month, month.AddMonths(1).AddDays(-1), null, ExpenseDateBasis.Accrual, token);
            foreach (var expense in expenses.Rows.Where(x => !x.IsPaid && !x.IsVoided && x.CategoryId != supplies))
                await store.RegisterExpensePaymentAsync(owner, academy, expense.Id, Guid.NewGuid(), expense.Amount, today, PaymentMethod.BankTransfer, token);
        }

        for (var month = first; month <= current; month = month.AddMonths(1))
        {
            var sessions = await store.SessionsAsync(owner, academy, month, token);
            foreach (var session in sessions.Sessions.Where(x => x.Status == ClassSessionStatus.Cancelled && x.TeacherPayable == null))
                await store.DecideTeacherSessionPayAsync(owner, academy, session.Id, null, false, "Festivo demo no remunerado", token);
            await store.GenerateTeacherSettlementDraftsAsync(owner, academy, month, token);
            if (month == current) continue;
            var rows = (await store.TeacherSettlementsAsync(owner, academy, month, token)).Rows.OrderBy(x => x.Teacher).ToArray();
            for (var i = 0; i < rows.Length; i++)
            {
                if (month != first && i == 0 || rows[i].Total is not decimal total) continue;
                var detail = await store.TeacherSettlementAsync(owner, academy, rows[i].Id, token);
                await store.ApproveTeacherSettlementAsync(owner, academy, rows[i].Id, detail.Version, Guid.NewGuid(), token);
                if (total > 0 && i % 2 == 0)
                    await store.RecordTeacherPaymentAsync(owner, academy, rows[i].Id, Guid.NewGuid(), PaymentMethod.BankTransfer, today, total, token);
            }
        }
        var closing = await store.FinancialPeriodAsync(owner, academy, first, token);
        if (!closing.Issues.BlocksClosing)
            await store.CloseFinancialPeriodAsync(owner, academy, first, closing.Version, Guid.NewGuid(), "Cierre demo", token);
        else
            Console.WriteLine($"Cierre demo requiere revisión: {closing.Issues}");

        // Actual expected results, based on the domain read models.
        Console.WriteLine($"Academia: {academy} | cuenta: {email} | fecha local: {today:yyyy-MM-dd}");
        var cash = await store.CashReceiptsAsync(owner, academy, today, today, token);
        Console.WriteLine($"Caja de hoy: recibido {cash.Received:F2} | devuelto {cash.Returned:F2} | neto {cash.Net:F2}");
        foreach (var method in Enum.GetValues<PaymentMethod>())
            Console.WriteLine($"{method}: {cash.NetFor(method):F2}");
        for (var month = first; month <= later; month = month.AddMonths(1))
        {
            var read = await store.PreviewBillingAsync(owner, academy, month, token);
            Console.WriteLine($"{month:yyyy-MM}: borradores {read.Drafts.Count}, cuotas {read.Issued.Count}, emitido ajustado {read.Issued.Sum(x => x.AdjustedTotal):F2}, cobrado {read.Issued.Sum(x => x.Paid):F2}, pendiente {read.Issued.Sum(x => x.Balance):F2}");
        }
        Console.WriteLine("DEMOSTRACIÓN COMPLETA. Guarda una copia de esta base antes de probar escrituras.");
    }

    private static async Task EnsureHistoricalDatabaseEmptyAsync(NpgsqlConnection connection, CancellationToken token)
    {
        await using var command = new NpgsqlCommand("""
            SELECT format('%I.%I', schemaname, tablename)
            FROM pg_tables
            WHERE schemaname NOT IN ('pg_catalog', 'information_schema')
                AND tablename <> '__EFMigrationsHistory'
            """, connection);
        var tables = new List<string>();
        await using (var reader = await command.ExecuteReaderAsync(token))
        {
            while (await reader.ReadAsync(token))
                tables.Add(reader.GetString(0));
        }

        foreach (var table in tables)
        {
            // PostgreSQL format(%I) quotes the identifiers returned by its own catalog.
            await using var rows = new NpgsqlCommand($"SELECT EXISTS (SELECT 1 FROM {table})", connection);
            if (await rows.ExecuteScalarAsync(token) is true)
                throw new InvalidOperationException("La base histórica ya contiene datos. Usa una base dedicada vacía.");
        }
    }
}
