using Academy.Application.Academies;
using Academy.Domain.Academic;
using Academy.Domain.Students;
using Microsoft.EntityFrameworkCore;

namespace Academy.Infrastructure.Persistence;

public sealed record AttendanceChange(Guid ParticipantId, int ExpectedRevision, AttendanceStatus Status, bool OwnerRecoveryReview = false);
public sealed record AttendanceRevisionView(int Revision, AttendanceStatus Status, string RecordedBy, DateTime RecordedAt);
public sealed record AttendanceParticipantView(Guid Id, Guid StudentId, string Student, bool Active,
    IReadOnlyList<AttendanceRevisionView> History, bool IsRecovery, bool ReleasedForRecovery)
{
    public AttendanceStatus Status => History.FirstOrDefault()?.Status ?? AttendanceStatus.Unrecorded;
    public int Revision => History.FirstOrDefault()?.Revision ?? 0;
}
public sealed record SessionAttendanceView(string Group, string Teacher, DateTime StartsAt, DateTime EndsAt,
    ClassSessionStatus Status, bool CanEdit, bool IsOwner, List<AttendanceParticipantView> Participants,
    IReadOnlyDictionary<Guid, bool> ActiveRecoveryCredits, bool CanGiveNotice, IReadOnlySet<Guid> WithdrawnRecoveryCredits);
public sealed record StudentAttendanceEntry(Guid SessionId, string Group, DateTime StartsAt,
    AttendanceParticipantView Attendance);
public sealed record StudentAttendanceView(string Student, List<StudentAttendanceEntry> Sessions, DateOnly Today);

public sealed partial class AcademyStore
{
    public Task<SessionAttendanceView> SessionAttendanceAsync(string actor, Guid academy, Guid sessionId, CancellationToken token) =>
        WithTenantAccessAsync(actor, academy, AcademyRoles.ManageAttendance, false, async (directory, db) =>
        {
            var scope = await GetAttendanceScopeAsync(directory, db, actor, token);
            var session = await scope.Sessions(db).Where(x => x.Id == sessionId)
                .Select(x => new { Group = x.Group.Name, Teacher = x.Teacher.Name, x.StartsAt, x.EndsAt, x.Status })
                .SingleOrDefaultAsync(token) ?? throw new UnauthorizedAccessException();
            var zone = await SessionTimeZoneAsync(db, token);
            var participants = await AttendanceParticipants(db).Where(p => p.ClassSessionId == sessionId)
                .OrderBy(p => p.LastName).ThenBy(p => p.FirstName).ThenBy(p => p.Id).ToListAsync(token);
            var history = await LoadAttendanceHistoryAsync(directory, db, participants.Select(p => p.Id), zone, token);
            var participantIds = participants.Select(p => p.Id).ToArray();
            var creditRows = await db.Set<RecoveryCredit>().Where(x => participantIds.Contains(x.OriginParticipantId))
                .Select(x => new { x.OriginParticipantId, x.IsRevoked, x.WithdrawnAt }).ToListAsync(token);
            var credits = creditRows.ToDictionary(x => x.OriginParticipantId, x => !x.IsRevoked);
            var withdrawn = creditRows.Where(x => x.WithdrawnAt != null).Select(x => x.OriginParticipantId).ToHashSet();
            return new SessionAttendanceView(session.Group, session.Teacher,
                TimeZoneInfo.ConvertTimeFromUtc(session.StartsAt, zone), TimeZoneInfo.ConvertTimeFromUtc(session.EndsAt, zone),
                session.Status, CanEditAttendance(session.Status, session.StartsAt, db.Clock.GetUtcNow().UtcDateTime), scope.IsOwner,
                participants.Select(p => ToAttendanceParticipant(p, history)).ToList(), credits, session.Status == ClassSessionStatus.Scheduled && session.StartsAt > db.Clock.GetUtcNow().UtcDateTime, withdrawn);
        }, token);

