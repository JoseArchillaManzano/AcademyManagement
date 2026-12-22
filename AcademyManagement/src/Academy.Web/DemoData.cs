using Academy.Domain.Billing;
using Academy.Domain.Students;
using Academy.Domain.Teachers;
using Academy.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Academy.Web;

internal static class DemoData
{
    internal const string Slug = "demo-local";

    internal static async Task SeedAsync(DirectoryDb directory, UserManager<ApplicationUser> users, string email)
    {
        var academy = await directory.Organizations.SingleAsync(o => o.Slug == Slug);
        var owner = await users.FindByEmailAsync(email) ?? throw new InvalidOperationException("Unknown demo account.");
        await using var db = AcademyStore.ForTenant(directory, academy.Id);
        await using var transaction = await db.Database.BeginTransactionAsync();
        await db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(483992102)");
        if (await db.Set<Student>().AnyAsync())
        {
            Console.WriteLine("La academia de demostración ya contiene alumnos. Se conservan sus datos.");
            return;
        }

        var now = DateTimeOffset.UtcNow;
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, TimeZoneInfo.FindSystemTimeZoneById(academy.TimeZone)).DateTime);
        var month = new DateOnly(today.Year, today.Month, 1);
        var start = month.AddMonths(-3);
        for (var index = 1; index <= 80; index++)
        {
            var student = new Student(academy.Id, index % 8 == 0 ? "Ágata" : "Estudiante", $"Demo {index:00}", start);
            db.Add(student);
            for (var offset = 0; offset < 4; offset++)
            {
                if ((index + offset) % 5 == 0) continue;
                var period = start.AddMonths(offset);
                var amount = 25m + (index + offset) % 9 * 7.50m;
                var charge = new MonthlyCharge
                {
                    AcademyId = academy.Id, StudentId = student.Id, Year = period.Year, Month = period.Month,
                    Status = MonthlyChargeStatus.Issued, IssueDate = period,
                    IssuedAt = period == month ? now : new DateTimeOffset(period.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero),
                    DueDate = period == month ? today.AddDays(10) : period.AddDays(10)
                };
                charge.Adjustments.Add(new()
                {
                    AcademyId = academy.Id, MonthlyChargeId = charge.Id, OperationId = Guid.NewGuid(),
                    Amount = amount, Reason = "Importe sintético de demostración", CreatedBy = owner.Id, CreatedAt = now
                });
                db.Add(charge);
                if ((index + offset) % 3 != 0) continue;

                var payment = new Payment
                {
                    AcademyId = academy.Id, StudentId = student.Id, OperationId = Guid.NewGuid(),
                    PaymentDate = period == month ? today : period.AddDays(5),
                    Amount = amount, Method = PaymentMethod.BankTransfer, RecordedBy = owner.Id
                };
                db.AddRange(payment, new PaymentAllocation
                {
                    AcademyId = academy.Id, StudentId = student.Id, PaymentId = payment.Id, MonthlyChargeId = charge.Id, Amount = amount
                });
            }
        }

        db.AddRange(new[] { "Laura Demo", "Pablo Demo", "Elena Demo" }
            .Select(name => new Teacher { AcademyId = academy.Id, Name = name }));
        var category = new ExpenseCategory { AcademyId = academy.Id, Name = "Material", NormalizedName = "MATERIAL" };
        db.Add(category);
        for (var index = 1; index <= 12; index++)
            db.Add(new Expense
            {
                AcademyId = academy.Id, CategoryId = category.Id, CategoryName = category.Name,
                Description = $"Material de aula {index:00}", Currency = academy.Currency, Amount = index * 6.50m,
                AccrualDate = month.AddDays(Math.Min(index - 1, today.Day - 1)), OperationId = Guid.NewGuid()
            });
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        Console.WriteLine("Datos de demostración creados: 80 alumnos, cuotas, cobros, tres profesores y doce gastos.");
    }
}
