using Academy.Domain.Academic;
using Academy.Domain.Students;
using Microsoft.EntityFrameworkCore;

namespace Academy.Infrastructure.Persistence;

public sealed record EnrollmentSlot(Guid Id, Guid GroupId, DayOfWeek Day, TimeOnly Start, TimeOnly End,
    DateOnly From, DateOnly? To, int Capacity);
public sealed record EnrollmentRow(string Student, string Group, DateOnly From, DateOnly? To, List<EnrollmentSlot> Slots, Guid Id, Guid GroupId, uint Version, bool Cancelled, Guid StudentId);
public sealed record EnrollmentsView(List<GroupOption> Students, List<GroupOption> Groups, List<EnrollmentSlot> Slots,
    List<EnrollmentRow> Enrollments, DateOnly Today,
    List<EnrollmentGroup> DirectoryGroups, List<EnrollmentSlot> DirectorySlots);
public sealed record EnrollmentGroup(Guid Id, string Name, Guid ServiceId, string Service,
    List<GroupOption> Levels, bool IsActive);
public sealed record EnrollmentSlotAvailability(Guid SlotId, int Capacity, int? MinimumFree, string? Issue)
{
    public bool Available => Issue == null;
}

public sealed partial class AcademyStore
{
    private const string ManageEnrollments = "enrollments.manage";

    public Task<EnrollmentsView> EnrollmentsAsync(string actor, Guid academy, CancellationToken token) =>
        WithTenantAccessAsync(actor, academy, ManageEnrollments, false, async db =>
        {
            var students = await db.Set<Student>().OrderBy(x => x.LastName).ThenBy(x => x.FirstName)
                .Select(x => new GroupOption(x.Id, x.FirstName + " " + x.LastName)).ToListAsync(token);
            var directoryGroups = await db.Set<ClassGroup>().OrderBy(x => x.Name).ThenBy(x => x.Id)
                .Select(x => new EnrollmentGroup(x.Id, x.Name, x.TeachingServiceId, x.Service.Name,
                    db.Set<ClassGroupEducationLevel>().Where(l => l.ClassGroupId == x.Id)
                        .OrderBy(l => l.Level.Name).Select(l => new GroupOption(l.EducationLevelId, l.Level.Name)).ToList(),
                    x.IsActive)).ToListAsync(token);
            var groups = directoryGroups.Where(x => x.IsActive).Select(x => new GroupOption(x.Id, x.Name)).ToList();
            var activeIds = groups.Select(x => x.Id).ToHashSet();
            var directorySlots = await db.Set<ClassSchedule>()
                .OrderBy(x => ((int)x.DayOfWeek + 6) % 7).ThenBy(x => x.StartTime).ThenByDescending(x => x.ValidFrom)
                .Select(x => new EnrollmentSlot(x.Id, x.ClassGroupId, x.DayOfWeek, x.StartTime, x.EndTime, x.ValidFrom, x.ValidTo, x.Capacity))
                .ToListAsync(token);
            var slots = directorySlots.Where(x => activeIds.Contains(x.GroupId)).ToList();
            var rows = await db.Set<Enrollment>().OrderByDescending(x => x.StartDate).ThenBy(x => x.Student.LastName)
                .Select(x => new EnrollmentRow(x.Student.FirstName + " " + x.Student.LastName, x.Group.Name,
                    x.StartDate, x.EndDate, db.Set<EnrollmentSchedule>().Where(l => l.EnrollmentId == x.Id)
                        .OrderBy(l => l.Schedule.DayOfWeek).ThenBy(l => l.Schedule.StartTime)
                        .Select(l => new EnrollmentSlot(l.ClassScheduleId, l.ClassGroupId, l.Schedule.DayOfWeek,
                            l.Schedule.StartTime, l.Schedule.EndTime, l.ValidFrom, l.ValidTo, l.Schedule.Capacity)).ToList(), x.Id, x.ClassGroupId, EF.Property<uint>(x, "Version"), x.IsCancelled, x.StudentId)).ToListAsync(token);
            return new EnrollmentsView(students, groups, slots, rows, DateOnly.FromDateTime(await AcademyLocalTimeAsync(db, token)),
                directoryGroups, directorySlots);
        }, token);