    public Task<int> SaveAttendanceAsync(string actor, Guid academy, Guid sessionId,
        IReadOnlyCollection<AttendanceChange> changes, CancellationToken token) =>
        WithTenantAccessAsync(actor, academy, AcademyRoles.ManageAttendance, true, async (directory, db) =>
        {
            var now = db.Clock.GetUtcNow();
            var scope = await GetAttendanceScopeAsync(directory, db, actor, token);
            var session = await scope.Sessions(db).SingleOrDefaultAsync(s => s.Id == sessionId, token)
                ?? throw new UnauthorizedAccessException();
            if (!CanEditAttendance(session.Status, session.StartsAt, now.UtcDateTime))
                throw new AttendanceNotOpenException();

            if (changes.Any(x => !Enum.IsDefined(x.Status) || x.ExpectedRevision < 0) ||
                changes.Select(x => x.ParticipantId).Distinct().Count() != changes.Count)
                throw new ArgumentException("Invalid attendance changes.");

            var ids = changes.Select(x => x.ParticipantId).ToArray();
            var participants = await db.Set<SessionParticipant>()
                .Where(x => x.ClassSessionId == sessionId && x.IsActive && ids.Contains(x.Id))
                .Select(x => new
                {
                    x.Id, x.EnrollmentId, x.ReleasedForRecovery,
                    Latest = db.Set<AttendanceMark>().Where(m => m.ParticipantId == x.Id)
                        .OrderByDescending(m => m.Revision).FirstOrDefault()
                }).ToDictionaryAsync(x => x.Id, token);
            if (participants.Count != changes.Count) throw new UnauthorizedAccessException();

            var profile = await db.Profiles.Select(p => new { p.Id, p.RecoveryPolicy }).SingleAsync(token);
            var credits = await db.Set<RecoveryCredit>().Where(x => ids.Contains(x.OriginParticipantId))
                .ToDictionaryAsync(x => x.OriginParticipantId, token);
            var changed = 0;
            foreach (var request in changes)
            {
                var participant = participants[request.ParticipantId];
                var latest = participant.Latest;
                var revision = latest?.Revision ?? 0;
                var status = latest?.Status ?? AttendanceStatus.Unrecorded;
                if (request.ExpectedRevision != revision)
                {
                    if (latest?.RecordedBy == actor && request.ExpectedRevision == revision - 1 && request.Status == status) continue;
                    throw new DbUpdateConcurrencyException("Attendance changed since the roster was loaded.");
                }
                if (request.Status == status) continue;

                var ownerReview = scope.IsOwner && request.OwnerRecoveryReview;
                var credit = credits.GetValueOrDefault(request.ParticipantId);
                if (participant.ReleasedForRecovery && request.Status == AttendanceStatus.Present)
                {
                    if (!ownerReview)
                        throw new RecoveryReviewRequiredException("El propietario debe confirmar la incidencia de asistencia tras el aviso previo.");
                    if (credit is { IsRevoked: false })
                    {
                        await ResolveCreditCorrection(db, await HeldBooking(db, credit.Id, token), ownerReview, actor, token);
                        credit.IsRevoked = true;
                        AddRecoveryAudit(db, profile.Id, actor, credit.Id, "recovery.advance_notice_attendance_corrected", now);
                    }
                }

                var mark = new AttendanceMark
                {
                    AcademyId = academy, ParticipantId = request.ParticipantId, Revision = revision + 1,
                    Status = request.Status, RecordedBy = actor, RecordedAt = now
                };
                db.Add(mark);
                if (participant.EnrollmentId is null)
                    await RecordRecoveryAttendance(db, mark, actor, token);
                else if (!participant.ReleasedForRecovery || credit is not { IsRevoked: true })
                    await ApplyRecoveryPolicy(db, profile.Id, profile.RecoveryPolicy, mark,
                        credit, actor, now, session, participant.EnrollmentId, ownerReview, token);
                changed++;
            }
            if (changed > 0) await db.SaveChangesAsync(token);
            return changed;
        }, token);

