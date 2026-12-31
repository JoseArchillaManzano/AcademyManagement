using System.Security.Cryptography;
using System.Text.Json;
using Academy.Application.Academies;
using Academy.Domain.Academic;
using Academy.Domain.Billing;
using Academy.Domain.Teachers;
using Microsoft.EntityFrameworkCore;

namespace Academy.Infrastructure.Persistence;

public sealed record ClosureImpactRow(Guid SessionId, DateOnly Date, DateTime Start, DateTime End, string Group, string Teacher,
    Guid TeacherId, ClassSessionStatus Status, bool Started, bool ExplicitCancellation, bool? Payable, int Participants,
    int ReservedRecoveries, int AdvanceNotices, int DraftLines, decimal DraftAmount, int IssuedLines, decimal IssuedAmount,
    decimal UnissuedEstimate, int UnknownRateLines, decimal DebtEstimate, decimal CompensationEstimate, decimal ReviewEstimate,
    decimal? PotentialTeacherCost, string? Blocker, int RecordedAttendance = 0, bool RecordedNotHeld = false)
{
    public bool RequiresIssuedCancellation => !Started && Status == ClassSessionStatus.Scheduled && IssuedLines > 0;
    public bool CanDecide => Status == ClassSessionStatus.Cancelled && Blocker is null;
    public bool RequiresHistoricalReview => Started && Status == ClassSessionStatus.Scheduled;
    public bool CanRecordNotHeld => RequiresHistoricalReview && Blocker is null && !ExplicitCancellation;
    public bool RequiresRecoveryConfirmation => ReservedRecoveries > 0 || AdvanceNotices > 0;
}

public sealed record ClosureImpact(DateOnly From, DateOnly Through, string Currency, string Version,
    CalendarClosure? Closure, List<ClosureImpactRow> Rows, int Unmaterialized, bool BeyondHorizon)
{
    public bool Active => Closure is { Cancelled: false };
}

public sealed record ClosurePayChoice(Guid SessionId, bool Payable);
public sealed class ClosureImpactChangedException() : InvalidOperationException("El impacto ha cambiado. Consulta de nuevo antes de confirmar.");

public sealed partial class AcademyStore
{
    public Task<ClosureImpact> PreviewCalendarClosureAsync(string actor, Guid academy, DateOnly from, DateOnly through,
        CancellationToken token) =>
        WithTenantAccessAsync(actor, academy, AcademyRoles.Manage, false,
            db => CalculateClosureImpactAsync(db, from, through, null, token), token);

    public Task<ClosureImpact> CalendarClosureImpactAsync(string actor, Guid academy, Guid closureId, CancellationToken token) =>
        WithTenantAccessAsync(actor, academy, AcademyRoles.Manage, false, async db =>
        {
            var closure = await RequireCalendarClosureAsync(db, closureId, token);
            return await CalculateClosureImpactAsync(db, closure.From, closure.To.AddDays(-1), closure, token);
        }, token);

    private static async Task<CalendarClosure> RequireCalendarClosureAsync(BusinessDb db, Guid id, CancellationToken token) =>
        await db.Set<CalendarException>().Where(c => c.Id == id)
            .Select(c => new CalendarClosure(c.Id, c.StartDate, c.EndDate, c.Reason, c.Type, c.IsCancelled))
            .SingleOrDefaultAsync(token) ?? throw new UnauthorizedAccessException();

