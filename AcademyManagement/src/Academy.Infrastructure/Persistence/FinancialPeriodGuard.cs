using System.Data;
using System.Data.Common;
using Academy.Domain.Billing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Academy.Infrastructure.Persistence;

public sealed partial class AcademyStore
{
    private sealed record LockedPeriod(bool Closed, Guid? Version);

    private static async Task RequireOpenFinancialPeriodAsync(BusinessDb db, DateOnly date, CancellationToken token)
    {
        var month = new DateOnly(date.Year, date.Month, 1);
        var period = await LockFinancialPeriodAsync(db, month, Guid.NewGuid(), token);
        if (period.Closed) throw new FinancialPeriodClosedException(month);
    }

    private static async Task<LockedPeriod> LockFinancialPeriodAsync(BusinessDb db, DateOnly month, Guid? writeVersion,
        CancellationToken token)
    {
        // Updating the row forces PostgreSQL SERIALIZABLE to retry a stale snapshot after a concurrent close or write.
        await using var command = db.Database.GetDbConnection().CreateCommand();
        command.Transaction = db.Database.CurrentTransaction?.GetDbTransaction()
            ?? throw new InvalidOperationException("Financial period operations require an active transaction.");
        command.CommandText = """
            INSERT INTO "FinancialPeriod" ("AcademyId", "Month", "IsClosed", "Version")
            VALUES (@academy, @month, FALSE, @version)
            ON CONFLICT ("AcademyId", "Month") DO UPDATE
                SET "Version" = CASE WHEN "FinancialPeriod"."IsClosed" THEN "FinancialPeriod"."Version"
                    ELSE COALESCE(EXCLUDED."Version", "FinancialPeriod"."Version") END
            RETURNING "IsClosed", "Version"
            """;
        AddPeriodParameter(command, "academy", DbType.Guid, db.TenantId);
        AddPeriodParameter(command, "month", DbType.Date, month);
        AddPeriodParameter(command, "version", DbType.Guid, writeVersion);
        await using var reader = await command.ExecuteReaderAsync(token);
        if (!await reader.ReadAsync(token)) throw new InvalidOperationException("The locked period was not returned.");
        return new LockedPeriod(reader.GetBoolean(0), reader.IsDBNull(1) ? null : reader.GetGuid(1));
    }

    private static void AddPeriodParameter(DbCommand command, string name, DbType type, object? value)
    {
        var parameter = command.CreateParameter();
        parameter.ParameterName = name;
        parameter.DbType = type;
        parameter.Value = value ?? DBNull.Value;
        command.Parameters.Add(parameter);
    }
}

public sealed class FinancialPeriodClosedException(DateOnly month) :
    InvalidOperationException($"El periodo {month:MM/yyyy} está cerrado. Debe reabrirse para guardar este cambio.")
{
    public DateOnly Month { get; } = month;
}