    public Task<StudentAttendanceView> StudentAttendanceAsync(string actor, Guid academy, Guid studentId, CancellationToken token) =>
        WithTenantAccessAsync(actor, academy, AcademyRoles.ManageAttendance, false, async (directory, db) =>
        {
            var scope = await GetAttendanceScopeAsync(directory, db, actor, token);
            var now = db.Clock.GetUtcNow().UtcDateTime;
            var zone = await SessionTimeZoneAsync(db, token);
            var scopedSessions = scope.Sessions(db);
            var participants = AttendanceParticipants(db).Where(p => p.StudentId == studentId);
            var own = from participant in participants
                      join session in scopedSessions on participant.ClassSessionId equals session.Id
                      select new { Participant = participant, session.Id, session.Group.Name, session.StartsAt, session.Status };

            if (!scope.IsOwner && !await own.AnyAsync(token))
            {
                var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(now, zone));
                if (!await TeacherStudentAssignments(db, scope.TeacherId!.Value, today)
                    .AnyAsync(x => x.Enrollment.StudentId == studentId, token))
                    throw new UnauthorizedAccessException();
            }

            var student = await db.Set<Student>().Where(s => s.Id == studentId)
                .Select(s => s.FirstName + " " + s.LastName).SingleOrDefaultAsync(token)
                ?? throw new UnauthorizedAccessException();
            var entries = await own.Where(x => x.StartsAt <= now &&
                    (x.Status == ClassSessionStatus.Scheduled ||
                     db.Set<AttendanceMark>().Any(m => m.ParticipantId == x.Participant.Id)))
                .OrderByDescending(x => x.StartsAt).ThenBy(x => x.Id).ToListAsync(token);
            var history = await LoadAttendanceHistoryAsync(directory, db, entries.Select(x => x.Participant.Id), zone, token);
            return new StudentAttendanceView(student, entries.Select(x =>
                new StudentAttendanceEntry(x.Id, x.Name, TimeZoneInfo.ConvertTimeFromUtc(x.StartsAt, zone),
                    ToAttendanceParticipant(x.Participant, history))).ToList(),
                DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(now, zone)));
        }, token);

    private sealed record AttendanceScope(bool IsOwner, Guid? TeacherId)
    {
        public IQueryable<ClassSession> Sessions(BusinessDb db) =>
            IsOwner ? db.Set<ClassSession>() : db.Set<ClassSession>().Where(s => s.TeacherId == TeacherId);
    }

    private static async Task<AttendanceScope> GetAttendanceScopeAsync(DirectoryDb directory, BusinessDb db,
        string actor, CancellationToken token)
    {
        if (await HasAccess(directory, actor, db.TenantId, AcademyRoles.Manage, token))
            return new AttendanceScope(true, null);
        var teacher = await LinkedTeacher(db, actor, token) ?? throw new UnauthorizedAccessException();
        return new AttendanceScope(false, teacher.Id);
    }

    private sealed class AttendanceParticipant
    {
        public Guid Id { get; init; }
        public Guid ClassSessionId { get; init; }
        public Guid StudentId { get; init; }
        public required string FirstName { get; init; }
        public required string LastName { get; init; }
        public bool Active { get; init; }
        public bool IsRecovery { get; init; }
        public bool ReleasedForRecovery { get; init; }
    }

    private static IQueryable<AttendanceParticipant> AttendanceParticipants(BusinessDb db) =>
        from p in db.Set<SessionParticipant>()
        where p.IsActive || db.Set<AttendanceMark>().Any(x => x.ParticipantId == p.Id)
        join student in db.Set<Student>() on p.StudentId equals student.Id
        select new AttendanceParticipant
        {
            Id = p.Id, ClassSessionId = p.ClassSessionId, StudentId = p.StudentId, FirstName = student.FirstName,
            LastName = student.LastName, Active = p.IsActive, IsRecovery = p.EnrollmentId == null,
            ReleasedForRecovery = p.ReleasedForRecovery
        };

    private static async Task<ILookup<Guid, AttendanceRevisionView>> LoadAttendanceHistoryAsync(
        DirectoryDb directory, BusinessDb db, IEnumerable<Guid> participants, TimeZoneInfo zone, CancellationToken token)
    {
        var ids = participants.ToArray();
        var revisions = await db.Set<AttendanceMark>().Where(m => ids.Contains(m.ParticipantId))
            .OrderByDescending(m => m.Revision).ToListAsync(token);
        var actorIds = revisions.Select(x => x.RecordedBy).Distinct().ToArray();
        var names = await directory.Users.Where(x => actorIds.Contains(x.Id))
            .ToDictionaryAsync(x => x.Id, x => x.Name == "" ? x.Email : x.Name, token);
        return revisions.ToLookup(m => m.ParticipantId, m => new AttendanceRevisionView(m.Revision, m.Status,
            names.GetValueOrDefault(m.RecordedBy) ?? "Usuario",
            TimeZoneInfo.ConvertTime(m.RecordedAt, zone).DateTime));
    }

    private static AttendanceParticipantView ToAttendanceParticipant(AttendanceParticipant p,
        ILookup<Guid, AttendanceRevisionView> history) =>
        new(p.Id, p.StudentId, $"{p.FirstName} {p.LastName}", p.Active, history[p.Id].ToList(), p.IsRecovery, p.ReleasedForRecovery);

    private static bool CanEditAttendance(ClassSessionStatus status, DateTime startsAt, DateTime now) =>
        status == ClassSessionStatus.Scheduled && startsAt <= now;
}

public sealed class AttendanceNotOpenException() : InvalidOperationException("Attendance is not open for this session.");
