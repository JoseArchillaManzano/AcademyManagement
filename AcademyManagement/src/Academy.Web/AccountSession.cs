using Academy.Application.Academies;
using System.Security.Claims;
using Academy.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Server.Circuits;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Academy.Web;

internal static class AccountSession
{
    private const string SessionClaim = "academy:session_id";
    internal const string PendingMfa = "academy:mfa_pending";
    internal enum Access { Invalid, MfaRequired, Allowed }
    internal sealed record SessionKey(Guid Id, string UserId);

    internal static void Configure(CookieAuthenticationOptions options, bool development)
    {
        options.LoginPath = "/login";
        options.ExpireTimeSpan = TimeSpan.FromHours(8);
        options.SlidingExpiration = false;
        options.Cookie.HttpOnly = true;
        options.Cookie.SameSite = SameSiteMode.Lax;
        options.Cookie.SecurePolicy = development ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
        options.Events.OnSigningIn = async context =>
        {
            if (context.Principal?.Identity is not ClaimsIdentity identity ||
                identity.FindFirst(ClaimTypes.NameIdentifier)?.Value is not string userId ||
                context.Properties.ExpiresUtc is not DateTimeOffset expires)
                throw new InvalidOperationException("The sign-in ticket is missing its user or expiration.");

            var services = context.HttpContext.RequestServices;
            var factory = services.GetRequiredService<IDbContextFactory<DirectoryDb>>();
            var cancellation = context.HttpContext.RequestAborted;
            var now = DateTimeOffset.UtcNow;
            await using var db = await factory.CreateDbContextAsync(cancellation);
            await db.AccountSignIns.Where(s => s.UserId == userId && s.ExpiresAt <= now).ExecuteDeleteAsync(cancellation);
            var session = new AccountSignIn { Id = Guid.NewGuid(), UserId = userId, ExpiresAt = expires };
            db.AccountSignIns.Add(session);
            await db.SaveChangesAsync(cancellation);

            foreach (var claim in identity.FindAll(SessionClaim).ToArray())
                identity.RemoveClaim(claim);
            identity.AddClaim(new Claim(SessionClaim, session.Id.ToString("N")));
        };
        options.Events.OnValidatePrincipal = async context =>
        {
            if (context.Principal is { } principal && GetKey(principal) is { } key)
            {
                var access = await CheckAsync(principal, key, context.HttpContext.RequestServices, context.HttpContext.RequestAborted);
                if (access != Access.Invalid)
                {
                    if (access == Access.MfaRequired) context.HttpContext.Items[PendingMfa] = true;
                    return;
                }
            }

            context.RejectPrincipal();
            await context.HttpContext.SignOutAsync(IdentityConstants.ApplicationScheme);
        };
    }

    internal static SessionKey? GetKey(ClaimsPrincipal principal) =>
        principal.Identity?.IsAuthenticated == true && principal.FindFirstValue(ClaimTypes.NameIdentifier) is string userId &&
        Guid.TryParseExact(principal.FindFirstValue(SessionClaim), "N", out var id)
            ? new SessionKey(id, userId) : null;

    internal static async Task<Access> CheckAsync(ClaimsPrincipal principal, SessionKey key, IServiceProvider services,
        CancellationToken cancellation = default)
    {
        var identity = services.GetRequiredService<IOptions<IdentityOptions>>().Value;
        var stamp = principal.FindFirstValue(identity.ClaimsIdentity.SecurityStampClaimType);
        if (string.IsNullOrEmpty(stamp)) return Access.Invalid;

        var factory = services.GetRequiredService<IDbContextFactory<DirectoryDb>>();
        await using var db = await factory.CreateDbContextAsync(cancellation);
        var now = DateTimeOffset.UtcNow;
        var requiresMfa = services.GetRequiredService<OwnerMfaPolicy>().Required;
        var account = await (from session in db.AccountSignIns
                      join user in db.Users on session.UserId equals user.Id
                      where session.Id == key.Id && session.UserId == key.UserId && session.ExpiresAt > now &&
                          user.SecurityStamp == stamp && db.Memberships.Any(m => m.UserId == user.Id && m.IsActive && m.Organization.IsActive)
                      select new { RequiresMfa = requiresMfa && db.Memberships.Any(m => m.UserId == user.Id && m.IsActive &&
                          m.Role == AcademyRoles.Owner && m.Organization.IsActive), user.TwoFactorEnabled }).SingleOrDefaultAsync(cancellation);
        if (account is null) return Access.Invalid;
        return account.RequiresMfa && (!account.TwoFactorEnabled || !principal.HasClaim("amr", "mfa"))
            ? Access.MfaRequired : Access.Allowed;
    }

    internal static async Task RevokeAsync(ClaimsPrincipal principal, IDbContextFactory<DirectoryDb> factory,
        CancellationToken cancellation)
    {
        if (GetKey(principal) is not { } key) return;
        await using var db = await factory.CreateDbContextAsync(cancellation);
        await db.AccountSignIns.Where(s => s.Id == key.Id && s.UserId == key.UserId).ExecuteDeleteAsync(cancellation);
    }
}

internal sealed class AccountSessionCircuit(AuthenticationStateProvider authentication,
    IServiceScopeFactory scopes, NavigationManager navigation) : CircuitHandler, IDisposable
{
    private readonly SemaphoreSlim validation = new(1);
    private AccountSession.SessionKey? startSession;

    public override Func<CircuitInboundActivityContext, Task> CreateInboundActivityHandler(
        Func<CircuitInboundActivityContext, Task> next) => async context =>
    {
        Task? activity = null;
        // Preserve the order in which events reach the renderer while the database check is in flight.
        await validation.WaitAsync();
        try
        {
            var user = (await authentication.GetAuthenticationStateAsync()).User;
            if (AccountSession.GetKey(user) is { } key && (startSession ??= key) == key)
            {
                await using var scope = scopes.CreateAsyncScope();
                if (await AccountSession.CheckAsync(user, key, scope.ServiceProvider) == AccountSession.Access.Allowed)
                    activity = next(context);
            }
            if (activity is null)
                navigation.NavigateTo("/login", new NavigationOptions { ForceLoad = true, ReplaceHistoryEntry = true });
        }
        finally
        {
            validation.Release();
        }
        // An event may await JS interop, so let its completion enter without waiting for the event to finish.
        if (activity is not null) await activity;
    };

    public void Dispose() => validation.Dispose();
}
