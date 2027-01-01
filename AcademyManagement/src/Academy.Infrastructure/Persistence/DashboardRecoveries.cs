using Academy.Domain.Academic;
using Microsoft.EntityFrameworkCore;

namespace Academy.Infrastructure.Persistence;

public sealed partial class AcademyStore
{
    private static async Task<DashboardRecoveries> ReadDashboardRecoveriesAsync(BusinessDb db, DateOnly first, DateOnly end,
        DateOnly reference, DateOnly today, DateTime utcNow, TimeZoneInfo zone, CancellationToken token)
    {
        bool InSelectedMonth(DateTimeOffset date)
        {
            var local = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(date, zone).DateTime);
            return local >= first && local < end;
        }

        if (reference == today)
        {
            var now = new DateTimeOffset(utcNow);
            var active = await db.Set<RecoveryCredit>().Where(c => !c.IsRevoked && c.Minutes > 0 && c.GrantedAt <= now)
                .Select(c => db.Set<RecoveryBooking>().Where(b => b.CreditId == c.Id &&
                    (b.Status == RecoveryBookingStatus.Reserved || b.Status == RecoveryBookingStatus.Completed ||
                     b.Status == RecoveryBookingStatus.NeedsReview || b.Status == RecoveryBookingStatus.DeniedAfterReview))
                    .Select(b => (RecoveryBookingStatus?)b.Status).FirstOrDefault()).ToListAsync(token);
            var lower = new DateTimeOffset(first.AddDays(-1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc));
            var confirmed = (await db.Audit.Where(a => a.OccurredAt >= lower && a.OccurredAt <= now &&
                    a.Action == "recovery.completed")
                .Select(a => new { a.SubjectId, a.OccurredAt }).ToListAsync(token))
                .Where(a => InSelectedMonth(a.OccurredAt) && Guid.TryParse(a.SubjectId, out _))
                .Select(a => Guid.Parse(a.SubjectId!)).Distinct().ToArray();
            var completed = await db.Set<RecoveryBooking>().Where(b => confirmed.Contains(b.Id) &&
                b.Status == RecoveryBookingStatus.Completed).Select(b => b.CreditId).Distinct().CountAsync(token);
            return new DashboardRecoveries(active.Count(s => s is null), active.Count(s => s == RecoveryBookingStatus.Reserved),
                active.Count(s => s == RecoveryBookingStatus.NeedsReview), completed);
        }

        // Bound the database reads broadly and compare in local dates to include zones whose offset changes at midnight.
        var ceiling = new DateTimeOffset(reference.AddDays(2).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc));
        bool AtReference(DateTimeOffset date) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(date, zone).DateTime) <= reference;

        var credits = (await db.Set<RecoveryCredit>().Where(c => c.Minutes > 0 && c.GrantedAt < ceiling)
                .Select(c => new { c.Id, c.GrantedAt }).ToListAsync(token))
            .Where(c => AtReference(c.GrantedAt)).ToList();
        var bookings = (await db.Set<RecoveryBooking>().Where(b => b.BookedAt < ceiling)
                .Select(b => new { b.Id, b.CreditId, b.BookedAt }).ToListAsync(token))
            .Where(b => AtReference(b.BookedAt)).ToLookup(b => b.CreditId);

        var changes = (await db.Audit.Where(a => a.OccurredAt < ceiling && a.Action.StartsWith("recovery."))
                .OrderBy(a => a.OccurredAt).ThenBy(a => a.Id)
                .Select(a => new { a.SubjectId, a.Action, a.OccurredAt }).ToListAsync(token))
            .Where(a => AtReference(a.OccurredAt)).ToLookup(a => a.SubjectId,
                a => new RecoveryTimelineAction(a.Action, a.OccurredAt));

        var available = 0;
        var reserved = 0;
        var review = 0;
        var completedInMonth = 0;
        foreach (var credit in credits)
        {
            var active = true;
            foreach (var change in changes[credit.Id.ToString()])
            {
                active = change.Action switch
                {
                    "recovery.credit_revoked_after_attendance_change" or "recovery.advance_notice_reverted" or
                        "recovery.advance_notice_invalidated" or "recovery.advance_notice_attendance_corrected" or "recovery.credit_withdrawn" => false,
                    "recovery.credit_granted_manually" or "recovery.credit_granted_automatically" or
                        "recovery.credit_restored_manually" or "recovery.credit_restored_automatically" or "recovery.advance_notice" => true,
                    _ => active
                };
            }
            var holding = bookings[credit.Id].Select(b => RecoveryBookingAtReference(changes[b.Id.ToString()]))
                .Where(b => RecoveryBookingRules.HoldsRight(b.State)).ToArray();
            if (holding.Any(b => b.State == RecoveryBookingStatus.Completed &&
                    b.ConfirmedAt is DateTimeOffset date && InSelectedMonth(date)))
                completedInMonth++;
            if (!active || holding.Any(b => b.State is RecoveryBookingStatus.Completed or RecoveryBookingStatus.DeniedAfterReview)) continue;
            if (holding.Any(b => b.State == RecoveryBookingStatus.NeedsReview)) review++;
            else if (holding.Any(b => b.State == RecoveryBookingStatus.Reserved)) reserved++;
            else available++;
        }
        return new DashboardRecoveries(available, reserved, review, completedInMonth);
    }

    private sealed record RecoveryTimelineAction(string Action, DateTimeOffset OccurredAt);

    private static (RecoveryBookingStatus State, DateTimeOffset? ConfirmedAt) RecoveryBookingAtReference(
        IEnumerable<RecoveryTimelineAction> actions)
    {
        var state = RecoveryBookingStatus.Reserved;
        DateTimeOffset? confirmed = null;
        foreach (var change in actions)
        {
            if (change.Action == "recovery.completed") confirmed = change.OccurredAt;
            state = change.Action switch
            {
                "recovery.reserved" or "recovery.attendance_reset" => RecoveryBookingStatus.Reserved,
                "recovery.cancelled" or "recovery.cancelled_after_origin_correction" or "recovery.cancelled_after_withdrawal" or "recovery.reprogrammed" => RecoveryBookingStatus.Cancelled,
                "recovery.completed" => RecoveryBookingStatus.Completed,
                "recovery.missed" => RecoveryBookingStatus.NeedsReview,
                "recovery.origin_correction_reviewed" when state == RecoveryBookingStatus.Reserved => RecoveryBookingStatus.NeedsReview,
                "recovery.reopened_after_review" => RecoveryBookingStatus.ReleasedAfterReview,
                "recovery.denied_after_review" => RecoveryBookingStatus.DeniedAfterReview,
                _ => state
            };
        }
        return (state, confirmed);
    }
}
