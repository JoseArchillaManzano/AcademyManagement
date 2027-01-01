using Academy.Domain.Billing;
using Academy.Domain.Teachers;
using Academy.Domain.Academic;
using Academy.Domain.Students;
using Academy.Domain.Academies;
using Microsoft.EntityFrameworkCore;

namespace Academy.Infrastructure.Persistence;

public sealed class AuditEntry
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid AcademyId { get; set; }
    public Guid ProfileId { get; set; }
    public required string ActorId { get; set; }
    public required string Action { get; set; }
    public string? SubjectId { get; set; }
    public DateTimeOffset OccurredAt { get; set; }
}

public sealed partial class BusinessDb(DbContextOptions<BusinessDb> options, Guid academyId) : DbContext(options)
{
    public DbSet<AcademyProfile> Profiles => Set<AcademyProfile>();
    public DbSet<AuditEntry> Audit => Set<AuditEntry>();
    public Guid TenantId => academyId;

    protected override void OnModelCreating(ModelBuilder builder)
    {
        builder.Entity<Organization>().ToTable("Organizations", t => t.ExcludeFromMigrations());
        var agenda = builder.Entity<AgendaReconciliation>();
        agenda.HasKey(x => new { x.AcademyId, x.Month });
        agenda.HasQueryFilter(x => x.AcademyId == TenantId);
        agenda.Property(x => x.Issue).HasMaxLength(24);
        agenda.HasOne<Organization>().WithMany().HasForeignKey(x => x.AcademyId);
        var profile = builder.Entity<AcademyProfile>();
        profile.HasQueryFilter(x => x.AcademyId == TenantId);
        profile.HasIndex(x => x.AcademyId).IsUnique();
        profile.HasAlternateKey(x => new { x.AcademyId, x.Id });
        profile.Property(x => x.Name).HasMaxLength(160);
        profile.Property(x => x.RecoveryPolicy).HasDefaultValue(RecoveryGrantPolicy.AutomaticForExcused);
        profile.ToTable(t => t.HasCheckConstraint("CK_AcademyProfile_RecoveryPolicy", "\"RecoveryPolicy\" IN (0, 1, 2)"));
        profile.Property(x => x.Version).IsConcurrencyToken();
        profile.Property(x => x.AcademyId).IsConcurrencyToken();
        profile.HasOne<Organization>().WithMany().HasForeignKey(x => x.AcademyId).OnDelete(DeleteBehavior.Restrict);
        var student = builder.Entity<Student>();
        student.HasQueryFilter(x => x.AcademyId == TenantId);
        student.Property(x => x.Email).HasMaxLength(256);
        student.Property(x => x.Phone).HasMaxLength(40);
        student.HasAlternateKey(x => new { x.AcademyId, x.Id });
        student.Property<uint>("Version").IsRowVersion();
        student.HasOne<Organization>().WithMany().HasForeignKey(x => x.AcademyId).OnDelete(DeleteBehavior.Restrict);
        student.HasIndex(x => new { x.AcademyId, x.LastName, x.FirstName });
        var guardian = builder.Entity<Guardian>();
        guardian.HasQueryFilter(x => x.AcademyId == TenantId);
        guardian.Property<uint>("Version").IsRowVersion();
        guardian.Property(x => x.Email).HasMaxLength(256);
        guardian.Property(x => x.Phone).HasMaxLength(40);
        guardian.HasAlternateKey(x => new { x.AcademyId, x.Id });
        guardian.HasOne<Organization>().WithMany().HasForeignKey(x => x.AcademyId).OnDelete(DeleteBehavior.Restrict);
        var link = builder.Entity<StudentGuardian>();
        link.HasQueryFilter(x => x.AcademyId == TenantId);
        link.HasKey(x => new { x.AcademyId, x.StudentId, x.GuardianId });
        link.HasOne<Student>().WithMany().HasForeignKey(x => new { x.AcademyId, x.StudentId })
            .HasPrincipalKey(x => new { x.AcademyId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        link.HasOne(x => x.Guardian).WithMany().HasForeignKey(x => new { x.AcademyId, x.GuardianId })
            .HasPrincipalKey(x => new { x.AcademyId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        var year = builder.Entity<AcademicYear>();
        year.HasQueryFilter(x => x.AcademyId == TenantId);
        year.HasAlternateKey(x => new { x.AcademyId, x.Id });
        year.HasIndex(x => new { x.AcademyId, x.Name }).IsUnique();
        year.Property(x => x.Name).HasMaxLength(120);
        year.ToTable(t => t.HasCheckConstraint("CK_AcademicYear_Dates", "\"EndDate\" > \"StartDate\""));
        year.HasOne<Organization>().WithMany().HasForeignKey(x => x.AcademyId).OnDelete(DeleteBehavior.Restrict);
        var level = builder.Entity<EducationLevel>();
        level.HasQueryFilter(x => x.AcademyId == TenantId);
        level.HasAlternateKey(x => new { x.AcademyId, x.Id });
        level.HasIndex(x => new { x.AcademyId, x.Category, x.Name }).IsUnique();
        level.Property(x => x.Name).HasMaxLength(120);
        level.Property<uint>("Version").IsRowVersion();
        level.HasOne<Organization>().WithMany().HasForeignKey(x => x.AcademyId).OnDelete(DeleteBehavior.Restrict);
        var academicRecord = builder.Entity<StudentAcademicRecord>();
        academicRecord.HasQueryFilter(x => x.AcademyId == TenantId);
        academicRecord.HasKey(x => new { x.AcademyId, x.StudentId, x.AcademicYearId });
        academicRecord.HasOne<Student>().WithMany().HasForeignKey(x => new { x.AcademyId, x.StudentId })
            .HasPrincipalKey(x => new { x.AcademyId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        academicRecord.HasOne(x => x.AcademicYear).WithMany().HasForeignKey(x => new { x.AcademyId, x.AcademicYearId })
            .HasPrincipalKey(x => new { x.AcademyId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        academicRecord.HasOne(x => x.EducationLevel).WithMany().HasForeignKey(x => new { x.AcademyId, x.EducationLevelId })
            .HasPrincipalKey(x => new { x.AcademyId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        var teacher = builder.Entity<Teacher>();
        teacher.HasQueryFilter(x => x.AcademyId == TenantId);
        teacher.HasAlternateKey(x => new { x.AcademyId, x.Id });
        teacher.HasIndex(x => new { x.AcademyId, x.UserId }).IsUnique();
        teacher.Property<uint>("Version").IsRowVersion();
        teacher.Property(x => x.Name).HasMaxLength(160);
        teacher.Property(x => x.Email).HasMaxLength(256);
        teacher.Property(x => x.Phone).HasMaxLength(40);
        teacher.HasOne<Organization>().WithMany().HasForeignKey(x => x.AcademyId).OnDelete(DeleteBehavior.Restrict);
        builder.Entity<ApplicationUser>().ToTable("AspNetUsers", t => t.ExcludeFromMigrations());
        teacher.HasOne<ApplicationUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
        var rate = builder.Entity<TeacherRate>();
        rate.HasQueryFilter(x => x.AcademyId == TenantId);
        rate.HasIndex(x => new { x.AcademyId, x.TeacherId, x.ValidFrom }).IsUnique();
        rate.Property(x => x.PricePerHour).HasPrecision(12, 4);
        rate.HasOne<Teacher>().WithMany().HasForeignKey(x => new { x.AcademyId, x.TeacherId })
            .HasPrincipalKey(x => new { x.AcademyId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        rate.ToTable(t =>
        {
            t.HasCheckConstraint("CK_TeacherRate_Dates", "\"ValidTo\" IS NULL OR \"ValidTo\" > \"ValidFrom\"");
            t.HasCheckConstraint("CK_TeacherRate_Price", "\"PricePerHour\" >= 0");
        });
        var subject = builder.Entity<Subject>();
        subject.HasQueryFilter(x => x.AcademyId == TenantId);
        subject.HasAlternateKey(x => new { x.AcademyId, x.Id });
        subject.HasIndex(x => new { x.AcademyId, x.NormalizedName }).IsUnique();
        subject.Property(x => x.Name).HasMaxLength(120);
        subject.Property<uint>("Version").IsRowVersion();
        subject.HasOne<Organization>().WithMany().HasForeignKey(x => x.AcademyId).OnDelete(DeleteBehavior.Restrict);
        var service = builder.Entity<TeachingService>();
        service.HasQueryFilter(x => x.AcademyId == TenantId);
        service.HasAlternateKey(x => new { x.AcademyId, x.Id });
        service.HasIndex(x => new { x.AcademyId, x.NormalizedName }).IsUnique();
        service.Property(x => x.Name).HasMaxLength(120);
        service.Property<uint>("Version").IsRowVersion();
        service.Property(x => x.Description).HasMaxLength(500);
        service.HasOne<Organization>().WithMany().HasForeignKey(x => x.AcademyId).OnDelete(DeleteBehavior.Restrict);
        var serviceRate = builder.Entity<HourlyRate>();
        serviceRate.HasQueryFilter(x => x.AcademyId == TenantId);
        serviceRate.HasIndex(x => new { x.AcademyId, x.TeachingServiceId, x.ValidFrom }).HasFilter("NOT \"IsArchived\"").IsUnique();
        serviceRate.Property<uint>("Version").IsRowVersion();
        serviceRate.Property(x => x.PricePerHour).HasPrecision(12, 4);
        serviceRate.HasOne<TeachingService>().WithMany().HasForeignKey(x => new { x.AcademyId, x.TeachingServiceId })
            .HasPrincipalKey(x => new { x.AcademyId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        serviceRate.ToTable(t =>
        {
            t.HasCheckConstraint("CK_HourlyRate_Dates", "\"ValidTo\" IS NULL OR \"ValidTo\" > \"ValidFrom\"");
            t.HasCheckConstraint("CK_HourlyRate_Price", "\"PricePerHour\" >= 0");
        });
        var group = builder.Entity<ClassGroup>();
        group.HasQueryFilter(x => x.AcademyId == TenantId);
        group.HasAlternateKey(x => new { x.AcademyId, x.Id });
        group.HasIndex(x => new { x.AcademyId, x.TeachingServiceId, x.IsActive });
        group.Property(x => x.Name).HasMaxLength(120);
        group.Property<uint>("Version").IsRowVersion();
        group.HasOne(x => x.Service).WithMany().HasForeignKey(x => new { x.AcademyId, x.TeachingServiceId })
            .HasPrincipalKey(x => new { x.AcademyId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        var groupSubject = builder.Entity<ClassGroupSubject>();
        groupSubject.HasQueryFilter(x => x.AcademyId == TenantId);
        groupSubject.HasKey(x => new { x.AcademyId, x.ClassGroupId, x.SubjectId });
        groupSubject.HasOne<ClassGroup>().WithMany().HasForeignKey(x => new { x.AcademyId, x.ClassGroupId })
            .HasPrincipalKey(x => new { x.AcademyId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        groupSubject.HasOne(x => x.Subject).WithMany().HasForeignKey(x => new { x.AcademyId, x.SubjectId })
            .HasPrincipalKey(x => new { x.AcademyId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        var groupLevel = builder.Entity<ClassGroupEducationLevel>();
        groupLevel.HasQueryFilter(x => x.AcademyId == TenantId);
        groupLevel.HasKey(x => new { x.AcademyId, x.ClassGroupId, x.EducationLevelId });
        groupLevel.HasOne<ClassGroup>().WithMany().HasForeignKey(x => new { x.AcademyId, x.ClassGroupId })
            .HasPrincipalKey(x => new { x.AcademyId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        groupLevel.HasOne(x => x.Level).WithMany().HasForeignKey(x => new { x.AcademyId, x.EducationLevelId })
            .HasPrincipalKey(x => new { x.AcademyId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        var classroom = builder.Entity<Classroom>();
        classroom.HasQueryFilter(x => x.AcademyId == TenantId);
        classroom.HasAlternateKey(x => new { x.AcademyId, x.Id });
        classroom.Property(x => x.Name).HasMaxLength(120);
        classroom.Property<uint>("Version").IsRowVersion();
        classroom.ToTable(t => t.HasCheckConstraint("CK_Classroom_Capacity", "\"Capacity\" > 0"));
        classroom.HasOne<Organization>().WithMany().HasForeignKey(x => x.AcademyId).OnDelete(DeleteBehavior.Restrict);
        var schedule = builder.Entity<ClassSchedule>();
        schedule.HasQueryFilter(x => x.AcademyId == TenantId);
        schedule.HasAlternateKey(x => new { x.AcademyId, x.Id });
        schedule.Property<uint>("Version").IsRowVersion();
        schedule.HasOne<ClassSchedule>().WithMany().HasForeignKey(x => new { x.AcademyId, x.PreviousScheduleId })
            .HasPrincipalKey(x => new { x.AcademyId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        schedule.HasIndex(x => new { x.AcademyId, x.TeacherId, x.DayOfWeek, x.ValidFrom });
        schedule.HasIndex(x => new { x.AcademyId, x.ClassroomId, x.DayOfWeek, x.ValidFrom });
        schedule.HasOne(x => x.Group).WithMany().HasForeignKey(x => new { x.AcademyId, x.ClassGroupId })
            .HasPrincipalKey(x => new { x.AcademyId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        schedule.HasOne(x => x.Teacher).WithMany().HasForeignKey(x => new { x.AcademyId, x.TeacherId })
            .HasPrincipalKey(x => new { x.AcademyId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        schedule.HasOne(x => x.Classroom).WithMany().HasForeignKey(x => new { x.AcademyId, x.ClassroomId })
            .HasPrincipalKey(x => new { x.AcademyId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        schedule.ToTable(t =>
        {
            t.HasCheckConstraint("CK_ClassSchedule_Dates", "\"ValidTo\" IS NULL OR \"ValidTo\" > \"ValidFrom\"");
            t.HasCheckConstraint("CK_ClassSchedule_Times", "\"EndTime\" > \"StartTime\"");
            t.HasCheckConstraint("CK_ClassSchedule_Capacity", "\"Capacity\" > 0");
            t.HasCheckConstraint("CK_ClassSchedule_Day", "\"DayOfWeek\" BETWEEN 0 AND 6");
        });
        schedule.HasAlternateKey(x => new { x.AcademyId, x.ClassGroupId, x.Id });
        var enrollment = builder.Entity<Enrollment>();
        enrollment.HasQueryFilter(x => x.AcademyId == TenantId);
        enrollment.Property<uint>("Version").IsRowVersion();
        enrollment.HasAlternateKey(x => new { x.AcademyId, x.ClassGroupId, x.Id });
        enrollment.HasIndex(x => new { x.AcademyId, x.StudentId, x.ClassGroupId, x.StartDate }).IsUnique()
            .HasFilter("NOT \"IsCancelled\"");
        enrollment.HasOne(x => x.Student).WithMany().HasForeignKey(x => new { x.AcademyId, x.StudentId })
            .HasPrincipalKey(x => new { x.AcademyId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        enrollment.HasOne(x => x.Group).WithMany().HasForeignKey(x => new { x.AcademyId, x.ClassGroupId })
            .HasPrincipalKey(x => new { x.AcademyId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        enrollment.ToTable(t => t.HasCheckConstraint("CK_Enrollment_Dates", "\"EndDate\" IS NULL OR \"EndDate\" > \"StartDate\""));
        var enrollmentSchedule = builder.Entity<EnrollmentSchedule>();
        enrollmentSchedule.HasQueryFilter(x => x.AcademyId == TenantId);
        enrollmentSchedule.HasKey(x => new { x.AcademyId, x.EnrollmentId, x.ClassScheduleId, x.ValidFrom });
        enrollmentSchedule.HasIndex(x => new { x.AcademyId, x.ClassScheduleId, x.ValidFrom });
        enrollmentSchedule.HasOne(x => x.Enrollment).WithMany()
            .HasForeignKey(x => new { x.AcademyId, x.ClassGroupId, x.EnrollmentId })
            .HasPrincipalKey(x => new { x.AcademyId, x.ClassGroupId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        enrollmentSchedule.HasOne(x => x.Schedule).WithMany()
            .HasForeignKey(x => new { x.AcademyId, x.ClassGroupId, x.ClassScheduleId })
            .HasPrincipalKey(x => new { x.AcademyId, x.ClassGroupId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        enrollmentSchedule.ToTable(t => t.HasCheckConstraint("CK_EnrollmentSchedule_Dates", "\"ValidTo\" IS NULL OR \"ValidTo\" > \"ValidFrom\""));
        var calendarException = builder.Entity<CalendarException>();
        calendarException.HasQueryFilter(x => x.AcademyId == TenantId);
        calendarException.HasIndex(x => new { x.AcademyId, x.StartDate, x.EndDate });
        calendarException.Property(x => x.Reason).HasMaxLength(200);
        calendarException.HasOne<Organization>().WithMany().HasForeignKey(x => x.AcademyId).OnDelete(DeleteBehavior.Restrict);
        calendarException.ToTable(t =>
        {
            t.HasCheckConstraint("CK_CalendarException_Dates", "\"EndDate\" > \"StartDate\"");
            t.HasCheckConstraint("CK_CalendarException_Type", "\"Type\" BETWEEN 0 AND 2");
        });
        var session = builder.Entity<ClassSession>();
        session.HasQueryFilter(x => x.AcademyId == TenantId);
        session.HasAlternateKey(x => new { x.AcademyId, x.ClassGroupId, x.Id });
        session.HasIndex(x => new { x.AcademyId, x.ClassScheduleId, x.OriginDate }).IsUnique();
        session.HasIndex(x => new { x.AcademyId, x.OriginDate });
        session.HasIndex(x => new { x.AcademyId, x.ClassGroupId, x.StartsAt });
        session.HasIndex(x => new { x.AcademyId, x.TeacherId, x.StartsAt });
        session.HasOne<ClassSchedule>().WithMany().HasForeignKey(x => new { x.AcademyId, x.ClassGroupId, x.ClassScheduleId })
            .HasPrincipalKey(x => new { x.AcademyId, x.ClassGroupId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        session.HasOne(x => x.Group).WithMany().HasForeignKey(x => new { x.AcademyId, x.ClassGroupId })
            .HasPrincipalKey(x => new { x.AcademyId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        session.HasOne(x => x.Teacher).WithMany().HasForeignKey(x => new { x.AcademyId, x.TeacherId })
            .HasPrincipalKey(x => new { x.AcademyId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        session.HasOne(x => x.Classroom).WithMany().HasForeignKey(x => new { x.AcademyId, x.ClassroomId })
            .HasPrincipalKey(x => new { x.AcademyId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        session.Property(x => x.CancellationReason).HasMaxLength(200);
        session.HasOne<ApplicationUser>().WithMany().HasForeignKey(x => x.CancelledBy).OnDelete(DeleteBehavior.Restrict);
        session.ToTable(t =>
        {
            t.HasCheckConstraint("CK_ClassSession_Times", "\"EndsAt\" > \"StartsAt\"");
            t.HasCheckConstraint("CK_ClassSession_Capacity", "\"Capacity\" > 0");
            t.HasCheckConstraint("CK_ClassSession_Status", "\"Status\" IN (0, 1, 2)");
        });
        var enrollmentRate = builder.Entity<EnrollmentRateOverride>();
        enrollmentRate.HasQueryFilter(x => x.AcademyId == TenantId);
        enrollmentRate.HasIndex(x => new { x.AcademyId, x.EnrollmentId, x.ValidFrom }).IsUnique();
        enrollmentRate.Property(x => x.PricePerHour).HasPrecision(12, 4);
        enrollmentRate.Property(x => x.Reason).HasMaxLength(200);
        enrollmentRate.HasOne<Enrollment>().WithMany().HasForeignKey(x => new { x.AcademyId, x.ClassGroupId, x.EnrollmentId })
            .HasPrincipalKey(x => new { x.AcademyId, x.ClassGroupId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        enrollmentRate.ToTable(t =>
        {
            t.HasCheckConstraint("CK_EnrollmentRateOverride_Dates", "\"ValidTo\" IS NULL OR \"ValidTo\" > \"ValidFrom\"");
            t.HasCheckConstraint("CK_EnrollmentRateOverride_Price", "\"PricePerHour\" >= 0");
        });
        session.HasOne<TeachingService>().WithMany().HasForeignKey(x => new { x.AcademyId, x.TeachingServiceId })
            .HasPrincipalKey(x => new { x.AcademyId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        var participant = builder.Entity<SessionParticipant>();
        participant.HasQueryFilter(x => x.AcademyId == TenantId);
        participant.Property(x => x.IsActive).HasDefaultValue(true);
        participant.HasIndex(x => new { x.AcademyId, x.ClassSessionId, x.StudentId }, "UX_SessionParticipant_Regular")
            .IsUnique().HasFilter("\"EnrollmentId\" IS NOT NULL");
        participant.HasIndex(x => new { x.AcademyId, x.ClassSessionId, x.StudentId }, "UX_SessionParticipant_Recovery")
            .IsUnique().HasFilter("\"EnrollmentId\" IS NULL");
        participant.HasOne(x => x.Session).WithMany().HasForeignKey(x => new { x.AcademyId, x.ClassGroupId, x.ClassSessionId })
            .HasPrincipalKey(x => new { x.AcademyId, x.ClassGroupId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        participant.HasOne<Enrollment>().WithMany().HasForeignKey(x => new { x.AcademyId, x.ClassGroupId, x.EnrollmentId })
            .HasPrincipalKey(x => new { x.AcademyId, x.ClassGroupId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        participant.HasOne<Student>().WithMany().HasForeignKey(x => new { x.AcademyId, x.StudentId })
            .HasPrincipalKey(x => new { x.AcademyId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        participant.HasAlternateKey(x => new { x.AcademyId, x.Id });
        var attendance = builder.Entity<AttendanceMark>();
        attendance.HasQueryFilter(x => x.AcademyId == TenantId);
        attendance.HasKey(x => new { x.AcademyId, x.ParticipantId, x.Revision });
        attendance.HasOne<SessionParticipant>().WithMany().HasForeignKey(x => new { x.AcademyId, x.ParticipantId })
            .HasPrincipalKey(x => new { x.AcademyId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        attendance.HasOne<ApplicationUser>().WithMany().HasForeignKey(x => x.RecordedBy).OnDelete(DeleteBehavior.Restrict);
        attendance.ToTable(t =>
        {
            t.HasCheckConstraint("CK_AttendanceMark_Status", "\"Status\" IN (0, 1, 2, 3)");
            t.HasCheckConstraint("CK_AttendanceMark_Revision", "\"Revision\" > 0");
        });
        var recovery = builder.Entity<RecoveryCredit>();
        recovery.HasQueryFilter(x => x.AcademyId == TenantId);
        recovery.HasIndex(x => new { x.AcademyId, x.OriginParticipantId }).IsUnique();
        recovery.HasOne<AttendanceMark>().WithMany()
            .HasForeignKey(x => new { x.AcademyId, x.OriginParticipantId, x.OriginRevision })
            .HasPrincipalKey(x => new { x.AcademyId, x.ParticipantId, x.Revision }).OnDelete(DeleteBehavior.Restrict);
        recovery.HasOne<ApplicationUser>().WithMany().HasForeignKey(x => x.GrantedBy).OnDelete(DeleteBehavior.Restrict);
        recovery.HasAlternateKey(x => new { x.AcademyId, x.Id });
        recovery.HasOne(x => x.Origin).WithMany().HasForeignKey(x => new { x.AcademyId, x.OriginParticipantId })
            .HasPrincipalKey(x => new { x.AcademyId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        recovery.Property(x => x.WithdrawalReason).HasMaxLength(500);
        recovery.ToTable(t =>
        {
            t.HasCheckConstraint("CK_RecoveryCredit_Minutes", "\"Minutes\" >= 0");
            t.HasCheckConstraint("CK_RecoveryCredit_Withdrawal",
                "(\"WithdrawnAt\" IS NULL AND \"WithdrawalReason\" IS NULL) OR (\"WithdrawnAt\" IS NOT NULL AND \"WithdrawalReason\" IS NOT NULL AND \"IsRevoked\" AND length(btrim(\"WithdrawalReason\")) > 0)");
        });
        var booking = builder.Entity<RecoveryBooking>();
        booking.Property(x => x.DenialReason).HasMaxLength(500);
        booking.HasQueryFilter(x => x.AcademyId == TenantId);
        booking.HasIndex(x => new { x.AcademyId, x.OperationId }).IsUnique();
        booking.HasIndex(x => new { x.AcademyId, x.CreditId }).HasFilter("\"Status\" IN (0, 1, 3, 5)").IsUnique();
        booking.HasIndex(x => new { x.AcademyId, x.TargetParticipantId }).HasFilter("\"Status\" = 0").IsUnique();
        booking.HasOne(x => x.Credit).WithMany().HasForeignKey(x => new { x.AcademyId, x.CreditId })
            .HasPrincipalKey(x => new { x.AcademyId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        booking.HasOne(x => x.Target).WithMany().HasForeignKey(x => new { x.AcademyId, x.TargetParticipantId })
            .HasPrincipalKey(x => new { x.AcademyId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        booking.HasOne<ApplicationUser>().WithMany().HasForeignKey(x => x.BookedBy).OnDelete(DeleteBehavior.Restrict);
        booking.ToTable(t =>
        {
            t.HasCheckConstraint("CK_RecoveryBooking_Status", "\"Status\" IN (0, 1, 2, 3, 4, 5)");
            t.HasCheckConstraint("CK_RecoveryBooking_Minutes", "\"Minutes\" > 0");
            t.HasCheckConstraint("CK_RecoveryBooking_DenialReason",
                "(\"Status\" = 5 AND \"DenialReason\" IS NOT NULL AND length(btrim(\"DenialReason\")) > 0) OR (\"Status\" <> 5 AND \"DenialReason\" IS NULL)");
        });
        var monthlyCharge = builder.Entity<MonthlyCharge>();
        monthlyCharge.HasQueryFilter(x => x.AcademyId == TenantId);
        monthlyCharge.HasAlternateKey(x => new { x.AcademyId, x.Id });
        monthlyCharge.Property<uint>("Version").IsRowVersion();
        monthlyCharge.HasIndex(x => new { x.AcademyId, x.Year, x.Month, x.StudentId }).IsUnique();
        monthlyCharge.HasOne(x => x.Student).WithMany().HasForeignKey(x => new { x.AcademyId, x.StudentId })
            .HasPrincipalKey(x => new { x.AcademyId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        monthlyCharge.ToTable(t =>
        {
            t.HasCheckConstraint("CK_MonthlyCharge_Period", "\"Year\" BETWEEN 1 AND 9999 AND \"Month\" BETWEEN 1 AND 12");
            t.HasCheckConstraint("CK_MonthlyCharge_Status", "\"Status\" IN (0, 1, 2)");
            t.HasCheckConstraint("CK_MonthlyCharge_IssueDates",
                "(\"Status\" = 0 AND \"IssueDate\" IS NULL AND \"DueDate\" IS NULL) OR " +
                "(\"Status\" IN (1, 2) AND \"IssueDate\" IS NOT NULL AND \"DueDate\" IS NOT NULL " +
                "AND \"DueDate\" >= \"IssueDate\" AND NOT \"RequiresReview\")");
        });
        var chargeLine = builder.Entity<ChargeLine>();
        chargeLine.HasQueryFilter(x => x.AcademyId == TenantId);
        chargeLine.HasIndex(x => new { x.AcademyId, x.MonthlyChargeId, x.EnrollmentId, x.ClassSessionId })
            .HasDatabaseName("IX_ChargeLine_DraftSource").IsUnique();
        chargeLine.Property(x => x.HourlyRate).HasPrecision(12, 4);
        chargeLine.Property(x => x.Amount).HasPrecision(14, 2);
        chargeLine.Property(x => x.Description).HasMaxLength(250);
        monthlyCharge.HasMany(x => x.Lines).WithOne().HasForeignKey(x => new { x.AcademyId, x.MonthlyChargeId })
            .HasPrincipalKey(x => new { x.AcademyId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        chargeLine.HasOne<ClassSession>().WithMany().HasForeignKey(x => new { x.AcademyId, x.ClassGroupId, x.ClassSessionId })
            .HasPrincipalKey(x => new { x.AcademyId, x.ClassGroupId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        chargeLine.HasOne<TeachingService>().WithMany().HasForeignKey(x => new { x.AcademyId, x.TeachingServiceId })
            .HasPrincipalKey(x => new { x.AcademyId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        chargeLine.HasOne<Enrollment>().WithMany().HasForeignKey(x => new { x.AcademyId, x.ClassGroupId, x.EnrollmentId })
            .HasPrincipalKey(x => new { x.AcademyId, x.ClassGroupId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        chargeLine.ToTable(t => t.HasCheckConstraint("CK_ChargeLine_Amounts",
            "\"BillableMinutes\" > 0 AND \"HourlyRate\" >= 0 AND \"Amount\" >= 0"));
        var adjustment = builder.Entity<ChargeAdjustment>();
        adjustment.HasQueryFilter(x => x.AcademyId == TenantId);
        adjustment.HasIndex(x => new { x.AcademyId, x.OperationId }).IsUnique();
        adjustment.Property(x => x.Amount).HasPrecision(14, 2);
        adjustment.Property(x => x.Reason).HasMaxLength(200);
        adjustment.HasOne<ApplicationUser>().WithMany().HasForeignKey(x => x.CreatedBy).OnDelete(DeleteBehavior.Restrict);
        monthlyCharge.HasMany(x => x.Adjustments).WithOne().HasForeignKey(x => new { x.AcademyId, x.MonthlyChargeId })
            .HasPrincipalKey(x => new { x.AcademyId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        adjustment.ToTable(t => t.HasCheckConstraint("CK_ChargeAdjustment_Amount", "\"Amount\" <> 0"));
        monthlyCharge.HasAlternateKey(x => new { x.AcademyId, x.StudentId, x.Id });
        var classCancellation = builder.Entity<ClassCancellationEvent>();
        classCancellation.HasQueryFilter(x => x.AcademyId == TenantId);
        classCancellation.HasAlternateKey(x => new { x.AcademyId, x.Id });
        classCancellation.HasIndex(x => new { x.AcademyId, x.SessionId }).IsUnique().HasFilter("\"RestoredAt\" IS NULL");
        classCancellation.HasOne<ClassSession>().WithMany().HasForeignKey(x => new { x.AcademyId, x.GroupId, x.SessionId })
            .HasPrincipalKey(x => new { x.AcademyId, x.ClassGroupId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        classCancellation.Property(x => x.Reason).HasMaxLength(200);
        classCancellation.Property(x => x.RestorationReason).HasMaxLength(200);

        chargeLine.HasAlternateKey(x => new { x.AcademyId, x.MonthlyChargeId, x.Id });
        adjustment.HasAlternateKey(x => new { x.AcademyId, x.MonthlyChargeId, x.Id });
        var correction = builder.Entity<CancellationCorrection>();
        correction.HasQueryFilter(x => x.AcademyId == TenantId);
        correction.HasAlternateKey(x => new { x.AcademyId, x.StudentId, x.Id });
        correction.HasIndex(x => new { x.AcademyId, x.CancellationId, x.LineId }).IsUnique();
        correction.HasIndex(x => new { x.AcademyId, x.LinkedAdjustmentId }).IsUnique().HasFilter("\"LinkedAdjustmentId\" IS NOT NULL");
        correction.Property(x => x.Amount).HasPrecision(14, 2);
        correction.Property(x => x.ReviewReason).HasMaxLength(200);
        correction.HasOne(x => x.Cancellation).WithMany().HasForeignKey(x => new { x.AcademyId, x.CancellationId })
            .HasPrincipalKey(x => new { x.AcademyId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        correction.HasOne(x => x.SourceCharge).WithMany(x => x.CancellationCorrections)
            .HasForeignKey(x => new { x.AcademyId, x.StudentId, x.SourceChargeId })
            .HasPrincipalKey(x => new { x.AcademyId, x.StudentId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        correction.HasOne(x => x.Line).WithMany().HasForeignKey(x => new { x.AcademyId, x.SourceChargeId, x.LineId })
            .HasPrincipalKey(x => new { x.AcademyId, x.MonthlyChargeId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        correction.HasOne<ChargeAdjustment>().WithMany().HasForeignKey(x => new { x.AcademyId, x.SourceChargeId, x.LinkedAdjustmentId })
            .HasPrincipalKey(x => new { x.AcademyId, x.MonthlyChargeId, x.Id }).OnDelete(DeleteBehavior.Restrict);

        var application = builder.Entity<CompensationApplication>();
        application.HasQueryFilter(x => x.AcademyId == TenantId);
        application.HasIndex(x => new { x.AcademyId, x.CorrectionId }).IsUnique().HasFilter("\"ReversedAt\" IS NULL");
        application.HasIndex(x => new { x.AcademyId, x.ReversalId }).IsUnique().HasFilter("\"ReversalId\" IS NOT NULL");
        application.Property(x => x.Amount).HasPrecision(14, 2);
        application.Property(x => x.RefundReference).HasMaxLength(120);
        application.Property(x => x.RefundReason).HasMaxLength(200);
        application.ToTable(t => t.HasCheckConstraint("CK_CompensationApplication_Resolution",
            "\"Amount\" > 0 AND ((\"ChargeId\" IS NOT NULL AND \"RefundMethod\" IS NULL AND \"RefundReference\" IS NULL AND \"RefundReason\" IS NULL) OR " +
            "(\"ChargeId\" IS NULL AND \"RefundMethod\" IS NOT NULL AND \"RefundMethod\" IN (0, 1, 2) AND \"RefundReason\" IS NOT NULL AND length(btrim(\"RefundReason\")) > 0))"));
        application.Property(x => x.ReversalReason).HasMaxLength(200);
        application.HasOne(x => x.Correction).WithMany(x => x.Applications)
            .HasForeignKey(x => new { x.AcademyId, x.StudentId, x.CorrectionId })
            .HasPrincipalKey(x => new { x.AcademyId, x.StudentId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        application.HasOne(x => x.Charge).WithMany(x => x.Compensations)
            .HasForeignKey(x => new { x.AcademyId, x.StudentId, x.ChargeId })
            .HasPrincipalKey(x => new { x.AcademyId, x.StudentId, x.Id }).OnDelete(DeleteBehavior.Restrict);

        var payment = builder.Entity<Payment>();
        payment.HasQueryFilter(x => x.AcademyId == TenantId);
        payment.HasAlternateKey(x => new { x.AcademyId, x.StudentId, x.Id });
        payment.HasIndex(x => new { x.AcademyId, x.OperationId }).IsUnique();
        payment.HasIndex(x => new { x.AcademyId, x.PaymentDate });
        payment.Property(x => x.Amount).HasPrecision(14, 2);
        payment.HasOne(x => x.Student).WithMany().HasForeignKey(x => new { x.AcademyId, x.StudentId })
            .HasPrincipalKey(x => new { x.AcademyId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        payment.HasOne<ApplicationUser>().WithMany().HasForeignKey(x => x.RecordedBy).OnDelete(DeleteBehavior.Restrict);
        payment.ToTable(t =>
        {
            t.HasCheckConstraint("CK_Payment_Amount", "\"Amount\" > 0");
            t.HasCheckConstraint("CK_Payment_Method", "\"Method\" IN (0, 1, 2)");
            t.HasCheckConstraint("CK_Payment_Status", "\"Status\" IN (0, 1)");
        });
        var reversal = builder.Entity<PaymentReversal>();
        reversal.HasQueryFilter(x => x.AcademyId == TenantId);
        reversal.HasKey(x => new { x.AcademyId, x.PaymentId });
        reversal.HasIndex(x => new { x.AcademyId, x.OperationId }).IsUnique();
        reversal.Property(x => x.Reason).HasMaxLength(200);
        reversal.HasOne<ApplicationUser>().WithMany().HasForeignKey(x => x.ReversedBy).OnDelete(DeleteBehavior.Restrict);
        payment.HasOne(x => x.Reversal).WithOne()
            .HasForeignKey<PaymentReversal>(x => new { x.AcademyId, x.StudentId, x.PaymentId })
            .HasPrincipalKey<Payment>(x => new { x.AcademyId, x.StudentId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        reversal.ToTable(t => t.HasCheckConstraint("CK_PaymentReversal_Reason", "length(btrim(\"Reason\")) > 0"));
        var allocation = builder.Entity<PaymentAllocation>();
        allocation.HasQueryFilter(x => x.AcademyId == TenantId);
        allocation.HasKey(x => new { x.AcademyId, x.PaymentId, x.MonthlyChargeId });
        allocation.Property(x => x.Amount).HasPrecision(14, 2);
        allocation.HasOne(x => x.Payment).WithMany().HasForeignKey(x => new { x.AcademyId, x.StudentId, x.PaymentId })
            .HasPrincipalKey(x => new { x.AcademyId, x.StudentId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        monthlyCharge.HasMany(x => x.Payments).WithOne()
            .HasForeignKey(x => new { x.AcademyId, x.StudentId, x.MonthlyChargeId })
            .HasPrincipalKey(x => new { x.AcademyId, x.StudentId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        allocation.ToTable(t => t.HasCheckConstraint("CK_PaymentAllocation_Amount", "\"Amount\" > 0"));
        var settlement = builder.Entity<TeacherSettlement>();
        settlement.HasQueryFilter(x => x.AcademyId == TenantId);
        settlement.HasAlternateKey(x => new { x.AcademyId, x.Id });
        settlement.HasIndex(x => new { x.AcademyId, x.TeacherId, x.Year, x.Month }).IsUnique();
        settlement.Property(x => x.Version).IsConcurrencyToken();
        settlement.Property(x => x.Currency).HasMaxLength(3);
        settlement.HasOne<ApplicationUser>().WithMany().HasForeignKey(x => x.ApprovedBy).OnDelete(DeleteBehavior.Restrict);
        MapTeacherSettlementOperations(builder);
        settlement.HasOne<Teacher>().WithMany().HasForeignKey(x => new { x.AcademyId, x.TeacherId })
            .HasPrincipalKey(x => new { x.AcademyId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        settlement.ToTable(t => t.HasCheckConstraint("CK_TeacherSettlement_Period", "\"Year\" BETWEEN 1 AND 9999 AND \"Month\" BETWEEN 1 AND 12"));

        var settlementLine = builder.Entity<TeacherSettlementLine>();
        settlementLine.HasQueryFilter(x => x.AcademyId == TenantId);
        settlementLine.HasKey(x => new { x.AcademyId, x.SettlementId, x.ClassSessionId });
        settlementLine.Property(x => x.HourlyRate).HasPrecision(12, 4);
        settlementLine.Property(x => x.Amount).HasPrecision(14, 2);
        settlementLine.Property(x => x.GroupName).HasMaxLength(120);
        settlement.HasMany(x => x.Lines).WithOne().HasForeignKey(x => new { x.AcademyId, x.SettlementId })
            .HasPrincipalKey(x => new { x.AcademyId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        settlementLine.HasOne<TeachingService>().WithMany().HasForeignKey(x => new { x.AcademyId, x.TeachingServiceId })
            .HasPrincipalKey(x => new { x.AcademyId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        settlementLine.HasOne<ClassSession>().WithMany()
            .HasForeignKey(x => new { x.AcademyId, x.ClassGroupId, x.ClassSessionId })
            .HasPrincipalKey(x => new { x.AcademyId, x.ClassGroupId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        settlementLine.ToTable(t => t.HasCheckConstraint("CK_TeacherSettlementLine_Values", "\"Minutes\" >= 0 AND (\"HourlyRate\" IS NULL OR \"HourlyRate\" >= 0)"));

        var payDecision = builder.Entity<TeacherSessionPayDecision>();
        payDecision.HasQueryFilter(x => x.AcademyId == TenantId);
        payDecision.HasIndex(x => new { x.AcademyId, x.ClassSessionId, x.DecidedAt });
        payDecision.Property(x => x.Reason).HasMaxLength(500);
        payDecision.HasOne<ClassSession>().WithMany()
            .HasForeignKey(x => new { x.AcademyId, x.ClassGroupId, x.ClassSessionId })
            .HasPrincipalKey(x => new { x.AcademyId, x.ClassGroupId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        payDecision.HasOne<ApplicationUser>().WithMany().HasForeignKey(x => x.DecidedBy).OnDelete(DeleteBehavior.Restrict);
        payDecision.ToTable(t => t.HasCheckConstraint("CK_TeacherSessionPayDecision_Reason", "length(btrim(\"Reason\")) > 0"));

        MapExpenses(builder);
        MapFinancialPeriods(builder);
        var audit = builder.Entity<AuditEntry>();
        audit.HasQueryFilter(x => x.AcademyId == TenantId);
        audit.HasOne<AcademyProfile>().WithMany().HasForeignKey(x => new { x.AcademyId, x.ProfileId })
            .HasPrincipalKey(x => new { x.AcademyId, x.Id }).OnDelete(DeleteBehavior.Restrict);
    }

    internal TimeProvider Clock { get; init; } = TimeProvider.System;

    private void ValidateWrites()
    {
        foreach (var entry in ChangeTracker.Entries().Where(e => e.State is EntityState.Added or EntityState.Modified or EntityState.Deleted))
        {
            if (TenantId == Guid.Empty || entry.Entity is Organization ||
                !Equals(entry.Property("AcademyId").CurrentValue, TenantId) ||
                (entry.State != EntityState.Added && !Equals(entry.Property("AcademyId").OriginalValue, TenantId)) ||
                (entry.Entity is AuditEntry or ChargeAdjustment or PaymentAllocation or PaymentReversal or AttendanceMark or TeacherSessionPayDecision or TeacherSettlementAdjustment or TeacherSettlementEvent or TeacherPaymentReversal or ExpenseChange or ExpensePaymentReversal or RecurringExpenseVersion or FinancialPeriodEvent && entry.State != EntityState.Added))
                throw new UnauthorizedAccessException("Invalid tenant write.");

            if (entry.Entity is RecoveryCredit credit && entry.State != EntityState.Added &&
                entry.Property(nameof(RecoveryCredit.WithdrawnAt)).OriginalValue is DateTimeOffset withdrawn &&
                (entry.State != EntityState.Modified || !credit.IsRevoked || credit.WithdrawnAt != withdrawn ||
                 !Equals(entry.Property(nameof(RecoveryCredit.WithdrawalReason)).OriginalValue, credit.WithdrawalReason)))
                throw new InvalidOperationException("A withdrawn recovery cannot be restored or changed.");

            if (entry.Entity is Expense expense && entry.State != EntityState.Added && !IsValidExpenseChange(entry, expense))
                throw new InvalidOperationException("The expense requires an audited change.");

            if (entry.Entity is ExpensePayment && entry.State != EntityState.Added && !IsValidExpensePaymentWrite(entry))
                throw new InvalidOperationException("The original expense payment cannot be changed.");

            if (entry.Entity is TeacherPayment && entry.State != EntityState.Added && !IsValidTeacherPaymentWrite(entry))
                throw new InvalidOperationException("The original teacher payment cannot be changed.");

            if (entry.Entity is Payment oldPayment && entry.State != EntityState.Added &&
                (entry.State != EntityState.Modified ||
                 !Equals(entry.Property(nameof(Payment.Status)).OriginalValue, PaymentStatus.Posted) ||
                 !Equals(entry.Property(nameof(Payment.Status)).CurrentValue, PaymentStatus.Voided) ||
                 entry.Properties.Any(p => p.IsModified && p.Metadata.Name != nameof(Payment.Status)) ||
                 !ChangeTracker.Entries<PaymentReversal>().Any(reversal => reversal.State == EntityState.Added &&
                     reversal.Entity.AcademyId == TenantId && reversal.Entity.PaymentId == oldPayment.Id)))
                throw new InvalidOperationException("The original payment cannot be changed.");
        }
    }

    private void SetAuditTimes()
    {
        foreach (var entry in ChangeTracker.Entries<AuditEntry>().Where(x =>
            x.State == EntityState.Added && x.Entity.OccurredAt == default))
            entry.Entity.OccurredAt = Clock.GetUtcNow();
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        SetAuditTimes();
        ValidateWrites();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        SetAuditTimes();
        ValidateWrites();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }
}
