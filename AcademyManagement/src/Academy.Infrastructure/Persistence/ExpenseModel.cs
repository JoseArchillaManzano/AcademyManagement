using Academy.Domain.Billing;
using Microsoft.EntityFrameworkCore;

namespace Academy.Infrastructure.Persistence;

public sealed partial class BusinessDb
{
    private void MapExpenses(ModelBuilder builder)
    {
        var category = builder.Entity<ExpenseCategory>();
        category.HasQueryFilter(x => x.AcademyId == TenantId);
        category.HasAlternateKey(x => new { x.AcademyId, x.Id });
        category.HasIndex(x => new { x.AcademyId, x.NormalizedName }).IsUnique();
        category.Property(x => x.Name).HasMaxLength(120);
        category.Property(x => x.NormalizedName).HasMaxLength(120);
        category.Property(x => x.Version).IsConcurrencyToken();
        category.HasOne<Organization>().WithMany().HasForeignKey(x => x.AcademyId).OnDelete(DeleteBehavior.Restrict);

        var expense = builder.Entity<Expense>();
        expense.HasQueryFilter(x => x.AcademyId == TenantId);
        expense.HasAlternateKey(x => new { x.AcademyId, x.Id });
        expense.HasIndex(x => new { x.AcademyId, x.OperationId }).IsUnique();
        expense.HasIndex(x => new { x.AcademyId, x.AccrualDate });
        expense.HasOne<ExpenseCategory>().WithMany().HasForeignKey(x => new { x.AcademyId, x.CategoryId })
            .HasPrincipalKey(x => new { x.AcademyId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        expense.Property(x => x.CategoryName).HasMaxLength(120);
        expense.Property(x => x.Description).HasMaxLength(240);
        expense.Property(x => x.Currency).HasMaxLength(3);
        expense.Property(x => x.Amount).HasPrecision(14, 2);
        expense.Property(x => x.Revision).IsConcurrencyToken();
        expense.Property(x => x.IsVoided).HasDefaultValue(false);
        expense.HasIndex(x => new { x.AcademyId, x.RecurringExpenseId, x.OccurrenceMonth })
            .HasDatabaseName("UX_Expense_Rule_Month").IsUnique();
        expense.HasOne<RecurringExpenseVersion>().WithMany()
            .HasForeignKey(x => new { x.AcademyId, x.RecurringExpenseId, x.RecurringExpenseVersionId })
            .HasPrincipalKey(x => new { x.AcademyId, x.RuleId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        expense.ToTable(t =>
        {
            t.HasCheckConstraint("CK_Expense_Amount", "\"Amount\" > 0");
            t.HasCheckConstraint("CK_Expense_Origin", """
                ("OperationId" IS NOT NULL AND "RecurringExpenseId" IS NULL AND "RecurringExpenseVersionId" IS NULL AND "OccurrenceMonth" IS NULL) OR
                ("OperationId" IS NULL AND "RecurringExpenseId" IS NOT NULL AND "RecurringExpenseVersionId" IS NOT NULL AND
                 "OccurrenceMonth" IS NOT NULL AND EXTRACT(DAY FROM "OccurrenceMonth") = 1 AND
                 "OccurrenceMonth" = CAST(date_trunc('month', CAST("AccrualDate" AS timestamp)) AS date))
                """);
        });

        var change = builder.Entity<ExpenseChange>();
        change.HasQueryFilter(x => x.AcademyId == TenantId);
        change.HasIndex(x => new { x.AcademyId, x.OperationId }).IsUnique();
        change.HasIndex(x => new { x.AcademyId, x.ExpenseId, x.Number }).IsUnique();
        change.Property(x => x.Before).HasColumnType("jsonb");
        change.Property(x => x.After).HasColumnType("jsonb");
        change.Property(x => x.Reason).HasMaxLength(500);
        change.HasOne<ApplicationUser>().WithMany().HasForeignKey(x => x.Actor).OnDelete(DeleteBehavior.Restrict);
        expense.HasMany(x => x.Changes).WithOne().HasForeignKey(x => new { x.AcademyId, x.ExpenseId })
            .HasPrincipalKey(x => new { x.AcademyId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        change.ToTable(t => t.HasCheckConstraint("CK_ExpenseChange_Details", """
            "Number" > 0 AND length(btrim("Reason")) > 0
            """));

        var payment = builder.Entity<ExpensePayment>();
        payment.HasQueryFilter(x => x.AcademyId == TenantId);
        payment.HasIndex(x => new { x.AcademyId, x.OperationId }).IsUnique();
        payment.HasIndex(x => new { x.AcademyId, x.PaymentDate });
        payment.HasAlternateKey(x => new { x.AcademyId, x.Id });
        payment.HasIndex(x => new { x.AcademyId, x.ExpenseId }).HasFilter("\"Status\" = 0").IsUnique();
        payment.Property(x => x.Amount).HasPrecision(14, 2);
        payment.HasOne<ApplicationUser>().WithMany().HasForeignKey(x => x.RecordedBy).OnDelete(DeleteBehavior.Restrict);
        expense.HasMany(x => x.Payments).WithOne().HasForeignKey(x => new { x.AcademyId, x.ExpenseId })
            .HasPrincipalKey(x => new { x.AcademyId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        payment.ToTable(t => t.HasCheckConstraint("CK_ExpensePayment_Details",
            "\"Amount\" > 0 AND \"Status\" IN (0, 1) AND \"Method\" IN (0, 1, 2)"));

        var reversal = builder.Entity<ExpensePaymentReversal>();
        reversal.HasQueryFilter(x => x.AcademyId == TenantId);
        reversal.HasKey(x => new { x.AcademyId, x.PaymentId });
        reversal.HasIndex(x => new { x.AcademyId, x.OperationId }).IsUnique();
        reversal.Property(x => x.Reason).HasMaxLength(500);
        reversal.HasOne<ApplicationUser>().WithMany().HasForeignKey(x => x.ReversedBy).OnDelete(DeleteBehavior.Restrict);
        payment.HasOne(x => x.Reversal).WithOne()
            .HasForeignKey<ExpensePaymentReversal>(x => new { x.AcademyId, x.PaymentId })
            .HasPrincipalKey<ExpensePayment>(x => new { x.AcademyId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        reversal.ToTable(t => t.HasCheckConstraint("CK_ExpensePaymentReversal_Reason", "length(btrim(\"Reason\")) > 0"));

        var rule = builder.Entity<RecurringExpense>();
        rule.HasQueryFilter(x => x.AcademyId == TenantId);
        rule.HasAlternateKey(x => new { x.AcademyId, x.Id });
        rule.HasIndex(x => new { x.AcademyId, x.CreationOperationId }).IsUnique();
        rule.Property(x => x.Version).IsConcurrencyToken();
        rule.HasOne<Organization>().WithMany().HasForeignKey(x => x.AcademyId).OnDelete(DeleteBehavior.Restrict);

        var version = builder.Entity<RecurringExpenseVersion>();
        version.HasQueryFilter(x => x.AcademyId == TenantId);
        version.HasAlternateKey(x => new { x.AcademyId, x.RuleId, x.Id });
        version.HasIndex(x => new { x.AcademyId, x.OperationId }).IsUnique();
        version.HasIndex(x => new { x.AcademyId, x.RuleId, x.Revision }).IsUnique();
        version.Property(x => x.CategoryName).HasMaxLength(120);
        version.Property(x => x.Description).HasMaxLength(240);
        version.Property(x => x.Currency).HasMaxLength(3);
        version.Property(x => x.Amount).HasPrecision(14, 2);
        version.HasOne<ExpenseCategory>().WithMany().HasForeignKey(x => new { x.AcademyId, x.CategoryId })
            .HasPrincipalKey(x => new { x.AcademyId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        rule.HasMany(x => x.Versions).WithOne().HasForeignKey(x => new { x.AcademyId, x.RuleId })
            .HasPrincipalKey(x => new { x.AcademyId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        version.ToTable(t => t.HasCheckConstraint("CK_RecurringExpenseVersion_Details",
            "\"DayOfMonth\" BETWEEN 1 AND 31 AND \"Amount\" > 0 AND \"Revision\" >= 1"));
    }

    private bool IsValidExpenseChange(Microsoft.EntityFrameworkCore.ChangeTracking.EntityEntry entry, Expense expense) =>
        entry.State == EntityState.Modified &&
        Equals(entry.Property(nameof(Expense.IsVoided)).OriginalValue, false) &&
        Equals(entry.Property(nameof(Expense.Revision)).OriginalValue, expense.Revision - 1) &&
        entry.Properties.All(p => !p.IsModified || p.Metadata.Name is nameof(Expense.IsVoided) or nameof(Expense.Revision) or
            nameof(Expense.AccrualDate) or nameof(Expense.Amount) or nameof(Expense.CategoryId) or nameof(Expense.CategoryName) or
            nameof(Expense.Description)) &&
        ChangeTracker.Entries<ExpenseChange>().Any(change => change.State == EntityState.Added &&
            change.Entity.AcademyId == TenantId && change.Entity.ExpenseId == expense.Id && change.Entity.Number == expense.Revision &&
            (change.Entity.After is null) == expense.IsVoided);

    private bool IsValidExpensePaymentWrite(Microsoft.EntityFrameworkCore.ChangeTracking.EntityEntry entry) =>
        entry.State == EntityState.Modified &&
        Equals(entry.Property(nameof(ExpensePayment.Status)).OriginalValue, PaymentStatus.Posted) &&
        Equals(entry.Property(nameof(ExpensePayment.Status)).CurrentValue, PaymentStatus.Voided) &&
        entry.Properties.All(p => !p.IsModified || p.Metadata.Name == nameof(ExpensePayment.Status)) &&
        ChangeTracker.Entries<ExpensePaymentReversal>().Any(reversal => reversal.State == EntityState.Added &&
            reversal.Entity.AcademyId == TenantId && reversal.Entity.PaymentId == ((ExpensePayment)entry.Entity).Id);
}
