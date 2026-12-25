using Academy.Domain.Academic;
using Microsoft.EntityFrameworkCore;

namespace Academy.Infrastructure.Persistence;

public sealed record GroupOption(Guid Id, string Name, bool IsActive = true);
public sealed record GroupLevelOption(Guid Id, string Name, LevelCategory Category, bool IsActive = true);
public sealed record GroupRow(Guid Id, string Name, string Service, List<string> Subjects, List<string> Levels,
    Guid ServiceId, List<Guid> SubjectIds, List<Guid> LevelIds, bool IsActive, uint Version)
{
    public IReadOnlyList<GroupScheduleSummary> WeeklySchedule { get; init; } = [];
    public int EnrolledStudents { get; init; }
}

public sealed record GroupScheduleSummary(Guid GroupId, DayOfWeek Day, TimeOnly Start, TimeOnly End, string Teacher);
public sealed record ClassroomRow(Guid Id, string Name, int Capacity, bool IsActive = true, uint Version = 0);
public sealed record GroupsView(List<GroupRow> Groups, List<ClassroomRow> Rooms, List<GroupOption> Services,
    List<GroupOption> Subjects, List<GroupLevelOption> Levels);

public sealed partial class AcademyStore
{
    private const string ManageGroups = "groups.manage";

    public Task<GroupsView> GroupsAsync(string actor, Guid academy, CancellationToken token) =>
        WithTenantAccessAsync(actor, academy, ManageGroups, false, async db =>
        {
            var groups = await db.Set<ClassGroup>().OrderBy(x => x.Name).ThenBy(x => x.Id)
                .Select(x => new GroupRow(x.Id, x.Name, x.Service.Name,
                    db.Set<ClassGroupSubject>().Where(y => y.ClassGroupId == x.Id).OrderBy(y => y.Subject.Name)
                        .Select(y => y.Subject.Name).ToList(),
                    db.Set<ClassGroupEducationLevel>().Where(y => y.ClassGroupId == x.Id).OrderBy(y => y.Level.Name)
                        .Select(y => y.Level.Name).ToList(),
                    x.TeachingServiceId,
                    db.Set<ClassGroupSubject>().Where(y => y.ClassGroupId == x.Id).Select(y => y.SubjectId).ToList(),
                    db.Set<ClassGroupEducationLevel>().Where(y => y.ClassGroupId == x.Id).Select(y => y.EducationLevelId).ToList(),
                    x.IsActive, EF.Property<uint>(x, "Version"))).ToListAsync(token);
            var rooms = await db.Set<Classroom>().OrderBy(x => x.Name).ThenBy(x => x.Id)
                .Select(x => new ClassroomRow(x.Id, x.Name, x.Capacity, x.IsActive, EF.Property<uint>(x, "Version"))).ToListAsync(token);
            var services = await db.Set<TeachingService>().OrderByDescending(x => x.IsActive).ThenBy(x => x.Name)
                .Select(x => new GroupOption(x.Id, x.Name, x.IsActive)).ToListAsync(token);
            var subjects = await db.Set<Subject>().OrderByDescending(x => x.IsActive).ThenBy(x => x.Name)
                .Select(x => new GroupOption(x.Id, x.Name, x.IsActive)).ToListAsync(token);
            var levels = await db.Set<EducationLevel>().OrderByDescending(x => x.IsActive).ThenBy(x => x.Category)
                .ThenBy(x => x.SortOrder).ThenBy(x => x.Name)
                .Select(x => new GroupLevelOption(x.Id, x.Name, x.Category, x.IsActive)).ToListAsync(token);
            var today = DateOnly.FromDateTime(await AcademyLocalTimeAsync(db, token));
            var schedules = await db.Set<ClassSchedule>()
                .Where(x => x.ValidFrom <= today && (x.ValidTo == null || today < x.ValidTo))
                .OrderBy(x => (7 + (int)x.DayOfWeek - 1) % 7)
                .ThenBy(x => x.StartTime).ThenBy(x => x.EndTime).ThenBy(x => x.Teacher.Name).ThenBy(x => x.Id)
                .Select(x => new GroupScheduleSummary(x.ClassGroupId, x.DayOfWeek, x.StartTime, x.EndTime, x.Teacher.Name))
                .ToListAsync(token);
            var schedulesByGroup = schedules.ToLookup(x => x.GroupId);
            var enrolledByGroup = await db.Set<Enrollment>()
                .Where(x => !x.IsCancelled && x.StartDate <= today && (x.EndDate == null || today < x.EndDate))
                .GroupBy(x => x.ClassGroupId)
                .Select(group => new { GroupId = group.Key, Count = group.Select(x => x.StudentId).Distinct().Count() })
                .ToDictionaryAsync(x => x.GroupId, x => x.Count, token);

            var summaries = groups.Select(group => group with
            {
                WeeklySchedule = schedulesByGroup[group.Id].ToArray(),
                EnrolledStudents = enrolledByGroup.GetValueOrDefault(group.Id)
            }).ToList();
            return new GroupsView(summaries, rooms, services, subjects, levels);
        }, token);

