using Academy.Application.Academies;
using Academy.Domain.Billing;
using Academy.Domain.Students;
using Academy.Infrastructure.Persistence;
using Academy.Testing;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Academy.IntegrationTests;

public sealed class PaymentReversalTests
{
    [Fact]
    public async Task ReversalPreservesTheOriginalAndCorrectsReadModelsAfterUpgrade()
    {
        await using var postgres = new PostgresFixture();
        await postgres.StartAsync();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDbContextFactory<DirectoryDb>(options => options.UseNpgsql(postgres.ConnectionString));
        services.AddIdentityCore<ApplicationUser>().AddEntityFrameworkStores<DirectoryDb>();
        services.AddScoped<Provisioning>();
        services.AddScoped<AcademyStore>();
        await using var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        var directory = scope.ServiceProvider.GetRequiredService<DirectoryDb>();
        await directory.Database.MigrateAsync();
        await using (var schema = AcademyStore.ForTenant(directory, Guid.Empty))
            await schema.Database.MigrateAsync();

        var provisioning = scope.ServiceProvider.GetRequiredService<Provisioning>();
        var password = Guid.NewGuid().ToString("N") + "aA!";
        await provisioning.BootstrapAsync("reversal", "Centro de prueba", "reversal@example.invalid", password, default);
        await provisioning.BootstrapAsync("other", "Otra academia", "other@example.invalid", password, default);
        var academy = await directory.Organizations.SingleAsync(o => o.Slug == "reversal");
        var other = await directory.Organizations.SingleAsync(o => o.Slug == "other");
        var owner = (await directory.Users.SingleAsync(u => u.Email == "reversal@example.invalid")).Id;
        var outsider = (await directory.Users.SingleAsync(u => u.Email == "other@example.invalid")).Id;
        await provisioning.AddTeacherAsync(owner, academy.Id, "teacher@example.invalid", default);
        var teacher = (await directory.Users.SingleAsync(u => u.Email == "teacher@example.invalid")).Id;

        var localNow = TimeZoneInfo.ConvertTimeBySystemTimeZoneId(DateTime.UtcNow, academy.TimeZone);
        var today = DateOnly.FromDateTime(localNow);
        var originalDate = today.AddDays(-10);
        var student = new Student(academy.Id, "Alumno", "de prueba", originalDate);
        var charge = new MonthlyCharge
        {
            AcademyId = academy.Id, StudentId = student.Id, Year = originalDate.Year, Month = originalDate.Month,
            Status = MonthlyChargeStatus.Issued, IssueDate = originalDate, DueDate = originalDate, IssuedAt = DateTimeOffset.UtcNow
        };
        await using (var data = AcademyStore.ForTenant(directory, academy.Id))
        {
            data.Add(student);
            data.Add(charge);
            await data.SaveChangesAsync();
        }

        var store = scope.ServiceProvider.GetRequiredService<AcademyStore>();
        await store.AddChargeAdjustmentAsync(owner, academy.Id, charge.Id, Guid.NewGuid(), 50m, "Saldo de prueba", default);
        await store.AddChargeAdjustmentAsync(owner, academy.Id, charge.Id, Guid.NewGuid(), -5m, "Ajuste autorizado", default);
        var originalOperation = Guid.NewGuid();
        Assert.True(await store.RecordFullPaymentAsync(owner, academy.Id, charge.Id, originalOperation,
            PaymentMethod.Bizum, originalDate, 45m, default));
        Payment original;
        await using (var data = AcademyStore.ForTenant(directory, academy.Id))
            original = await data.Set<Payment>().SingleAsync();

        await using (var schema = AcademyStore.ForTenant(directory, Guid.Empty))
        {
            await schema.GetService<IMigrator>().MigrateAsync("20261205211504_ManualFullPayments");
            await schema.Database.MigrateAsync();
        }

        await Assert.ThrowsAsync<ChargeCreditPendingException>(() => store.AddChargeAdjustmentAsync(
            owner, academy.Id, charge.Id, Guid.NewGuid(), -1m, "Generaría saldo acreedor", default));
        var op = Guid.NewGuid();
        const string reason = "Cobro registrado por duplicado";
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            store.ReversePaymentAsync(teacher, academy.Id, charge.Id, original.Id, op, reason, default));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            store.ReversePaymentAsync(outsider, other.Id, charge.Id, original.Id, op, reason, default));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            store.ReversePaymentAsync(owner, academy.Id, Guid.NewGuid(), original.Id, op, reason, default));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            store.ReversePaymentAsync(owner, academy.Id, charge.Id, original.Id, op, " ", default));

        var concurrent = await Task.WhenAll(
            store.ReversePaymentAsync(owner, academy.Id, charge.Id, original.Id, op, reason, default),
            store.ReversePaymentAsync(owner, academy.Id, charge.Id, original.Id, op, reason, default));
        Assert.Single(concurrent, changed => changed);
        await Assert.ThrowsAsync<PaymentAlreadyReversedException>(() =>
            store.ReversePaymentAsync(owner, academy.Id, charge.Id, original.Id, Guid.NewGuid(), "Otro motivo", default));

        var corrected = await store.ChargePaymentsAsync(owner, academy.Id, charge.Id, default);
        Assert.Equal(45m, corrected.Balance);
        var historical = Assert.Single(corrected.Payments);
        Assert.Equal(PaymentStatus.Voided, historical.Status);
        Assert.Equal(reason, historical.Reversal?.Reason);
        Assert.Equal(today, historical.Reversal?.Date);
        Assert.Equal(45m, Assert.Single((await store.AnnualBillingAsync(owner, academy.Id, originalDate, default)).Charges).Balance);

        var cash = await store.CashReceiptsAsync(owner, academy.Id, originalDate, originalDate, default);
        Assert.Empty(cash.Receipts);
        Assert.Equal(PaymentStatus.Voided, Assert.Single(cash.Entries).Status);
        Assert.Empty((await store.CashReceiptsAsync(owner, academy.Id, today, today, default)).Entries);
        var proof = await store.PaymentReceiptAsync(owner, academy.Id, original.Id, default);
        Assert.Equal(PaymentStatus.Voided, proof.Status);
        Assert.Equal(reason, proof.Reversal?.Reason);
        Assert.Equal(originalDate, proof.Date);
        Assert.Equal(45m, proof.Amount);
        var allocation = Assert.Single(proof.Allocations);
        Assert.Equal(charge.Id, allocation.ChargeId);
        Assert.Equal(45m, allocation.Amount);

        await using (var data = AcademyStore.ForTenant(directory, academy.Id))
        {
            Assert.Equal(originalOperation, (await data.Set<Payment>().SingleAsync()).OperationId);
            Assert.Equal(45m, (await data.Set<PaymentAllocation>().SingleAsync()).Amount);
            var reversal = await data.Set<PaymentReversal>().SingleAsync();
            Assert.Equal(owner, reversal.ReversedBy);
            Assert.Equal(op, reversal.OperationId);
            Assert.Single(await data.Audit.Where(a => a.Action == "payment.reversed").ToListAsync());
        }

        Assert.False(await store.RecordFullPaymentAsync(owner, academy.Id, charge.Id, originalOperation,
            PaymentMethod.Bizum, originalDate, 45m, default));
        Assert.True(await store.AddChargeAdjustmentAsync(owner, academy.Id, charge.Id,
            Guid.NewGuid(), -10m, "Ajuste tras corregir el registro", default));
        Assert.True(await store.RecordFullPaymentAsync(owner, academy.Id, charge.Id, Guid.NewGuid(),
            PaymentMethod.Cash, today, 35m, default));
        Assert.Equal(0m, (await store.ChargePaymentsAsync(owner, academy.Id, charge.Id, default)).Balance);
    }
}
