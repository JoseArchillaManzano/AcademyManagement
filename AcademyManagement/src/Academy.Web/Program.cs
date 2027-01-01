using Academy.Application.Academies;
using Academy.Infrastructure.Persistence;
using Academy.Web;
using Academy.Web.Components;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Components.Server.Circuits;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using MudBlazor.Services;

var builder = WebApplication.CreateBuilder(args);
var historicalClock = args is ["seed-demo", "historical"] && builder.Environment.IsDevelopment()
    ? new HistoricalDemoClock() : null;
builder.Services.AddSingleton<TimeProvider>(historicalClock is null ? TimeProvider.System : historicalClock);
var ownerMfa = new OwnerMfaPolicy(!builder.Environment.IsDevelopment() ||
    builder.Configuration.GetValue("Authentication:RequireMfaInDevelopment", true));
builder.Services.AddSingleton(ownerMfa);
var connection = builder.Configuration.GetConnectionString("Academy")
    ?? throw new InvalidOperationException("Configure ConnectionStrings:Academy.");
builder.Services.AddDbContextFactory<DirectoryDb>(o => o.UseNpgsql(connection));
builder.Services.AddIdentityCore<ApplicationUser>(o => o.User.RequireUniqueEmail = false)
    .AddEntityFrameworkStores<DirectoryDb>().AddSignInManager().AddDefaultTokenProviders();
builder.Services.AddAuthentication(IdentityConstants.ApplicationScheme).AddIdentityCookies();
builder.Services.ConfigureApplicationCookie(o => AccountSession.Configure(o, builder.Environment.IsDevelopment()));
builder.Services.AddScoped<CircuitHandler, AccountSessionCircuit>();
builder.Services.Configure<CookieAuthenticationOptions>(IdentityConstants.TwoFactorUserIdScheme,
    o => OwnerMfa.ConfigureChallenge(o, builder.Environment.IsDevelopment()));
builder.Services.Configure<DataProtectionTokenProviderOptions>(o => o.TokenLifespan = TimeSpan.FromHours(1));
builder.Services.AddAuthorization(o => o.AddPolicy(AcademyRoles.ManageUsers,
    p => p.AddRequirements(new AcademyPermission(AcademyRoles.ManageUsers))));
builder.Services.AddScoped<IAuthorizationHandler, AcademyPermissionHandler>();
builder.Services.AddScoped<AcademyStore>();
builder.Services.AddScoped<IAcademyAccess>(s => s.GetRequiredService<AcademyStore>());
builder.Services.AddScoped<Provisioning>();
builder.Services.AddCascadingAuthenticationState();
builder.Services.AddRazorComponents().AddInteractiveServerComponents();
builder.Services.AddScoped<Microsoft.AspNetCore.Components.Server.ProtectedBrowserStorage.ProtectedSessionStorage>();
builder.Services.AddMudServices();
var maintenanceCommand = args.FirstOrDefault() is "migrate" or "bootstrap" or "seed-demo" or "issue-token" or "catch-up-sessions" or "reset-owner-mfa";
if (!maintenanceCommand) builder.AddSessionAutomation(connection);
var app = builder.Build();

if (maintenanceCommand)
{
    await using var scope = app.Services.CreateAsyncScope();
    var services = scope.ServiceProvider;
    if (args[0] == "migrate")
    {
        var directory = services.GetRequiredService<DirectoryDb>();
        await directory.Database.MigrateAsync();
        await using var db = AcademyStore.ForTenant(directory, Guid.Empty);
        await db.Database.MigrateAsync();
    }
    else if (args[0] == "bootstrap" && args.Length == 4)
    {
        var password = builder.Configuration["Bootstrap:Password"] ?? throw new InvalidOperationException("Supply Bootstrap:Password.");
        await services.GetRequiredService<Provisioning>().BootstrapAsync(args[1], args[2], args[3], password, default);
    }
    else if (args is ["seed-demo", "historical"] && historicalClock is null)
        throw new InvalidOperationException("La demo histórica requiere Development.");
    else if (args is ["seed-demo"] or ["seed-demo", "historical"])
    {
        await DemoSeed.RunAsync(services, connection, app.Environment.IsDevelopment(), builder.Configuration["Bootstrap:Password"], default, historicalClock);
    }
    else if (args[0] == "seed-demo" && args.Length == 2)
    {
        var target = new Npgsql.NpgsqlConnectionStringBuilder(connection);
        if (!app.Environment.IsDevelopment() ||
            target.Host is not ("127.0.0.1" or "localhost" or "::1") ||
            target.Database?.EndsWith("_demo", StringComparison.OrdinalIgnoreCase) != true)
            throw new InvalidOperationException("Usa una base local dedicada con nombre terminado en _demo y entorno Development.");

        var password = builder.Configuration["Bootstrap:Password"] ?? throw new InvalidOperationException("Supply Bootstrap:Password.");
        await services.GetRequiredService<Provisioning>().BootstrapAsync(DemoData.Slug, "Academia de demostración", args[1], password, default);
        await DemoData.SeedAsync(services.GetRequiredService<DirectoryDb>(),
            services.GetRequiredService<UserManager<ApplicationUser>>(), args[1]);
    }
    else if (args[0] == "issue-token" && args.Length == 2)
    {
        var users = services.GetRequiredService<UserManager<ApplicationUser>>();
        var user = await users.FindByNameAsync(args[1].Trim()) ?? throw new InvalidOperationException("Unknown account.");
        if (!await services.GetRequiredService<DirectoryDb>().Memberships.AnyAsync(m =>
            m.UserId == user.Id && m.IsActive && m.Organization.IsActive))
            throw new InvalidOperationException("Account has no active academy membership.");
        Console.WriteLine(await users.GeneratePasswordResetTokenAsync(user));
    }
    else if (args[0] == "reset-owner-mfa")
        Environment.ExitCode = await OwnerMfaRecoveryCommand.RunAsync(services, args, Console.In, Console.Out);
    else if (args[0] == "catch-up-sessions")
    {
        using var cancellation = new CancellationTokenSource();
        ConsoleCancelEventHandler cancel = (_, e) => { e.Cancel = true; cancellation.Cancel(); };
        Console.CancelKeyPress += cancel;
        try { await SessionMaintenance.RunAsync(services, args, cancellation.Token); }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            Console.Error.WriteLine("Recuperación interrumpida. Puedes repetir el comando para completarla.");
            Environment.ExitCode = 1;
        }
        catch (SessionLocalTimeException ex)
        {
            Console.Error.WriteLine($"Revisa la franja del {ex.Date:dd/MM/yyyy} a las {ex.Time:HH:mm} por el cambio de hora.");
            Environment.ExitCode = 1;
        }
        catch (UnauthorizedAccessException)
        {
            Console.Error.WriteLine("Comprueba la academia activa y el correo de un propietario con acceso vigente.");
            Environment.ExitCode = 1;
        }
        catch (ArgumentException ex)
        {
            Console.Error.WriteLine(ex.Message);
            Environment.ExitCode = 1;
        }
        finally { Console.CancelKeyPress -= cancel; }
    }
    else throw new ArgumentException("Invalid maintenance command arguments.");
    return;
}

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
    app.UseHsts();
}
app.UseHttpsRedirection();
app.UseAuthentication();
app.Use(OwnerMfa.RequireForOwners);
app.UseAuthorization();
app.UseAntiforgery();
app.MapStaticAssets();
app.MapAccountEndpoints();
if (ownerMfa.Required) app.MapOwnerMfa();
app.MapRazorComponents<App>().AddInteractiveServerRenderMode();
app.Run();
