using Academy.Domain.Billing;
using Microsoft.EntityFrameworkCore;

namespace Academy.Infrastructure.Persistence;

public sealed partial class BusinessDb
{
    private void MapFinancialPeriods(ModelBuilder builder)
    {
        var period = builder.Entity<FinancialPeriod>();
        period.HasQueryFilter(x => x.AcademyId == TenantId);
        period.HasKey(x => new { x.AcademyId, x.Month });
        period.Property(x => x.Version).IsConcurrencyToken();
        period.HasOne<Organization>().WithMany().HasForeignKey(x => x.AcademyId).OnDelete(DeleteBehavior.Restrict);
        period.ToTable(t => t.HasCheckConstraint("CK_FinancialPeriod_Month", "EXTRACT(DAY FROM \"Month\") = 1"));

        var history = builder.Entity<FinancialPeriodEvent>();
        history.HasQueryFilter(x => x.AcademyId == TenantId);
        history.HasOne<FinancialPeriod>().WithMany().HasForeignKey(x => new { x.AcademyId, x.Month })
            .OnDelete(DeleteBehavior.Restrict);
        history.HasOne<ApplicationUser>().WithMany().HasForeignKey(x => x.Actor).OnDelete(DeleteBehavior.Restrict);
        history.Property(x => x.Reason).HasMaxLength(500);
        history.Property(x => x.Snapshot).HasColumnType("jsonb");
        history.HasIndex(x => new { x.AcademyId, x.OperationId }).IsUnique();
        history.HasIndex(x => new { x.AcademyId, x.Month, x.ClosingNumber, x.Closed }).IsUnique();
        history.ToTable(t => t.HasCheckConstraint("CK_FinancialPeriodEvent_Details",
            "length(btrim(\"Reason\")) > 0 AND \"ClosingNumber\" > 0 AND (\"Closed\" = (\"Snapshot\" IS NOT NULL))"));
    }
}
