using System.Security.Claims;
using Academy.Application.Academies;
using Academy.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;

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
        app.MapPost("/account/login", async ([FromForm] string email, [FromForm] string password, SignInManager<ApplicationUser> signin) =>
        {
            var result = await signin.PasswordSignInAsync(email.Trim(), password, false, lockoutOnFailure: true);
            return Results.LocalRedirect(result.Succeeded ? "/" : "/login?failed=true");
        });
        app.MapPost("/account/logout", async (SignInManager<ApplicationUser> signin, HttpContext context,
            Microsoft.AspNetCore.Antiforgery.IAntiforgery antiforgery) =>
        {
            await antiforgery.ValidateRequestAsync(context);
            await signin.SignOutAsync();
            return Results.LocalRedirect("/login");
        }).RequireAuthorization();
        app.MapPost("/account/reset", async ([FromForm] string email, [FromForm] string token, [FromForm] string password,
            UserManager<ApplicationUser> users) =>
        {
            var user = await users.FindByEmailAsync(email.Trim());
            if (user != null && (await users.ResetPasswordAsync(user, token.Trim(), password)).Succeeded)
                return Results.LocalRedirect("/login");
            return Results.LocalRedirect("/recover?failed=true");
        });
        app.MapPost("/academies/{academyId:guid}/teachers", async (Guid academyId, [FromForm] string email,
            HttpContext http, IAuthorizationService authorization, Provisioning provisioning, CancellationToken token) =>
        {
            if (!(await authorization.AuthorizeAsync(http.User, academyId, AcademyRoles.ManageUsers)).Succeeded)
                return Results.StatusCode(403);
            try
            {
                await provisioning.AddTeacherAsync(http.User.FindFirstValue(ClaimTypes.NameIdentifier)!, academyId, email.Trim(), token);
                return Results.LocalRedirect($"/academy/{academyId}?added=true");
            }
            catch (UnauthorizedAccessException) { return Results.StatusCode(403); }
            catch (ArgumentException) { return Results.LocalRedirect($"/academy/{academyId}?invalid=true"); }
        }).RequireAuthorization();
    }
}
