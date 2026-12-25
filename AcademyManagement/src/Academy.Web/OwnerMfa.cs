using System.Security.Claims;
using Academy.Application.Academies;
using Academy.Infrastructure.Persistence;
using Academy.Web.Components.Pages;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Academy.Web;

internal sealed record OwnerMfaPolicy(bool Required);

internal static class OwnerMfa
{
    internal const string SetupPath = "/account/security";
    internal const string ChallengePath = "/login/mfa";
    private const string StartPath = "/account/mfa/start";
    private const string EnablePath = "/account/mfa/enable";

    internal static async Task RequireForOwners(HttpContext context, Func<Task> next)
    {
        if (context.Items.ContainsKey(AccountSession.PendingMfa) &&
            (context.GetEndpoint()?.Metadata.GetMetadata<IAuthorizeData>() is not null ||
                context.Request.Path.StartsWithSegments("/_blazor")) &&
            context.Request.Path.Value is not (SetupPath or StartPath or EnablePath or "/account/logout"))
        {
            if (HttpMethods.IsGet(context.Request.Method) && !context.Request.Path.StartsWithSegments("/_blazor"))
                context.Response.Redirect(SetupPath);
            else
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }
        await next();
    }

    internal static void ConfigureChallenge(CookieAuthenticationOptions options, bool development)
    {
        options.Cookie.HttpOnly = true;
        options.Cookie.SameSite = SameSiteMode.Lax;
        options.Cookie.SecurePolicy = development ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
        options.Events.OnSigningIn = async context =>
        {
            if (context.Principal?.Identity is not ClaimsIdentity identity || identity.Name is not string userId)
                throw new InvalidOperationException("The MFA challenge is missing its user.");
            var users = context.HttpContext.RequestServices.GetRequiredService<UserManager<ApplicationUser>>();
            var user = await users.FindByIdAsync(userId) ?? throw new InvalidOperationException("The MFA challenge user is unavailable.");
            identity.AddClaim(new Claim("academy:mfa_stamp", await users.GetSecurityStampAsync(user)));
        };
        options.Events.OnValidatePrincipal = async context =>
        {
            if (context.Principal?.Identity?.Name is string userId &&
                context.Principal.FindFirstValue("academy:mfa_stamp") is string stamp)
            {
                var users = context.HttpContext.RequestServices.GetRequiredService<UserManager<ApplicationUser>>();
                var user = await users.FindByIdAsync(userId);
                if (user is not null && await users.GetTwoFactorEnabledAsync(user) &&
                    await users.GetSecurityStampAsync(user) == stamp) return;
            }
            context.RejectPrincipal();
        };
    }

    internal static void MapOwnerMfa(this WebApplication app)
    {
        app.MapPost("/account/login/mfa", async ([FromForm] string code, [FromForm] bool? recovery,
            SignInManager<ApplicationUser> signIn, UserManager<ApplicationUser> users) =>
        {
            var user = await signIn.GetTwoFactorAuthenticationUserAsync();
            if (user is null || await users.IsLockedOutAsync(user)) return Results.LocalRedirect("/login?failed=true");
            code = code.Trim().Replace(" ", "");
            var result = recovery == true
                ? await signIn.TwoFactorRecoveryCodeSignInAsync(code)
                : await signIn.TwoFactorAuthenticatorSignInAsync(code.Replace("-", ""), false, false);
            if (recovery == true && !result.Succeeded) await users.AccessFailedAsync(user);
            return Results.LocalRedirect(result.Succeeded ? "/" : ChallengePath + "?failed=true");
        });

        app.MapPost(StartPath, async ([FromForm] string password, HttpContext context, DirectoryDb directory,
            UserManager<ApplicationUser> users, SignInManager<ApplicationUser> signIn, CancellationToken token) =>
        {
            var user = await EnrollmentOwnerAsync(context, directory, users, token);
            if (user is null) return Results.Forbid();
            if (!(await signIn.CheckPasswordSignInAsync(user, password, lockoutOnFailure: true)).Succeeded)
                return Results.LocalRedirect(SetupPath + "?failed=true");

            var key = await users.GetAuthenticatorKeyAsync(user);
            if (key is null)
            {
                if (!(await users.ResetAuthenticatorKeyAsync(user)).Succeeded)
                    return Results.LocalRedirect(SetupPath + "?failed=true");
                key = await users.GetAuthenticatorKeyAsync(user);
                await signIn.RefreshSignInAsync(user);
            }
            if (key is null) return Results.LocalRedirect(SetupPath + "?failed=true");
            context.Response.Headers.CacheControl = "no-store";
            return new RazorComponentResult<MfaEnrollment>(new { Key = key });
        }).RequireAuthorization();

        app.MapPost(EnablePath, async ([FromForm] string code, HttpContext context, DirectoryDb directory,
            UserManager<ApplicationUser> users, SignInManager<ApplicationUser> signIn, CancellationToken token) =>
        {
            await using var tx = await directory.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, token);
            var user = await EnrollmentOwnerAsync(context, directory, users, token);
            if (user is null) return Results.Forbid();
            if (await users.IsLockedOutAsync(user)) return Results.LocalRedirect(SetupPath + "?failed=true");
            var valid = await users.VerifyTwoFactorTokenAsync(user, users.Options.Tokens.AuthenticatorTokenProvider,
                code.Trim().Replace(" ", "").Replace("-", ""));
            if (!valid)
            {
                await users.AccessFailedAsync(user);
                await tx.CommitAsync(token);
                return Results.LocalRedirect(SetupPath + "?failed=true");
            }

            if (!(await users.SetTwoFactorEnabledAsync(user, true)).Succeeded)
                return Results.LocalRedirect(SetupPath + "?failed=true");
            var codes = await users.GenerateNewTwoFactorRecoveryCodesAsync(user, 10);
            if (codes is null) return Results.LocalRedirect(SetupPath + "?failed=true");
            await directory.AccountSignIns.Where(s => s.UserId == user.Id).ExecuteDeleteAsync(token);
            await tx.CommitAsync(token);
            await signIn.SignOutAsync();
            context.Response.Headers.CacheControl = "no-store";
            return new RazorComponentResult<MfaRecoveryCodes>(new { Codes = codes.ToArray() });
        }).RequireAuthorization();
    }

    private static async Task<ApplicationUser?> EnrollmentOwnerAsync(HttpContext context, DirectoryDb directory,
        UserManager<ApplicationUser> users, CancellationToken token)
    {
        var user = await users.GetUserAsync(context.User);
        return user is not null && !user.TwoFactorEnabled &&
            await directory.Memberships.AnyAsync(m => m.UserId == user.Id && m.Role == AcademyRoles.Owner &&
                m.IsActive && m.Organization.IsActive, token) ? user : null;
    }
}
