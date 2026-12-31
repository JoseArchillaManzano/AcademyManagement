using Academy.Domain.Academic;
using Academy.Domain.Students;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Academy.Infrastructure.Persistence;

public sealed record AcademicYearOption(Guid Id, string Name, DateOnly StartDate, DateOnly EndDate);
public sealed record LevelOption(Guid Id, string Name, LevelCategory Category);
public sealed record AcademicRecordRow(Guid YearId, Guid LevelId, string Year, string Level, LevelCategory Category);
public sealed record AcademicCatalogView(List<AcademicYearOption> Years, List<LevelOption> Levels);
public sealed record AcademicHistoryView(string StudentName, List<AcademicYearOption> Years, List<LevelOption> Levels,
    List<AcademicRecordRow> Records);

public sealed partial class AcademyStore
{
    public Task<AcademicHistoryView> AcademicHistoryAsync(string actor, Guid academy, Guid studentId, CancellationToken token) =>
        WithTenantAccessAsync(actor, academy, "students.manage", false, async db =>
        {
            var name = await db.Set<Student>().Where(s => s.Id == studentId)
                .Select(s => s.FirstName + " " + s.LastName).SingleOrDefaultAsync(token)
                ?? throw new UnauthorizedAccessException();
            var catalog = await ReadAcademicCatalog(db, token);
            var history = await db.Set<StudentAcademicRecord>().Where(r => r.StudentId == studentId)
                .OrderByDescending(r => r.AcademicYear.StartDate).ThenBy(r => r.AcademicYear.Name)
                .Select(r => new AcademicRecordRow(r.AcademicYearId, r.EducationLevelId, r.AcademicYear.Name,
                    r.EducationLevel.Name, r.EducationLevel.Category)).ToListAsync(token);
            return new AcademicHistoryView(name, catalog.Years, catalog.Levels, history);
        }, token);

    public Task<AcademicCatalogView> AcademicCatalogAsync(string actor, Guid academy, CancellationToken token) =>
        WithTenantAccessAsync(actor, academy, "catalog.manage", false, db => ReadAcademicCatalog(db, token), token);

    private static async Task<AcademicCatalogView> ReadAcademicCatalog(BusinessDb db, CancellationToken token)
    {
        var years = await db.Set<AcademicYear>().Where(y => y.IsActive).OrderByDescending(y => y.StartDate)
            .ThenBy(y => y.Name).Select(y => new AcademicYearOption(y.Id, y.Name, y.StartDate, y.EndDate))
            .ToListAsync(token);
        var levels = await db.Set<EducationLevel>().Where(l => l.IsActive).OrderBy(l => l.Category)
            .ThenBy(l => l.SortOrder).ThenBy(l => l.Name).Select(l => new LevelOption(l.Id, l.Name, l.Category))
            .ToListAsync(token);
        return new AcademicCatalogView(years, levels);
    }

    public Task<Guid> AddAcademicYearAsync(string actor, Guid academy, string name, DateOnly start, DateOnly end,
        CancellationToken token) =>
        WithTenantAccessAsync(actor, academy, "catalog.manage", true, async db =>
        {
            if (start >= end) throw new ArgumentException("Invalid academic year dates.");
            var year = new AcademicYear { AcademyId = academy, Name = AcademicName(name), StartDate = start, EndDate = end };
            db.Add(year);
            await db.SaveChangesAsync(token);
            return year.Id;
        }, token);

    public Task<Guid> AddEducationLevelAsync(string actor, Guid academy, string name, LevelCategory category,
        CancellationToken token) =>
        WithTenantAccessAsync(actor, academy, "catalog.manage", true, async db =>
        {
            if (!Enum.IsDefined(category)) throw new ArgumentOutOfRangeException(nameof(category));
            var level = new EducationLevel { AcademyId = academy, Name = AcademicName(name), Category = category };
            db.Add(level);
            await db.SaveChangesAsync(token);
            return level.Id;
        }, token);

    public Task<bool> SetAcademicLevelAsync(string actor, Guid academy, Guid studentId, Guid yearId, Guid levelId,
        Guid? previousLevel, CancellationToken token) =>
        WithTenantAccessAsync(actor, academy, "students.manage", true, async db =>
        {
            if (!await db.Set<Student>().AnyAsync(s => s.Id == studentId, token) ||
                !await db.Set<AcademicYear>().AnyAsync(y => y.Id == yearId && y.IsActive, token) ||
                !await db.Set<EducationLevel>().AnyAsync(l => l.Id == levelId && l.IsActive, token))
                throw new UnauthorizedAccessException();

            var record = await db.Set<StudentAcademicRecord>()
                .SingleOrDefaultAsync(r => r.StudentId == studentId && r.AcademicYearId == yearId, token);
            if (record?.EducationLevelId != previousLevel) throw new DbUpdateConcurrencyException();
            if (record?.EducationLevelId == levelId) return false;

            if (record == null)
                db.Add(new StudentAcademicRecord
                {
                    AcademyId = academy, StudentId = studentId, AcademicYearId = yearId, EducationLevelId = levelId
                });
            else
                record.EducationLevelId = levelId;

            await AuditStudentAsync(db, actor, studentId, record == null ? "student.level_recorded" : "student.level_corrected", token);
            await db.SaveChangesAsync(token);
            return true;
        }, token);

