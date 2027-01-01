using System.Security.Claims;
using Academy.Application.Academies;
using Academy.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Academy.Web;

public sealed record AcademyPermission(string Name) : IAuthorizationRequirement;

public sealed class AcademyPermissionHandler(IAcademyAccess access) : AuthorizationHandler<AcademyPermission, Guid>
{
    protected override async Task HandleRequirementAsync(AuthorizationHandlerContext context, AcademyPermission requirement, Guid resource)
    {
        if (context.User.FindFirstValue(ClaimTypes.NameIdentifier) is string id &&
            await access.IsAllowedAsync(id, resource, requirement.Name, default))
            context.Succeed(requirement);
    }
}

public static class Accounts
{
    public static void MapAccountEndpoints(this WebApplication app)
    {
        app.MapPost("/account/login", async ([FromForm(Name = "email")] string userName, [FromForm] string password,
            SignInManager<ApplicationUser> signin, OwnerMfaPolicy mfa, DirectoryDb directory, CancellationToken token) =>
        {
            var name = userName.Trim();
            var user = await signin.UserManager.FindByNameAsync(name);
            if (user is null || !await directory.Memberships.AnyAsync(m => m.UserId == user.Id &&
                m.IsActive && m.Organization.IsActive, token))
                return Results.LocalRedirect("/login?failed=true");
            if (!mfa.Required)
            {
                if (!(await signin.CheckPasswordSignInAsync(user, password, lockoutOnFailure: true)).Succeeded)
                    return Results.LocalRedirect("/login?failed=true");
                if (signin.UserManager.SupportsUserLockout && !(await signin.UserManager.ResetAccessFailedCountAsync(user)).Succeeded)
                    return Results.LocalRedirect("/login?failed=true");
                await signin.SignInAsync(user, isPersistent: false);
                return Results.LocalRedirect("/");
            }

            var result = await signin.PasswordSignInAsync(user, password, false, lockoutOnFailure: true);
            return Results.LocalRedirect(result.Succeeded ? "/" : result.RequiresTwoFactor ? OwnerMfa.ChallengePath : "/login?failed=true");
        });
        app.MapPost("/account/logout", async (SignInManager<ApplicationUser> signin, HttpContext context,
            Microsoft.AspNetCore.Antiforgery.IAntiforgery antiforgery, IDbContextFactory<DirectoryDb> directory) =>
        {
            if (!await antiforgery.IsRequestValidAsync(context)) return Results.BadRequest();
            await AccountSession.RevokeAsync(context.User, directory, context.RequestAborted);
            await signin.SignOutAsync();
            return Results.LocalRedirect("/login");
        }).RequireAuthorization();
        app.MapPost("/account/reset", async ([FromForm(Name = "email")] string userName, [FromForm] string token, [FromForm] string password,
            UserManager<ApplicationUser> users, DirectoryDb directory, CancellationToken cancellation) =>
        {
            var user = await users.FindByNameAsync(userName.Trim());
            if (user != null && await directory.Memberships.AnyAsync(m => m.UserId == user.Id &&
                m.IsActive && m.Organization.IsActive, cancellation) &&
                (await users.ResetPasswordAsync(user, token.Trim(), password)).Succeeded)
                return Results.LocalRedirect("/login");
            return Results.LocalRedirect("/recover?failed=true");
        });
        app.MapPost("/academies/{academyId:guid}/teachers", async (Guid academyId, [FromForm(Name = "email")] string userName,
            HttpContext http, IAuthorizationService authorization, Provisioning provisioning, CancellationToken token) =>
        {
            if (!(await authorization.AuthorizeAsync(http.User, academyId, AcademyRoles.ManageUsers)).Succeeded)
                return Results.StatusCode(403);
            try
            {
                await provisioning.AddTeacherAsync(http.User.FindFirstValue(ClaimTypes.NameIdentifier)!, academyId, userName.Trim(), token);
                return Results.LocalRedirect($"/academy/{academyId}/users?added=true");
            }
            catch (UnauthorizedAccessException) { return Results.StatusCode(403); }
            catch (Exception ex) when (ex is ArgumentException or DbUpdateException or Npgsql.NpgsqlException) { return Results.LocalRedirect($"/academy/{academyId}/users?invalid=true"); }
        }).RequireAuthorization();
    }
}