    // Read-only preview; registration still validates the complete selection inside its write transaction.
    public Task<List<EnrollmentSlotAvailability>> EnrollmentAvailabilityAsync(string actor, Guid academy, Guid groupId,
        Guid? studentId, DateOnly from, DateOnly? to, CancellationToken token) =>
        WithTenantAccessAsync(actor, academy, ManageEnrollments, false, async db =>
        {
            if (to <= from) return new List<EnrollmentSlotAvailability>();
            var slots = await db.Set<ClassSchedule>().Where(x => x.ClassGroupId == groupId && x.Group.IsActive)
                .OrderBy(x => x.DayOfWeek).ThenBy(x => x.StartTime).ToListAsync(token);
            var ids = slots.Select(x => x.Id).ToArray();
            var reservations = await db.Set<EnrollmentSchedule>().Where(x => ids.Contains(x.ClassScheduleId) &&
                    !x.Enrollment.IsCancelled && (x.ValidTo == null || from < x.ValidTo) &&
                    (to == null || x.ValidFrom < to))
                .Select(x => new { x.ClassScheduleId, x.ValidFrom, x.ValidTo }).ToListAsync(token);
            var result = new List<EnrollmentSlotAvailability>();
            foreach (var slot in slots)
            {
                if (slot.ValidFrom > from || (slot.ValidTo is DateOnly end && (to == null || to > end)) ||
                    !ClassSchedule.OccursWithin(slot.DayOfWeek, from, to))
                {
                    result.Add(new(slot.Id, slot.Capacity, null, "La franja no cubre toda la vigencia o no tiene clases en el periodo."));
                    continue;
                }

                var periods = reservations.Where(x => x.ClassScheduleId == slot.Id).Select(x => (x.ValidFrom, x.ValidTo));
                var (peak, firstFull) = RecurringOccupancy(slot, from, to, periods);
                var minimumFree = Math.Max(0, slot.Capacity - peak);
                if (firstFull is DateOnly full)
                {
                    result.Add(new(slot.Id, slot.Capacity, minimumFree, $"Completa el {full:dd/MM/yyyy}. No hay plazas durante toda la vigencia."));
                    continue;
                }

                string? issue = null;
                try
                {
                    // Guid.Empty allows the same capacity checks before a student is selected.
                    await ValidateEnrollmentSlotsAsync(db, studentId ?? Guid.Empty, groupId, from, to, [slot.Id], null, token);
                }
                catch (EnrollmentValidationException ex) { issue = ex.Message; }
                result.Add(new(slot.Id, slot.Capacity, minimumFree, issue));
            }
            return result;
        }, token);

    public Task<Guid> RegisterEnrollmentAsync(string actor, Guid academy, Guid studentId, Guid groupId, DateOnly from,
        DateOnly? to, IReadOnlyCollection<Guid> selectedSlots, CancellationToken token) =>
        WithTenantAccessAsync(actor, academy, ManageEnrollments, true, async db =>
        {
            var ids = selectedSlots.Distinct().ToArray();
            if (ids.Length == 0 || to <= from) throw new EnrollmentValidationException("Indica la vigencia y al menos una franja.");
            var student = await db.Set<Student>().SingleOrDefaultAsync(s => s.Id == studentId, token);
            if (student == null || !student.IsActiveOn(from) || (student.LeftOn is DateOnly left && (to == null || to > left)))
                throw new EnrollmentValidationException("La vigencia debe quedar dentro del periodo de alta del alumno.");
            if (!await db.Set<ClassGroup>().AnyAsync(x => x.Id == groupId && x.IsActive, token))
                throw new EnrollmentValidationException("Selecciona un grupo activo de la academia.");

            if (await db.Set<Enrollment>().AnyAsync(x => x.StudentId == studentId && x.ClassGroupId == groupId && !x.IsCancelled &&
                (x.EndDate == null || from < x.EndDate) && (to == null || x.StartDate < to), token))
                throw new EnrollmentValidationException("El alumno ya tiene una matrícula en ese grupo durante el periodo indicado.");
            var slots = await ValidateEnrollmentSlotsAsync(db, studentId, groupId, from, to, ids, null, token);

            var enrollment = new Enrollment
            {
                AcademyId = academy, StudentId = studentId, ClassGroupId = groupId, StartDate = from, EndDate = to,
                RegisteredAt = db.Clock.GetUtcNow()
            };
            db.Add(enrollment);
            db.AddRange(slots.Select(x => new EnrollmentSchedule
            {
                AcademyId = academy, EnrollmentId = enrollment.Id, ClassGroupId = groupId,
                ClassScheduleId = x.Id, ValidFrom = from, ValidTo = to
            }));
            await AddGroupAuditAsync(db, actor, enrollment.Id, "enrollment.created", token);
            await QueueAgendaRangeAsync(db, from, to, token);
            await db.SaveChangesAsync(token);
            await ReconcileEnrollmentRosterAsync(db, enrollment, from, to, token);
            return enrollment.Id;
        }, token);