    private Task<T> WithTenantAccessAsync<T>(string actor, Guid academy, string permission, bool write,
        Func<BusinessDb, Task<T>> action, CancellationToken token) =>
        WithTenantAccessAsync(actor, academy, permission, write, (_, business) => action(business), token);

    private async Task<T> WithTenantAccessAsync<T>(string actor, Guid academy, string permission, bool write,
        Func<DirectoryDb, BusinessDb, Task<T>> action, CancellationToken token)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                await using var directory = await directoryFactory.CreateDbContextAsync(token);
                await using var tx = await directory.Database.BeginTransactionAsync(
                    write ? System.Data.IsolationLevel.Serializable : System.Data.IsolationLevel.RepeatableRead, token);
                if (!await HasAccess(directory, actor, academy, permission, token)) throw new UnauthorizedAccessException();
                await using var db = ForTenant(directory, academy, Clock);
                await db.Database.UseTransactionAsync(tx.GetDbTransaction(), token);
                var result = await action(directory, db);
                if (write) await tx.CommitAsync(token);
                return result;
            }
            catch (Exception ex) when (write && IsRetryableTransactionConflict(ex))
            {
                // PostgreSQL rolled back the transaction. Revalidate against a fresh snapshot.
                if (attempt == 2) throw new DbUpdateConcurrencyException("Concurrent transaction could not be completed.", ex);
                token.ThrowIfCancellationRequested();
            }
        }
    }

    private static bool IsRetryableTransactionConflict(Exception exception)
    {
        for (Exception? error = exception; error != null; error = error.InnerException)
        {
            if (error is Npgsql.PostgresException { SqlState: "40001" or "40P01" } ||
                error is Npgsql.PostgresException
                {
                    SqlState: "23505", ConstraintName: "IX_ClassSession_AcademyId_ClassScheduleId_OriginDate" or
                        "IX_MonthlyCharge_AcademyId_Year_Month_StudentId" or "IX_ChargeLine_DraftSource" or
                        "IX_ChargeAdjustment_AcademyId_OperationId" or "IX_Payment_AcademyId_OperationId" or
                        "PK_PaymentReversal" or "IX_PaymentReversal_AcademyId_OperationId" or "PK_AttendanceMark" or "IX_RecoveryCredit_AcademyId_OriginParticipantId" or
                        "IX_RecoveryBooking_AcademyId_OperationId" or "IX_RecoveryBooking_AcademyId_CreditId" or
                        "IX_RecoveryBooking_AcademyId_TargetParticipantId" or "UX_SessionParticipant_Regular" or "UX_SessionParticipant_Recovery" or
                        "IX_TeacherSettlement_AcademyId_TeacherId_Year_Month" or "IX_TeacherSettlementEvent_AcademyId_OperationId" or
                        "IX_TeacherSettlementAdjustment_AcademyId_OperationId" or "IX_TeacherPayment_AcademyId_OperationId" or
                        "IX_TeacherPayment_AcademyId_SettlementId" or "PK_TeacherPaymentReversal" or
                        "IX_TeacherPaymentReversal_AcademyId_OperationId" or "IX_ExpenseCategory_AcademyId_NormalizedName" or
                        "IX_Expense_AcademyId_OperationId" or "IX_ExpensePayment_AcademyId_OperationId" or "IX_ExpensePayment_AcademyId_ExpenseId" or
                        "UX_Expense_Rule_Month" or "PK_ExpensePaymentReversal" or "IX_ExpensePaymentReversal_AcademyId_OperationId" or
                        "IX_RecurringExpense_AcademyId_CreationOperationId" or "IX_RecurringExpenseVersion_AcademyId_OperationId" or
                        "IX_RecurringExpenseVersion_AcademyId_RuleId_Revision" or "IX_FinancialPeriodEvent_AcademyId_OperationId" or "PK_CompensationApplication" or
                        "IX_CompensationApplication_AcademyId_CorrectionId" or "IX_CompensationApplication_AcademyId_ReversalId" or
                        "IX_CancellationCorrection_AcademyId_LinkedAdjustmentId" or "IX_ClassCancellationEvent_AcademyId_SessionId"
                        or "IX_ExpenseChange_AcademyId_OperationId"
                })
                return true;
        }
        return false;
    }

    private static string AcademicName(string value)
    {
        value = value.Trim();
        if (value.Length is < 1 or > 120) throw new ArgumentException("Invalid academic catalog name.");
        return value;
    }
}
