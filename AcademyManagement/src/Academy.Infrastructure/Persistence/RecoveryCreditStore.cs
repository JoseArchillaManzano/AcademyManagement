using Academy.Application.Academies;
using Academy.Domain.Academic;
using Microsoft.EntityFrameworkCore;

namespace Academy.Infrastructure.Persistence;

public sealed record RecoveryPolicyView(RecoveryGrantPolicy Policy, Guid Version);

public sealed partial class AcademyStore
{
    public Task<RecoveryPolicyView> RecoveryPolicyAsync(string actor, Guid academy, CancellationToken token) =>
        WithTenantAccessAsync(actor, academy, AcademyRoles.Manage, false,
            db => db.Profiles.Select(p => new RecoveryPolicyView(p.RecoveryPolicy, p.Version)).SingleAsync(token), token);

    public Task<bool> ChangeRecoveryPolicyAsync(string actor, Guid academy, Guid version, RecoveryGrantPolicy policy,
        CancellationToken token) =>
        WithTenantAccessAsync(actor, academy, AcademyRoles.Manage, true, async db =>
        {
            var profile = await db.Profiles.SingleAsync(token);
            if (profile.Version != version) throw new DbUpdateConcurrencyException();
            if (!profile.ChangeRecoveryPolicy(policy)) return false;
            AddRecoveryAudit(db, profile.Id, actor, profile.Id, "recovery.policy_changed", db.Clock.GetUtcNow());
            await db.SaveChangesAsync(token);
            return true;
        }, token);

    public Task<bool> GrantRecoveryCreditAsync(string actor, Guid academy, Guid sessionId, Guid participantId,
        int expectedRevision, CancellationToken token) =>
        WithTenantAccessAsync(actor, academy, AcademyRoles.ManageAttendance, true, async (directory, db) =>
        {
            var scope = await GetAttendanceScopeAsync(directory, db, actor, token);
            var session = await scope.Sessions(db).SingleOrDefaultAsync(x => x.Id == sessionId, token)
                ?? throw new UnauthorizedAccessException();
            var now = db.Clock.GetUtcNow();
            if (!CanEditAttendance(session.Status, session.StartsAt, now.UtcDateTime))
                throw new AttendanceNotOpenException();
            var participant = await db.Set<SessionParticipant>().SingleOrDefaultAsync(p =>
                p.Id == participantId && p.ClassSessionId == sessionId && p.IsActive && p.EnrollmentId != null, token)
                ?? throw new UnauthorizedAccessException();
            if (!session.IsBillable || !await HasOriginEnrollmentAsync(db, session, participant.EnrollmentId, token))
                throw new RecoveryBookingException("La sesión de origen o su matrícula ya no admite un derecho de recuperación.");

            var mark = await db.Set<AttendanceMark>().Where(x => x.ParticipantId == participantId)
                .OrderByDescending(x => x.Revision).FirstOrDefaultAsync(token);
            if ((mark?.Revision ?? 0) != expectedRevision) throw new DbUpdateConcurrencyException();
            if (mark is null || !RecoveryCredit.IsAbsence(mark.Status)) throw new RecoveryAbsenceRequiredException();
            var credit = await db.Set<RecoveryCredit>().SingleOrDefaultAsync(x => x.OriginParticipantId == participantId, token);
            if (credit?.WithdrawnAt is not null)
                throw new RecoveryBookingException("La recuperación fue anulada definitivamente por el propietario.");
            if (credit is { IsRevoked: false }) return false;

            var profile = await db.Profiles.Select(p => p.Id).SingleAsync(token);
            GrantCredit(db, profile, credit, mark, actor, now,
                RecoveryBookingRules.Minutes(session.StartsAt, session.EndsAt), manual: true);
            await db.SaveChangesAsync(token);
            return true;
        }, token);

    private static async Task ApplyRecoveryPolicy(BusinessDb db, Guid profileId, RecoveryGrantPolicy policy,
        AttendanceMark mark, RecoveryCredit? credit, string actor, DateTimeOffset now, ClassSession session,
        Guid? enrollmentId, bool ownerReview, CancellationToken token)
    {
        if (credit?.WithdrawnAt is not null) return;
        var automatic = RecoveryCredit.GrantsAutomatically(policy, mark.Status);
        if (credit is { IsRevoked: false })
        {
            if (credit.AdvanceNotice) return;
            if (!RecoveryCredit.IsAbsence(mark.Status) || (!credit.ManuallyGranted &&
                mark.Status == AttendanceStatus.Absent && !automatic))
            {
                await ResolveCreditCorrection(db, await HeldBooking(db, credit.Id, token), ownerReview, actor, token);
                credit.IsRevoked = true;
                AddRecoveryAudit(db, profileId, actor, credit.Id, "recovery.credit_revoked_after_attendance_change", now);
            }
            return;
        }

        if (automatic && session.IsBillable && await HasOriginEnrollmentAsync(db, session, enrollmentId, token))
            GrantCredit(db, profileId, credit, mark, actor, now,
                RecoveryBookingRules.Minutes(session.StartsAt, session.EndsAt), manual: false);
    }

    private static void GrantCredit(BusinessDb db, Guid profileId, RecoveryCredit? existing, AttendanceMark mark,
        string actor, DateTimeOffset now, int minutes, bool manual)
    {
        var credit = existing ?? new RecoveryCredit
        {
            AcademyId = db.TenantId, OriginParticipantId = mark.ParticipantId,
            OriginRevision = mark.Revision, GrantedBy = actor, GrantedAt = now
        };
        credit.IsRevoked = false;
        credit.AdvanceNotice = false;
        credit.OriginRevision ??= mark.Revision;
        credit.Minutes = minutes;
        credit.ManuallyGranted = manual;
        if (existing is null) db.Add(credit);
        var action = (existing is not null, manual) switch
        {
            (false, true) => "recovery.credit_granted_manually",
            (false, false) => "recovery.credit_granted_automatically",
            (true, true) => "recovery.credit_restored_manually",
            _ => "recovery.credit_restored_automatically"
        };
        AddRecoveryAudit(db, profileId, actor, credit.Id, action, now);
    }

    private static void AddRecoveryAudit(BusinessDb db, Guid profileId, string actor, Guid subject, string action, DateTimeOffset now) =>
        db.Audit.Add(new()
        {
            AcademyId = db.TenantId, ProfileId = profileId, ActorId = actor,
            SubjectId = subject.ToString(), Action = action, OccurredAt = now
        });
}

public sealed class RecoveryAbsenceRequiredException() : InvalidOperationException("A recovery right requires a recorded absence.");
