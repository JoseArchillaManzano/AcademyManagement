using System.Globalization;
using Academy.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Academy.Web;

internal static class SessionMaintenance
{
    internal static async Task RunAsync(IServiceProvider services, string[] arguments, CancellationToken token)
    {
        if (arguments.Length is < 3 or > 4)
            throw new ArgumentException("Uso: catch-up-sessions <academia> <correo-propietario> [AAAA-MM]");

        DateOnly? from = null;
        if (arguments.Length == 4)
        {
            if (!DateOnly.TryParseExact(arguments[3] + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out var parsed))
                throw new ArgumentException("Indica el mes inicial con el formato AAAA-MM.");
            from = parsed;
        }

        var factory = services.GetRequiredService<IDbContextFactory<DirectoryDb>>();
        await using var directory = await factory.CreateDbContextAsync(token);
        var slug = arguments[1].Trim();
        var academy = await directory.Organizations.Where(organization => organization.Slug == slug && organization.IsActive)
            .Select(organization => (Guid?)organization.Id).SingleOrDefaultAsync(token);
        var users = services.GetRequiredService<UserManager<ApplicationUser>>();
        var actor = await users.FindByEmailAsync(arguments[2].Trim());
        if (academy is null || actor is null) throw new UnauthorizedAccessException("Academia o cuenta autorizada no disponible.");

        var store = services.GetRequiredService<AcademyStore>();
        var results = await store.CatchUpSessionsAsync(actor.Id, academy.Value, from, token);
        foreach (var (month, changes, closed) in results)
        {
            if (closed)
            {
                Console.WriteLine($"{month:yyyy-MM} | periodo económico cerrado");
                continue;
            }
            Console.WriteLine($"{month:yyyy-MM} | nuevas {changes.Sessions} | actualizadas {changes.Updated} | retiradas {changes.Withdrawn} | participantes añadidos {changes.Participants} | participantes retirados {changes.ParticipantsRemoved}");
        }
    }
}