    public Task<Guid> AddGroupAsync(string actor, Guid academy, string name, Guid serviceId,
        IReadOnlyCollection<Guid> subjectIds, IReadOnlyCollection<Guid> levelIds, CancellationToken token) =>
        WithTenantAccessAsync(actor, academy, ManageGroups, true, async db =>
        {
            var subjects = subjectIds.Distinct().ToArray();
            var levels = levelIds.Distinct().ToArray();
            if (!await db.Set<TeachingService>().AnyAsync(x => x.Id == serviceId && x.IsActive, token) ||
                await db.Set<Subject>().CountAsync(x => subjects.Contains(x.Id) && x.IsActive, token) != subjects.Length ||
                await db.Set<EducationLevel>().CountAsync(x => levels.Contains(x.Id) && x.IsActive, token) != levels.Length)
                throw new ArgumentException("Selected catalog entries must be active in the academy.");

            var group = new ClassGroup { AcademyId = academy, Name = AcademicName(name), TeachingServiceId = serviceId };
            db.Add(group);
            db.AddRange(subjects.Select(id => new ClassGroupSubject
            {
                AcademyId = academy, ClassGroupId = group.Id, SubjectId = id
            }));
            db.AddRange(levels.Select(id => new ClassGroupEducationLevel
            {
                AcademyId = academy, ClassGroupId = group.Id, EducationLevelId = id
            }));
            await AddGroupAuditAsync(db, actor, group.Id, "class_group.created", token);
            await db.SaveChangesAsync(token);
            return group.Id;
        }, token);

    public Task<Guid> AddClassroomAsync(string actor, Guid academy, string name, int capacity, CancellationToken token) =>
        WithTenantAccessAsync(actor, academy, ManageGroups, true, async db =>
        {
            if (capacity <= 0) throw new ArgumentOutOfRangeException(nameof(capacity));
            var room = new Classroom { AcademyId = academy, Name = AcademicName(name), Capacity = capacity };
            db.Add(room);
            await AddGroupAuditAsync(db, actor, room.Id, "classroom.created", token);
            await db.SaveChangesAsync(token);
            return room.Id;
        }, token);

