using Academy.Application.Academies;
using Academy.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Academy.Web;

internal static class OwnerMfaRecoveryCommand
{
    internal static async Task<int> RunAsync(IServiceProvider services, string[] arguments, TextReader input, TextWriter output)
    {
        if (arguments.Length != 3 || string.IsNullOrWhiteSpace(arguments[1]) || string.IsNullOrWhiteSpace(arguments[2]))
        {
            await output.WriteLineAsync("Uso: reset-owner-mfa <academia> <correo-del-propietario>");
            return 1;
        }
        var slug = arguments[1].Trim();
        var email = arguments[2].Trim();
        var db = services.GetRequiredService<DirectoryDb>();
        var users = services.GetRequiredService<UserManager<ApplicationUser>>();
        var account = await users.FindByEmailAsync(email);
        var academy = account is null ? null : await FindAcademyAsync(db, slug, account.Id);
        if (account is null || academy is null || !account.TwoFactorEnabled)
        {
            await output.WriteLineAsync("La academia, el propietario activo o su autenticador no están disponibles.");
            return 1;
        }

        await output.WriteLineAsync("Comprueba la identidad por el canal previamente acordado. Introduce la referencia privada de esa verificación:");
        var reference = (await input.ReadLineAsync())?.Trim();
        await output.WriteLineAsync("Introduce el motivo del restablecimiento sin incluir credenciales ni datos de verificación:");
        var reason = (await input.ReadLineAsync())?.Trim();
        if (reference is null || reference.Length is < 1 or > 200 || reason is null || reason.Length is < 1 or > 500)
        {
            await output.WriteLineAsync("Se requiere una referencia de hasta 200 caracteres y un motivo de hasta 500.");
            return 1;
        }
        await output.WriteLineAsync("La cuenta es global. Se invalidarán sus sesiones, autenticador y códigos. Escribe VERIFICADO Y RESTABLECER para confirmar:");
        if (!string.Equals(await input.ReadLineAsync(), "VERIFICADO Y RESTABLECER", StringComparison.Ordinal))
        {
            await output.WriteLineAsync("Operación cancelada.");
            return 1;
        }

        await using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
        await db.Entry(account).ReloadAsync();
        if (db.Entry(account).State == EntityState.Detached || !account.TwoFactorEnabled ||
            await FindAcademyAsync(db, slug, account.Id) != academy)
        {
            await output.WriteLineAsync("El acceso o la configuración de la cuenta ha cambiado.");
            return 1;
        }
        if (!(await users.ResetAuthenticatorKeyAsync(account)).Succeeded ||
            await users.GenerateNewTwoFactorRecoveryCodesAsync(account, 0) is null ||
            !(await users.SetTwoFactorEnabledAsync(account, false)).Succeeded)
        {
            await output.WriteLineAsync("No se pudo completar el restablecimiento.");
            return 1;
        }

        await db.AccountSignIns.Where(s => s.UserId == account.Id).ExecuteDeleteAsync();
        db.OwnerMfaResets.Add(new OwnerMfaReset { Id = Guid.NewGuid(), AcademyId = academy.Value, UserId = account.Id,
            Operator = Environment.UserName, VerificationReference = reference, Reason = reason, OccurredAt = DateTimeOffset.UtcNow });
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        await output.WriteLineAsync("MFA restablecido. El propietario debe autenticarse y configurar otro autenticador.");
        return 0;
    }

    private static Task<Guid?> FindAcademyAsync(DirectoryDb db, string slug, string userId) =>
        db.Memberships.Where(m => m.UserId == userId && m.Role == AcademyRoles.Owner && m.IsActive &&
            m.Organization.IsActive && m.Organization.Slug == slug).Select(m => (Guid?)m.AcademyId).SingleOrDefaultAsync();
}