    // Read-only, and never materializes sessions. Amounts are for saved charge lines; a missing
    // session or unenrolled student does not get an invented fee. Collect exact line identities and
    // balances for the confirmation fingerprint, not just aggregate display values.
    private static async Task<ClosureImpact> CalculateClosureImpactAsync(BusinessDb db, DateOnly from, DateOnly through,
        CalendarClosure? closure, CancellationToken token)
    {
        if (from.Year < 2 || through.Year >= 9999 || through < from) throw new ArgumentException("Invalid closure dates.");
        var end = through.AddDays(1);
        var zone = await SessionTimeZoneAsync(db, token);
        var now = db.Clock.GetUtcNow().UtcDateTime;
        var localNow = TimeZoneInfo.ConvertTimeFromUtc(now, zone);
        var today = DateOnly.FromDateTime(localNow);
        var horizon = MonthRange(today.AddDays(SessionHorizonDays)).To;
        var sessions = await db.Set<ClassSession>().AsNoTracking()
            .Where(s => s.OriginDate >= from && s.OriginDate < end && s.Status != ClassSessionStatus.Withdrawn)
            .OrderBy(s => s.OriginDate).ThenBy(s => s.StartsAt).ThenBy(s => s.Id)
            .Select(s => new { s.Id, s.OriginDate, s.StartsAt, s.EndsAt, Group = s.Group.Name,
                Teacher = s.Teacher.Name, s.TeacherId, s.Status, s.CancelledAt, s.IsTeacherPayable, s.IsBillable,
                s.ClassGroupId, s.ClassScheduleId, s.TeachingServiceId, s.ClassroomId, s.Capacity }).ToListAsync(token);
        var ids = sessions.Select(s => s.Id).ToArray();
        var teacherIds = sessions.Select(s => s.TeacherId).Distinct().ToArray();
        var participants = await db.Set<SessionParticipant>().Where(p => ids.Contains(p.ClassSessionId))
            .OrderBy(p => p.Id).Select(p => new { p.Id, p.ClassSessionId, p.StudentId, p.EnrollmentId, p.IsActive, p.ReleasedForRecovery }).ToListAsync(token);
        var bySession = participants.ToLookup(p => p.ClassSessionId);
        var participantIds = participants.Select(p => p.Id).ToArray();
        var attendance = await db.Set<AttendanceMark>().Where(a => participantIds.Contains(a.ParticipantId))
            .OrderBy(a => a.ParticipantId).ThenBy(a => a.Revision)
            .Select(a => new { a.ParticipantId, a.Revision, a.Status }).ToListAsync(token);
        var latestAttendance = attendance.GroupBy(a => a.ParticipantId)
            .ToDictionary(g => g.Key, g => g.Last().Status);
        var credits = await db.Set<RecoveryCredit>().Where(c => participantIds.Contains(c.OriginParticipantId))
            .OrderBy(c => c.Id).Select(c => new { c.Id, c.OriginParticipantId, c.AdvanceNotice, c.IsRevoked }).ToListAsync(token);
        var creditIds = credits.Select(c => c.Id).ToArray();
        var originCredits = credits.Where(c => !c.IsRevoked).ToLookup(c => c.OriginParticipantId);
        var bookings = await db.Set<RecoveryBooking>().Where(b => ids.Contains(b.Target.ClassSessionId) || creditIds.Contains(b.CreditId))
            .OrderBy(b => b.Id).Select(b => new { b.Id, b.CreditId, b.Status, b.Target.ClassSessionId, b.Target.Session.StartsAt }).ToListAsync(token);
        var targets = bookings.ToLookup(b => b.ClassSessionId);
        var blockedCredits = bookings.Where(b => b.Status is RecoveryBookingStatus.Completed or RecoveryBookingStatus.NeedsReview ||
            b.Status == RecoveryBookingStatus.Reserved && b.StartsAt <= now).Select(b => b.CreditId).ToHashSet();
        var lines = await db.Set<MonthlyCharge>().Where(c => c.Status == MonthlyChargeStatus.Draft || c.Status == MonthlyChargeStatus.Issued)
            .SelectMany(c => c.Lines.Where(l => ids.Contains(l.ClassSessionId)).Select(l => new
            {
                l.Id, l.ClassSessionId, l.MonthlyChargeId, l.EnrollmentId, l.Amount, c.Status, c.Year, c.Month, c.StudentId,
                Version = EF.Property<uint>(c, "Version")
            })).OrderBy(l => l.Id).ToListAsync(token);
        var byLineSession = lines.ToLookup(l => l.ClassSessionId);
        var issuedIds = lines.Where(l => l.Status == MonthlyChargeStatus.Issued).Select(l => l.MonthlyChargeId).Distinct().ToArray();
        var amounts = await ChargeAmountsFor(db.Set<MonthlyCharge>().Where(c => issuedIds.Contains(c.Id))).ToListAsync(token);
        var balances = amounts.OrderBy(c => c.Charge.Id).Select(c => new { c.Charge.Id, c.Total, c.Paid, c.Compensated }).ToArray();
        var originalBalances = amounts.ToDictionary(c => c.Charge.Id);
        var simulatedBalances = amounts.ToDictionary(c => c.Charge.Id);
        var unmatched = await db.Set<ChargeAdjustment>().Where(a => issuedIds.Contains(a.MonthlyChargeId) && a.Amount < 0 &&
            !db.Set<CancellationCorrection>().Any(c => c.LinkedAdjustmentId == a.Id))
            .OrderBy(a => a.Id).Select(a => new { a.Id, a.MonthlyChargeId, a.Amount }).ToListAsync(token);
        var unlinkedIds = unmatched.Select(a => a.MonthlyChargeId).ToHashSet();
        var issuedKeys = lines.Where(l => l.Status == MonthlyChargeStatus.Issued)
            .Select(l => (l.ClassSessionId, l.EnrollmentId)).ToHashSet();
        var unissued = new List<MonthlyPreviewLine>();
        var scheduledIds = sessions.Where(s => s.Status == ClassSessionStatus.Scheduled).Select(s => s.Id).ToHashSet();
        foreach (var month in sessions.Where(s => scheduledIds.Contains(s.Id)).Select(s => MonthRange(s.OriginDate).From).Distinct())
        {
            var calculated = await CalculateBillingPreviewAsync(db, month, token);
            unissued.AddRange(calculated.Students.SelectMany(s => s.Lines)
                .Where(l => scheduledIds.Contains(l.SessionId) && !issuedKeys.Contains((l.SessionId, l.EnrollmentId))));
        }
        var unissuedBySession = unissued.ToLookup(l => l.SessionId);
        var approved = (await SessionsInApprovedSettlements(db).Where(s => ids.Contains(s.Id)).Select(s => s.Id).ToListAsync(token)).ToHashSet();
        var closedMonths = (await db.Set<FinancialPeriod>().Where(p => p.IsClosed).Select(p => p.Month).ToListAsync(token)).ToHashSet();
        var rates = await db.Set<TeacherRate>().Where(r => teacherIds.Contains(r.TeacherId) &&
            r.ValidFrom < end && (r.ValidTo == null || r.ValidTo > from))
            .OrderBy(r => r.Id).Select(r => new { r.Id, r.TeacherId, r.ValidFrom, r.ValidTo, r.PricePerHour }).ToListAsync(token);
        var byTeacher = rates.ToLookup(r => r.TeacherId);
        var rows = new List<ClosureImpactRow>();
        foreach (var s in sessions)
        {
            var started = s.StartsAt <= now;
            var regular = bySession[s.Id].Count(p => p.IsActive && p.EnrollmentId != null);
            var activeCredits = bySession[s.Id].SelectMany(p => originCredits[p.Id]).ToList();
            var activeNotices = activeCredits.Where(c => c.AdvanceNotice).ToList();
            var marked = bySession[s.Id].Count(p => latestAttendance.TryGetValue(p.Id, out var status) && status != AttendanceStatus.Unrecorded);
            var issued = byLineSession[s.Id].Where(l => l.Status == MonthlyChargeStatus.Issued).ToList();
            var draft = byLineSession[s.Id].Where(l => l.Status == MonthlyChargeStatus.Draft).ToList();
            string? blocker = null;
            if (closedMonths.Contains(MonthRange(s.OriginDate).From)) blocker = "Periodo económico cerrado.";
            else if (approved.Contains(s.Id)) blocker = "Liquidación docente aprobada.";
            else if (s.Status == ClassSessionStatus.Scheduled && started && s.CancelledAt != null)
                blocker = "La clase ya tiene una cancelación registrada.";
            else if (s.Status == ClassSessionStatus.Scheduled && started && marked > 0)
                blocker = "Hay asistencias registradas. Corrige el registro a Sin registrar solo si fue erróneo, antes de confirmar que no se celebró.";
            else if (s.Status == ClassSessionStatus.Scheduled && started &&
                (activeCredits.Any(c => !c.AdvanceNotice) ||
                 targets[s.Id].Any(b => b.Status is RecoveryBookingStatus.Completed or RecoveryBookingStatus.NeedsReview)))
                blocker = "Hay recuperaciones concedidas, consumidas o pendientes de revisión. Resuelve la incidencia antes de corregir la clase.";
            else if (s.Status == ClassSessionStatus.Scheduled && activeNotices.Any(c => blockedCredits.Contains(c.Id)))
                blocker = "Recuperación de un aviso previo iniciada, consumida o pendiente de revisión.";
            else if (s.Status == ClassSessionStatus.Scheduled &&
                ((started || issued.Count > 0) && closedMonths.Contains(MonthRange(today).From) ||
                 issued.Any(l => closedMonths.Contains(new(l.Year, l.Month, 1)))))
                blocker = "Periodo económico de origen o de cancelación cerrado.";
            var matching = byTeacher[s.TeacherId].Where(r => r.ValidFrom <= s.OriginDate && (r.ValidTo == null || s.OriginDate < r.ValidTo)).ToArray();
            var minutes = RecoveryBookingRules.Minutes(s.StartsAt, s.EndsAt);
            decimal? cost = minutes > 0 && matching.Length == 1 ? ChargePreview.Calculate(minutes, matching[0].PricePerHour) : null;
            decimal debt = 0, compensation = 0, review = 0;
            if (s.Status == ClassSessionStatus.Scheduled)
            {
                foreach (var charge in issued.Where(l => l.Amount > 0).GroupBy(l => l.MonthlyChargeId))
                {
                    var value = charge.Sum(l => l.Amount);
                    // Historical corrections are individually reviewed, not part of the future batch.
                    var current = started ? originalBalances[charge.Key] : simulatedBalances[charge.Key];
                    var kind = unlinkedIds.Contains(charge.Key) ? CancellationCorrectionKind.Review : ClassifyCorrection(current, value);
                    if (kind == CancellationCorrectionKind.DebtAdjustment)
                    {
                        debt += value;
                        if (!started) simulatedBalances[charge.Key] = current with { Total = current.Total - value };
                    }
                    else if (kind == CancellationCorrectionKind.Compensation) compensation += value;
                    else review += value;
                }
            }
            rows.Add(new(s.Id, s.OriginDate, TimeZoneInfo.ConvertTimeFromUtc(s.StartsAt, zone), TimeZoneInfo.ConvertTimeFromUtc(s.EndsAt, zone),
                s.Group, s.Teacher, s.TeacherId, s.Status, started, s.CancelledAt != null, s.IsTeacherPayable, regular,
                targets[s.Id].Count(b => b.Status == RecoveryBookingStatus.Reserved), activeNotices.Count,
                draft.Count, draft.Sum(l => l.Amount), issued.Count, issued.Sum(l => l.Amount),
                unissuedBySession[s.Id].Sum(l => l.Amount ?? 0m), unissuedBySession[s.Id].Count(l => l.Amount == null),
                debt, compensation, review, cost, blocker, marked,
                s.CancelledAt is DateTimeOffset cancelled && cancelled.UtcDateTime >= s.StartsAt));
        }

        var missingFrom = from > today ? from : today;
        var missingTo = end < horizon ? end : horizon;
        var missing = missingFrom < missingTo
            ? (await MissingAgendaRowsAsync(db, missingFrom, missingTo, token))
                .Where(r => r.Date > today || r.Start > TimeOnly.FromDateTime(localNow))
                .OrderBy(r => r.Date).ThenBy(r => r.Start).ThenBy(r => r.Group).ThenBy(r => r.Teacher).ThenBy(r => r.Room).ToList()
            : [];
        var currency = await BillingCurrencyAsync(db, token);
        var version = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            from, through, closure, currency, sessions, rows, participants, attendance, credits, bookings, lines, balances, unmatched, Unissued = unissued.OrderBy(l => l.SessionId).ThenBy(l => l.EnrollmentId).ToArray(),
            Approved = approved.Order().ToArray(), Closed = closedMonths.Order().ToArray(), rates, missing, today
        })));
        return new(from, through, currency, version, closure, rows, missing.Count, end > horizon);
    }

    // Only the explicit, confirmed economic cancellation path may correct issued lines. Reuse
    // the same core as a single cancellation, in one serializable transaction for the whole batch.
    public Task<int> CancelClosureIssuedSessionsAsync(string actor, Guid academy, Guid closureId, string version, CancellationToken token) =>
        WithTenantAccessAsync(actor, academy, AcademyRoles.Manage, true, async db =>
        {
            var closure = await RequireCalendarClosureAsync(db, closureId, token);
            if (closure.Cancelled) throw new SessionCancellationException("El cierre está anulado.");
            var impact = await CalculateClosureImpactAsync(db, closure.From, closure.To.AddDays(-1), closure, token);
            if (impact.Version != version) throw new ClosureImpactChangedException();
            var selected = impact.Rows.Where(r => r.RequiresIssuedCancellation).ToList();
            if (selected.Any(r => r.Blocker != null)) throw new SessionCancellationException("Hay clases bloqueadas. Revisa las incidencias antes de cancelar.");
            var count = 0;
            foreach (var row in selected)
            {
                var session = await db.Set<ClassSession>().SingleAsync(s => s.Id == row.SessionId, token);
                var expected = await CancellationImpactAsync(db, session, token);
                if (await CancelSessionCoreAsync(db, actor, academy, expected, closure.Reason, null, token)) count++;
            }
            // A billing flag might have been left by the automatic reconciler. Ask the same
            // guarded planner to examine the remaining changes instead of hiding the warning.
            foreach (var month in selected.Select(r => MonthRange(r.Date).From).Distinct())
            {
                var revision = Guid.NewGuid();
                await db.Set<AgendaReconciliation>().Where(x => x.Month == month && x.Issue == "billing")
                    .ExecuteUpdateAsync(setters => setters.SetProperty(x => x.Issue, (string?)null)
                        .SetProperty(x => x.Revision, revision), token);
            }
            if (count > 0)
            {
                await AddGroupAuditAsync(db, actor, closureId, "calendar_exception.issued_sessions_cancelled", token);
                await db.SaveChangesAsync(token);
            }
            return count;
        }, token);

    // Explicit, owner-only retrospective exception, scoped to a current closure.
    // Review and write share the serializable tenant transaction. The ordinary cancellation
    // entry points never pass notHeld:true. No dates, amounts, or flags come from the client.
    public Task<bool> RecordClosureClassNotHeldAsync(string actor, Guid academy, Guid closureId, string version,
        Guid sessionId, string reason, bool confirmRecoveries, Guid operationId, CancellationToken token) =>
        WithTenantAccessAsync(actor, academy, AcademyRoles.Manage, true, async db =>
        {
            reason = reason.Trim();
            if (reason.Length is < 1 or > 200)
                throw new SessionCancellationException("Indica un motivo de entre 1 y 200 caracteres.");
            if (operationId == Guid.Empty) throw new ArgumentException("Operation is required.");
            var closure = await RequireCalendarClosureAsync(db, closureId, token);
            if (closure.Cancelled) throw new SessionCancellationException("El cierre está anulado.");
            var session = await db.Set<ClassSession>().SingleOrDefaultAsync(s => s.Id == sessionId, token)
                ?? throw new UnauthorizedAccessException();
            if (session.OriginDate < closure.From || session.OriginDate >= closure.To)
                throw new UnauthorizedAccessException();

            var replay = await db.Set<ClassCancellationEvent>().SingleOrDefaultAsync(e => e.Id == operationId, token);
            if (replay is not null)
            {
                if (replay.SessionId == sessionId && replay.CreatedBy == actor && replay.Reason == reason &&
                    await db.Audit.AnyAsync(a => a.SubjectId == operationId.ToString() &&
                        a.Action == "session.not_held_recorded" && a.ActorId == actor, token))
                    return false;
                throw new DbUpdateConcurrencyException();
            }

            var impact = await CalculateClosureImpactAsync(db, closure.From, closure.To.AddDays(-1), closure, token);
            if (impact.Version != version) throw new ClosureImpactChangedException();
            var row = impact.Rows.SingleOrDefault(r => r.SessionId == sessionId)
                ?? throw new UnauthorizedAccessException();
            if (!row.CanRecordNotHeld)
                throw new SessionCancellationException(row.Blocker ?? "Esta clase no admite la corrección retrospectiva.");
            if (row.RequiresRecoveryConfirmation && !confirmRecoveries)
                throw new SessionCancellationException("Revisa y confirma la liberación de reservas y avisos previos afectados.");

            // This core still validates the original period, approval, chronology and origin
            // recoveries. Registration of issued corrections also guards the effective month.
            var expected = await CancellationImpactAsync(db, session, token, notHeld: true);
            var changed = await CancelSessionCoreAsync(db, actor, academy, expected, reason, null, token,
                operationId, notHeld: true);
            if (changed)
            {
                await AddGroupAuditAsync(db, actor, closureId, "calendar_exception.class_not_held_recorded", token);
                await db.SaveChangesAsync(token);
            }
            return changed;
        }, token);

    public Task<int> DecideClosureTeacherPayAsync(string actor, Guid academy, Guid closureId, string version,
        IReadOnlyCollection<ClosurePayChoice> choices, string reason, CancellationToken token) =>
        WithTenantAccessAsync(actor, academy, AcademyRoles.Manage, true, async db =>
        {
            reason = RequiredSettlementReason(reason);
            var closure = await RequireCalendarClosureAsync(db, closureId, token);
            if (closure.Cancelled) throw new TeacherSettlementException("El cierre está anulado.");
            var impact = await CalculateClosureImpactAsync(db, closure.From, closure.To.AddDays(-1), closure, token);
            if (version != impact.Version) throw new ClosureImpactChangedException();
            if (choices.Count == 0 || choices.Select(c => c.SessionId).Distinct().Count() != choices.Count)
                throw new ArgumentException("Invalid decisions.");
            var rows = impact.Rows.ToDictionary(r => r.SessionId);
            if (choices.Any(c => !rows.TryGetValue(c.SessionId, out var r) || !r.CanDecide))
                throw new TeacherSettlementException("Hay clases que no admiten esta decisión.");
            var changes = choices.Where(c => rows[c.SessionId].Payable != c.Payable).OrderBy(c => rows[c.SessionId].Date).ThenBy(c => c.SessionId).ToList();
            foreach (var month in changes.Select(c => MonthRange(rows[c.SessionId].Date).From).Distinct().Order())
                await RequireOpenFinancialPeriodAsync(db, month, token);
            foreach (var choice in changes)
            {
                var session = await db.Set<ClassSession>().SingleAsync(s => s.Id == choice.SessionId, token);
                session.IsTeacherPayable = choice.Payable;
                var decision = new TeacherSessionPayDecision { AcademyId = academy, ClassSessionId = session.Id,
                    ClassGroupId = session.ClassGroupId, Payable = choice.Payable, Reason = reason, DecidedBy = actor,
                    DecidedAt = db.Clock.GetUtcNow() };
                db.Add(decision);
                await AddGroupAuditAsync(db, actor, decision.Id, "settlement.session_pay_decided", token);
            }
            if (changes.Count > 0)
                await AddGroupAuditAsync(db, actor, closureId, "calendar_exception.teacher_pay_decided", token);
            await db.SaveChangesAsync(token);
            foreach (var pair in changes.Select(c => (Month: MonthRange(rows[c.SessionId].Date).From, TeacherId: rows[c.SessionId].TeacherId)).Distinct())
                await RefreshTeacherSettlementDraftsAsync(db, academy, pair.Month, token, pair.TeacherId);
            return changes.Count;
        }, token);
}
