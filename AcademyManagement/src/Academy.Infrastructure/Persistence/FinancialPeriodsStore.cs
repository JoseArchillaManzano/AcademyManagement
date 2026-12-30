using System.Text.Json;
using Academy.Application.Academies;
using Academy.Domain.Billing;
using Microsoft.EntityFrameworkCore;

namespace Academy.Infrastructure.Persistence;

public sealed record FinancialPeriodHistory(Guid Id, int Number, bool Closed, string Reason, string Actor, DateTimeOffset OccurredAt,
    FinancialClosingSnapshot? Snapshot);

public sealed record FinancialPeriodView(DateOnly Month, DateOnly Today, bool IsClosed, Guid? Version, FinancialPeriodIssues Issues,
    FinancialClosingSnapshot Current, int UnrecordedAttendance, int RecoveriesPending, List<FinancialPeriodHistory> History);

public sealed partial class AcademyStore
{
    public Task<FinancialPeriodView> FinancialPeriodAsync(string actor, Guid academy, DateOnly? date, CancellationToken token) =>
        WithTenantAccessAsync(actor, academy, AcademyRoles.Manage, false, async (directory, db) =>
        {
            var zone = await SessionTimeZoneAsync(db, token);
            var utcNow = db.Clock.GetUtcNow().UtcDateTime;
            var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(utcNow, zone));
            var requested = date ?? today.AddMonths(-1);
            var month = new DateOnly(requested.Year, requested.Month, 1);
            if (month > today) throw new FinancialPeriodValidationException("Elige el mes en curso o un mes anterior.");
            var end = month.AddMonths(1);

            var period = await db.Set<FinancialPeriod>().SingleOrDefaultAsync(p => p.Month == month, token);
            var history = await db.Set<FinancialPeriodEvent>().Where(e => e.Month == month)
                .OrderByDescending(e => e.ClosingNumber).ThenBy(e => e.Closed).ToListAsync(token);
            var actors = history.Select(e => e.Actor).Distinct().ToArray();
            var actorNames = await directory.Users.Where(u => actors.Contains(u.Id))
                .ToDictionaryAsync(u => u.Id, u => u.Name == "" ? u.Email : u.Name, token);
            var reference = end <= today ? end.AddDays(-1) : today;
            var activity = await ReadDashboardActivityAsync(db, month, end, reference, utcNow, token);
            var recoveries = await ReadDashboardRecoveriesAsync(db, month, end, reference, today, utcNow, zone, token);
            return new FinancialPeriodView(month, today, period?.IsClosed == true, period?.Version,
                await ReviewFinancialIssuesAsync(db, month, end, today, token),
                await ReadClosingSnapshotAsync(db, month, end, today, token), activity.Unrecorded, recoveries.Pending,
                history.Select(e => new FinancialPeriodHistory(e.Id, e.ClosingNumber, e.Closed, e.Reason,
                    actorNames.GetValueOrDefault(e.Actor) ?? "—", TimeZoneInfo.ConvertTime(e.OccurredAt, zone),
                    e.Snapshot is null ? null : JsonSerializer.Deserialize<FinancialClosingSnapshot>(e.Snapshot))).ToList());
        }, token);

    public Task<bool> CloseFinancialPeriodAsync(string actor, Guid academy, DateOnly date, Guid? expectedVersion,
        Guid operation, string reason, CancellationToken token) =>
        ChangeFinancialPeriodAsync(actor, academy, date, expectedVersion, operation, reason, true, token);

    public Task<bool> ReopenFinancialPeriodAsync(string actor, Guid academy, DateOnly date, Guid? expectedVersion,
        Guid operation, string reason, CancellationToken token) =>
        ChangeFinancialPeriodAsync(actor, academy, date, expectedVersion, operation, reason, false, token);

    private Task<bool> ChangeFinancialPeriodAsync(string actor, Guid academy, DateOnly date, Guid? expectedVersion,
        Guid operation, string reason, bool close, CancellationToken token) =>
        WithTenantAccessAsync(actor, academy, AcademyRoles.Manage, true, async db =>
        {
            var (month, end) = MonthRange(date);
            reason = reason?.Trim() ?? "";
            if (operation == Guid.Empty)
                throw new FinancialPeriodValidationException("Identificador de operación no válido.");
            if (reason.Length > 500 || (!close && reason.Length == 0))
                throw new FinancialPeriodValidationException(close
                    ? "Las observaciones del cierre deben tener como máximo 500 caracteres."
                    : "Indica un motivo de entre 1 y 500 caracteres.");
            // Preserve the non-empty audit column and deterministic idempotent replays.
            if (close && reason.Length == 0) reason = "Cierre mensual (sin observaciones)";

            var replay = await db.Set<FinancialPeriodEvent>().SingleOrDefaultAsync(e => e.OperationId == operation, token);
            if (replay is not null)
            {
                if (replay.Month == month && replay.Actor == actor && replay.Reason == reason &&
                    replay.Closed == close && replay.ExpectedVersion == expectedVersion) return false;
                throw new DbUpdateConcurrencyException();
            }

            var today = DateOnly.FromDateTime(await AcademyLocalTimeAsync(db, token));
            if (close && end > today)
                throw new FinancialPeriodValidationException("Solo se pueden cerrar meses ya finalizados.");
            var locked = await LockFinancialPeriodAsync(db, month, null, token);
            if (locked.Version != expectedVersion) throw new DbUpdateConcurrencyException();
            if (locked.Closed == close)
                throw new FinancialPeriodValidationException(close ? "El periodo ya está cerrado." : "El periodo ya está abierto.");

            string? snapshot = null;
            var events = db.Set<FinancialPeriodEvent>().Where(e => e.Month == month && e.Closed);
            var number = (await events.MaxAsync(e => (int?)e.ClosingNumber, token)).GetValueOrDefault();
            if (close)
            {
                if ((await ReviewFinancialIssuesAsync(db, month, end, today, token)).BlocksClosing)
                    throw new FinancialPeriodValidationException("Resuelve las incidencias bloqueantes antes de cerrar el periodo.");
                var agenda = db.Set<AgendaReconciliation>().Where(x => x.Month == month && x.Issue == "historical-finance");
                await agenda.Where(x => x.RosterSessionIds.Length == 0).ExecuteDeleteAsync(token);
                await agenda.Where(x => x.RosterSessionIds.Length > 0).ExecuteUpdateAsync(setters => setters.SetProperty(x => x.Issue, "roster"), token);
                snapshot = JsonSerializer.Serialize(await ReadClosingSnapshotAsync(db, month, end, today, token));
                number++;
            }

            var period = await db.Set<FinancialPeriod>().SingleAsync(p => p.Month == month, token);
            period.IsClosed = close;
            period.Version = Guid.NewGuid();
            var entry = new FinancialPeriodEvent { AcademyId = academy, Month = month, OperationId = operation,
                ExpectedVersion = expectedVersion, Closed = close, ClosingNumber = number, Reason = reason, Actor = actor,
                OccurredAt = db.Clock.GetUtcNow(), Snapshot = snapshot };
            db.Add(entry);
            await AddGroupAuditAsync(db, actor, entry.Id, close ? "finance.period_closed" : "finance.period_reopened", token);
            await db.SaveChangesAsync(token);
            return true;
        }, token);
}

public sealed class FinancialPeriodValidationException(string message) : InvalidOperationException(message);