    public Task<bool> UpdateGroupAsync(string actor, Guid academy, Guid id, uint version, string name, Guid serviceId,
        IReadOnlyCollection<Guid> subjectIds, IReadOnlyCollection<Guid> levelIds, bool active, CancellationToken token,
        bool ownerReview = false) =>
        WithTenantAccessAsync(actor, academy, ManageGroups, true, async db =>
        {
            var group = await db.Set<ClassGroup>().SingleOrDefaultAsync(x => x.Id == id, token)
                ?? throw new UnauthorizedAccessException();
            var entry = db.Entry(group);
            if (entry.Property<uint>("Version").CurrentValue != version) throw new DbUpdateConcurrencyException();

            var subjectLinks = await db.Set<ClassGroupSubject>().Where(x => x.ClassGroupId == id).ToListAsync(token);
            var levelLinks = await db.Set<ClassGroupEducationLevel>().Where(x => x.ClassGroupId == id).ToListAsync(token);
            var newSubjects = subjectIds.Except(subjectLinks.Select(x => x.SubjectId)).ToArray();
            var newLevels = levelIds.Except(levelLinks.Select(x => x.EducationLevelId)).ToArray();
            if ((serviceId != group.TeachingServiceId &&
                    !await db.Set<TeachingService>().AnyAsync(x => x.Id == serviceId && x.IsActive, token)) ||
                await db.Set<Subject>().CountAsync(x => newSubjects.Contains(x.Id) && x.IsActive, token) != newSubjects.Length ||
                await db.Set<EducationLevel>().CountAsync(x => newLevels.Contains(x.Id) && x.IsActive, token) != newLevels.Length)
                throw new ArgumentException("Selected catalog entries must be active in the academy.");

            var now = db.Clock.GetUtcNow().UtcDateTime;
            if ((!active || serviceId != group.TeachingServiceId || !levelIds.ToHashSet().SetEquals(levelLinks.Select(x => x.EducationLevelId))) &&
                await db.Set<RecoveryBooking>().AnyAsync(b => b.Status == RecoveryBookingStatus.Reserved &&
                    b.Target.ClassGroupId == id && b.Target.Session.StartsAt > now, token))
                throw new RecoveryBookingException("Reprograma o cancela las recuperaciones pendientes antes de cambiar el servicio, el nivel o el estado del grupo.");

            if (serviceId != group.TeachingServiceId || !active && group.IsActive)
                await InvalidateAdvanceNoticesAsync(db, FutureAdvanceNotices(db, now).Where(p => p.ClassGroupId == id),
                    actor, ownerReview, token);

            var changesAgenda = serviceId != group.TeachingServiceId || active != group.IsActive;
            group.Name = AcademicName(name);
            group.TeachingServiceId = serviceId;
            group.IsActive = active;
            db.RemoveRange(subjectLinks.Where(x => !subjectIds.Contains(x.SubjectId)));
            db.RemoveRange(levelLinks.Where(x => !levelIds.Contains(x.EducationLevelId)));
            db.AddRange(newSubjects.Select(subjectId => new ClassGroupSubject
            {
                AcademyId = academy, ClassGroupId = id, SubjectId = subjectId
            }));
            db.AddRange(newLevels.Select(levelId => new ClassGroupEducationLevel
            {
                AcademyId = academy, ClassGroupId = id, EducationLevelId = levelId
            }));
            if (!db.ChangeTracker.HasChanges()) return false;
            // Update the aggregate version even when only its associations changed.
            entry.Property(x => x.Name).IsModified = true;
            await AddGroupAuditAsync(db, actor, id, "class_group.updated", token);
            if (changesAgenda) await QueueAgendaRangeAsync(db, null, null, token);
            await db.SaveChangesAsync(token);
            return true;
        }, token);

    public Task<bool> UpdateClassroomAsync(string actor, Guid academy, Guid id, uint version, string name,
        int capacity, bool active, CancellationToken token) =>
        WithTenantAccessAsync(actor, academy, ManageGroups, true, async db =>
        {
            if (capacity <= 0) throw new ArgumentOutOfRangeException(nameof(capacity));
            var room = await db.Set<Classroom>().SingleOrDefaultAsync(x => x.Id == id, token)
                ?? throw new UnauthorizedAccessException();
            if (db.Entry(room).Property<uint>("Version").CurrentValue != version) throw new DbUpdateConcurrencyException();
            if (capacity < room.Capacity)
            {
                var zoneId = await db.Set<Organization>().Where(x => x.Id == academy).Select(x => x.TimeZone).SingleAsync(token);
                var localNow = TimeZoneInfo.ConvertTime(db.Clock.GetUtcNow(), TimeZoneInfo.FindSystemTimeZoneById(zoneId));
                var today = DateOnly.FromDateTime(localNow.DateTime);
                var localTime = TimeOnly.FromDateTime(localNow.DateTime);
                var candidates = await db.Set<ClassSchedule>().Where(x => x.ClassroomId == id && x.Capacity > capacity &&
                    (x.ValidTo == null || x.ValidTo > today)).ToListAsync(token);
                if (candidates.Any(x =>
                    ClassSchedule.OccursWithin(x.DayOfWeek,
                        x.ValidFrom > today ? x.ValidFrom : x.EndTime <= localTime ? today.AddDays(1) : today, x.ValidTo)))
                    throw new ClassroomCapacityException();
            }

            room.Name = AcademicName(name);
            room.Capacity = capacity;
            room.IsActive = active;
            if (!db.ChangeTracker.HasChanges()) return false;
            await AddGroupAuditAsync(db, actor, id, "classroom.updated", token);
            await db.SaveChangesAsync(token);
            return true;
        }, token);

    private static async Task AddGroupAuditAsync(BusinessDb db, string actor, Guid id, string action, CancellationToken token)
    {
        var profile = await db.Profiles.Select(p => p.Id).SingleAsync(token);
        db.Audit.Add(new()
        {
            AcademyId = db.TenantId, ProfileId = profile, ActorId = actor, SubjectId = id.ToString(), Action = action
        });
    }
}

public sealed class ClassroomCapacityException() : InvalidOperationException("A scheduled class exceeds the proposed room capacity.");