    public Task<bool> ChangeEnrollmentSlotsAsync(string actor, Guid academy, Guid id, uint version, DateOnly effective,
        IReadOnlyCollection<Guid> selectedSlots, CancellationToken token, bool ownerReview = false) =>
        WithTenantAccessAsync(actor, academy, ManageEnrollments, true, async db =>
        {
            var enrollment = await LoadEnrollmentForChangeAsync(db, id, version, effective, token);
            var ids = selectedSlots.Distinct().ToArray();
            if (ids.Length == 0) throw new EnrollmentValidationException("Selecciona al menos una franja.");
            if (!await db.Set<ClassGroup>().AnyAsync(x => x.Id == enrollment.ClassGroupId && x.IsActive, token))
                throw new EnrollmentValidationException("El grupo debe estar activo para cambiar las franjas.");

            await InvalidateAdvanceNoticesAsync(db, FutureAdvanceNotices(db, db.Clock.GetUtcNow().UtcDateTime).Where(p =>
                p.EnrollmentId == id && p.Session.OriginDate >= effective && !ids.Contains(p.Session.ClassScheduleId)),
                actor, ownerReview, token);
            if (db.ChangeTracker.HasChanges()) await db.SaveChangesAsync(token);
            var slots = await ValidateEnrollmentSlotsAsync(db, enrollment.StudentId, enrollment.ClassGroupId,
                effective, enrollment.EndDate, ids, id, token);
            var now = await AcademyLocalTimeAsync(db, token);
            if (effective == DateOnly.FromDateTime(now) &&
                slots.Any(x => x.DayOfWeek == effective.DayOfWeek && x.StartTime <= TimeOnly.FromDateTime(now)))
                throw new EnrollmentValidationException("Una franja nueva ya ha comenzado ese día. Usa una fecha posterior.");
            var future = await FutureEnrollmentLinksAsync(db, id, effective, token);
            // Retain links already starting on the effective date when their selected slot remains.
            var retained = future.Where(x => x.ValidFrom == effective && ids.Contains(x.ClassScheduleId)).ToList();
            CloseEnrollmentLinks(db, future.Except(retained), effective);
            foreach (var link in retained) link.ValidTo = enrollment.EndDate;
            db.AddRange(slots.Where(slot => !retained.Any(x => x.ClassScheduleId == slot.Id))
                .Select(slot => new EnrollmentSchedule
                {
                    AcademyId = academy, EnrollmentId = id, ClassGroupId = enrollment.ClassGroupId,
                    ClassScheduleId = slot.Id, ValidFrom = effective, ValidTo = enrollment.EndDate
                }));
            if (!db.ChangeTracker.HasChanges()) return false;
            db.Entry(enrollment).Property(x => x.EndDate).IsModified = true;
            await AddGroupAuditAsync(db, actor, id, "enrollment.schedule_changed", token);
            await QueueAgendaRangeAsync(db, effective, enrollment.EndDate, token);
            await db.SaveChangesAsync(token);
            await ReconcileEnrollmentRosterAsync(db, enrollment, effective, enrollment.EndDate, token);
            return true;
        }, token);

    public Task<bool> EndEnrollmentAsync(string actor, Guid academy, Guid id, uint version, DateOnly effective,
        CancellationToken token, bool ownerReview = false) =>
        WithTenantAccessAsync(actor, academy, ManageEnrollments, true, async db =>
        {
            var enrollment = await LoadEnrollmentForChangeAsync(db, id, version, effective, token);
            await InvalidateAdvanceNoticesAsync(db, FutureAdvanceNotices(db, db.Clock.GetUtcNow().UtcDateTime)
                .Where(p => p.EnrollmentId == id && p.Session.OriginDate >= effective), actor, ownerReview, token);
            var previousEnd = enrollment.EndDate;
            if (effective == enrollment.StartDate)
            {
                enrollment.IsCancelled = true;
                await AddGroupAuditAsync(db, actor, id, "enrollment.cancelled", token);
            }
            else
            {
                CloseEnrollmentLinks(db, await FutureEnrollmentLinksAsync(db, id, effective, token), effective);
                enrollment.EndDate = effective;
                await AddGroupAuditAsync(db, actor, id, "enrollment.ended", token);
            }
            await QueueAgendaRangeAsync(db, effective, previousEnd, token);
            await db.SaveChangesAsync(token);
            await ReconcileEnrollmentRosterAsync(db, enrollment, effective, previousEnd, token);
            return true;
        }, token);

