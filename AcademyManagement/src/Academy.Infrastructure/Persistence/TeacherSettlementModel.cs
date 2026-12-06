using Academy.Domain.Billing;
using Academy.Domain.Teachers;
using Microsoft.EntityFrameworkCore;

namespace Academy.Infrastructure.Persistence;

public sealed partial class BusinessDb
{
    private void MapTeacherSettlementOperations(ModelBuilder builder)
    {
        var settlement = builder.Entity<TeacherSettlement>();
        var adjustment = builder.Entity<TeacherSettlementAdjustment>();
        adjustment.HasQueryFilter(x => x.AcademyId == TenantId);
        adjustment.HasIndex(x => new { x.AcademyId, x.OperationId }).IsUnique();
        adjustment.Property(x => x.Amount).HasPrecision(14, 2);
        adjustment.Property(x => x.Reason).HasMaxLength(500);
        settlement.HasMany(x => x.Adjustments).WithOne().HasForeignKey(x => new { x.AcademyId, x.SettlementId })
            .HasPrincipalKey(x => new { x.AcademyId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        adjustment.HasOne<ApplicationUser>().WithMany().HasForeignKey(x => x.Actor).OnDelete(DeleteBehavior.Restrict);
        adjustment.ToTable(t => t.HasCheckConstraint("CK_TeacherSettlementAdjustment_Details",
            "\"Amount\" <> 0 AND length(btrim(\"Reason\")) > 0"));

        var history = builder.Entity<TeacherSettlementEvent>();
        history.HasQueryFilter(x => x.AcademyId == TenantId);
        history.HasIndex(x => new { x.AcademyId, x.OperationId }).IsUnique();
        history.Property(x => x.Snapshot).HasColumnType("jsonb");
        history.Property(x => x.Reason).HasMaxLength(500);
        settlement.HasMany(x => x.Events).WithOne().HasForeignKey(x => new { x.AcademyId, x.SettlementId })
            .HasPrincipalKey(x => new { x.AcademyId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        history.HasOne<ApplicationUser>().WithMany().HasForeignKey(x => x.Actor).OnDelete(DeleteBehavior.Restrict);
        history.ToTable(t => t.HasCheckConstraint("CK_TeacherSettlementEvent_Details",
            "(\"Approved\" AND \"Snapshot\" IS NOT NULL AND \"Reason\" IS NULL) OR " +
            "(NOT \"Approved\" AND \"Snapshot\" IS NULL AND \"Reason\" IS NOT NULL AND length(btrim(\"Reason\")) > 0)"));

        var payment = builder.Entity<TeacherPayment>();
        payment.HasQueryFilter(x => x.AcademyId == TenantId);
        payment.HasAlternateKey(x => new { x.AcademyId, x.Id });
        payment.HasIndex(x => new { x.AcademyId, x.OperationId }).IsUnique();
        payment.HasIndex(x => new { x.AcademyId, x.SettlementId }).IsUnique().HasFilter("\"Status\" = 0");
        payment.Property(x => x.Amount).HasPrecision(14, 2);
        payment.HasOne<ApplicationUser>().WithMany().HasForeignKey(x => x.RecordedBy).OnDelete(DeleteBehavior.Restrict);
        settlement.HasMany(x => x.Payments).WithOne().HasForeignKey(x => new { x.AcademyId, x.SettlementId })
            .HasPrincipalKey(x => new { x.AcademyId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        payment.ToTable(t => t.HasCheckConstraint("CK_TeacherPayment_Details",
            "\"Amount\" > 0 AND \"Status\" IN (0, 1) AND \"Method\" IN (0, 1, 2)"));

        var reversal = builder.Entity<TeacherPaymentReversal>();
        reversal.HasQueryFilter(x => x.AcademyId == TenantId);
        reversal.HasKey(x => new { x.AcademyId, x.PaymentId });
        reversal.HasIndex(x => new { x.AcademyId, x.OperationId }).IsUnique();
        reversal.Property(x => x.Reason).HasMaxLength(500);
        reversal.HasOne<ApplicationUser>().WithMany().HasForeignKey(x => x.ReversedBy).OnDelete(DeleteBehavior.Restrict);
        payment.HasOne(x => x.Reversal).WithOne()
            .HasForeignKey<TeacherPaymentReversal>(x => new { x.AcademyId, x.PaymentId })
            .HasPrincipalKey<TeacherPayment>(x => new { x.AcademyId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        reversal.ToTable(t => t.HasCheckConstraint("CK_TeacherPaymentReversal_Reason", "length(btrim(\"Reason\")) > 0"));
    }

    private bool IsValidTeacherPaymentWrite(Microsoft.EntityFrameworkCore.ChangeTracking.EntityEntry entry) =>
        entry.State == EntityState.Modified &&
        Equals(entry.Property(nameof(TeacherPayment.Status)).OriginalValue, PaymentStatus.Posted) &&
        Equals(entry.Property(nameof(TeacherPayment.Status)).CurrentValue, PaymentStatus.Voided) &&
        entry.Properties.All(p => !p.IsModified || p.Metadata.Name == nameof(TeacherPayment.Status)) &&
        ChangeTracker.Entries<TeacherPaymentReversal>().Any(reversal => reversal.State == EntityState.Added &&
            reversal.Entity.AcademyId == TenantId && reversal.Entity.PaymentId == ((TeacherPayment)entry.Entity).Id);
}