    private static async Task<Enrollment> LoadEnrollmentForChangeAsync(BusinessDb db, Guid id, uint version,
        DateOnly effective, CancellationToken token)
    {
        var enrollment = await db.Set<Enrollment>().SingleOrDefaultAsync(x => x.Id == id, token)
            ?? throw new UnauthorizedAccessException();
        if (db.Entry(enrollment).Property<uint>("Version").CurrentValue != version)
            throw new DbUpdateConcurrencyException();
        var now = await AcademyLocalTimeAsync(db, token);
        var today = DateOnly.FromDateTime(now);
        if (enrollment.IsCancelled || effective < today || effective < enrollment.StartDate || effective >= enrollment.EndDate)
            throw new EnrollmentValidationException("Elige una fecha de hoy en adelante dentro de la vigencia de la matrícula.");
        if (effective == today)
        {
            var localTime = TimeOnly.FromDateTime(now);
            if (await db.Set<EnrollmentSchedule>().AnyAsync(x => x.EnrollmentId == id && x.ValidFrom <= today &&
                (x.ValidTo == null || today < x.ValidTo) && x.Schedule.DayOfWeek == today.DayOfWeek &&
                x.Schedule.StartTime <= localTime, token))
                throw new EnrollmentValidationException("Ese día ya ha comenzado una clase. Usa una fecha posterior.");
        }
        return enrollment;
    }

    private static Task<List<EnrollmentSchedule>> FutureEnrollmentLinksAsync(BusinessDb db, Guid id, DateOnly effective,
        CancellationToken token) =>
        db.Set<EnrollmentSchedule>().Where(x => x.EnrollmentId == id && (x.ValidTo == null || x.ValidTo > effective))
            .ToListAsync(token);

    private static void CloseEnrollmentLinks(BusinessDb db, IEnumerable<EnrollmentSchedule> links, DateOnly effective)
    {
        foreach (var link in links)
        {
            if (link.ValidFrom >= effective) db.Remove(link);
            else link.ValidTo = effective;
        }
    }

    private static async Task<List<ClassSchedule>> ValidateEnrollmentSlotsAsync(BusinessDb db, Guid studentId,
        Guid groupId, DateOnly from, DateOnly? to, Guid[] ids, Guid? excluded, CancellationToken token)
    {
        var slots = await db.Set<ClassSchedule>().Where(x => x.ClassGroupId == groupId && ids.Contains(x.Id))
            .OrderBy(x => x.Id).ToListAsync(token);
        if (slots.Count != ids.Length || slots.Any(x => x.ValidFrom > from ||
            (x.ValidTo is DateOnly end && (to == null || to > end)) || !ClassSchedule.OccursWithin(x.DayOfWeek, from, to)))
            throw new EnrollmentValidationException("Cada franja seleccionada debe cubrir el periodo indicado y tener al menos una clase.");
        var prior = await db.Set<EnrollmentSchedule>().Where(x => x.Enrollment.StudentId == studentId && !x.Enrollment.IsCancelled && x.EnrollmentId != excluded &&
                (x.ValidTo == null || from < x.ValidTo) && (to == null || x.ValidFrom < to))
            .Select(x => new EnrollmentSlot(x.ClassScheduleId, x.ClassGroupId, x.Schedule.DayOfWeek,
                x.Schedule.StartTime, x.Schedule.EndTime, x.ValidFrom, x.ValidTo, x.Schedule.Capacity)).ToListAsync(token);
        foreach (var slot in slots)
        {
            if (prior.Any(x => Overlaps(slot, from, to, x)))
                throw new EnrollmentValidationException("Una de las franjas se solapa con el horario del alumno.");
            prior.Add(new EnrollmentSlot(slot.Id, groupId, slot.DayOfWeek, slot.StartTime, slot.EndTime, from, to, slot.Capacity));
        }

        var reservations = await db.Set<EnrollmentSchedule>().Where(x => ids.Contains(x.ClassScheduleId) && !x.Enrollment.IsCancelled && x.EnrollmentId != excluded &&
                (x.ValidTo == null || from < x.ValidTo) && (to == null || x.ValidFrom < to))
            .Select(x => new { x.ClassScheduleId, x.ValidFrom, x.ValidTo }).ToListAsync(token);
        foreach (var slot in slots)
        {
            var periods = reservations.Where(x => x.ClassScheduleId == slot.Id).Select(x => (x.ValidFrom, x.ValidTo));
            if (RecurringOccupancy(slot, from, to, periods).FirstFull != null)
                throw new EnrollmentValidationException("Una de las franjas no tiene plazas durante toda la vigencia.");
        }
        var now = db.Clock.GetUtcNow().UtcDateTime;
        var zone = await SessionTimeZoneAsync(db, token);
        var recoverySessions = await db.Set<RecoveryBooking>().Where(b =>
                b.Status == RecoveryBookingStatus.Reserved && b.Target.StudentId == studentId &&
                b.Target.Session.StartsAt > now && b.Target.Session.OriginDate >= from &&
                (to == null || b.Target.Session.OriginDate < to))
            .Select(b => new { b.Target.Session.OriginDate, b.Target.Session.StartsAt, b.Target.Session.EndsAt })
            .ToListAsync(token);
        if (recoverySessions.Any(s => slots.Any(slot => slot.DayOfWeek == s.OriginDate.DayOfWeek &&
            slot.StartTime < TimeOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(s.EndsAt, zone)) &&
            TimeOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(s.StartsAt, zone)) < slot.EndTime)))
            throw new EnrollmentValidationException("Una de las franjas se solapa con una recuperación reservada.");

        var sessionsWithBookings = await db.Set<ClassSession>().Where(s => s.StartsAt > now &&
                ids.Contains(s.ClassScheduleId) && s.OriginDate >= from && (to == null || s.OriginDate < to) &&
                db.Set<SessionParticipant>().Any(p => p.ClassSessionId == s.Id && p.IsActive && p.EnrollmentId == null))
            .ToListAsync(token);
        foreach (var session in sessionsWithBookings)
        {
            var alreadyCounted = excluded != null && await db.Set<EnrollmentSchedule>().AnyAsync(x =>
                x.EnrollmentId == excluded && x.ClassScheduleId == session.ClassScheduleId && !x.Enrollment.IsCancelled &&
                x.ValidFrom <= session.OriginDate && (x.ValidTo == null || session.OriginDate < x.ValidTo), token);
            if (!alreadyCounted && await RecoveryOccupancy(db, session, token) >= session.Capacity)
                throw new EnrollmentValidationException($"La sesión del {session.OriginDate:dd/MM/yyyy} tiene el aforo cubierto por recuperaciones reservadas.");
        }
        return slots;
    }

    private static bool Overlaps(ClassSchedule slot, DateOnly from, DateOnly? to, EnrollmentSlot other) =>
        slot.DayOfWeek == other.Day && slot.StartTime < other.End && other.Start < slot.EndTime &&
        ClassSchedule.OccursWithin(slot.DayOfWeek, other.From > from ? other.From : from, Earlier(to, other.To));

    private static (int Peak, DateOnly? FirstFull) RecurringOccupancy(ClassSchedule slot, DateOnly from, DateOnly? to,
        IEnumerable<(DateOnly From, DateOnly? To)> periods)
    {
        var changes = new SortedDictionary<DateOnly, int> { [from] = 0 };
        foreach (var period in periods)
        {
            RecordChange(period.From > from ? period.From : from, 1);
            if (Earlier(period.To, to) is DateOnly end) RecordChange(end, -1);
        }
        var checkpoints = changes.ToArray();
        var occupied = 0;
        var peak = 0;
        DateOnly? firstFull = null;
        for (var index = 0; index < checkpoints.Length; index++)
        {
            var (day, delta) = checkpoints[index];
            occupied += delta;
            var until = index + 1 < checkpoints.Length ? checkpoints[index + 1].Key : to;
            if (!ClassSchedule.OccursWithin(slot.DayOfWeek, day, until)) continue;
            peak = Math.Max(peak, occupied);
            if (occupied >= slot.Capacity && firstFull == null)
                firstFull = day.AddDays(((int)slot.DayOfWeek - (int)day.DayOfWeek + 7) % 7);
        }
        return (peak, firstFull);

        void RecordChange(DateOnly day, int delta) => changes[day] = changes.GetValueOrDefault(day) + delta;
    }

    private static DateOnly? Earlier(DateOnly? first, DateOnly? second) =>
        first == null || (second != null && second < first) ? second : first;
}

public sealed class EnrollmentValidationException(string message) : ArgumentException(message);
