using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Globalization;
using System.Diagnostics;
using Academy.Infrastructure.Persistence;
using Academy.Domain.Academic;
using Academy.Domain.Billing;
using Academy.Domain.Students;
using Academy.Domain.Teachers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Playwright;
using Academy.Testing;
using Xunit;

namespace Academy.EndToEndTests;

public class AccessFlowTests(Xunit.Abstractions.ITestOutputHelper output)
{
    [Fact]
    public async Task OwnerChangesAcademyAndRevocationIsEnforcedInOpenPage()
    {
        await using var container = new PostgresFixture();
        await container.StartAsync();
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "AcademyManagement.sln")))
            directory = directory.Parent;
        var web = Path.Combine(directory!.FullName, "src", "Academy.Web");
        var configuration = new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name;
        var password = Guid.NewGuid().ToString("N") + "aA!";
        const string email = "owner@example.invalid";
        Guid? scheduledAcademy = null;
        var requireMfa = true;

        Process Start(params string[] args)
        {
            var info = new ProcessStartInfo("dotnet") { WorkingDirectory = web, UseShellExecute = false,
                RedirectStandardOutput = true, RedirectStandardInput = args.FirstOrDefault() == "reset-owner-mfa", CreateNoWindow = true };
            info.ArgumentList.Add(Environment.GetEnvironmentVariable("ACADEMY_TEST_WEB_DLL")
                ?? Path.Combine(web, "bin", configuration, "net10.0", "Academy.Web.dll"));
            foreach (var arg in args) info.ArgumentList.Add(arg);
            info.Environment["ASPNETCORE_ENVIRONMENT"] = "Development";
            if (requireMfa) info.Environment["Authentication__RequireMfaInDevelopment"] = "true";
            else info.Environment.Remove("Authentication__RequireMfaInDevelopment");
            info.Environment["ConnectionStrings__Academy"] = container.ConnectionString;
            info.Environment["Bootstrap__Password"] = password;
            if (scheduledAcademy is { } academy && args.FirstOrDefault() == "--urls")
            {
                info.Environment["SessionAutomation__Enabled"] = "true";
                info.Environment["SessionAutomation__Academies__0__AcademyId"] = academy.ToString();
                info.Environment["SessionAutomation__Academies__0__OwnerEmail"] = email;
                info.Environment["SessionAutomation__Academies__0__DraftDay"] = "1";
            }
            return Process.Start(info)!;
        }

        async Task Run(params string[] args)
        {
            using var process = Start(args);
            var output = await process.StandardOutput.ReadToEndAsync();
            await process.WaitForExitAsync();
            Assert.True(process.ExitCode == 0, output);
        }

        await Run("migrate");
        await Run("bootstrap", "norte", "Academia Norte", email);
        await Run("catch-up-sessions", "norte", email);
        await Run("bootstrap", "sur", "Academia Sur", "other@example.invalid");
        await using var db = new DirectoryDb(new DbContextOptionsBuilder<DirectoryDb>()
            .UseNpgsql(container.ConnectionString).Options);
        var north = await db.Organizations.SingleAsync(o => o.Slug == "norte");
        var south = await db.Organizations.SingleAsync(o => o.Slug == "sur");
        var membership = await db.Memberships.SingleAsync(m => m.AcademyId == north.Id);
        db.Memberships.Add(new() { AcademyId = south.Id, UserId = membership.UserId, Role = "Teacher" });
        await db.SaveChangesAsync();

        scheduledAcademy = north.Id;
        using var server = Start("--urls", "http://127.0.0.1:0");
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            string? url = null;
            while (await server.StandardOutput.ReadLineAsync(timeout.Token) is string line)
            {
                const string marker = "Now listening on: ";
                var index = line.IndexOf(marker, StringComparison.Ordinal);
                if (index >= 0) { url = line[(index + marker.Length)..].Trim(); break; }
            }
            Assert.NotNull(url);
            async Task DrainAsync() { while (await server.StandardOutput.ReadLineAsync() is string line) output.WriteLine(line); }
            var drain = DrainAsync();
            await using (var storage = new Npgsql.NpgsqlConnection(container.ConnectionString))
            {
                await storage.OpenAsync(timeout.Token);
                await using var saved = new Npgsql.NpgsqlCommand(
                    "SELECT value FROM hangfire.hash WHERE key = @checkpoint AND field = 'month'", storage);
                saved.Parameters.AddWithValue("checkpoint", $"academy:sessions:{north.Id:N}");
                while (await saved.ExecuteScalarAsync(timeout.Token) is null)
                    await Task.Delay(TimeSpan.FromMilliseconds(250), timeout.Token);
                await using var schedule = new Npgsql.NpgsqlCommand(
                    "SELECT value FROM hangfire.hash WHERE key = @job AND field = 'Cron'", storage);
                schedule.Parameters.AddWithValue("job", $"recurring-job:academy-sessions-{north.Id:N}");
                Assert.Equal("0 2 * * *", await schedule.ExecuteScalarAsync(timeout.Token));
                schedule.Parameters["job"].Value = $"recurring-job:academy-drafts-{north.Id:N}";
                Assert.Equal("0 2 * * *", await schedule.ExecuteScalarAsync(timeout.Token));

                await using var draftProgress = new Npgsql.NpgsqlCommand(
                    "SELECT value FROM hangfire.hash WHERE key = @checkpoint AND field = 'nextMonth'", storage);
                draftProgress.Parameters.AddWithValue("checkpoint", $"academy:drafts:{north.Id:N}");
                var localNow = TimeZoneInfo.ConvertTimeBySystemTimeZoneId(DateTime.UtcNow, "Europe/Madrid");
                var nextDraftMonth = new DateOnly(localNow.Year, localNow.Month, 1).AddMonths(1).ToString("yyyy-MM-dd");
                while (!Equals(nextDraftMonth, await draftProgress.ExecuteScalarAsync(timeout.Token)))
                    await Task.Delay(TimeSpan.FromMilliseconds(250), timeout.Token);
            }
            using var playwright = await Playwright.CreateAsync();
            var browserChannel = Environment.GetEnvironmentVariable("ACADEMY_BROWSER_CHANNEL");
            await using var browser = browserChannel == "firefox"
                ? await playwright.Firefox.LaunchAsync()
                : await playwright.Chromium.LaunchAsync(new() { Channel = browserChannel });
            await using var sharedBrowser = await browser.NewContextAsync();
            var page = await sharedBrowser.NewPageAsync();
            page.PageError += (_, error) => output.WriteLine(error);
            page.Console += (_, message) => { if (message.Type == "error") output.WriteLine(message.Text); };
            await page.GotoAsync(url);
            await SubmitOwnerPassword(page);
            await page.GetByRole(AriaRole.Heading, new() { Name = "Configurar autenticador" }).WaitForAsync();
            await page.GotoAsync(url + $"/academy/{north.Id}");
            Assert.EndsWith("/account/security", page.Url);
            var (ownerKey, oldRecoveryCode) = await EnrollOwnerAsync(page);
            await page.GotoAsync(url + "/login");
            await SignInOwnerAsync(page, ownerKey);
            await page.GetByRole(AriaRole.Link, new() { Name = "norte" }).ClickAsync();
            await page.GetByRole(AriaRole.Heading, new() { Name = "Academia Norte" }).WaitForAsync();
            await page.GetByRole(AriaRole.Heading, new() { Name = "Devengo y deuda · EUR" }).WaitForAsync();
            foreach (var width in new[] { 1440, 768, 390 })
            {
                await page.SetViewportSizeAsync(width, 900);
                var overflow = await page.EvaluateAsync<string[]>("Array.from(document.querySelectorAll('*')).filter(e => e.getBoundingClientRect().right > innerWidth + 1).map(e => e.tagName + '.' + e.className)");
                Assert.True(overflow.Length == 0, $"Overflow at {width}px: {string.Join(", ", overflow.Take(8))}");
                var toggle = page.GetByRole(AriaRole.Button, new() { Name = "Abrir menú" });
                if (width == 390) await toggle.ClickAsync();
                Assert.True(await page.GetByRole(AriaRole.Link, new() { Name = "Alumnos", Exact = true }).IsVisibleAsync());
                if (width == 390) await page.Keyboard.PressAsync("Escape");
            }
            await page.SetViewportSizeAsync(1440, 900);
            await Assertions.Expect(page.GetByLabel("Nombre de la academia")).ToHaveCountAsync(0);
            await page.GetByRole(AriaRole.Link, new() { Name = "Configuración", Exact = true }).ClickAsync();
            await page.GetByRole(AriaRole.Heading, new() { Name = "Configuración", Exact = true }).WaitForAsync();
            await page.GetByLabel("Nombre de la academia").FillAsync("Centro Norte");
            await page.GetByRole(AriaRole.Button, new() { Name = "Guardar nombre" }).ClickAsync();
            await page.GetByText("Nombre guardado.", new() { Exact = true }).WaitForAsync();
            await page.GetByRole(AriaRole.Link, new() { Name = "Política de recuperaciones" }).ClickAsync();
            await Assertions.Expect(page.GetByRole(AriaRole.Radio)).ToHaveCountAsync(3);
            await Assertions.Expect(page.GetByRole(AriaRole.Button, new() { Name = "Guardar política" })).ToBeDisabledAsync();
            await page.GetByRole(AriaRole.Link, new() { Name = "Volver a configuración" }).ClickAsync();
            await page.GetByRole(AriaRole.Heading, new() { Name = "Configuración", Exact = true }).WaitForAsync();
            await page.GetByRole(AriaRole.Link, new() { Name = "Volver a inicio" }).ClickAsync();
            await page.GetByRole(AriaRole.Heading, new() { Name = "Centro Norte" }).WaitForAsync();
            const string invitedUserName = "docente.ficticio";

            await page.GetByRole(AriaRole.Link, new() { Name = "Catálogos", Exact = true }).ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Nueva asignatura", Exact = true }).ClickAsync();
            var catalogEditor = page.GetByRole(AriaRole.Dialog);
            await catalogEditor.GetByRole(AriaRole.Button, new() { Name = "Añadir asignatura" }).ClickAsync();
            await Assertions.Expect(catalogEditor.GetByLabel("Nombre de la asignatura")).ToHaveAttributeAsync("aria-invalid", "true");
            await catalogEditor.GetByLabel("Nombre de la asignatura").FillAsync("Matemáticas");
            await page.GetByRole(AriaRole.Button, new() { Name = "Añadir asignatura" }).ClickAsync();
            await page.GetByText("Asignatura añadida.", new() { Exact = true }).WaitForAsync();
            await page.GetByRole(AriaRole.Tab, new() { Name = "Servicios educativos" }).ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Nuevo servicio", Exact = true }).ClickAsync();
            await catalogEditor.GetByLabel("Nombre del servicio").FillAsync("Servicio ficticio");
            await page.GetByRole(AriaRole.Button, new() { Name = "Añadir servicio" }).ClickAsync();
            await page.GetByRole(AriaRole.Link, new() { Name = "Ver tarifas de Servicio ficticio" }).ClickAsync();
            await page.GetByText("Este servicio aún no tiene tarifa.", new() { Exact = true }).WaitForAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Nueva tarifa" }).ClickAsync();
            await page.GetByLabel("Importe por hora").FillAsync("15,25 €");
            await page.GetByLabel("Válida desde").FillAsync("2026-09-01");
            await page.GetByRole(AriaRole.Button, new() { Name = "Guardar tarifa" }).ClickAsync();
            await page.GetByText("01/09/2026 – sin fin", new() { Exact = true }).WaitForAsync();
            Assert.Equal(0, await page.GetByLabel("Importe por hora").CountAsync());
            await page.GetByRole(AriaRole.Link, new() { Name = "Volver a catálogos" }).ClickAsync();
            var catalogService = page.GetByRole(AriaRole.Row).Filter(new() { HasText = "Servicio ficticio" });
            await catalogService.GetByText("15,25 EUR/h", new() { Exact = true }).WaitForAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Nuevo servicio", Exact = true }).ClickAsync();
            await catalogEditor.GetByLabel("Nombre del servicio").FillAsync("Tarifas de prueba");
            await page.GetByRole(AriaRole.Button, new() { Name = "Añadir servicio" }).ClickAsync();
            await page.GetByRole(AriaRole.Link, new() { Name = "Ver tarifas de Tarifas de prueba" }).ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Nueva tarifa" }).ClickAsync();
            await page.GetByLabel("Importe por hora").FillAsync("4,50€");
            await page.GetByLabel("Válida desde").FillAsync("2027-01-01");
            await page.GetByRole(AriaRole.Button, new() { Name = "Guardar tarifa" }).ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Nueva tarifa" }).ClickAsync();
            await page.GetByLabel("Importe por hora").FillAsync("5");
            await page.GetByLabel("Válida desde").FillAsync("2027-01-01");
            await page.GetByRole(AriaRole.Button, new() { Name = "Guardar tarifa" }).ClickAsync();
            await page.GetByRole(AriaRole.Alert).GetByText("La vigencia coincide", new() { Exact = false }).WaitForAsync();
            await page.GetByLabel("Válida desde").FillAsync("2027-02-01");
            await page.GetByRole(AriaRole.Button, new() { Name = "Guardar tarifa" }).ClickAsync();
            await page.GetByText("01/01/2027 – 01/02/2027", new() { Exact = true }).WaitForAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Editar tarifa 5", Exact = true }).ClickAsync();
            await page.GetByLabel("Importe por hora").FillAsync("6");
            await page.GetByRole(AriaRole.Button, new() { Name = "Guardar tarifa" }).ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Eliminar tarifa 6", Exact = true }).ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Confirmar eliminación" }).ClickAsync();
            await page.GetByText("Tarifa retirada.", new() { Exact = true }).WaitForAsync();
            await page.GetByText("Tarifas retiradas", new() { Exact = true }).ClickAsync();
            await page.GetByText("6 por hora · 01/02/2027 – sin fin", new() { Exact = true }).WaitForAsync();
            await page.GetByRole(AriaRole.Link, new() { Name = "Volver a catálogos" }).ClickAsync();
            await page.GetByRole(AriaRole.Link, new() { Name = "Volver a la academia" }).ClickAsync();
            await page.GetByRole(AriaRole.Link, new() { Name = "Grupos y aulas" }).ClickAsync();
            await page.GetByText("Todavía no hay grupos.", new() { Exact = true }).WaitForAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Nuevo grupo", Exact = true }).ClickAsync();
            var groupEditor = page.GetByRole(AriaRole.Dialog);
            await groupEditor.GetByRole(AriaRole.Button, new() { Name = "Crear grupo" }).ClickAsync();
            await groupEditor.GetByText("Introduce el nombre del grupo.").WaitForAsync();
            Assert.Equal("true", await groupEditor.GetByLabel("Nombre del grupo").GetAttributeAsync("aria-invalid"));
            await groupEditor.GetByLabel("Nombre del grupo").FillAsync("Grupo ficticio");
            await groupEditor.GetByLabel("Servicio educativo").SelectOptionAsync(new SelectOptionValue { Label = "Servicio ficticio" });
            await groupEditor.GetByLabel("Matemáticas").CheckAsync();
            await page.Keyboard.PressAsync("Escape");
            await groupEditor.GetByText("¿Descartar los cambios?", new() { Exact = false }).WaitForAsync();
            await groupEditor.GetByRole(AriaRole.Button, new() { Name = "Seguir editando" }).ClickAsync();
            Assert.Equal("Grupo ficticio", await groupEditor.GetByLabel("Nombre del grupo").InputValueAsync());
            await groupEditor.GetByRole(AriaRole.Button, new() { Name = "Crear grupo" }).ClickAsync();
            await page.GetByText("Grupo creado.", new() { Exact = true }).WaitForAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Editar grupo Grupo ficticio" }).WaitForAsync();
            await page.GetByRole(AriaRole.Tab, new() { Name = "Aulas", Exact = true }).ClickAsync();
            await page.GetByText("Todavía no hay aulas.", new() { Exact = true }).WaitForAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Nueva aula", Exact = true }).ClickAsync();
            var roomEditor = page.GetByRole(AriaRole.Dialog);
            await roomEditor.GetByLabel("Nombre del aula").FillAsync("Aula descartada");
            await roomEditor.GetByRole(AriaRole.Button, new() { Name = "Cancelar", Exact = true }).ClickAsync();
            await roomEditor.GetByRole(AriaRole.Button, new() { Name = "Descartar", Exact = true }).ClickAsync();
            await page.GetByText("Todavía no hay aulas.", new() { Exact = true }).WaitForAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Nueva aula", Exact = true }).ClickAsync();
            Assert.Equal(string.Empty, await roomEditor.GetByLabel("Nombre del aula").InputValueAsync());
            await roomEditor.GetByLabel("Nombre del aula").FillAsync("Aula ficticia");
            await roomEditor.GetByLabel("Capacidad del aula").FillAsync("12");
            await roomEditor.GetByRole(AriaRole.Button, new() { Name = "Crear aula" }).ClickAsync();
            await page.GetByText("Aula creada.", new() { Exact = true }).WaitForAsync();
            var roomRow = page.GetByRole(AriaRole.Row).Filter(new() { HasText = "Aula ficticia" });
            await roomRow.GetByRole(AriaRole.Cell, new() { Name = "12 plazas", Exact = true }).WaitForAsync();
            await VerifyGroupsAndRoomsAsync(page, db, north.Id);
            await page.GetByRole(AriaRole.Link, new() { Name = "Volver a la academia" }).ClickAsync();
            await page.GetByRole(AriaRole.Link, new() { Name = "Catálogos", Exact = true }).ClickAsync();
            await page.GetByRole(AriaRole.Tab, new() { Name = "Servicios educativos" }).ClickAsync();
            var catalogSearch = page.GetByRole(AriaRole.Searchbox, new() { Name = "Buscar por nombre" });
            var otherCatalogService = page.GetByRole(AriaRole.Row).Filter(new() { HasText = "Tarifas de prueba" });
            await otherCatalogService.WaitForAsync();
            await catalogSearch.FillAsync("servício");
            await otherCatalogService.WaitForAsync(new() { State = WaitForSelectorState.Hidden });
            await page.GetByRole(AriaRole.Button, new() { Name = "Editar servicio Servicio ficticio" }).ClickAsync();
            await page.GetByLabel("Nombre de la entrada").FillAsync("Servicio anterior");
            await page.GetByLabel("Entrada activa").UncheckAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Guardar cambios" }).ClickAsync();
            await catalogEditor.WaitForAsync(new() { State = WaitForSelectorState.Hidden });
            await Assertions.Expect(catalogSearch).ToHaveValueAsync("servício");
            await page.GetByRole(AriaRole.Combobox, new() { Name = "Estado del catálogo", Exact = true }).SelectOptionAsync("inactive");
            var inactiveService = page.GetByRole(AriaRole.Row).Filter(new() { HasText = "Servicio anterior" });
            await inactiveService.GetByText("Inactivo", new() { Exact = true }).WaitForAsync();
            Assert.Equal(0, await page.GetByLabel("Nombre de la entrada").CountAsync());
            await page.GetByRole(AriaRole.Link, new() { Name = "Ver tarifas de Servicio anterior" }).ClickAsync();
            await page.GetByText("01/09/2026 – sin fin", new() { Exact = true }).WaitForAsync();
            Assert.Equal(0, await page.GetByRole(AriaRole.Button, new() { Name = "Nueva tarifa" }).CountAsync());
            await page.GetByRole(AriaRole.Link, new() { Name = "Volver a catálogos" }).ClickAsync();
            await page.GetByRole(AriaRole.Link, new() { Name = "Volver a la academia" }).ClickAsync();
            await page.GetByRole(AriaRole.Link, new() { Name = "Profesores", Exact = true }).ClickAsync();
            await page.GetByRole(AriaRole.Link, new() { Name = "Nuevo profesor" }).ClickAsync();
            await page.GetByLabel("Nombre y apellidos").WaitForAsync();
            foreach (var width in new[] { 390, 768, 1440 })
            {
                await page.SetViewportSizeAsync(width, 900);
                Assert.True(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth <= innerWidth"));
            }
            await page.GetByRole(AriaRole.Button, new() { Name = "Guardar profesor" }).ClickAsync();
            var teacherName = page.GetByLabel("Nombre y apellidos");
            await Assertions.Expect(teacherName).ToHaveAttributeAsync("aria-invalid", "true");
            await Assertions.Expect(teacherName).ToHaveAccessibleDescriptionAsync("Introduce el nombre del profesor.");
            await teacherName.FillAsync("Docente ficticio");
            await teacherName.PressAsync("Tab");
            await Assertions.Expect(teacherName).Not.ToHaveAttributeAsync("aria-invalid", "true");
            await page.GetByLabel("Usuario de la aplicación").SelectOptionAsync("true");
            await page.GetByLabel("Nombre de usuario").FillAsync(invitedUserName);
            await page.GetByLabel("Tarifa inicial por hora (opcional)").FillAsync("12,50");
            await page.GetByLabel("Válida desde").FillAsync("2026-09-01");
            await page.GetByRole(AriaRole.Button, new() { Name = "Guardar profesor" }).ClickAsync();
            await page.GetByRole(AriaRole.Heading, new() { Name = "Ficha del profesor" }).WaitForAsync();
            await page.GetByRole(AriaRole.Cell, new() { Name = "12,50 EUR/h" }).WaitForAsync();
            await page.GetByText("Pendiente de activación", new() { Exact = true }).WaitForAsync();
            var createdTeacherUrl = page.Url;
            await page.GetByRole(AriaRole.Link, new() { Name = "Usuarios", Exact = true }).ClickAsync();
            var accessRow = page.GetByRole(AriaRole.Row).Filter(new() { HasText = invitedUserName });
            await accessRow.GetByText("Pendiente de activación", new() { Exact = true }).WaitForAsync();
            await accessRow.GetByRole(AriaRole.Link, new() { Name = "Gestionar acceso de Docente ficticio" }).ClickAsync();
            await page.GetByRole(AriaRole.Link, new() { Name = "Volver a usuarios" }).ClickAsync();
            await accessRow.WaitForAsync();
            await page.GotoAsync(createdTeacherUrl);
            using (var issue = Start("issue-token", invitedUserName))
            {
                var response = await issue.StandardOutput.ReadToEndAsync();
                await issue.WaitForExitAsync();
                Assert.Equal(0, issue.ExitCode);
                var token = response.Trim().Split('\n')[^1].Trim();
                await using var invitedContext = await browser.NewContextAsync();
                var invited = await invitedContext.NewPageAsync();
                await invited.GotoAsync(url + "/recover");
                await invited.GetByLabel("Usuario o correo electrónico").FillAsync(invitedUserName);
                await invited.GetByLabel("Código privado").FillAsync(token);
                await invited.GetByLabel("Nueva contraseña").FillAsync(password);
                await invited.GetByRole(AriaRole.Button, new() { Name = "Guardar contraseña" }).ClickAsync();
                await invited.GetByRole(AriaRole.Heading, new() { Name = "Acceso a la academia" }).WaitForAsync();
                await invited.GetByLabel("Usuario o correo electrónico").FillAsync(invitedUserName);
                await invited.GetByLabel("Contraseña", new() { Exact = true }).FillAsync(password);
                await invited.GetByRole(AriaRole.Button, new() { Name = "Entrar" }).ClickAsync();
                await invited.GetByRole(AriaRole.Link, new() { Name = "norte" }).ClickAsync();
                await invited.GetByRole(AriaRole.Heading, new() { Name = "Mi jornada" }).WaitForAsync();
                await invited.GetByText("No tienes sesiones programadas para este día.", new() { Exact = true }).WaitForAsync();
                foreach (var width in new[] { 1440, 390 })
                {
                    await invited.SetViewportSizeAsync(width, 844);
                    await invited.GetByRole(AriaRole.Link, new() { Name = "Mi horario" }).ClickAsync();
                    await invited.GetByRole(AriaRole.Heading, new() { Name = "Mi horario" }).WaitForAsync();
                    Assert.True(await invited.EvaluateAsync<bool>("document.documentElement.scrollWidth <= innerWidth"));
                    await invited.GetByRole(AriaRole.Link, new() { Name = "Mis alumnos" }).ClickAsync();
                    await invited.GetByText("Actualmente no tienes alumnos asignados.", new() { Exact = true }).WaitForAsync();
                }
                foreach (var route in new[] { "settings", "settings/academic", "users" })
                {
                    await invited.GotoAsync($"{url}/academy/{north.Id}/{route}");
                    await invited.GetByText("Acceso denegado.", new() { Exact = false }).WaitForAsync();
                    await Assertions.Expect(invited.GetByRole(AriaRole.Table)).ToHaveCountAsync(0);
                }
            }
            await page.SetViewportSizeAsync(390, 844);
            var addTeacherRate = page.GetByRole(AriaRole.Button, new() { Name = "Añadir tarifa", Exact = true });
            await addTeacherRate.ClickAsync();
            var teacherRateDialog = page.GetByRole(AriaRole.Dialog);
            await teacherRateDialog.GetByRole(AriaRole.Button, new() { Name = "Guardar tarifa" }).ClickAsync();
            await Assertions.Expect(teacherRateDialog.GetByLabel("Importe por hora")).ToHaveAttributeAsync("aria-invalid", "true");
            Assert.True(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth <= innerWidth + 1"));
            await teacherRateDialog.GetByLabel("Importe por hora").FillAsync("13,25");
            await teacherRateDialog.GetByLabel("Válida desde").FillAsync("2026-10-01");
            await teacherRateDialog.GetByRole(AriaRole.Button, new() { Name = "Guardar tarifa" }).ClickAsync();
            await Assertions.Expect(teacherRateDialog).ToBeHiddenAsync();
            await Assertions.Expect(addTeacherRate).ToBeFocusedAsync();
            await page.GetByRole(AriaRole.Cell, new() { Name = "01/09/2026 – 01/10/2026" }).WaitForAsync();
            await page.GetByRole(AriaRole.Link, new() { Name = "Volver al listado" }).ClickAsync();
            var teacherRow = page.GetByRole(AriaRole.Row).Filter(new() { HasText = "Docente ficticio" });
            await teacherRow.GetByRole(AriaRole.Cell, new() { Name = "Activo", Exact = true }).WaitForAsync();
            await teacherRow.GetByRole(AriaRole.Cell, new() { Name = "Acceso activo", Exact = true }).WaitForAsync();
            await teacherRow.GetByRole(AriaRole.Link, new() { Name = "Docente ficticio" }).ClickAsync();
            await page.GetByRole(AriaRole.Cell, new() { Name = "13,25 EUR/h" }).WaitForAsync();
            await page.GetByRole(AriaRole.Link, new() { Name = "Volver al listado" }).ClickAsync();
            await using (var teachersData = AcademyStore.ForTenant(db, north.Id))
            {
                teachersData.AddRange(Enumerable.Range(1, 11).Select(index => new Teacher
                {
                    AcademyId = north.Id, Name = $"Docente ficticio {index:00}"
                }));
                await teachersData.SaveChangesAsync();
            }
            await page.ReloadAsync();
            var teacherSearch = page.GetByRole(AriaRole.Searchbox, new() { Name = "Buscar por nombre o apellidos" });
            await teacherSearch.FillAsync("dócente ficticio");
            await page.GetByRole(AriaRole.Button, new() { Name = "Siguiente", Exact = true }).ClickAsync();
            var laterTeacher = page.GetByRole(AriaRole.Link, new() { Name = "Docente ficticio 11", Exact = true });
            await laterTeacher.ClickAsync();
            await page.GetByRole(AriaRole.Link, new() { Name = "Volver al listado" }).ClickAsync();
            await Assertions.Expect(teacherSearch).ToHaveValueAsync("dócente ficticio");
            await Assertions.Expect(laterTeacher).ToBeVisibleAsync();
            await Assertions.Expect(page.GetByRole(AriaRole.Button, new() { Name = "Anterior", Exact = true })).ToBeEnabledAsync();
            Assert.True(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth <= innerWidth + 1"));
            await page.SetViewportSizeAsync(1440, 900);
            await page.GetByRole(AriaRole.Link, new() { Name = "Volver a la academia" }).ClickAsync();
            await page.GetByRole(AriaRole.Link, new() { Name = "Grupos y aulas" }).ClickAsync();
            await page.GetByRole(AriaRole.Link, new() { Name = "Horario semanal" }).ClickAsync();
            async Task FillNewSlot()
            {
                await page.GetByRole(AriaRole.Button, new() { Name = "Nueva franja", Exact = true }).ClickAsync();
                var dialog = page.GetByRole(AriaRole.Dialog);
                await dialog.GetByLabel("Grupo", new() { Exact = true }).SelectOptionAsync(new SelectOptionValue { Label = "Grupo ficticio" });
                await dialog.GetByLabel("Profesor", new() { Exact = true }).SelectOptionAsync(new SelectOptionValue { Label = "Docente ficticio" });
                await dialog.GetByLabel("Aula (opcional)").SelectOptionAsync(new SelectOptionValue { Label = "Aula ficticia (12 plazas)" });
                await dialog.GetByLabel("Hora de inicio").FillAsync("16:00");
                await dialog.GetByLabel("Hora de fin").FillAsync("17:00");
                await dialog.GetByLabel("Plazas de la franja").FillAsync("10");
                await dialog.GetByLabel("Válida desde").FillAsync("2026-09-07");
            }

            await FillNewSlot();
            await page.GetByRole(AriaRole.Button, new() { Name = "Crear franja", Exact = true }).ClickAsync();
            await page.GetByText("Franja creada.", new() { Exact = true }).WaitForAsync();
            await FillNewSlot();
            await page.GetByRole(AriaRole.Dialog).GetByLabel("Miércoles", new() { Exact = true }).CheckAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Crear franjas" }).ClickAsync();
            await page.GetByText("El profesor ya tiene otra franja en ese horario.", new() { Exact = true }).WaitForAsync();
            await page.GetByText("No se ha creado ninguna franja.", new() { Exact = false }).WaitForAsync();
            await page.GetByRole(AriaRole.Dialog).GetByRole(AriaRole.Button, new() { Name = "Cancelar", Exact = true }).ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Listado", Exact = true }).ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Ver detalles de Grupo ficticio", Exact = false }).ClickAsync();
            await page.GetByRole(AriaRole.Dialog).GetByRole(AriaRole.Button, new() { Name = "Cambiar franja", Exact = true }).ClickAsync();
            var effectiveDate = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(14);
            await page.GetByLabel("Fecha efectiva del cambio").FillAsync(effectiveDate.ToString("yyyy-MM-dd"));
            await page.GetByLabel("Hora de inicio").FillAsync("17:00");
            await page.GetByLabel("Hora de fin").FillAsync("18:00");
            await page.GetByRole(AriaRole.Button, new() { Name = "Guardar cambio" }).ClickAsync();
            await page.GetByText("Cambio de franja guardado.", new() { Exact = true }).WaitForAsync();
            await page.GetByLabel("Incluir otras vigencias").CheckAsync();
            await page.GetByText("Lunes 16:00–17:00", new() { Exact = true }).WaitForAsync();
            await page.GetByText("Lunes 17:00–18:00", new() { Exact = true }).WaitForAsync();
            await page.GetByLabel("Fecha de referencia").FillAsync(effectiveDate.AddDays(1).ToString("yyyy-MM-dd"));
            await page.GetByText("Histórica", new() { Exact = true }).WaitForAsync();
            await page.GetByLabel("Incluir otras vigencias").UncheckAsync();
            await page.GetByText("Lunes 16:00–17:00", new() { Exact = true }).WaitForAsync(new() { State = WaitForSelectorState.Hidden });

            await VerifyPlannerAsync(page, db, north.Id, effectiveDate);
            await page.GetByRole(AriaRole.Link, new() { Name = "Volver a grupos y aulas" }).ClickAsync();
            await page.GetByRole(AriaRole.Tab, new() { Name = "Aulas", Exact = true }).ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Editar aula Aula ficticia" }).ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Guardar aula" }).WaitForAsync();
            await page.GetByLabel("Capacidad del aula").FillAsync("9");
            await page.GetByRole(AriaRole.Button, new() { Name = "Guardar aula" }).ClickAsync();
            await page.GetByText("El nuevo aforo es inferior al de una franja vigente o futura.", new() { Exact = true }).WaitForAsync();
            await page.GetByLabel("Capacidad del aula").FillAsync("15");
            await page.GetByRole(AriaRole.Button, new() { Name = "Guardar aula" }).ClickAsync();
            await roomRow.GetByRole(AriaRole.Cell, new() { Name = "15 plazas", Exact = true }).WaitForAsync();
            await page.GetByRole(AriaRole.Tab, new() { Name = "Grupos", Exact = true }).ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Editar grupo Grupo ficticio" }).ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Guardar grupo" }).WaitForAsync();
            await page.GetByLabel("Nombre del grupo").FillAsync("Grupo actualizado");
            await page.GetByRole(AriaRole.Button, new() { Name = "Guardar grupo" }).ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Editar grupo Grupo actualizado" }).WaitForAsync();
            await page.GetByRole(AriaRole.Link, new() { Name = "Volver a la academia" }).ClickAsync();
            await page.GetByRole(AriaRole.Link, new() { Name = "Alumnos", Exact = true }).ClickAsync();
            await page.GetByText("Todavía no hay alumnos.", new() { Exact = true }).WaitForAsync();
            var studentSearch = page.GetByRole(AriaRole.Searchbox, new() { Name = "Buscar por nombre o apellidos" });
            await studentSearch.FillAsync("PRUEBA");
            var studentDialog = page.GetByRole(AriaRole.Dialog, new() { Name = "Nuevo alumno", Exact = true });
            await page.SetViewportSizeAsync(390, 900);
            await page.GetByRole(AriaRole.Button, new() { Name = "Nuevo alumno", Exact = true }).ClickAsync();
            await studentDialog.GetByRole(AriaRole.Button, new() { Name = "Registrar alumno" }).ClickAsync();
            await studentDialog.GetByText("Introduce el nombre.").WaitForAsync();
            var registrationBounds = (await studentDialog.BoundingBoxAsync())!;
            Assert.True(registrationBounds.X >= 0 && registrationBounds.X + registrationBounds.Width <= 391);
            var studentScreenshots = Environment.GetEnvironmentVariable("ACADEMY_STUDENT_SCREENSHOTS");
            if (studentScreenshots is not null)
                await studentDialog.ScreenshotAsync(new() { Path = Path.Combine(studentScreenshots, "alumnos-alta-390.png") });
            Assert.Equal("true", await studentDialog.GetByLabel("Nombre", new() { Exact = true }).GetAttributeAsync("aria-invalid"));
            await studentDialog.GetByLabel("Nombre", new() { Exact = true }).FillAsync("Descartado");
            await studentDialog.GetByLabel("Nombre", new() { Exact = true }).PressAsync("Escape");
            await studentDialog.GetByText("¿Descartar los cambios?", new() { Exact = false }).WaitForAsync();
            await studentDialog.GetByRole(AriaRole.Button, new() { Name = "Seguir editando" }).ClickAsync();
            Assert.Equal("Descartado", await studentDialog.GetByLabel("Nombre", new() { Exact = true }).InputValueAsync());
            await studentDialog.GetByRole(AriaRole.Button, new() { Name = "Cancelar", Exact = true }).ClickAsync();
            await studentDialog.GetByRole(AriaRole.Button, new() { Name = "Descartar", Exact = true }).ClickAsync();
            await studentDialog.WaitForAsync(new() { State = WaitForSelectorState.Hidden });
            await Assertions.Expect(page.GetByRole(AriaRole.Button, new() { Name = "Nuevo alumno", Exact = true })).ToBeFocusedAsync();
            Assert.Equal("PRUEBA", await studentSearch.InputValueAsync());
            await page.GetByRole(AriaRole.Button, new() { Name = "Nuevo alumno", Exact = true }).ClickAsync();
            Assert.Equal("", await studentDialog.GetByLabel("Nombre", new() { Exact = true }).InputValueAsync());
            await page.GetByLabel("Nombre", new() { Exact = true }).FillAsync("Ana");
            await page.GetByLabel("Apellidos", new() { Exact = true }).FillAsync("Prueba");
            await page.GetByLabel("Fecha de alta").FillAsync("2026-09-01");
            await page.GetByLabel("Nombre del tutor (opcional)").FillAsync("Tutor de prueba");
            await page.GetByRole(AriaRole.Button, new() { Name = "Registrar alumno" }).ClickAsync();
            await page.GetByText("Alumno registrado.", new() { Exact = true }).WaitForAsync();
            await page.SetViewportSizeAsync(1440, 900);
            await page.GetByRole(AriaRole.Link, new() { Name = "Ver ficha de Ana Prueba" }).ClickAsync();
            await page.GetByRole(AriaRole.Heading, new() { Name = "Ana Prueba", Exact = true }).WaitForAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Editar nombre", Exact = true }).ClickAsync();
            await page.GetByRole(AriaRole.Textbox, new() { Name = "Nombre", Exact = true }).FillAsync("Elena");
            await page.GetByRole(AriaRole.Button, new() { Name = "Guardar nombre" }).ClickAsync();
            await page.GetByRole(AriaRole.Heading, new() { Name = "Elena Prueba", Exact = true }).WaitForAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Registrar baja", Exact = true }).ClickAsync();
            await page.GetByLabel("Fecha de baja").FillAsync("2026-10-01");
            await page.GetByRole(AriaRole.Button, new() { Name = "Confirmar fecha de baja", Exact = true }).ClickAsync();
            await page.GetByText("Fecha de baja guardada.", new() { Exact = true }).WaitForAsync();
            await page.GetByRole(AriaRole.Link, new() { Name = "Volver a alumnos" }).ClickAsync();
            await Assertions.Expect(studentSearch).ToHaveValueAsync("PRUEBA");
            await page.GetByText("Baja desde 01/10/2026").WaitForAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Nuevo alumno", Exact = true }).ClickAsync();
            await page.GetByLabel("Nombre", new() { Exact = true }).FillAsync("Luis");
            await page.GetByLabel("Apellidos", new() { Exact = true }).FillAsync("Prueba");
            await page.GetByLabel("Fecha de alta").FillAsync("2026-09-01");
            await page.GetByRole(AriaRole.Button, new() { Name = "Registrar alumno" }).ClickAsync();
            foreach (var width in new[] { 390, 768, 1024, 1440 })
            {
                await page.SetViewportSizeAsync(width, 900);
                await page.GetByRole(AriaRole.Link, new() { Name = "Ver ficha de Luis Prueba" }).WaitForAsync();
                Assert.True(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth <= innerWidth"));
                if (studentScreenshots is not null)
                    await page.ScreenshotAsync(new() { Path = Path.Combine(studentScreenshots, $"alumnos-{width}.png"), FullPage = true, Animations = ScreenshotAnimations.Disabled });
            }
            Assert.Equal("PRUEBA", await studentSearch.InputValueAsync());
            await VerifyStudentDirectoryAsync(page, db, north.Id);
            var sibling = page.GetByRole(AriaRole.Row).Filter(new() { HasText = "Luis Prueba" });
            await sibling.GetByRole(AriaRole.Link, new() { Name = "Ver ficha de Luis Prueba" }).ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Buscar tutores existentes" }).ClickAsync();
            await page.GetByLabel("Tutor existente").SelectOptionAsync(new SelectOptionValue { Label = "Tutor de prueba (Elena Prueba)" });
            await page.GetByRole(AriaRole.Button, new() { Name = "Vincular tutor" }).ClickAsync();
            await page.GetByText("Tutor de prueba", new() { Exact = true }).WaitForAsync();
            await page.GetByRole(AriaRole.Link, new() { Name = "Datos de contacto" }).ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Editar tutor Tutor de prueba" }).ClickAsync();
            var contactDialog = page.GetByRole(AriaRole.Dialog);
            await contactDialog.GetByLabel("Correo de contacto").FillAsync("correo-invalido");
            await contactDialog.GetByRole(AriaRole.Button, new() { Name = "Guardar contacto" }).ClickAsync();
            await Assertions.Expect(contactDialog.GetByLabel("Correo de contacto")).ToHaveAttributeAsync("aria-invalid", "true");
            await contactDialog.GetByRole(AriaRole.Button, new() { Name = "Cancelar edición" }).ClickAsync();
            await contactDialog.WaitForAsync(new() { State = WaitForSelectorState.Hidden });
            await page.GetByRole(AriaRole.Button, new() { Name = "Editar tutor Tutor de prueba" }).ClickAsync();
            await contactDialog.GetByLabel("Correo de contacto").FillAsync("tutor@example.invalid");
            await page.GetByRole(AriaRole.Button, new() { Name = "Guardar contacto" }).ClickAsync();
            await page.GetByText("tutor@example.invalid", new() { Exact = true }).WaitForAsync();
            var contactsUrl = page.Url;
            await page.GetByRole(AriaRole.Link, new() { Name = "Volver a la ficha" }).ClickAsync();
            await page.GetByRole(AriaRole.Link, new() { Name = "Historial de nivel" }).ClickAsync();
            await Assertions.Expect(page.GetByRole(AriaRole.Button, new() { Name = "Nuevo curso académico" })).ToHaveCountAsync(0);
            await page.GetByRole(AriaRole.Link, new() { Name = "Gestionar cursos y niveles de la academia" }).ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Nuevo curso académico" }).ClickAsync();
            var historyDialog = page.GetByRole(AriaRole.Dialog);
            await historyDialog.GetByRole(AriaRole.Button, new() { Name = "Añadir curso" }).ClickAsync();
            await Assertions.Expect(historyDialog.GetByLabel("Nombre del curso")).ToHaveAttributeAsync("aria-invalid", "true");
            await page.GetByLabel("Nombre del curso").FillAsync("Curso de prueba");
            await page.GetByLabel("Fecha de inicio").FillAsync("2026-09-01");
            await page.GetByLabel("Fecha de fin (exclusiva)").FillAsync("2027-07-01");
            await page.GetByRole(AriaRole.Button, new() { Name = "Añadir curso" }).ClickAsync();
            await page.GetByText("Curso añadido.", new() { Exact = true }).WaitForAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Nuevo nivel", Exact = true }).ClickAsync();
            await page.GetByLabel("Nombre del nivel").FillAsync("Nivel ficticio");
            await page.GetByRole(AriaRole.Button, new() { Name = "Añadir nivel" }).ClickAsync();
            await page.GetByText("Nivel añadido.", new() { Exact = true }).WaitForAsync();
            await page.GetByRole(AriaRole.Link, new() { Name = "Volver al historial de nivel" }).ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Registrar nivel" }).ClickAsync();
            await historyDialog.GetByLabel("Curso académico").SelectOptionAsync(new SelectOptionValue { Label = "Curso de prueba (01/09/2026 – 30/06/2027)" });
            await historyDialog.GetByLabel("Nivel", new() { Exact = true }).SelectOptionAsync(new SelectOptionValue { Label = "Nivel ficticio (Escolar)" });
            await historyDialog.GetByRole(AriaRole.Button, new() { Name = "Guardar nivel" }).ClickAsync();
            var recordedLevel = page.GetByRole(AriaRole.Row).Filter(new() { HasText = "Curso de prueba" });
            await recordedLevel.GetByText("Nivel ficticio (Escolar)", new() { Exact = true }).WaitForAsync();
            var levelHistoryUrl = page.Url;
            await recordedLevel.GetByRole(AriaRole.Button, new() { Name = "Corregir nivel" }).ClickAsync();
            await Assertions.Expect(historyDialog.GetByRole(AriaRole.Button, new() { Name = "Guardar nivel" })).ToBeDisabledAsync();
            await historyDialog.GetByRole(AriaRole.Button, new() { Name = "Cancelar", Exact = true }).ClickAsync();
            await historyDialog.WaitForAsync(new() { State = WaitForSelectorState.Hidden });
            await page.GetByRole(AriaRole.Link, new() { Name = "Volver a la ficha" }).ClickAsync();
            await page.GetByRole(AriaRole.Heading, new() { Name = "Luis Prueba", Exact = true }).WaitForAsync();
            foreach (var width in new[] { 390, 768, 1024, 1440 })
            {
                await page.SetViewportSizeAsync(width, 900).WaitAsync(TimeSpan.FromSeconds(30));
                await page.GetByRole(AriaRole.Heading, new() { Name = "Luis Prueba", Exact = true }).WaitForAsync();
                Assert.True(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth <= innerWidth + 1"));
                if (Environment.GetEnvironmentVariable("ACADEMY_PROFILE_SCREENSHOTS") is { } screenshots)
                    await page.ScreenshotAsync(new() { Path = Path.Combine(screenshots, $"ficha-alumno-{width}.png"), FullPage = true });
            }
            await page.GetByRole(AriaRole.Link, new() { Name = "Historial de asistencia" }).ClickAsync();
            await page.GetByRole(AriaRole.Heading, new() { Name = "Historial de asistencia" }).WaitForAsync();
            var studentAttendancePage = page.Url;
            await page.GetByRole(AriaRole.Link, new() { Name = "Volver a la ficha" }).ClickAsync();
            await page.GetByRole(AriaRole.Heading, new() { Name = "Luis Prueba", Exact = true }).WaitForAsync();
            await page.GetByRole(AriaRole.Link, new() { Name = "Nueva matrícula", Exact = true }).ClickAsync();
            await page.GetByRole(AriaRole.Heading, new() { Name = "Nueva matrícula", Exact = true }).WaitForAsync();
            await page.GetByText("Luis Prueba", new() { Exact = true }).WaitForAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Revisar matrícula" }).ClickAsync();
            await page.GetByText("Selecciona un grupo.", new() { Exact = true }).WaitForAsync();
            await page.GetByLabel("Grupo", new() { Exact = true }).SelectOptionAsync(new SelectOptionValue { Label = "Grupo actualizado" });
            await page.GetByLabel("Fecha de inicio").FillAsync("2026-09-07");
            await page.GetByLabel("Fecha de fin (exclusiva, opcional)").FillAsync("2026-10-01");
            await page.GetByLabel("lunes 16:00–17:00", new() { Exact = false }).CheckAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Revisar matrícula" }).ClickAsync();
            await page.GetByRole(AriaRole.Heading, new() { Name = "Revisar matrícula" }).WaitForAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Matricular alumno" }).ClickAsync();
            await page.GetByText("Matrícula guardada.", new() { Exact = true }).WaitForAsync();
            await page.GetByRole(AriaRole.Heading, new() { Name = "Luis Prueba", Exact = true }).WaitForAsync();
            await page.GetByRole(AriaRole.Navigation, new() { Name = "Consultas del alumno" })
                .GetByRole(AriaRole.Link, new() { Name = "Matrículas", Exact = true }).ClickAsync();
            await page.GetByRole(AriaRole.Heading, new() { Name = "Matrículas de Luis Prueba" }).WaitForAsync();
            var enrollmentSearch = page.GetByRole(AriaRole.Searchbox, new() { Name = "Buscar por alumno o grupo" });
            await enrollmentSearch.FillAsync("actualizado");
            await page.GetByRole(AriaRole.Link, new() { Name = "Tarifa personalizada" }).ClickAsync();
            await page.GetByLabel("Importe personalizado por hora").FillAsync("9,50");
            await page.GetByLabel("Motivo de la tarifa").FillAsync("Acuerdo de prueba");
            await page.GetByRole(AriaRole.Button, new() { Name = "Guardar tarifa personalizada" }).ClickAsync();
            await page.GetByText("Tarifa personalizada guardada.", new() { Exact = true }).WaitForAsync();
            await page.GetByRole(AriaRole.Link, new() { Name = "Volver a matrículas" }).ClickAsync();
            await Assertions.Expect(enrollmentSearch).ToHaveValueAsync("actualizado");
            await page.Locator(".academy-sidebar").GetByRole(AriaRole.Link, new() { Name = "Grupos y aulas" }).ClickAsync();
            await page.GetByRole(AriaRole.Link, new() { Name = "Horario semanal" }).ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Listado", Exact = true }).ClickAsync();
            var plannerDate = effectiveDate.AddDays(7).ToString("yyyy-MM-dd");
            var plannerGroup = page.GetByLabel("Filtrar por grupo");
            var selectedGroup = Assert.Single(await plannerGroup.SelectOptionAsync(new SelectOptionValue { Label = "Grupo actualizado" }));
            await page.GetByLabel("Fecha de referencia").FillAsync(plannerDate);
            var plannedRow = page.GetByRole(AriaRole.Row).Filter(new() { HasText = "Lunes 17:00–18:00" });
            await plannedRow.GetByRole(AriaRole.Button, new() { Name = "Ver detalles de Grupo actualizado", Exact = false }).ClickAsync();
            var slotDialog = page.GetByRole(AriaRole.Dialog);
            await slotDialog.GetByText("10 libres · 0 ocupadas de 10").WaitForAsync();
            await slotDialog.GetByText("No hay alumnos matriculados en esta franja.").WaitForAsync();
            foreach (var width in new[] { 390, 768, 1024, 1440 })
            {
                await page.SetViewportSizeAsync(width, 900);
                var bounds = (await slotDialog.BoundingBoxAsync())!;
                Assert.True(bounds.X >= 0 && bounds.X + bounds.Width <= width + 1);
            }
            var enrollHere = slotDialog.GetByRole(AriaRole.Link, new() { Name = "Matricular en esta franja" });
            await enrollHere.ClickAsync();
            await page.GetByRole(AriaRole.Link, new() { Name = "Volver al horario semanal" }).ClickAsync();
            await using var pickerData = AcademyStore.ForTenant(db, north.Id);
            var pickerStudents = Enumerable.Range(1, 21).Select(index => new Academy.Domain.Students.Student(north.Id,
                index == 1 ? "Álvaro" : "Estudiante", $"Sintético {index:00}", new DateOnly(2026, 9, 1))).ToArray();
            pickerData.AddRange(pickerStudents);
            await pickerData.SaveChangesAsync();
            await enrollHere.ClickAsync();
            var openLearnerPicker = page.GetByRole(AriaRole.Button, new() { Name = "Seleccionar alumno", Exact = true });
            await openLearnerPicker.ClickAsync();
            var learnerPicker = page.GetByRole(AriaRole.Dialog);
            await learnerPicker.GetByText("1–10 de 23 resultados", new() { Exact = true }).WaitForAsync();
            await learnerPicker.GetByRole(AriaRole.Button, new() { Name = "Siguiente", Exact = true }).ClickAsync();
            await learnerPicker.GetByRole(AriaRole.Button, new() { Name = "Siguiente", Exact = true }).ClickAsync();
            await learnerPicker.GetByText("21–23 de 23 resultados", new() { Exact = true }).WaitForAsync();
            await learnerPicker.GetByRole(AriaRole.Button, new() { Name = "Seleccionar Estudiante Sintético 21", Exact = true }).ClickAsync();
            await Assertions.Expect(learnerPicker).ToBeHiddenAsync();
            var changeLearnerPicker = page.GetByRole(AriaRole.Button, new() { Name = "Cambiar alumno", Exact = true });
            await Assertions.Expect(page.Locator(".enrollment-student-choice")).ToContainTextAsync("Estudiante Sintético 21");
            await Assertions.Expect(changeLearnerPicker).ToBeFocusedAsync();
            await changeLearnerPicker.ClickAsync();
            await learnerPicker.GetByRole(AriaRole.Button, new() { Name = "Cancelar", Exact = true }).ClickAsync();
            await Assertions.Expect(learnerPicker).ToBeHiddenAsync();
            await Assertions.Expect(changeLearnerPicker).ToBeFocusedAsync();
            await Assertions.Expect(page.Locator(".enrollment-student-choice")).ToContainTextAsync("Estudiante Sintético 21");
            await changeLearnerPicker.ClickAsync();
            var learnerSearch = learnerPicker.GetByRole(AriaRole.Searchbox, new() { Name = "Buscar por nombre o apellidos" });
            await learnerSearch.FillAsync("ALVARO SINT");
            await learnerPicker.GetByRole(AriaRole.Button, new() { Name = "Seleccionar Álvaro Sintético 01", Exact = true }).WaitForAsync();
            await learnerSearch.FillAsync("LUIS PRU");
            await learnerPicker.GetByRole(AriaRole.Button, new() { Name = "Seleccionar Luis Prueba", Exact = true }).ClickAsync();
            await Assertions.Expect(learnerPicker).ToBeHiddenAsync();
            await Assertions.Expect(page.GetByRole(AriaRole.Button, new() { Name = "Cambiar alumno" })).ToBeFocusedAsync();
            await Assertions.Expect(page.Locator(".enrollment-student-choice")).ToContainTextAsync("Luis Prueba");
            pickerData.RemoveRange(pickerStudents);
            await pickerData.SaveChangesAsync();
            Assert.Equal("Grupo actualizado", await page.GetByLabel("Grupo", new() { Exact = true }).Locator("option:checked").InnerTextAsync());
            await Assertions.Expect(page.GetByLabel("Fecha de inicio")).ToHaveValueAsync(plannerDate);
            await Assertions.Expect(page.GetByLabel("lunes 17:00–18:00", new() { Exact = false })).ToBeCheckedAsync();
            var enrollmentScreenshots = Environment.GetEnvironmentVariable("ACADEMY_ENROLLMENT_SCREENSHOTS");
            foreach (var width in new[] { 390, 768, 1024, 1440 })
            {
                await page.SetViewportSizeAsync(width, 900);
                Assert.True(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth <= innerWidth + 1"));
                if (enrollmentScreenshots is not null)
                    await page.ScreenshotAsync(new() { Path = Path.Combine(enrollmentScreenshots, $"matricula-{width}.png"), FullPage = true });
            }
            await page.GetByRole(AriaRole.Button, new() { Name = "Revisar matrícula" }).ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Matricular alumno" }).ClickAsync();
            await slotDialog.GetByText("9 libres · 1 ocupadas de 10").WaitForAsync();
            await slotDialog.GetByText("Luis Prueba").WaitForAsync();
            await slotDialog.GetByRole(AriaRole.Button, new() { Name = "Cerrar", Exact = true }).ClickAsync();
            await Assertions.Expect(page.GetByLabel("Fecha de referencia")).ToHaveValueAsync(plannerDate);
            await Assertions.Expect(plannerGroup).ToHaveValueAsync(selectedGroup);
            await Assertions.Expect(page.GetByRole(AriaRole.Button, new() { Name = "Listado", Exact = true })).ToHaveAttributeAsync("aria-pressed", "true");
            await page.Locator(".academy-sidebar").GetByRole(AriaRole.Link, new() { Name = "Matrículas", Exact = true }).ClickAsync();
            await Assertions.Expect(page.GetByRole(AriaRole.Button, new() { Name = "Por grupo", Exact = true })).ToHaveAttributeAsync("aria-pressed", "true");
            await page.GetByRole(AriaRole.Searchbox, new() { Name = "Buscar por grupo" }).FillAsync("actualizado");
            await page.GetByLabel("Fecha de referencia").FillAsync(plannerDate);
            await page.GetByRole(AriaRole.Button, new() { Name = "Ver matrículas de Grupo actualizado" }).ClickAsync();
            await page.GetByRole(AriaRole.Heading, new() { Name = "Matrículas · Grupo actualizado" }).WaitForAsync();
            await page.GetByRole(AriaRole.Link, new() { Name = "Editar matrícula de Luis Prueba en Grupo actualizado" }).WaitForAsync();
            // The test temporarily fills the planned recurring slot and adds a free alternative.
            await using (var capacityData = AcademyStore.ForTenant(db, north.Id))
            {
                var groupId = Guid.Parse(selectedGroup);
                var day = DateOnly.Parse(plannerDate);
                var fullSlot = await capacityData.Set<ClassSchedule>().SingleAsync(x => x.ClassGroupId == groupId &&
                    x.ValidFrom <= day && (x.ValidTo == null || x.ValidTo > day) && x.StartTime == new TimeOnly(17, 0));
                var originalCapacity = fullSlot.Capacity;
                fullSlot.Capacity = 1;
                var alternative = new ClassSchedule
                {
                    AcademyId = north.Id, ClassGroupId = groupId, TeacherId = fullSlot.TeacherId,
                    DayOfWeek = fullSlot.DayOfWeek, StartTime = new(20, 0), EndTime = new(21, 0),
                    Capacity = 2, ValidFrom = day
                };
                capacityData.Add(alternative);
                await capacityData.SaveChangesAsync();
                await page.GetByRole(AriaRole.Link, new() { Name = "Nueva matrícula", Exact = true }).ClickAsync();
                await Assertions.Expect(page.GetByLabel("Grupo", new() { Exact = true })).ToHaveValueAsync(selectedGroup);
                await page.GetByLabel("Fecha de inicio").FillAsync(plannerDate);
                var fullChoice = page.Locator(".slot-choice").Filter(new() { HasText = "17:00–18:00" });
                await fullChoice.GetByText("Completa", new() { Exact = true }).WaitForAsync();
                await Assertions.Expect(fullChoice.GetByRole(AriaRole.Checkbox)).ToBeDisabledAsync();
                var freeChoice = page.Locator(".slot-choice").Filter(new() { HasText = "20:00–21:00" });
                await Assertions.Expect(freeChoice.GetByRole(AriaRole.Checkbox)).ToBeEnabledAsync();
                await freeChoice.GetByRole(AriaRole.Checkbox).CheckAsync();
                await page.GetByRole(AriaRole.Button, new() { Name = "Cancelar", Exact = true }).ClickAsync();
                await page.GetByRole(AriaRole.Button, new() { Name = "Descartar", Exact = true }).ClickAsync();
                await page.GetByRole(AriaRole.Heading, new() { Name = "Matrículas · Grupo actualizado" }).WaitForAsync();
                await Assertions.Expect(page.GetByLabel("Fecha de referencia")).ToHaveValueAsync(plannerDate);
                fullSlot.Capacity = originalCapacity;
                capacityData.Remove(alternative);
                await capacityData.SaveChangesAsync();
            }
            await page.GetByRole(AriaRole.Link, new() { Name = "Editar matrícula de Luis Prueba en Grupo actualizado" }).ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Guardar nuevas franjas", Exact = true }).ClickAsync();
            await page.GetByText("Las franjas siguen igual.", new() { Exact = true }).WaitForAsync();
            await page.GetByRole(AriaRole.Heading, new() { Name = "Matrículas · Grupo actualizado" }).WaitForAsync();
            await Assertions.Expect(page.GetByLabel("Fecha de referencia")).ToHaveValueAsync(plannerDate);
            await page.GetByRole(AriaRole.Link, new() { Name = "Editar matrícula de Luis Prueba en Grupo actualizado" }).ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Cerrar matrícula", Exact = true }).ClickAsync();
            await page.GetByRole(AriaRole.Heading, new() { Name = "Revisar cierre" }).WaitForAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Confirmar cierre de matrícula" }).ClickAsync();
            await page.GetByText("Matrícula anulada.", new() { Exact = true }).WaitForAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Volver a grupos" }).ClickAsync();
            await Assertions.Expect(page.GetByRole(AriaRole.Searchbox, new() { Name = "Buscar por grupo" })).ToHaveValueAsync("actualizado");
            await page.GetByRole(AriaRole.Button, new() { Name = "Por alumno", Exact = true }).ClickAsync();
            await page.GetByRole(AriaRole.Searchbox, new() { Name = "Buscar por alumno o grupo" }).FillAsync("Luis Prueba");
            await page.GetByRole(AriaRole.Cell, new() { Name = "Luis Prueba", Exact = true }).First.WaitForAsync();
            await page.GetByRole(AriaRole.Link, new() { Name = "Volver a la academia" }).ClickAsync();
            await page.Locator(".academy-sidebar").GetByRole(AriaRole.Link, new() { Name = "Agenda de clases" }).ClickAsync();
            await page.GetByRole(AriaRole.Link, new() { Name = "Festivos y cierres" }).ClickAsync();
            await page.SetViewportSizeAsync(390, 844);
            await page.GetByRole(AriaRole.Button, new() { Name = "Nuevo cierre", Exact = true }).ClickAsync();
            await page.GetByLabel("Primer día del cierre").FillAsync("2026-09-07");
            await page.GetByLabel("Último día del cierre (incluido)").FillAsync("2026-09-07");
            await page.GetByLabel("Tipo de cierre").SelectOptionAsync("Holiday");
            await page.GetByLabel("Motivo del cierre").FillAsync("Festivo de prueba");
            await page.GetByRole(AriaRole.Button, new() { Name = "Revisar impacto" }).ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Registrar cierre" }).WaitForAsync();
            await page.SetViewportSizeAsync(1440, 900);
            var closureGrid = page.GetByRole(AriaRole.Dialog).Locator(".closure-metrics").First;
            Assert.True(await closureGrid.EvaluateAsync<bool>("grid => grid.children[0].getBoundingClientRect().top === grid.children[1].getBoundingClientRect().top"));
            await page.SetViewportSizeAsync(390, 844);
            await page.GetByRole(AriaRole.Button, new() { Name = "Registrar cierre" }).ClickAsync();
            await page.GetByText("Cierre registrado.", new() { Exact = true }).WaitForAsync();
            var agendaScreenshots = Environment.GetEnvironmentVariable("ACADEMY_AGENDA_SCREENSHOTS");
            var closureRow = page.GetByRole(AriaRole.Row).Filter(new() { HasText = "Festivo de prueba" });
            await closureRow.GetByText("07/09/2026 · Vigente", new() { Exact = true }).WaitForAsync();
            await page.GetByText("Cierre registrado.", new() { Exact = true }).WaitForAsync(new() { State = WaitForSelectorState.Hidden });
            await closureRow.GetByRole(AriaRole.Link, new() { Name = "Ver impacto" }).ClickAsync();
            await page.GetByRole(AriaRole.Heading, new() { Name = "Impacto del cierre", Exact = true }).WaitForAsync();
            var impactPath = new Uri(page.Url).AbsolutePath;
            await page.GetByRole(AriaRole.Link, new() { Name = "Consultar cuotas y compensaciones" }).ClickAsync();
            await ExpectMonthAsync(page, "Mes de cuotas", new(2026, 9, 1));
            await page.GetByRole(AriaRole.Link, new() { Name = "Volver al impacto del cierre" }).ClickAsync();
            await page.GetByRole(AriaRole.Heading, new() { Name = "Impacto del cierre", Exact = true }).WaitForAsync();
            Assert.Equal(impactPath, new Uri(page.Url).AbsolutePath);
            await page.GetByRole(AriaRole.Link, new() { Name = "Volver a festivos y cierres" }).ClickAsync();
            await closureRow.GetByText("07/09/2026 · Vigente", new() { Exact = true }).WaitForAsync();

            if (agendaScreenshots is not null)
                await page.ScreenshotAsync(new() { Path = Path.Combine(agendaScreenshots, "agenda-festivos-390.png"), FullPage = true });
            await page.GetByRole(AriaRole.Link, new() { Name = "Volver a la agenda" }).ClickAsync();
            await page.GetByLabel("Fecha de la agenda").FillAsync("2026-09-07");
            await page.GetByLabel("Fecha de la agenda").BlurAsync();
            await page.GetByText("Festivo de prueba", new() { Exact = false }).WaitForAsync();
            await page.GetByText("Cargando agenda…", new() { Exact = true }).WaitForAsync(new() { State = WaitForSelectorState.Hidden });
            var monthMode = page.GetByRole(AriaRole.Button, new() { Name = "Mes", Exact = true });
            await Assertions.Expect(monthMode).ToBeEnabledAsync();
            await monthMode.ClickAsync();
            await Assertions.Expect(monthMode).ToHaveAttributeAsync("aria-pressed", "true");
            var closedDay = page.GetByRole(AriaRole.Button, new() { Name = "lunes 7 de septiembre,", Exact = false });
            await closedDay.GetByText("Festivo", new() { Exact = true }).WaitForAsync();
            if (agendaScreenshots is not null)
                await page.ScreenshotAsync(new() { Path = Path.Combine(agendaScreenshots, "agenda-mes-390.png"), FullPage = true });
            await closedDay.ClickAsync();
            await page.GetByText("Festivo de prueba", new() { Exact = false }).WaitForAsync();
            await page.GetByRole(AriaRole.Link, new() { Name = "Festivos y cierres" }).ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Anular cierre Festivo de prueba" }).ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Confirmar anulación" }).ClickAsync();
            await page.GetByText("Cierre anulado.", new() { Exact = true }).WaitForAsync();
            await closureRow.GetByText("07/09/2026 · Anulado", new() { Exact = true }).WaitForAsync();
            await closureRow.GetByRole(AriaRole.Link, new() { Name = "Revisar reapertura" }).ClickAsync();
            await page.GetByRole(AriaRole.Heading, new() { Name = "Revisión de reapertura", Exact = true }).WaitForAsync();
            await page.GetByRole(AriaRole.Table, new() { Name = "Clases del cierre anulado" }).WaitForAsync();
            await page.GetByRole(AriaRole.Link, new() { Name = "Volver a festivos y cierres" }).ClickAsync();
            await closureRow.GetByText("07/09/2026 · Anulado", new() { Exact = true }).WaitForAsync();
            await Assertions.Expect(page.GetByRole(AriaRole.Link, new() { Name = "Sesiones del mes" })).ToHaveCountAsync(0);
            await ExpectMonthAsync(page, "Mes de festivos y cierres", new(2026, 9, 1));
            await PickMonthAsync(page, "Mes de festivos y cierres", new(2027, 1, 1));
            await page.GetByRole(AriaRole.Button, new() { Name = "Consultar mes" }).ClickAsync();
            await page.GetByRole(AriaRole.Heading, new() { Name = "enero 2027" }).WaitForAsync();
            await ExpectMonthAsync(page, "Mes de festivos y cierres", new(2027, 1, 1));
            await PickMonthAsync(page, "Mes de festivos y cierres", new(2026, 10, 1));
            await page.GetByRole(AriaRole.Button, new() { Name = "Consultar mes" }).ClickAsync();
            await page.GetByRole(AriaRole.Heading, new() { Name = "octubre 2026" }).WaitForAsync();
            await PickMonthAsync(page, "Mes de festivos y cierres", new(2026, 9, 1));
            await page.GetByRole(AriaRole.Button, new() { Name = "Consultar mes" }).ClickAsync();
            await closureRow.GetByText("07/09/2026 · Anulado", new() { Exact = true }).WaitForAsync();
            await page.GetByRole(AriaRole.Navigation, new() { Name = "Secciones de la agenda" })
                .GetByRole(AriaRole.Link, new() { Name = "Agenda", Exact = true }).ClickAsync();
            await Assertions.Expect(page.GetByLabel("Fecha de la agenda")).ToHaveValueAsync("2026-09-07");
            await page.GotoAsync($"{url}/academy/{north.Id}/sessions");
            await page.GetByLabel("Fecha del mes").FillAsync("2026-09-01");
            await page.GetByRole(AriaRole.Button, new() { Name = "Generar sesiones" }).ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Cancelar", Exact = true }).ClickAsync();
            await Assertions.Expect(page.GetByRole(AriaRole.Button, new() { Name = "Confirmar generación" })).ToHaveCountAsync(0);
            await page.GetByRole(AriaRole.Button, new() { Name = "Generar sesiones" }).ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Confirmar generación" }).ClickAsync();
            await page.GetByText("Sesiones nuevas:", new() { Exact = false }).WaitForAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Generar sesiones" }).ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Confirmar generación" }).ClickAsync();
            await page.GetByText("No se han creado sesiones nuevas.", new() { Exact = true }).WaitForAsync();
            var maintenancePage = page.Url;
            await page.SetViewportSizeAsync(1440, 900);
            await page.Locator(".academy-sidebar").GetByRole(AriaRole.Link, new() { Name = "Agenda de clases" }).ClickAsync();
            await page.GetByLabel("Fecha de la agenda").FillAsync("2026-09-07");
            var passList = page.GetByRole(AriaRole.Link, new() { Name = "Pasar lista", Exact = true });
            await passList.WaitForAsync();
            await page.Locator(".agenda-filters summary").ClickAsync();
            var studentFilter = page.Locator(".agenda-student-filter input.mud-input-slot");
            await studentFilter.WaitForAsync();
            foreach (var width in new[] { 390, 768, 1024, 1440 })
            {
                await page.SetViewportSizeAsync(width, 900);
                Assert.True(await studentFilter.EvaluateAsync<bool>("el => { const outer = el.closest('.agenda-student-filter').getBoundingClientRect(); const input = el.getBoundingClientRect(); return getComputedStyle(el).borderTopWidth === '0px' && input.left >= outer.left - 1 && input.right <= outer.right + 1; }"));
            }
            await page.Locator(".agenda-filters summary").ClickAsync();
            foreach (var width in new[] { 390, 768, 1024, 1440 })
            {
                await page.SetViewportSizeAsync(width, 900);
                Assert.True(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth <= innerWidth + 1"));
                if (agendaScreenshots is not null && width is 390 or 1440)
                    await page.ScreenshotAsync(new() { Path = Path.Combine(agendaScreenshots, $"agenda-dia-{width}.png"), FullPage = true });
            }
            await passList.ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Descartar cambios" }).ClickAsync();
            await page.GetByRole(AriaRole.Link, new() { Name = "Volver a la agenda" }).ClickAsync();
            await Assertions.Expect(page.GetByLabel("Fecha de la agenda")).ToHaveValueAsync("2026-09-07");
            await page.GetByRole(AriaRole.Button, new() { Name = "Listado", Exact = true }).ClickAsync();
            await page.GetByRole(AriaRole.Searchbox, new() { Name = "Buscar por grupo, profesor o aula" }).WaitForAsync();
            if (agendaScreenshots is not null)
                await page.ScreenshotAsync(new() { Path = Path.Combine(agendaScreenshots, "agenda-listado-1440.png"), FullPage = true });
            await page.GetByRole(AriaRole.Button, new() { Name = "Semana", Exact = true }).ClickAsync();
            var weekGrid = page.GetByRole(AriaRole.Region, new() { Name = "Clases de la semana" });
            var classBlock = weekGrid.GetByRole(AriaRole.Button, new() { Name = "Grupo actualizado", Exact = false });
            await classBlock.WaitForAsync();
            await page.GetByText("Cargando agenda…", new() { Exact = true }).WaitForAsync(new() { State = WaitForSelectorState.Hidden });
            if (agendaScreenshots is not null)
                await page.ScreenshotAsync(new() { Path = Path.Combine(agendaScreenshots, "agenda-semana-1440.png"), FullPage = true });
            await classBlock.ClickAsync();
            var classDetail = page.GetByRole(AriaRole.Dialog);
            await classDetail.GetByRole(AriaRole.Link, new() { Name = "Pasar lista", Exact = true }).ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Descartar cambios" }).ClickAsync();
            await page.GetByRole(AriaRole.Link, new() { Name = "Volver a la agenda" }).ClickAsync();
            await weekGrid.WaitForAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Mes", Exact = true }).ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "lunes 14 de septiembre, 1 clases, 0 canceladas" }).WaitForAsync();
            if (agendaScreenshots is not null)
                await page.ScreenshotAsync(new() { Path = Path.Combine(agendaScreenshots, "agenda-mes-1440.png"), FullPage = true });
            await page.GotoAsync(maintenancePage + (maintenancePage.Contains('?') ? "&" : "?") + "month=2026-09-01");
            var septemberSession = page.GetByRole(AriaRole.Row).Filter(new() { HasText = "07/09/2026" });
            await septemberSession.GetByRole(AriaRole.Link, new() { Name = "Ver asistencia" }).ClickAsync();
            var roster = page.GetByRole(AriaRole.Group, new() { Name = "Asistencia de Luis Prueba" });
            await Assertions.Expect(roster.GetByRole(AriaRole.Button, new() { Name = "Presente", Exact = true })).ToHaveAttributeAsync("aria-pressed", "true");
            await page.GetByText("1 cambio pendiente", new() { Exact = true }).WaitForAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Descartar cambios" }).ClickAsync();
            await Assertions.Expect(roster.GetByRole(AriaRole.Button, new() { Name = "Sin registrar" })).ToHaveAttributeAsync("aria-pressed", "true");
            await Assertions.Expect(page.GetByRole(AriaRole.Button, new() { Name = "Guardar asistencia" })).ToBeDisabledAsync();
            await page.SetViewportSizeAsync(390, 844);
            var attendanceSearch = page.GetByRole(AriaRole.Searchbox, new() { Name = "Buscar alumno" });
            await attendanceSearch.FillAsync("SIN COINCIDENCIAS");
            await page.GetByText("No hay alumnos que coincidan con la búsqueda.").WaitForAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Marcar todos presentes" }).PressAsync("Enter");
            await page.GetByText("1 cambio pendiente", new() { Exact = true }).WaitForAsync();
            await attendanceSearch.FillAsync("LUÍS PRU");
            await Assertions.Expect(roster.GetByRole(AriaRole.Button, new() { Name = "Presente", Exact = true }))
                .ToHaveAttributeAsync("aria-pressed", "true");
            await page.GetByRole(AriaRole.Button, new() { Name = "Limpiar búsqueda" }).ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Guardar asistencia" }).ClickAsync();
            await page.GetByText("Asistencia guardada.", new() { Exact = true }).WaitForAsync();
            await roster.GetByRole(AriaRole.Button, new() { Name = "Ausencia justificada" }).ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Guardar asistencia" }).ClickAsync();
            await page.GetByText("Historial de cambios (2)", new() { Exact = true }).WaitForAsync();
            await page.GetByText("Derecho de recuperación concedido", new() { Exact = true }).WaitForAsync();
            foreach (var width in new[] { 390, 768, 1024, 1440 })
            {
                await page.SetViewportSizeAsync(width, 900);
                Assert.True(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth <= innerWidth"));
            }
            await page.GetByRole(AriaRole.Link, new() { Name = "Volver a sesiones" }).ClickAsync();
            await Assertions.Expect(page.GetByLabel("Fecha del mes")).ToHaveValueAsync("2026-09-01");
            var sessionsPage = page.Url;
            await page.GotoAsync(studentAttendancePage);
            var attendanceYear = page.GetByLabel("Mes de asistencia (año)");
            var attendanceMonth = page.GetByLabel("Mes de asistencia (mes)");
            await attendanceYear.SelectOptionAsync("2026");
            await attendanceMonth.SelectOptionAsync("9");
            await page.GetByRole(AriaRole.Button, new() { Name = "Consultar mes", Exact = true }).ClickAsync();
            await page.GetByText("Periodo consultado: septiembre 2026", new() { Exact = true }).WaitForAsync();
            var attendedSession = page.GetByRole(AriaRole.Row).Filter(new() { HasText = "07/09/2026" });
            var historySession = attendedSession.GetByRole(AriaRole.Link, new() { Name = "Ver sesión" });
            await Assertions.Expect(historySession).ToHaveAttributeAsync("href", new System.Text.RegularExpressions.Regex("historyMonth=2026-09-01"));
            await historySession.ClickAsync();
            await page.GetByRole(AriaRole.Link, new() { Name = "Volver al historial" }).ClickAsync();
            await Assertions.Expect(attendanceYear).ToHaveValueAsync("2026");
            await Assertions.Expect(attendanceMonth).ToHaveValueAsync("9");
            await page.GetByText("Periodo consultado: septiembre 2026", new() { Exact = true }).WaitForAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Mostrar todos los meses" }).ClickAsync();
            await page.GetByText("Periodo consultado: todos los meses", new() { Exact = true }).WaitForAsync();
            await page.GetByRole(AriaRole.Link, new() { Name = "Volver a la ficha" }).WaitForAsync();
            await page.GotoAsync(sessionsPage);
            await page.GetByRole(AriaRole.Button, new() { Name = "Actualizar sesiones futuras" }).ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Confirmar actualización" }).ClickAsync();
            await page.GetByText("Las sesiones futuras ya están al día.", new() { Exact = true }).WaitForAsync();
            var futureMonth = DateOnly.FromDateTime(DateTime.UtcNow).AddMonths(2);
            await page.GetByLabel("Fecha del mes").FillAsync(futureMonth.ToString("yyyy-MM-dd"));
            await page.GetByRole(AriaRole.Button, new() { Name = "Actualizar sesiones futuras" }).ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Confirmar actualización" }).ClickAsync();
            await page.GetByText("Sesiones nuevas:", new() { Exact = false })
                .Or(page.GetByText("Las sesiones futuras ya están al día.", new() { Exact = true })).WaitForAsync();
            await page.SetViewportSizeAsync(1440, 900);
            await page.GetByRole(AriaRole.Link, new() { Name = "Recuperaciones", Exact = true }).ClickAsync();
            await page.GetByRole(AriaRole.Heading, new() { Name = "Recuperaciones", Exact = true }).WaitForAsync();
            await Assertions.Expect(page.GetByRole(AriaRole.Button, new() { Name = "Por alumno", Exact = true })).ToHaveAttributeAsync("aria-pressed", "true");
            var recoveryRow = page.GetByRole(AriaRole.Row).Filter(new() { HasText = "Luis Prueba" });
            await recoveryRow.WaitForAsync();
            var recoverySearch = page.GetByRole(AriaRole.Searchbox, new() { Name = "Buscar por alumno o grupo" });
            await recoverySearch.FillAsync("sin coincidencias 9283");
            await page.GetByText("No hay coincidencias.", new() { Exact = true }).WaitForAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Limpiar búsqueda" }).ClickAsync();
            await recoveryRow.WaitForAsync();
            await page.GetByLabel("Estado de la recuperación").SelectOptionAsync("Available");
            await recoveryRow.WaitForAsync();
            await page.GetByLabel("Estado de la recuperación").SelectOptionAsync("All");
            await page.GetByRole(AriaRole.Button, new() { Name = "Gestionar recuperaciones de Luis Prueba" }).ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Anular recuperación", Exact = true }).ClickAsync();
            var withdrawalReview = page.GetByRole(AriaRole.Dialog);
            await Assertions.Expect(withdrawalReview.GetByRole(AriaRole.Button, new() { Name = "Confirmar anulación" })).ToBeDisabledAsync();
            await withdrawalReview.GetByLabel("Motivo de la anulación (obligatorio)").FillAsync("Prueba sin guardar");
            await Assertions.Expect(withdrawalReview.GetByRole(AriaRole.Button, new() { Name = "Confirmar anulación" })).ToBeEnabledAsync();
            await withdrawalReview.GetByRole(AriaRole.Button, new() { Name = "Volver", Exact = true }).ClickAsync();
            await withdrawalReview.WaitForAsync(new() { State = WaitForSelectorState.Hidden });
            await page.GetByRole(AriaRole.Button, new() { Name = "Volver a alumnos" }).ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Por sesión", Exact = true }).ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Buscar sesiones" }).WaitForAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Por alumno", Exact = true }).ClickAsync();
            await using (var teachingContext = await browser.NewContextAsync(new() { ViewportSize = new() { Width = 390, Height = 844 } }))
            {
                var teaching = await teachingContext.NewPageAsync();
                await teaching.GotoAsync(url);
                await teaching.GetByLabel("Usuario o correo electrónico").FillAsync(invitedUserName);
                await teaching.GetByLabel("Contraseña", new() { Exact = true }).FillAsync(password);
                await teaching.GetByRole(AriaRole.Button, new() { Name = "Entrar" }).ClickAsync();
                await teaching.GetByRole(AriaRole.Link, new() { Name = "norte" }).ClickAsync();
                await teaching.GetByRole(AriaRole.Heading, new() { Name = "Mi jornada", Exact = true }).WaitForAsync();
                var teachingNav = teaching.GetByRole(AriaRole.Navigation, new() { Name = "Accesos del profesor" });
                await teachingNav.GetByRole(AriaRole.Link, new() { Name = "Recuperaciones" }).ClickAsync();
                await teaching.GetByRole(AriaRole.Button, new() { Name = "Gestionar recuperaciones de Luis Prueba" }).ClickAsync();
                await Assertions.Expect(teaching.GetByRole(AriaRole.Button, new() { Name = "Anular recuperación" })).ToHaveCountAsync(0);
                await teaching.GetByRole(AriaRole.Link, new() { Name = "Ver sesión original" }).ClickAsync();

                var teachingRoster = teaching.GetByRole(AriaRole.Group, new() { Name = "Asistencia de Luis Prueba" });
                await Assertions.Expect(teachingRoster.GetByRole(AriaRole.Button, new() { Name = "Ausencia justificada" }))
                    .ToHaveAttributeAsync("aria-pressed", "true");
                var present = teachingRoster.GetByRole(AriaRole.Button, new() { Name = "Presente", Exact = true });
                var saveAttendance = teaching.GetByRole(AriaRole.Button, new() { Name = "Guardar asistencia" });
                await present.PressAsync("Enter");
                await Assertions.Expect(present).ToHaveAttributeAsync("aria-pressed", "true");
                await Assertions.Expect(saveAttendance).ToBeEnabledAsync();
                await saveAttendance.PressAsync("Enter");
                await teaching.GetByText("Derecho de recuperación revocado", new() { Exact = true }).WaitForAsync();
                var excused = teachingRoster.GetByRole(AriaRole.Button, new() { Name = "Ausencia justificada" });
                await excused.PressAsync("Enter");
                await Assertions.Expect(excused).ToHaveAttributeAsync("aria-pressed", "true");
                await Assertions.Expect(saveAttendance).ToBeEnabledAsync();
                await saveAttendance.PressAsync("Enter");
                await teaching.GetByText("Historial de cambios (4)", new() { Exact = true }).WaitForAsync();

                await teaching.GetByRole(AriaRole.Link, new() { Name = "Volver a recuperaciones", Exact = true }).ClickAsync();
                await Assertions.Expect(teaching.GetByLabel("Estado de la recuperación")).ToHaveValueAsync("All");
                await teaching.GetByRole(AriaRole.Button, new() { Name = "Buscar sesiones" }).ClickAsync();
                var compatible = teaching.GetByRole(AriaRole.Dialog);
                await compatible.GetByText("¿Qué sesiones aparecen y por qué?", new() { Exact = true }).ClickAsync();
                await compatible.GetByText("Mismo servicio educativo y duración", new() { Exact = false }).WaitForAsync();
                var firstChoice = compatible.Locator(".records-selectable-row").First;
                await firstChoice.GetByRole(AriaRole.Cell).First.ClickAsync();
                await Assertions.Expect(firstChoice.GetByRole(AriaRole.Radio)).ToBeCheckedAsync();
                await compatible.GetByText("Sesión elegida", new() { Exact = true }).WaitForAsync();
                await Assertions.Expect(compatible.GetByRole(AriaRole.Radio).First).ToBeCheckedAsync();
                foreach (var width in new[] { 1440, 768, 390 })
                {
                    await teaching.SetViewportSizeAsync(width, 900);
                    Assert.True(await teaching.EvaluateAsync<bool>("document.documentElement.scrollWidth <= innerWidth"));
                }
                var confirmBooking = teaching.GetByRole(AriaRole.Button, new() { Name = "Confirmar reserva" });
                await Assertions.Expect(confirmBooking).ToBeEnabledAsync();
                await confirmBooking.PressAsync("Enter");
                await teaching.GetByText("Recuperación reservada.", new() { Exact = true }).WaitForAsync();
                await teaching.GetByRole(AriaRole.Button, new() { Name = "Cancelar reserva" }).ClickAsync();
                await teaching.GetByRole(AriaRole.Dialog).GetByRole(AriaRole.Button, new() { Name = "Confirmar cancelación", Exact = true }).PressAsync("Enter");
                await teaching.GetByText("Reserva cancelada.", new() { Exact = true }).WaitForAsync();
            }
            await page.ReloadAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Gestionar recuperaciones de Luis Prueba" }).ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Historial de reservas (1)", Exact = true }).ClickAsync();
            var recoveryHistory = page.GetByRole(AriaRole.Dialog);
            await recoveryHistory.GetByText("Cancelada", new() { Exact = true }).WaitForAsync();
            await recoveryHistory.GetByRole(AriaRole.Button, new() { Name = "Cerrar", Exact = true }).ClickAsync();
            await recoveryHistory.WaitForAsync(new() { State = WaitForSelectorState.Hidden });
            await page.GetByRole(AriaRole.Link, new() { Name = "Pagos a profesores", Exact = true }).ClickAsync();
            await PickMonthAsync(page, "Mes de liquidaciones", new(2026, 9, 1));
            await page.GetByRole(AriaRole.Button, new() { Name = "Consultar mes", Exact = true }).ClickAsync();
            await Assertions.Expect(page).ToHaveURLAsync(new System.Text.RegularExpressions.Regex(@"settlements\?month=2026-09$"));
            await page.GetByRole(AriaRole.Button, new() { Name = "Calcular importes", Exact = true })
                .Or(page.GetByRole(AriaRole.Button, new() { Name = "Actualizar cálculo", Exact = true })).ClickAsync();
            await page.GetByText("Cálculo actualizado.", new() { Exact = true }).WaitForAsync();
            var settlementSearch = page.GetByRole(AriaRole.Searchbox, new() { Name = "Buscar profesor", Exact = true });
            await settlementSearch.FillAsync("sin resultados 9283");
            await page.GetByText("No hay coincidencias.", new() { Exact = true }).WaitForAsync();
            await settlementSearch.FillAsync("ficticio");
            await page.GetByLabel("Estado de la liquidación").SelectOptionAsync("Por aprobar");
            await page.GetByRole(AriaRole.Link, new() { Name = "Revisar y aprobar · Docente ficticio", Exact = true }).WaitForAsync();
            await page.GetByRole(AriaRole.Link, new() { Name = "Docente ficticio", Exact = true }).ClickAsync();
            await page.GetByRole(AriaRole.Heading, new() { Name = "Liquidación · Docente ficticio" }).WaitForAsync();
            foreach (var label in new[] { "Horas programadas", "Horas remunerables", "Horas no remunerables" })
                await page.GetByText(label, new() { Exact = true }).WaitForAsync();
            foreach (var width in new[] { 1440, 768, 390 })
            {
                await page.SetViewportSizeAsync(width, 900);
                Assert.True(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth <= innerWidth"));
            }
            await page.GetByRole(AriaRole.Button, new() { Name = "Añadir ajuste económico" }).ClickAsync();
            var adjustment = page.GetByLabel("Importe del ajuste (€)");
            var preview = page.Locator(".settlement-adjustment-values");
            var culture = System.Globalization.CultureInfo.GetCultureInfo("es-ES");
            var currentAmount = decimal.Parse((await preview.Locator("strong").First.InnerTextAsync()).Replace("€", "").Trim(), culture);
            await adjustment.FillAsync("25");
            await Assertions.Expect(preview.Locator("strong").Last).ToHaveTextAsync($"{(currentAmount + 25).ToString("N2", culture)} €");
            await page.GetByLabel("Motivo (obligatorio)").FillAsync("Ajuste de prueba");
            await Assertions.Expect(page.GetByRole(AriaRole.Button, new() { Name = "Confirmar", Exact = true })).ToBeEnabledAsync();
            await adjustment.FillAsync("-999999999999.99");
            await Assertions.Expect(page.GetByRole(AriaRole.Button, new() { Name = "Confirmar", Exact = true })).ToBeDisabledAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Cancelar", Exact = true }).ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Aprobar liquidación" }).ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Confirmar", Exact = true }).ClickAsync();
            await page.GetByText("Aprobada pendiente de pago", new() { Exact = true }).WaitForAsync();
            await CaptureBillingSectionAsync(page, "detalle-liquidacion");
            await page.GetByRole(AriaRole.Button, new() { Name = "Registrar pago completo" }).ClickAsync();
            await page.GetByLabel("Método de pago").SelectOptionAsync(new SelectOptionValue { Label = "Bizum" });
            await page.GetByRole(AriaRole.Button, new() { Name = "Confirmar", Exact = true }).ClickAsync();
            await page.GetByText("Pagada", new() { Exact = true }).WaitForAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Anular pago erróneo" }).ClickAsync();
            await page.GetByLabel("Motivo (obligatorio)").FillAsync("Anulación de prueba");
            await page.GetByRole(AriaRole.Button, new() { Name = "Confirmar", Exact = true }).ClickAsync();
            await page.GetByText("Aprobada pendiente de pago", new() { Exact = true }).WaitForAsync();
            await Assertions.Expect(page.GetByText("Anulación de prueba", new() { Exact = true })).ToBeVisibleAsync();
            await page.SetViewportSizeAsync(1440, 900);
            await page.GetByRole(AriaRole.Link, new() { Name = "Volver a pagos a profesores", Exact = true }).ClickAsync();
            await ExpectMonthAsync(page, "Mes de liquidaciones", new(2026, 9, 1));
            await page.GetByRole(AriaRole.Link, new() { Name = "Registrar pago · Docente ficticio", Exact = true }).ClickAsync();
            await page.GetByLabel("Fecha efectiva del pago").WaitForAsync();
            await CaptureBillingSectionAsync(page, "registro-pago");
            var teacherPaymentUrl = page.Url;
            await page.GetByRole(AriaRole.Button, new() { Name = "Cancelar", Exact = true }).ClickAsync();
            await Assertions.Expect(page.GetByLabel("Fecha efectiva del pago")).ToHaveCountAsync(0);
            await page.GetByRole(AriaRole.Link, new() { Name = "Volver a pagos a profesores", Exact = true }).ClickAsync();
            await page.GetByRole(AriaRole.Link, new() { Name = "Registrar pago · Docente ficticio", Exact = true }).WaitForAsync();
            await page.GetByRole(AriaRole.Link, new() { Name = "Configurar acceso docente", Exact = true }).ClickAsync();
            await page.GetByLabel("Permitir a cada profesor consultar sus propias liquidaciones aprobadas").CheckAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Guardar acceso docente" }).ClickAsync();
            await page.GetByText("Acceso docente actualizado.", new() { Exact = true }).WaitForAsync();
            await CaptureBillingSectionAsync(page, "acceso-docente");
            var accessUrl = page.Url;
            await using (var financeTeacherContext = await browser.NewContextAsync())
            {
                var financeTeacher = await financeTeacherContext.NewPageAsync();
                await financeTeacher.GotoAsync(url);
                await financeTeacher.GetByLabel("Usuario o correo electrónico").FillAsync(invitedUserName);
                await financeTeacher.GetByLabel("Contraseña", new() { Exact = true }).FillAsync(password);
                await financeTeacher.GetByRole(AriaRole.Button, new() { Name = "Entrar" }).ClickAsync();
                await financeTeacher.GetByRole(AriaRole.Link, new() { Name = "norte" }).ClickAsync();
                await financeTeacher.GetByRole(AriaRole.Link, new() { Name = "Mis liquidaciones", Exact = true }).ClickAsync();
                await PickMonthAsync(financeTeacher, "Mes de liquidaciones", new(2026, 9, 1));
                await financeTeacher.GetByRole(AriaRole.Button, new() { Name = "Consultar mes", Exact = true }).ClickAsync();
                await financeTeacher.GetByRole(AriaRole.Link, new() { Name = "Ver detalle · Docente ficticio", Exact = true }).WaitForAsync();
                await Assertions.Expect(financeTeacher.GetByRole(AriaRole.Link, new() { Name = "Configurar acceso docente" })).ToHaveCountAsync(0);
                await Assertions.Expect(financeTeacher.GetByRole(AriaRole.Button, new() { Name = "Actualizar cálculo" })).ToHaveCountAsync(0);
                await financeTeacher.GetByRole(AriaRole.Link, new() { Name = "Docente ficticio", Exact = true }).ClickAsync();
                await financeTeacher.GetByText("Aprobada pendiente de pago", new() { Exact = true }).WaitForAsync();
                Assert.Equal(0, await financeTeacher.GetByRole(AriaRole.Button, new() { Name = "Registrar pago completo" }).CountAsync());
                foreach (var label in new[] { "Horas programadas", "Horas remunerables", "Horas no remunerables" })
                    await financeTeacher.GetByText(label, new() { Exact = true }).WaitForAsync();
                await financeTeacher.GotoAsync(teacherPaymentUrl);
                await financeTeacher.GetByText("Aprobada pendiente de pago", new() { Exact = true }).WaitForAsync();
                await Assertions.Expect(financeTeacher.GetByLabel("Fecha efectiva del pago")).ToHaveCountAsync(0);
                await financeTeacher.GotoAsync(accessUrl);
                await financeTeacher.GetByText("No tienes permiso para gestionar el acceso docente.", new() { Exact = true }).WaitForAsync();
                await page.GetByLabel("Permitir a cada profesor consultar sus propias liquidaciones aprobadas").UncheckAsync();
                await page.GetByRole(AriaRole.Button, new() { Name = "Guardar acceso docente" }).ClickAsync();
                await page.GetByText("Acceso docente actualizado.", new() { Exact = true }).WaitForAsync();
                await financeTeacher.GotoAsync(teacherPaymentUrl);
                await financeTeacher.GetByText("Liquidación no disponible.", new() { Exact = true }).WaitForAsync();
                await Assertions.Expect(financeTeacher.GetByLabel("Fecha efectiva del pago")).ToHaveCountAsync(0);
                await Assertions.Expect(financeTeacher.GetByText("Aprobada pendiente de pago", new() { Exact = true })).ToHaveCountAsync(0);
            }
            await VerifyTeacherPaymentOverviewAsync(page, db, north.Id, membership.UserId, url);
            await page.GetByRole(AriaRole.Link, new() { Name = "Gastos", Exact = true }).ClickAsync();
            await Assertions.Expect(page.GetByRole(AriaRole.Link, new() { Name = "Crear o activar una categoría", Exact = true })).ToBeVisibleAsync();
            await page.GetByRole(AriaRole.Link, new() { Name = "Categorías", Exact = true }).ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Nueva categoría", Exact = true }).ClickAsync();
            await page.GetByLabel("Nombre de la categoría").FillAsync("Suministros de prueba");
            await page.GetByRole(AriaRole.Button, new() { Name = "Añadir categoría" }).ClickAsync();
            await page.GetByText("Categoría guardada.", new() { Exact = true }).WaitForAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Nueva categoría", Exact = true }).ClickAsync();
            await page.GetByLabel("Nombre de la categoría").FillAsync("Categoría temporal");
            await page.GetByRole(AriaRole.Button, new() { Name = "Añadir categoría" }).ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Editar categoría Categoría temporal" }).ClickAsync();
            await page.GetByLabel("Nombre de la categoría").FillAsync("Categoría archivada");
            await page.GetByLabel("Categoría activa").UncheckAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Guardar categoría", Exact = true }).ClickAsync();
            await Assertions.Expect(page.GetByRole(AriaRole.Row).Filter(new() { HasText = "Categoría archivada" })
                .GetByText("Inactiva", new() { Exact = true })).ToBeVisibleAsync();
            await CaptureBillingSectionAsync(page, "gastos-categorias");
            await page.GetByRole(AriaRole.Link, new() { Name = "Movimientos", Exact = true }).ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Nuevo gasto", Exact = true }).ClickAsync();
            await Assertions.Expect(page.GetByLabel("Categoría del gasto").Locator("option")
                .Filter(new() { HasText = "Categoría archivada" })).ToHaveCountAsync(0);
            await page.GetByLabel("Categoría del gasto").SelectOptionAsync(new SelectOptionValue { Label = "Suministros de prueba" });
            await page.GetByLabel("Concepto del gasto").FillAsync("Material sintético");
            await page.GetByLabel("Importe del gasto").FillAsync("20.5");
            await CaptureBillingSectionAsync(page, "gastos-nuevo");
            await page.GetByRole(AriaRole.Button, new() { Name = "Guardar y revisar pago", Exact = true }).ClickAsync();
            await page.GetByText("Gasto guardado. Si cancelas ahora, quedará pendiente de pago.").WaitForAsync();
            await CaptureBillingSectionAsync(page, "gastos-pago");
            await page.GetByRole(AriaRole.Button, new() { Name = "Cancelar", Exact = true }).ClickAsync();
            await page.GetByText("Gasto guardado.", new() { Exact = true }).WaitForAsync();
            var expenseRow = page.GetByRole(AriaRole.Row).Filter(new() { HasText = "Material sintético" });
            await expenseRow.GetByText("Pendiente", new() { Exact = true }).WaitForAsync();
            await CaptureBillingSectionAsync(page, "gastos-movimientos");
            await expenseRow.GetByRole(AriaRole.Button, new() { Name = "Registrar pago", Exact = true }).ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Confirmar", Exact = true }).ClickAsync();
            await page.GetByText("Pago registrado.", new() { Exact = true }).WaitForAsync();
            await expenseRow.GetByRole(AriaRole.Button, new() { Name = "Ver detalle", Exact = true }).ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Anular pago erróneo" }).ClickAsync();
            await page.GetByLabel("Motivo de anulación").FillAsync("Registro de prueba");
            await page.GetByRole(AriaRole.Button, new() { Name = "Confirmar", Exact = true }).ClickAsync();
            await page.GetByText("Registro de pago anulado.", new() { Exact = true }).WaitForAsync();
            await expenseRow.GetByRole(AriaRole.Button, new() { Name = "Ver detalle", Exact = true }).ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Corregir gasto", Exact = true }).ClickAsync();
            await page.GetByLabel("Importe corregido").FillAsync("21.75");
            await page.GetByLabel("Motivo del cambio").FillAsync("Precio en factura corregido");
            await page.GetByRole(AriaRole.Button, new() { Name = "Guardar corrección" }).ClickAsync();
            await page.GetByText("Corrección del gasto guardada.", new() { Exact = true }).WaitForAsync();
            await expenseRow.GetByRole(AriaRole.Button, new() { Name = "Ver detalle", Exact = true }).ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Anular gasto", Exact = true }).ClickAsync();
            await page.GetByLabel("Motivo del cambio").FillAsync("Documento duplicado");
            await page.GetByRole(AriaRole.Button, new() { Name = "Confirmar anulación del gasto" }).ClickAsync();
            await page.GetByText("Gasto anulado.", new() { Exact = true }).WaitForAsync();
            await expenseRow.GetByRole(AriaRole.Button, new() { Name = "Ver detalle", Exact = true }).ClickAsync();
            await page.GetByText("Historial del gasto (2)", new() { Exact = true }).ClickAsync();
            await page.GetByText("Documento duplicado", new() { Exact = true }).WaitForAsync();
            await page.GetByText("Precio en factura corregido", new() { Exact = true }).WaitForAsync();
            await CaptureBillingSectionAsync(page, "gastos-historial");
            await page.GetByRole(AriaRole.Button, new() { Name = "Cerrar", Exact = true }).ClickAsync();
            await page.GetByRole(AriaRole.Link, new() { Name = "Gastos recurrentes", Exact = true }).ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Nuevo gasto recurrente", Exact = true }).ClickAsync();
            await page.GetByLabel("Categoría de la regla").SelectOptionAsync(new SelectOptionValue { Label = "Suministros de prueba" });
            await page.GetByLabel("Concepto recurrente").FillAsync("Cuota mensual sintética");
            await page.GetByLabel("Importe recurrente").FillAsync("12.50");
            await page.GetByRole(AriaRole.Button, new() { Name = "Crear regla mensual" }).ClickAsync();
            await page.GetByText("Regla guardada.", new() { Exact = true }).WaitForAsync();
            var recurringToggle = page.GetByRole(AriaRole.Button, new() { Name = "Cuota mensual sintética", Exact = true });
            await recurringToggle.ClickAsync();
            await Assertions.Expect(page.GetByText("Historial de versiones (1)", new() { Exact = true })).ToBeVisibleAsync();
            await recurringToggle.ClickAsync();
            await CaptureBillingSectionAsync(page, "gastos-recurrentes");
            await page.GetByRole(AriaRole.Button, new() { Name = "Generar gastos pendientes" }).ClickAsync();
            await page.GetByText("Se ha generado 1 gasto pendiente de pago.", new() { Exact = true }).WaitForAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Generar gastos pendientes" }).ClickAsync();
            await page.GetByText("No hay gastos pendientes de generar.", new() { Exact = true }).WaitForAsync();

            await page.SetViewportSizeAsync(1440, 900);
            await page.GetByRole(AriaRole.Link, new() { Name = "Cuotas y cobros" }).ClickAsync();
            await PickMonthAsync(page, "Mes de cuotas", new(2026, 9, 1));
            await page.GetByRole(AriaRole.Button, new() { Name = "Consultar mes", Exact = true }).ClickAsync();
            var calculationRow = page.Locator("tr").Filter(new() { Has = page.GetByText("Luis Prueba", new() { Exact = true }) });
            await calculationRow.GetByText("38,00 €", new() { Exact = true }).WaitForAsync();
            await CaptureBillingSectionAsync(page, "preparacion");
            await page.GetByRole(AriaRole.Button, new() { Name = "Preparar cuotas del mes" }).ClickAsync();
            await page.GetByText("Borradores listos: 1. Para revisar: 0. Retirados: 0.", new() { Exact = true }).WaitForAsync();
            await calculationRow.GetByText("Lista", new() { Exact = true }).WaitForAsync();
            await Assertions.Expect(calculationRow.GetByText("38,00 €", new() { Exact = true })).ToHaveCountAsync(2);
            await page.ReloadAsync();
            await ExpectMonthAsync(page, "Mes de cuotas", new(2026, 9, 1));
            await calculationRow.GetByText("Lista", new() { Exact = true }).WaitForAsync();
            await Assertions.Expect(calculationRow.GetByText("38,00 €", new() { Exact = true })).ToHaveCountAsync(2);
            var dueDate = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(2);
            await page.GetByRole(AriaRole.Searchbox, new() { Name = "Buscar por alumno" }).FillAsync("Sin coincidencias");
            await page.GetByRole(AriaRole.Button, new() { Name = "Emitir 1 cuota lista" }).ClickAsync();
            var issueDialog = page.GetByRole(AriaRole.Dialog);
            await Assertions.Expect(issueDialog.GetByLabel("Vencimiento común")).ToHaveValueAsync(new System.Text.RegularExpressions.Regex(@"^\d{4}-\d{2}-\d{2}$"));
            await issueDialog.GetByLabel("Vencimiento común").FillAsync("");
            await issueDialog.GetByRole(AriaRole.Button, new() { Name = "Revisar emisión" }).ClickAsync();
            await Assertions.Expect(issueDialog.GetByLabel("Vencimiento común")).ToHaveAttributeAsync("aria-invalid", "true");
            await issueDialog.GetByLabel("Vencimiento común").FillAsync(dueDate.ToString("yyyy-MM-dd"));
            await issueDialog.GetByRole(AriaRole.Button, new() { Name = "Revisar emisión" }).ClickAsync();
            await Assertions.Expect(issueDialog.GetByText("Cuotas a emitir", new() { Exact = true }).Locator("..").GetByText("1", new() { Exact = true })).ToBeVisibleAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Confirmar emisión" }).ClickAsync();
            await page.GetByText("Cuotas emitidas: 1. Borradores que requieren revisión: 0.", new() { Exact = true }).WaitForAsync();
            await issueDialog.WaitForAsync(new() { State = WaitForSelectorState.Hidden });
            await CaptureBillingSectionAsync(page, "cobros");
            await page.GetByRole(AriaRole.Button, new() { Name = "Compensaciones", Exact = false }).ClickAsync();
            await page.GetByRole(AriaRole.Heading, new() { Name = "Compensaciones y ajustes por clases canceladas" }).WaitForAsync();
            await CaptureBillingSectionAsync(page, "compensaciones");
            await page.GetByRole(AriaRole.Button, new() { Name = "Cobros del mes", Exact = false }).ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Luis Prueba", Exact = true }).ClickAsync();
            await page.GetByText($"Vence el {dueDate:dd/MM/yyyy}", new() { Exact = false }).WaitForAsync();
            await page.GetByRole(AriaRole.Link, new() { Name = "Ajustes de cuota" }).ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Nuevo ajuste", Exact = true }).ClickAsync();
            await page.GetByLabel("Importe del ajuste").FillAsync("-3");
            await page.GetByLabel("Motivo del ajuste").FillAsync("Corrección de prueba");
            await page.GetByRole(AriaRole.Button, new() { Name = "Revisar ajuste" }).ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Confirmar ajuste" }).ClickAsync();
            await page.GetByText("Ajuste registrado.", new() { Exact = true }).WaitForAsync();
            await page.GetByText("35,00 EUR", new() { Exact = true }).WaitForAsync();
            await page.GetByRole(AriaRole.Link, new() { Name = "Volver a cuotas" }).ClickAsync();
            await Assertions.Expect(page.GetByRole(AriaRole.Table, new() { Name = "Cuotas emitidas" }).Locator("tbody tr").First).ToContainTextAsync("35,00 €");
            await page.GetByRole(AriaRole.Button, new() { Name = "Luis Prueba", Exact = true }).ClickAsync();
            await page.GetByRole(AriaRole.Link, new() { Name = "Cargos adicionales" }).ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Preparar cargos" }).ClickAsync();
            await page.GetByText("No hay sesiones adicionales pendientes.", new() { Exact = true }).WaitForAsync();
            await page.GetByRole(AriaRole.Link, new() { Name = "Volver a cuotas" }).ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Luis Prueba", Exact = true }).ClickAsync();
            await page.GetByRole(AriaRole.Dialog).GetByRole(AriaRole.Link, new() { Name = "Cobrar", Exact = true }).ClickAsync();
            var paymentDialog = page.GetByRole(AriaRole.Dialog);
            foreach (var width in new[] { 390, 768, 1024, 1440 })
            {
                await page.SetViewportSizeAsync(width, 900);
                var bounds = (await paymentDialog.BoundingBoxAsync())!;
                Assert.True(bounds.X >= 0 && bounds.X + bounds.Width <= width + 1);
            }
            await paymentDialog.GetByRole(AriaRole.Button, new() { Name = "Revisar cobro" }).ClickAsync();
            await Assertions.Expect(paymentDialog.GetByLabel("Método de cobro")).ToHaveAttributeAsync("aria-invalid", "true");
            await paymentDialog.GetByLabel("Método de cobro").SelectOptionAsync(new SelectOptionValue { Label = "Bizum" });
            await page.GetByRole(AriaRole.Button, new() { Name = "Revisar cobro" }).ClickAsync();
            await Assertions.Expect(paymentDialog.GetByText("Saldo tras el cobro", new() { Exact = true }).Locator("..").GetByText("0,00 EUR", new() { Exact = true })).ToBeVisibleAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Confirmar cobro" }).ClickAsync();
            await page.GetByText("Cuota saldada.", new() { Exact = true }).WaitForAsync();
            await page.GetByText("Bizum · 35,00 EUR", new() { Exact = false }).WaitForAsync();
            var paymentPage = page.Url.Split('?')[0];
            var chargeProof = page.GetByRole(AriaRole.Link, new() { Name = "Ver justificante" });
            var proofLink = (await chargeProof.GetAttributeAsync("href"))!.Split('?')[0];
            await chargeProof.ClickAsync();
            await page.GetByRole(AriaRole.Link, new() { Name = "Volver a cobros de cuota" }).ClickAsync();
            await page.GetByText("Cuota saldada.", new() { Exact = true }).WaitForAsync();
            await Assertions.Expect(page.GetByRole(AriaRole.Dialog)).ToBeHiddenAsync();
            await page.GetByRole(AriaRole.Link, new() { Name = "Volver a cuotas" }).ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Luis Prueba", Exact = true }).ClickAsync();
            await page.GetByRole(AriaRole.Dialog).GetByRole(AriaRole.Link, new() { Name = "Historial de cobros" }).WaitForAsync();
            await page.GetByRole(AriaRole.Dialog).GetByRole(AriaRole.Button, new() { Name = "Cerrar", Exact = true }).ClickAsync();
            await Assertions.Expect(page.GetByRole(AriaRole.Dialog)).ToBeHiddenAsync();
            await page.GetByRole(AriaRole.Link, new() { Name = "Control anual", Exact = true }).ClickAsync();
            await PickMonthAsync(page, "Fecha del mes inicial", new(2026, 9, 1));
            await page.GetByRole(AriaRole.Button, new() { Name = "Mostrar 12 meses" }).ClickAsync();
            await page.WaitForURLAsync("**/billing/annual?start=2026-09&**");
            var annualPaid = page.GetByRole(AriaRole.Link, new() { Name = "Luis Prueba, septiembre 2026: Pagada" });
            await Assertions.Expect(annualPaid).ToHaveAttributeAsync("href", new System.Text.RegularExpressions.Regex("annualStart=2026-09-01"));
            await page.GetByLabel("Cuotas del periodo").SelectOptionAsync("settled");
            await page.GetByRole(AriaRole.Searchbox, new() { Name = "Buscar alumno" }).FillAsync("Luís Prueba");
            await Assertions.Expect(annualPaid).ToHaveAttributeAsync("href", new System.Text.RegularExpressions.Regex("annualDebt=settled"));
            await CaptureBillingSectionAsync(page, "anual-saldadas");
            await annualPaid.ClickAsync();
            await page.GetByRole(AriaRole.Link, new() { Name = "Volver a Control anual" }).ClickAsync();
            await Assertions.Expect(page.GetByLabel("Cuotas del periodo")).ToHaveValueAsync("settled");
            await ExpectMonthAsync(page, "Fecha del mes inicial", new(2026, 9, 1));
            await page.SetViewportSizeAsync(390, 844);
            Assert.True(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth <= innerWidth"));
            await page.SetViewportSizeAsync(1440, 900);
            await page.GetByRole(AriaRole.Link, new() { Name = "Caja", Exact = true }).ClickAsync();
            var cashSearch = page.GetByRole(AriaRole.Searchbox, new() { Name = "Buscar por alumno", Exact = true });
            await page.GetByRole(AriaRole.Button, new() { Name = "Hoy", Exact = true }).ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Este mes hasta hoy" }).ClickAsync();
            await page.GetByLabel("Movimiento", new() { Exact = true }).SelectOptionAsync("receipt");
            await page.GetByLabel("Método de pago", new() { Exact = true }).SelectOptionAsync("Bizum");
            await page.GetByLabel("Estado del movimiento").SelectOptionAsync("posted");
            await cashSearch.FillAsync("SIN COINCIDENCIAS");
            await page.GetByText("No hay coincidencias.", new() { Exact = true }).WaitForAsync();
            await cashSearch.FillAsync("LUÍS PRU");
            var receipt = page.GetByRole(AriaRole.Row).Filter(new() { HasText = "Luis Prueba" });
            await receipt.GetByRole(AriaRole.Cell, new() { Name = "Bizum", Exact = true }).WaitForAsync();
            await receipt.GetByRole(AriaRole.Cell, new() { Name = "35,00 €", Exact = true }).WaitForAsync();
            await CaptureBillingSectionAsync(page, "caja-cobros");
            var cashProof = receipt.GetByRole(AriaRole.Link, new() { Name = "Ver justificante" });
            var cashProofLink = await cashProof.GetAttributeAsync("href");
            Assert.Equal(proofLink, cashProofLink!.Split('?')[0]);
            Assert.Contains("?from=", cashProofLink);
            await cashProof.ClickAsync();
            var proof = page.GetByRole(AriaRole.Article, new() { Name = "Justificante interno de cobro" });
            await proof.Locator(".receipt-total").GetByText("35,00 EUR", new() { Exact = true }).WaitForAsync();
            await Assertions.Expect(proof.GetByRole(AriaRole.Table, new() { Name = "Cuotas asociadas al cobro" }).GetByText("Cuota de septiembre 2026", new() { Exact = true })).ToBeVisibleAsync();
            await proof.GetByText("Luis Prueba", new() { Exact = true }).WaitForAsync();
            await page.EvaluateAsync("window.print = () => document.body.dataset.printRequested = 'yes'");
            await page.GetByRole(AriaRole.Button, new() { Name = "Imprimir" }).ClickAsync();
            await Assertions.Expect(page.Locator("body")).ToHaveAttributeAsync("data-print-requested", "yes");
            await page.EmulateMediaAsync(new() { Media = Media.Print });
            Assert.False(await page.GetByRole(AriaRole.Button, new() { Name = "Imprimir" }).IsVisibleAsync());
            Assert.True(await proof.IsVisibleAsync());
            Assert.True(await proof.Locator(".receipt-print-reference").IsVisibleAsync());
            Assert.False(await proof.Locator(".receipt-technical").IsVisibleAsync());
            await page.EmulateMediaAsync(new() { Media = Media.Screen });
            await page.GetByRole(AriaRole.Link, new() { Name = "Ir a caja" }).ClickAsync();
            Assert.EndsWith(cashProofLink[cashProofLink.IndexOf('?')..], page.Url);
            await Assertions.Expect(page.GetByLabel("Movimiento", new() { Exact = true })).ToHaveValueAsync("");
            await Assertions.Expect(page.GetByLabel("Método de pago", new() { Exact = true })).ToHaveValueAsync("");
            await receipt.GetByRole(AriaRole.Cell, new() { Name = "Bizum", Exact = true }).WaitForAsync();
            await page.GotoAsync(paymentPage);
            await page.GetByRole(AriaRole.Button, new() { Name = "Anular cobro", Exact = true }).ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Confirmar anulación" }).ClickAsync();
            await Assertions.Expect(page.GetByLabel("Motivo de la anulación")).ToHaveAttributeAsync("aria-invalid", "true");
            await page.GetByLabel("Motivo de la anulación").FillAsync("Registro incorrecto de prueba");
            await page.GetByRole(AriaRole.Button, new() { Name = "Confirmar anulación" }).ClickAsync();
            await page.GetByText("Cobro anulado.", new() { Exact = true }).WaitForAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Registrar cobro completo" }).WaitForAsync();
            await page.GetByRole(AriaRole.Link, new() { Name = "Control anual", Exact = true }).ClickAsync();
            await PickMonthAsync(page, "Fecha del mes inicial", new(2026, 9, 1));
            await page.GetByRole(AriaRole.Button, new() { Name = "Mostrar 12 meses" }).ClickAsync();
            await page.WaitForURLAsync("**/billing/annual?start=2026-09&**");
            await page.GetByRole(AriaRole.Link, new() { Name = "Luis Prueba, septiembre 2026: Pendiente" }).WaitForAsync();
            await page.GetByLabel("Cuotas del periodo").SelectOptionAsync("due");
            await CaptureBillingSectionAsync(page, "anual-pendientes");
            await page.GetByRole(AriaRole.Link, new() { Name = "Caja", Exact = true }).ClickAsync();
            await page.WaitForURLAsync("**/billing/cash");
            await Assertions.Expect(page.GetByLabel("Estado del movimiento")).ToHaveValueAsync("");
            await receipt.GetByText("Anulado", new() { Exact = true }).WaitForAsync();
            await page.GetByLabel("Estado del movimiento").SelectOptionAsync("void");
            await page.GetByText("Total recibido", new() { Exact = true }).Locator("..").GetByText("0,00 €", new() { Exact = true }).WaitForAsync();
            await receipt.GetByText("Anulado", new() { Exact = true }).WaitForAsync();
            await CaptureBillingSectionAsync(page, "caja-anulados");
            await cashProof.ClickAsync();
            await page.GetByRole(AriaRole.Heading, new() { Name = "Justificante anulado" }).WaitForAsync();
            await page.GetByText("Registro incorrecto de prueba", new() { Exact = false }).WaitForAsync();
            Assert.Equal(0, await page.GetByRole(AriaRole.Button, new() { Name = "Imprimir" }).CountAsync());
            await page.GetByRole(AriaRole.Link, new() { Name = "Ir a caja" }).ClickAsync();
            await page.GetByRole(AriaRole.Link, new() { Name = "Volver a cuotas" }).ClickAsync();
            await page.GetByRole(AriaRole.Link, new() { Name = "Volver a la academia" }).ClickAsync();
            await page.GetByRole(AriaRole.Heading, new() { Name = "Resumen de la academia" }).WaitForAsync();
            await page.GetByLabel("Fecha del mes del resumen").FillAsync("2026-09-01");
            await page.GetByRole(AriaRole.Button, new() { Name = "Mostrar resumen" }).ClickAsync();
            await page.GetByText("septiembre 2026", new() { Exact = true }).WaitForAsync();
            var issuedTotal = page.GetByText("Cuotas emitidas", new() { Exact = true }).Locator("xpath=following-sibling::dd[1]");
            await Assertions.Expect(issuedTotal).ToHaveTextAsync("35,00");
            var schoolCash = page.GetByText("Cobros recibidos", new() { Exact = true }).Locator("xpath=following-sibling::dd[1]");
            await Assertions.Expect(schoolCash).ToHaveTextAsync("0,00");
            foreach (var width in new[] { 1440, 768, 390 })
            {
                await page.SetViewportSizeAsync(width, 900);
                Assert.True(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth <= innerWidth"));
            }
            await page.GetByRole(AriaRole.Link, new() { Name = "Ver cobros de Caja" }).ClickAsync();
            await Assertions.Expect(page.GetByLabel("Hasta (incluido)")).ToHaveValueAsync("2026-09-30");
            await page.SetViewportSizeAsync(1440, 900);
            await page.GetByRole(AriaRole.Link, new() { Name = "Estadísticas", Exact = true }).ClickAsync();
            await page.GetByRole(AriaRole.Heading, new() { Name = "Estadísticas", Exact = true }).WaitForAsync();
            await page.GetByLabel("Mes inicial (año)").SelectOptionAsync("2026");
            await page.GetByLabel("Mes inicial (mes)").SelectOptionAsync("8");
            await page.GetByLabel("Mes final (año)").SelectOptionAsync("2026");
            await page.GetByLabel("Mes final (mes)").SelectOptionAsync("9");
            await page.GetByRole(AriaRole.Button, new() { Name = "Mostrar estadísticas" }).ClickAsync();
            await page.GetByText("agosto 2026 – septiembre 2026", new() { Exact = true }).WaitForAsync();
            await page.GetByLabel("Mes inicial (mes)").SelectOptionAsync("9");
            await page.GetByRole(AriaRole.Button, new() { Name = "Mostrar estadísticas" }).ClickAsync();
            await Assertions.Expect(page.Locator(".statistics-context h2")).ToHaveTextAsync("septiembre 2026");
            await page.GetByLabel("Mes final (mes)").SelectOptionAsync("8");
            await page.GetByRole(AriaRole.Button, new() { Name = "Mostrar estadísticas" }).ClickAsync();
            await page.GetByText("El mes inicial no puede ser posterior al mes final.", new() { Exact = false }).WaitForAsync();
            await Assertions.Expect(page.Locator(".statistics-context h2")).ToHaveTextAsync("septiembre 2026");
            await page.GetByLabel("Mes final (mes)").SelectOptionAsync("9");
            await page.GetByRole(AriaRole.Button, new() { Name = "Mostrar estadísticas" }).ClickAsync();
            var monthlyStatistics = page.GetByRole(AriaRole.Table, new() { Name = "Evolución económica mensual" });
            await monthlyStatistics.GetByRole(AriaRole.Cell, new() { Name = "35,00 €", Exact = true }).WaitForAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Flujo de caja", Exact = true }).ClickAsync();
            await page.GetByRole(AriaRole.Table, new() { Name = "Flujo de caja mensual" }).WaitForAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Rentabilidad", Exact = true }).ClickAsync();
            await page.GetByRole(AriaRole.Heading, new() { Name = "Margen directo por servicio" }).WaitForAsync();
            await page.GetByRole(AriaRole.Heading, new() { Name = "Margen directo por grupo" }).WaitForAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Actividad académica", Exact = true }).ClickAsync();
            await page.GetByRole(AriaRole.Table, new() { Name = "Alumnos y asistencia mensual" }).WaitForAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Resultados", Exact = true }).ClickAsync();
            await Assertions.Expect(page.GetByLabel("Mes inicial (mes)")).ToHaveValueAsync("9");
            await Assertions.Expect(page.GetByLabel("Mes inicial (año)")).ToHaveValueAsync("2026");
            await Assertions.Expect(page.GetByLabel("Mes final (mes)")).ToHaveValueAsync("9");
            await Assertions.Expect(page.GetByLabel("Mes final (año)")).ToHaveValueAsync("2026");
            await monthlyStatistics.GetByRole(AriaRole.Cell, new() { Name = "35,00 €", Exact = true }).WaitForAsync();
            foreach (var width in new[] { 1440, 768, 390 })
            {
                await page.SetViewportSizeAsync(width, 900);
                Assert.True(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth <= innerWidth"));
            }
            await page.SetViewportSizeAsync(1440, 900);
            await page.GetByRole(AriaRole.Link, new() { Name = "Cierre mensual", Exact = true }).ClickAsync();
            await page.GetByRole(AriaRole.Heading, new() { Name = "Cierre mensual", Exact = true }).WaitForAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Este mes", Exact = true }).ClickAsync();
            var currentClosingMonth = TimeZoneInfo.ConvertTimeBySystemTimeZoneId(DateTime.UtcNow, "Europe/Madrid");
            await page.WaitForURLAsync($"**/closing?month={currentClosingMonth:yyyy-MM}");
            await Assertions.Expect(page.GetByText("El periodo en curso se puede cerrar a partir del primer día del mes siguiente.")).ToBeVisibleAsync();
            await Assertions.Expect(page.GetByRole(AriaRole.Button, new() { Name = "Cerrar periodo", Exact = true })).ToBeDisabledAsync();
            await page.GetByLabel("Mes a consultar (año)", new() { Exact = true }).SelectOptionAsync("2026");
            await page.GetByLabel("Mes a consultar (mes)", new() { Exact = true }).SelectOptionAsync("8");
            await page.GetByRole(AriaRole.Button, new() { Name = "Consultar periodo" }).ClickAsync();
            await page.GetByRole(AriaRole.Heading, new() { Name = "agosto 2026" }).WaitForAsync();
            await page.GetByText("No hay incidencias bloqueantes.").WaitForAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Cerrar periodo", Exact = true }).ClickAsync();
            await Assertions.Expect(page.GetByLabel("Observaciones (opcional)")).ToBeVisibleAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Cancelar", Exact = true }).ClickAsync();
            await Assertions.Expect(page.GetByText("Periodo abierto", new() { Exact = true })).ToBeVisibleAsync();
            await Assertions.Expect(page.GetByRole(AriaRole.Button, new() { Name = "Cerrar periodo", Exact = true })).ToBeFocusedAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Cerrar periodo", Exact = true }).ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Confirmar cierre", Exact = true }).ClickAsync();
            await page.GetByText("Periodo cerrado", new() { Exact = true }).WaitForAsync();
            await page.GetByText("Cierre 1 ·", new() { Exact = false }).ClickAsync();
            await page.GetByRole(AriaRole.Heading, new() { Name = "Valores al cierre 1" }).WaitForAsync();
            await Assertions.Expect(page.GetByText("Cierre mensual (sin observaciones)", new() { Exact = true })).ToBeVisibleAsync();
            foreach (var width in new[] { 1440, 768, 390 })
            {
                await page.SetViewportSizeAsync(width, 900);
                Assert.True(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth <= innerWidth"));
            }
            var reopenPeriod = page.GetByRole(AriaRole.Button, new() { Name = "Reabrir periodo", Exact = true });
            await Assertions.Expect(reopenPeriod).ToBeEnabledAsync();
            await reopenPeriod.PressAsync("Enter");
            await page.GetByRole(AriaRole.Button, new() { Name = "Confirmar reapertura" }).ClickAsync();
            await Assertions.Expect(page.GetByText("Indica el motivo de la reapertura.", new() { Exact = true })).ToBeVisibleAsync();
            await page.GetByLabel("Motivo obligatorio").FillAsync("Revisión auditada");
            await page.GetByRole(AriaRole.Button, new() { Name = "Confirmar reapertura" }).ClickAsync();
            await page.GetByText("Periodo abierto", new() { Exact = true }).WaitForAsync();
            await page.GetByText("Reapertura del cierre 1 ·", new() { Exact = false }).WaitForAsync();

            await VerifyBillingRedesignAsync(page, db, north.Id, membership.UserId, url);
            if (Environment.GetEnvironmentVariable("ACADEMY_BILLING_FIREFOX") == "1")
            {
                await using var firefox = await playwright.Firefox.LaunchAsync();
                await using var firefoxContext = await firefox.NewContextAsync(new() { StorageState = await page.Context.StorageStateAsync() });
                var firefoxPage = await firefoxContext.NewPageAsync();
                await firefoxPage.GotoAsync(contactsUrl);
                await firefoxPage.GetByText("tutor@example.invalid", new() { Exact = true }).WaitForAsync();
                await firefoxPage.GetByRole(AriaRole.Button, new() { Name = "Editar tutor Tutor de prueba" }).ClickAsync();
                var firefoxContact = firefoxPage.GetByRole(AriaRole.Dialog);
                await firefoxContact.GetByLabel("Correo de contacto").FillAsync("correo-invalido");
                await firefoxContact.GetByRole(AriaRole.Button, new() { Name = "Guardar contacto" }).ClickAsync();
                await Assertions.Expect(firefoxContact.GetByLabel("Correo de contacto")).ToHaveAttributeAsync("aria-invalid", "true");
                await firefoxContact.GetByRole(AriaRole.Button, new() { Name = "Cancelar edición" }).ClickAsync();
                await firefoxContact.WaitForAsync(new() { State = WaitForSelectorState.Hidden });

                await firefoxPage.GotoAsync(levelHistoryUrl);
                var firefoxLevel = firefoxPage.GetByRole(AriaRole.Row).Filter(new() { HasText = "Curso de prueba" });
                await Assertions.Expect(firefoxLevel.GetByText("Nivel ficticio (Escolar)", new() { Exact = true })).ToBeVisibleAsync();
                await firefoxLevel.GetByRole(AriaRole.Button, new() { Name = "Corregir nivel" }).ClickAsync();
                await Assertions.Expect(firefoxPage.GetByRole(AriaRole.Button, new() { Name = "Guardar nivel" })).ToBeDisabledAsync();

                await firefoxPage.GotoAsync($"{url}/academy/{north.Id}/recoveries");
                var firefoxSearch = firefoxPage.GetByRole(AriaRole.Searchbox, new() { Name = "Buscar por alumno o grupo" });
                await firefoxSearch.FillAsync("Sin coincidencias sintéticas");
                await firefoxPage.GetByText("No hay coincidencias.", new() { Exact = true }).WaitForAsync();
                await firefoxPage.GetByRole(AriaRole.Button, new() { Name = "Limpiar búsqueda" }).ClickAsync();
                await firefoxPage.GetByRole(AriaRole.Row).Filter(new() { HasText = "Luis Prueba" }).First.WaitForAsync();


                await firefoxPage.GotoAsync($"{url}/academy/{north.Id}/billing/preview?month=2026-09-01");
                await ExpectMonthAsync(firefoxPage, "Mes de cuotas", new(2026, 9, 1));
                await PickMonthAsync(firefoxPage, "Mes de cuotas", new(2029, 3, 1));
                await firefoxPage.GetByRole(AriaRole.Button, new() { Name = "Consultar mes", Exact = true }).ClickAsync();
                await Assertions.Expect(firefoxPage).ToHaveURLAsync(new System.Text.RegularExpressions.Regex(@"\?month=2029-03$"));
                await Assertions.Expect(firefoxPage.GetByRole(AriaRole.Button, new() { Name = "Preparar cuotas (0)", Exact = true }))
                    .ToHaveAttributeAsync("aria-pressed", "true");
                await ExpectMonthAsync(firefoxPage, "Mes de cuotas", new(2029, 3, 1));
                await firefoxPage.GotoAsync($"{url}/academy/{north.Id}/settlements?month=2026-09-01");
                await ExpectMonthAsync(firefoxPage, "Mes de liquidaciones", new(2026, 9, 1));
                await PickMonthAsync(firefoxPage, "Mes de liquidaciones", new(2029, 3, 1));
                await firefoxPage.GetByRole(AriaRole.Button, new() { Name = "Consultar mes", Exact = true }).ClickAsync();
                await ExpectMonthAsync(firefoxPage, "Mes de liquidaciones", new(2029, 3, 1));
                await Assertions.Expect(firefoxPage.GetByRole(AriaRole.Button, new() { Name = "Calcular importes", Exact = true })).ToBeVisibleAsync();
                await firefoxPage.GotoAsync($"{url}/academy/{north.Id}/expenses?month=2026-09");
                await Assertions.Expect(firefoxPage.GetByLabel("Mes inicial (mes)", new() { Exact = true })).ToHaveValueAsync("9");
                foreach (var label in new[] { "Mes inicial", "Mes final" })
                {
                    await firefoxPage.GetByLabel($"{label} (año)", new() { Exact = true }).SelectOptionAsync("2028");
                    await firefoxPage.GetByLabel($"{label} (mes)", new() { Exact = true }).SelectOptionAsync("2");
                }
                await firefoxPage.GetByRole(AriaRole.Button, new() { Name = "Mostrar gastos", Exact = true }).ClickAsync();
                await Assertions.Expect(firefoxPage.GetByText("01/02/2028 – 29/02/2028", new() { Exact = true })).ToBeVisibleAsync();
                await firefoxPage.GotoAsync($"{url}/academy/{north.Id}/billing/annual?start=2026-09-01");
                await ExpectMonthAsync(firefoxPage, "Fecha del mes inicial", new(2026, 9, 1));
                await PickMonthAsync(firefoxPage, "Fecha del mes inicial", new(2028, 2, 1));
                await firefoxPage.GetByRole(AriaRole.Button, new() { Name = "Mostrar 12 meses" }).ClickAsync();
                await Assertions.Expect(firefoxPage.GetByRole(AriaRole.Heading, new() { Name = "febrero 2028 – enero 2029" })).ToBeVisibleAsync();
                await firefoxPage.GotoAsync($"{url}/academy/{north.Id}/billing/cash");
                await firefoxPage.GetByLabel("Desde", new() { Exact = true }).FillAsync("2024-12-31");
                await firefoxPage.GetByLabel("Hasta (incluido)").FillAsync("2025-01-01");
                await firefoxPage.GetByRole(AriaRole.Button, new() { Name = "Mostrar movimientos" }).ClickAsync();
                await Assertions.Expect(firefoxPage.GetByRole(AriaRole.Heading, new() { Name = "31/12/2024 – 01/01/2025" })).ToBeVisibleAsync();
            }

            await VerifyExpensePeriodsAsync(page, db, north.Id, membership.UserId, url);
            // The account is independent of the teacher and can be withdrawn after activation.
            await page.GotoAsync(createdTeacherUrl);
            await page.GetByText("Acceso activo", new() { Exact = true }).WaitForAsync();
            await using (var withdrawnContext = await browser.NewContextAsync())
            {
                var withdrawnPage = await withdrawnContext.NewPageAsync();
                await withdrawnPage.GotoAsync(url);
                await withdrawnPage.GetByLabel("Usuario o correo electrónico").FillAsync(invitedUserName.ToUpperInvariant());
                await withdrawnPage.GetByLabel("Contraseña", new() { Exact = true }).FillAsync(password);
                await withdrawnPage.GetByRole(AriaRole.Button, new() { Name = "Entrar" }).ClickAsync();
                await withdrawnPage.GetByRole(AriaRole.Link, new() { Name = "norte" }).ClickAsync();
                await withdrawnPage.GetByRole(AriaRole.Heading, new() { Name = "Mi jornada", Exact = true }).WaitForAsync();

                var removeAccess = page.GetByRole(AriaRole.Button, new() { Name = "Retirar acceso", Exact = true });
                await removeAccess.ClickAsync();
                var accessDialog = page.GetByRole(AriaRole.Dialog);
                await accessDialog.GetByRole(AriaRole.Button, new() { Name = "Cancelar", Exact = true }).ClickAsync();
                await Assertions.Expect(accessDialog).ToBeHiddenAsync();
                await Assertions.Expect(removeAccess).ToBeFocusedAsync();
                await removeAccess.ClickAsync();
                await accessDialog.GetByRole(AriaRole.Button, new() { Name = "Confirmar retirada" }).ClickAsync();
                await page.GetByRole(AriaRole.Button, new() { Name = "Dar acceso", Exact = true }).WaitForAsync();
                await page.GetByText("Sin acceso", new() { Exact = true }).WaitForAsync();
                await page.GetByRole(AriaRole.Cell, new() { Name = "13,25 EUR/h" }).WaitForAsync();

                // The old ticket cannot open another authenticated page.
                await withdrawnPage.GotoAsync($"{url}/academy/{north.Id}");
                await withdrawnPage.GetByRole(AriaRole.Heading, new() { Name = "Acceso a la academia" }).WaitForAsync();
                await withdrawnPage.GetByLabel("Usuario o correo electrónico").FillAsync(invitedUserName);
                await withdrawnPage.GetByLabel("Contraseña", new() { Exact = true }).FillAsync(password);
                await withdrawnPage.GetByRole(AriaRole.Button, new() { Name = "Entrar" }).ClickAsync();
                await withdrawnPage.GetByText("No se ha podido iniciar sesión.", new() { Exact = false }).WaitForAsync();
            }

            // Do not allow a revoked login to be silently recycled; assign a fresh alias instead.
            await page.GetByRole(AriaRole.Button, new() { Name = "Dar acceso", Exact = true }).ClickAsync();
            var linkDialog = page.GetByRole(AriaRole.Dialog);
            var userNameInput = linkDialog.GetByLabel("Nombre de usuario");
            await userNameInput.FillAsync(invitedUserName);
            await linkDialog.GetByRole(AriaRole.Button, new() { Name = "Asignar cuenta" }).ClickAsync();
            await Assertions.Expect(userNameInput).ToHaveAttributeAsync("aria-invalid", "true");
            await userNameInput.FillAsync("docente.nueva-cuenta");
            await linkDialog.GetByRole(AriaRole.Button, new() { Name = "Asignar cuenta" }).ClickAsync();
            await Assertions.Expect(linkDialog).ToBeHiddenAsync();
            await page.GetByText("Pendiente de activación", new() { Exact = true }).WaitForAsync();
            await page.GetByRole(AriaRole.Cell, new() { Name = "13,25 EUR/h" }).WaitForAsync();
            await page.GetByRole(AriaRole.Link, new() { Name = "Cambiar de academia" }).ClickAsync();
            await page.SetViewportSizeAsync(390, 844);
            await page.GetByRole(AriaRole.Link, new() { Name = "sur" }).ClickAsync();
            await page.GetByRole(AriaRole.Heading, new() { Name = "Academia Sur" }).WaitForAsync();
            Assert.Equal(0, await page.GetByRole(AriaRole.Heading, new() { Name = "Resumen de la academia" }).CountAsync());
            Assert.True(await page.GetByRole(AriaRole.Navigation, new() { Name = "Accesos del profesor" }).IsVisibleAsync());
            await page.GetByRole(AriaRole.Button, new() { Name = "Abrir menú" }).ClickAsync();
            Assert.Equal(0, await page.GetByRole(AriaRole.Link, new() { Name = "Cuotas y cobros" }).CountAsync());
            Assert.Equal(0, await page.GetByRole(AriaRole.Link, new() { Name = "Estadísticas" }).CountAsync());
            Assert.Equal(0, await page.GetByRole(AriaRole.Link, new() { Name = "Cierre mensual" }).CountAsync());
            await page.Keyboard.PressAsync("Escape");
            Assert.Equal(0, await page.GetByRole(AriaRole.Button, new() { Name = "Guardar nombre" }).CountAsync());
            await page.GetByRole(AriaRole.Link, new() { Name = "Cambiar de academia" }).ClickAsync();
            await page.GetByRole(AriaRole.Link, new() { Name = "norte" }).ClickAsync();
            await page.GotoAsync($"{url}/academy/{north.Id}/settings");
            await page.GetByRole(AriaRole.Button, new() { Name = "Guardar nombre" }).WaitForAsync();
            membership.IsActive = false;
            await db.SaveChangesAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Guardar nombre" }).ClickAsync();
            await page.GetByText("Acceso denegado.", new() { Exact = false }).WaitForAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Salir" }).ClickAsync();
            await page.GetByRole(AriaRole.Heading, new() { Name = "Acceso a la academia" }).WaitForAsync();

            membership.IsActive = true;
            await db.SaveChangesAsync();
            await SignInOwnerAsync(page, ownerKey);
            await page.GetByRole(AriaRole.Link, new() { Name = "norte" }).ClickAsync();
            await page.GotoAsync($"{url}/academy/{north.Id}/settings");
            var saveName = page.GetByRole(AriaRole.Button, new() { Name = "Guardar nombre" });
            await saveName.WaitForAsync();
            var invalidLogout = await page.APIRequest.PostAsync(url + "/account/logout");
            Assert.Equal(400, invalidLogout.Status);

            var academyUrl = url + $"/academy/{north.Id}/settings";
            var sameSession = await page.Context.NewPageAsync();
            await using var separateBrowser = await browser.NewContextAsync();
            var separateSession = await separateBrowser.NewPageAsync();
            await separateSession.GotoAsync(url);
            await SignInOwnerAsync(separateSession, ownerKey);
            await separateSession.GetByRole(AriaRole.Link, new() { Name = "norte" }).ClickAsync();
            await separateSession.GotoAsync(academyUrl);
            await separateSession.GetByRole(AriaRole.Button, new() { Name = "Guardar nombre" }).WaitForAsync();

            await sameSession.GotoAsync(academyUrl);
            var browserTitle = sameSession.GetByLabel("Nombre de la academia");
            await browserTitle.FillAsync("Nombre desde sesión cerrada");
            await browserTitle.BlurAsync();
            var activeBefore = await db.AccountSignIns.CountAsync(s => s.UserId == membership.UserId);
            await page.GetByRole(AriaRole.Button, new() { Name = "Salir" }).ClickAsync();
            await WaitForLogin(page);
            Assert.Equal(activeBefore - 1, await db.AccountSignIns.CountAsync(s => s.UserId == membership.UserId));
            await TrySaveFromRevokedPage(sameSession);
            await WaitForLogin(sameSession);
            await using var verify = AcademyStore.ForTenant(db, north.Id);
            Assert.Equal("Centro Norte", await verify.Profiles.Select(p => p.Name).SingleAsync());

            var independentTitle = separateSession.GetByLabel("Nombre de la academia");
            await independentTitle.FillAsync("Centro Norte desde otra sesión");
            await separateSession.GetByRole(AriaRole.Button, new() { Name = "Guardar nombre" }).ClickAsync();
            await separateSession.GetByText("Nombre guardado.", new() { Exact = true }).WaitForAsync();

            await independentTitle.FillAsync("Nombre desde sesión revocada");
            await independentTitle.BlurAsync();
            // The account recovery flow changes this same Identity stamp.
            await db.Users.Where(u => u.Id == membership.UserId).ExecuteUpdateAsync(setters =>
                setters.SetProperty(u => u.SecurityStamp, Guid.NewGuid().ToString("N")));
            await TrySaveFromRevokedPage(separateSession);
            await WaitForLogin(separateSession);
            Assert.Equal("Centro Norte desde otra sesión", await verify.Profiles.Select(p => p.Name).SingleAsync());
            await separateSession.GotoAsync(academyUrl);
            await WaitForLogin(separateSession);

            await SignInOwnerAsync(separateSession, ownerKey);
            await separateSession.GotoAsync(academyUrl);
            await separateSession.GetByRole(AriaRole.Button, new() { Name = "Guardar nombre" }).WaitForAsync();
            Assert.Equal(1, await ResetMfaAsync("sur"));
            Assert.Equal(1, await ResetMfaAsync("norte", "CANCELAR"));
            Assert.Empty(await db.OwnerMfaResets.ToListAsync());

            Assert.Equal(0, await ResetMfaAsync("norte"));
            var audit = await db.OwnerMfaResets.SingleAsync();
            Assert.Equal(north.Id, audit.AcademyId);
            Assert.Equal(membership.UserId, audit.UserId);
            Assert.Equal("CASE-TEST-1", audit.VerificationReference);
            Assert.Equal("Pérdida del autenticador", audit.Reason);
            Assert.False(string.IsNullOrWhiteSpace(audit.Operator));
            Assert.False(await db.AccountSignIns.AnyAsync(s => s.UserId == membership.UserId));
            await TrySaveFromRevokedPage(separateSession);
            await WaitForLogin(separateSession);

            await SubmitOwnerPassword(separateSession);
            await separateSession.GetByRole(AriaRole.Heading, new() { Name = "Configurar autenticador" }).WaitForAsync();
            await separateSession.GotoAsync(academyUrl);
            Assert.EndsWith("/account/security", separateSession.Url);
            var (freshKey, _) = await EnrollOwnerAsync(separateSession);
            Assert.False(freshKey == ownerKey);
            await separateSession.GotoAsync(url + "/login");
            await SubmitOwnerPassword(separateSession);
            await separateSession.GetByLabel("Código de verificación").FillAsync(oldRecoveryCode);
            await separateSession.GetByLabel("Usar un código de recuperación").CheckAsync();
            await separateSession.GetByRole(AriaRole.Button, new() { Name = "Verificar acceso" }).ClickAsync();
            await separateSession.GetByRole(AriaRole.Alert).WaitForAsync();
            await separateSession.GetByLabel("Código de verificación").FillAsync(AuthenticatorCode(freshKey));
            await separateSession.GetByLabel("Usar un código de recuperación").UncheckAsync();
            await separateSession.GetByRole(AriaRole.Button, new() { Name = "Verificar acceso" }).ClickAsync();
            await separateSession.GetByRole(AriaRole.Link, new() { Name = "norte" }).WaitForAsync();

            requireMfa = false;
            scheduledAcademy = null;
            using (var localServer = Start("--urls", "http://127.0.0.1:0"))
            {
                Task<string>? localDrain = null;
                try
                {
                    using var localTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
                    string? localUrl = null;
                    const string marker = "Now listening on: ";
                    while (await localServer.StandardOutput.ReadLineAsync(localTimeout.Token) is string line)
                    {
                        var index = line.IndexOf(marker, StringComparison.Ordinal);
                        if (index >= 0) { localUrl = line[(index + marker.Length)..].Trim(); break; }
                    }
                    Assert.NotNull(localUrl);
                    localDrain = localServer.StandardOutput.ReadToEndAsync();
                    await using var localBrowser = await browser.NewContextAsync();
                    var localPage = await localBrowser.NewPageAsync();
                    await localPage.GotoAsync(localUrl + "/login");
                    await SubmitOwnerPassword(localPage);
                    await localPage.GetByRole(AriaRole.Link, new() { Name = "norte" }).ClickAsync();
                    await localPage.GetByRole(AriaRole.Heading, new() { Name = "Devengo y deuda · EUR" }).WaitForAsync();
                    var fixtureStart = DateOnly.FromDateTime(DateTime.UtcNow).AddMonths(7);
                    DateOnly cancellationDate;
                    await using (var data = AcademyStore.ForTenant(db, north.Id))
                    {
                        var fixtureEnd = fixtureStart.AddDays(30);
                        var occupiedDates = (await data.Set<ClassSession>()
                            .Where(x => x.OriginDate >= fixtureStart && x.OriginDate < fixtureEnd)
                            .Select(x => x.OriginDate).ToListAsync()).ToHashSet();
                        cancellationDate = Enumerable.Range(0, 30).Select(fixtureStart.AddDays)
                            .First(date => !occupiedDates.Contains(date));
                        var template = await data.Set<ClassSession>().FirstAsync();
                        var starts = DateTime.SpecifyKind(cancellationDate.ToDateTime(new TimeOnly(12, 0)), DateTimeKind.Utc);
                        data.Add(new ClassSession
                        {
                            AcademyId = north.Id, ClassGroupId = template.ClassGroupId, ClassScheduleId = template.ClassScheduleId,
                            TeachingServiceId = template.TeachingServiceId, TeacherId = template.TeacherId, OriginDate = cancellationDate,
                            StartsAt = starts, EndsAt = starts.AddHours(1), Capacity = 6, IsBillable = true, IsTeacherPayable = true
                        });
                        var month = new DateOnly(cancellationDate.Year, cancellationDate.Month, 1);
                        if (!await data.Set<AgendaReconciliation>().AnyAsync(x => x.Month == month))
                            data.Add(new AgendaReconciliation { AcademyId = north.Id, Month = month, Revision = Guid.NewGuid() });
                        await data.SaveChangesAsync();
                    }
                    await localPage.SetViewportSizeAsync(390, 844);
                    await localPage.GotoAsync($"{localUrl}/academy/{north.Id}/agenda?date={cancellationDate:yyyy-MM-dd}");
                    var pendingMonth = localPage.Locator(".agenda-update-list > li").Filter(new()
                    {
                        HasText = cancellationDate.ToString("MMMM yyyy", System.Globalization.CultureInfo.GetCultureInfo("es-ES"))
                    });
                    await pendingMonth.GetByRole(AriaRole.Link, new() { Name = "Revisar actualización" }).ClickAsync();
                    await localPage.GetByRole(AriaRole.Heading, new() { Name = "Vista previa de la actualización" }).WaitForAsync();
                    await Assertions.Expect(localPage.Locator(".agenda-update-list")).ToHaveCountAsync(0);
                    await localPage.GetByRole(AriaRole.Link, new() { Name = "Cancelar", Exact = true }).ClickAsync();
                    await Assertions.Expect(localPage.GetByLabel("Fecha de la agenda")).ToHaveValueAsync(cancellationDate.ToString("yyyy-MM-dd"));
                    await localPage.GetByRole(AriaRole.Button, new() { Name = "Ver clase", Exact = true }).ClickAsync();
                    var cancellationDialog = localPage.GetByRole(AriaRole.Dialog);
                    await cancellationDialog.GetByRole(AriaRole.Link, new() { Name = "Consultar alumnos y avisos previos" }).WaitForAsync();
                    await Assertions.Expect(localPage.GetByRole(AriaRole.Link, new() { Name = "Ver asistencia", Exact = true })).ToHaveCountAsync(0);
                    await cancellationDialog.GetByRole(AriaRole.Button, new() { Name = "Cancelar clase", Exact = true }).ClickAsync();
                    await cancellationDialog.GetByText("Se cancela esta clase y se conserva su historial.", new() { Exact = false }).WaitForAsync();
                    await cancellationDialog.GetByRole(AriaRole.Button, new() { Name = "Volver al detalle" }).ClickAsync();
                    await Assertions.Expect(cancellationDialog.GetByText("Se cancela esta clase y se conserva su historial.", new() { Exact = false })).ToHaveCountAsync(0);
                    await cancellationDialog.GetByRole(AriaRole.Button, new() { Name = "Cancelar clase", Exact = true }).ClickAsync();
                    var confirmCancellation = cancellationDialog.GetByRole(AriaRole.Button, new() { Name = "Confirmar cancelación" });
                    await confirmCancellation.ClickAsync();
                    await cancellationDialog.GetByText("Escribe el motivo de la cancelación.").WaitForAsync();
                    await Assertions.Expect(cancellationDialog.GetByRole(AriaRole.Radio, new() { Name = "Decidir más adelante" })).ToBeCheckedAsync();
                    await cancellationDialog.GetByRole(AriaRole.Radio, new() { Name = "No, excluirla de su liquidación" }).CheckAsync();
                    await cancellationDialog.GetByText("La clase no se incluirá entre las horas remunerables.").WaitForAsync();
                    await cancellationDialog.GetByRole(AriaRole.Radio, new() { Name = "Sí, remunerar la clase" }).CheckAsync();
                    await cancellationDialog.GetByText("La clase seguirá incluida en las horas remunerables.").WaitForAsync();
                    await cancellationDialog.GetByRole(AriaRole.Radio, new() { Name = "Decidir más adelante" }).CheckAsync();
                    await cancellationDialog.GetByLabel("Motivo de cancelación").FillAsync("Cancelación puntual de prueba");
                    foreach (var width in new[] { 390, 768, 1024, 1440 })
                    {
                        await localPage.SetViewportSizeAsync(width, 844);
                        Assert.True(await localPage.EvaluateAsync<bool>("document.documentElement.scrollWidth <= innerWidth + 1"));
                    }
                    await confirmCancellation.ClickAsync();
                    await cancellationDialog.WaitForAsync(new() { State = WaitForSelectorState.Hidden });
                    await localPage.GetByText("Clase cancelada.", new() { Exact = true }).WaitForAsync();
                    await Assertions.Expect(localPage.GetByLabel("Fecha de la agenda")).ToHaveValueAsync($"{cancellationDate:yyyy-MM-dd}");
                    await localPage.GetByRole(AriaRole.Button, new() { Name = "Ver clase", Exact = true }).ClickAsync();
                    await cancellationDialog.GetByText("Cancelación puntual de prueba", new() { Exact = false }).WaitForAsync();
                    await Assertions.Expect(cancellationDialog.GetByRole(AriaRole.Button, new() { Name = "Cancelar clase", Exact = true }))
                        .ToHaveCountAsync(0);
                    await cancellationDialog.GetByRole(AriaRole.Button, new() { Name = "Cerrar", Exact = true }).ClickAsync();
                    await localPage.GotoAsync(localUrl + "/account/security");
                    await localPage.GetByRole(AriaRole.Link, new() { Name = "norte" }).WaitForAsync();
                    await localPage.GetByRole(AriaRole.Button, new() { Name = "Salir" }).ClickAsync();
                    await localPage.GetByLabel("Usuario o correo electrónico").FillAsync("other@example.invalid");
                    await localPage.GetByLabel("Contraseña", new() { Exact = true }).FillAsync(password);
                    await localPage.GetByRole(AriaRole.Button, new() { Name = "Entrar" }).ClickAsync();
                    await localPage.GetByRole(AriaRole.Link, new() { Name = "sur" }).ClickAsync();
                    await localPage.GetByRole(AriaRole.Heading, new() { Name = "Academia Sur" }).WaitForAsync();
                }
                finally
                {
                    if (!localServer.HasExited) localServer.Kill(entireProcessTree: true);
                    await localServer.WaitForExitAsync();
                    if (localDrain is not null) await localDrain;
                }
            }

            async Task<int> ResetMfaAsync(string academy, string confirmation = "VERIFICADO Y RESTABLECER")
            {
                using var process = Start("reset-owner-mfa", academy, email);
                if (academy == "norte")
                    await process.StandardInput.WriteAsync($"CASE-TEST-1\nPérdida del autenticador\n{confirmation}\n");
                process.StandardInput.Close();
                await process.StandardOutput.ReadToEndAsync();
                await process.WaitForExitAsync();
                return process.ExitCode;
            }

            async Task SubmitOwnerPassword(IPage tab)
            {
                await tab.GetByLabel("Usuario o correo electrónico").FillAsync(email);
                await tab.GetByLabel("Contraseña", new() { Exact = true }).FillAsync(password);
                await tab.GetByRole(AriaRole.Button, new() { Name = "Entrar" }).ClickAsync();
            }

            async Task SignInOwnerAsync(IPage tab, string key)
            {
                await SubmitOwnerPassword(tab);
                await tab.GetByLabel("Código de verificación").FillAsync(AuthenticatorCode(key));
                await tab.GetByRole(AriaRole.Button, new() { Name = "Verificar acceso" }).ClickAsync();
            }

            async Task<(string Key, string RecoveryCode)> EnrollOwnerAsync(IPage tab)
            {
                await tab.GetByLabel("Confirma tu contraseña").FillAsync(password);
                await tab.GetByRole(AriaRole.Button, new() { Name = "Preparar autenticador" }).ClickAsync();
                var key = await tab.GetByLabel("Clave del autenticador").InnerTextAsync();
                await tab.GetByLabel("Código de alta").FillAsync(AuthenticatorCode(key));
                await tab.GetByRole(AriaRole.Button, new() { Name = "Activar verificación en dos pasos" }).ClickAsync();
                var codes = tab.GetByRole(AriaRole.List, new() { Name = "Códigos de recuperación" }).GetByRole(AriaRole.Listitem);
                await Assertions.Expect(codes).ToHaveCountAsync(10);
                return (key, await codes.First.InnerTextAsync());
            }

            static Task WaitForLogin(IPage tab) =>
                tab.GetByRole(AriaRole.Heading, new() { Name = "Acceso a la academia" }).WaitForAsync();

            static async Task TrySaveFromRevokedPage(IPage tab)
            {
                try
                {
                    await tab.EvaluateAsync("""
                        () => Array.from(document.querySelectorAll('button'))
                            .find(button => button.textContent.trim() === 'Guardar nombre')?.click()
                        """);
                }
                catch (PlaywrightException ex) when (ex.Message.Contains("Execution context was destroyed", StringComparison.Ordinal))
                {
                    await WaitForLogin(tab);
                }
            }
        }
        finally
        {
            if (!server.HasExited) server.Kill(entireProcessTree: true);
            await server.WaitForExitAsync();
        }
    }

    private static async Task VerifyStudentDirectoryAsync(IPage page, DirectoryDb db, Guid academy)
    {
        await using var data = AcademyStore.ForTenant(db, academy);
        var demo = Enumerable.Range(1, 21).Select(index => new Academy.Domain.Students.Student(academy,
            index == 1 ? "Álvaro" : "Estudiante", $"Sintético {index:00}", new DateOnly(2026, 9, 1))).ToArray();
        data.AddRange(demo);
        await data.SaveChangesAsync();

        await page.ReloadAsync();
        await page.GetByText("1–10 de 23 resultados", new() { Exact = true }).WaitForAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Siguiente", Exact = true }).ClickAsync();
        await page.GetByText("11–20 de 23 resultados", new() { Exact = true }).WaitForAsync();
        await page.GetByRole(AriaRole.Link, new() { Name = "Ver ficha de Estudiante Sintético 11" }).ClickAsync();
        await page.GetByRole(AriaRole.Heading, new() { Name = "Estudiante Sintético 11", Exact = true }).WaitForAsync();
        await page.GetByRole(AriaRole.Link, new() { Name = "Volver a alumnos" }).ClickAsync();
        await page.GetByText("11–20 de 23 resultados", new() { Exact = true }).WaitForAsync();
        var search = page.GetByRole(AriaRole.Searchbox, new() { Name = "Buscar por nombre o apellidos" });
        await search.FillAsync("ALVARO SINTETICO");
        await page.GetByRole(AriaRole.Link, new() { Name = "Ver ficha de Álvaro Sintético 01" }).WaitForAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Limpiar búsqueda" }).ClickAsync();
        await page.GetByText("1–10 de 23 resultados", new() { Exact = true }).WaitForAsync();
        var size = page.GetByLabel("Filas por página");
        await size.SelectOptionAsync("20");
        await page.GetByText("1–20 de 23 resultados", new() { Exact = true }).WaitForAsync();
        await size.SelectOptionAsync("50");
        await page.GetByText("1–23 de 23 resultados", new() { Exact = true }).WaitForAsync();

        data.RemoveRange(demo);
        await data.SaveChangesAsync();
        await page.ReloadAsync();
        await page.GetByText("1–2 de 2 resultados", new() { Exact = true }).WaitForAsync();
    }


    private static async Task VerifyBillingRedesignAsync(IPage page, DirectoryDb directory, Guid academy, string owner, string url)
    {
        var root = $"{url}/academy/{academy}";
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeBySystemTimeZoneId(DateTime.UtcNow, "Europe/Madrid"));
        var current = new DateOnly(today.Year, today.Month, 1);
        var sourcePeriod = current.AddMonths(4);
        var targetPeriod = sourcePeriod.AddMonths(1);
        var volumePeriod = targetPeriod.AddMonths(1);
        var preparationPeriod = volumePeriod.AddMonths(1);
        await using var db = AcademyStore.ForTenant(directory, academy);
        var template = await db.Set<ChargeLine>().FirstAsync(l => l.Amount > 0);
        var studentId = await db.Set<MonthlyCharge>().Where(c => c.Id == template.MonthlyChargeId).Select(c => c.StudentId).SingleAsync();
        var originalSession = await db.Set<ClassSession>().SingleAsync(s => s.Id == template.ClassSessionId);
        var starts = DateTime.SpecifyKind(sourcePeriod.ToDateTime(new TimeOnly(12, 0)), DateTimeKind.Utc);
        var session = new ClassSession
        {
            AcademyId = academy, ClassScheduleId = originalSession.ClassScheduleId, ClassGroupId = originalSession.ClassGroupId,
            TeachingServiceId = originalSession.TeachingServiceId, TeacherId = originalSession.TeacherId,
            OriginDate = sourcePeriod, StartsAt = starts, EndsAt = starts.AddHours(1), Capacity = 6, Status = ClassSessionStatus.Cancelled
        };
        var source = Charge(studentId, sourcePeriod);
        var target = Charge(studentId, targetPeriod);
        var line = new ChargeLine
        {
            AcademyId = academy, MonthlyChargeId = source.Id, ClassGroupId = template.ClassGroupId,
            TeachingServiceId = template.TeachingServiceId, EnrollmentId = template.EnrollmentId, ClassSessionId = session.Id,
            SessionDate = sourcePeriod, BillableMinutes = 60, Amount = 12m, HourlyRate = 12m, Description = "Clase sintética cancelada"
        };
        var cancelled = new ClassCancellationEvent
        {
            Id = Guid.NewGuid(), AcademyId = academy, SessionId = session.Id, GroupId = session.ClassGroupId,
            Date = today, CreatedAt = DateTimeOffset.UtcNow, CreatedBy = owner, Reason = "Cancelación sintética"
        };
        var originalPayment = new Payment { AcademyId = academy, StudentId = studentId, OperationId = Guid.NewGuid(),
            PaymentDate = today, Amount = 12m, RecordedBy = owner };
        db.AddRange(session, source, target, line, cancelled, originalPayment);
        db.Add(new PaymentAllocation { AcademyId = academy, StudentId = studentId, PaymentId = originalPayment.Id,
            MonthlyChargeId = source.Id, Amount = 12m });
        db.Add(new CancellationCorrection { AcademyId = academy, CancellationId = cancelled.Id, LineId = line.Id,
            SourceChargeId = source.Id, StudentId = studentId, Amount = 12m, Kind = CancellationCorrectionKind.Review });
        AddAmount(target, 80m);
        var preparationSessions = new[] { MakePreparationSession(preparationPeriod), MakePreparationSession(preparationPeriod.AddDays(1)) };
        db.AddRange(preparationSessions);
        Guid readyExample = default;
        foreach (var index in Enumerable.Range(1, 80))
        {
            var student = new Student(academy, index <= 3 ? "Ágata" : "Estudiante", $"Paginación {index:D2}", today);
            var charge = Charge(student.Id, volumePeriod);
            if (index == 1)
            {
                charge.IssueDate = today.AddDays(-2);
                charge.DueDate = today.AddDays(-1);
                var lastCharge = Charge(student.Id, volumePeriod.AddMonths(11));
                db.Add(lastCharge);
                AddAmount(lastCharge, 30m);
            }
            if (index == 2) charge.DueDate = today;
            db.AddRange(student, charge);
            AddAmount(charge, index);
            if (index == 4)
            {
                var paid = new Payment { AcademyId = academy, StudentId = student.Id, OperationId = Guid.NewGuid(),
                    PaymentDate = today, Amount = index, RecordedBy = owner };
                db.AddRange(paid, new PaymentAllocation { AcademyId = academy, StudentId = student.Id,
                    PaymentId = paid.Id, MonthlyChargeId = charge.Id, Amount = index });
            }
            var planned = preparationSessions[index <= 10 ? 0 : 1];
            var enrollment = new Enrollment
            {
                AcademyId = academy, StudentId = student.Id, ClassGroupId = planned.ClassGroupId,
                StartDate = planned.OriginDate, EndDate = planned.OriginDate.AddDays(1)
            };
            var draft = new MonthlyCharge { AcademyId = academy, StudentId = student.Id,
                Year = preparationPeriod.Year, Month = preparationPeriod.Month, Status = MonthlyChargeStatus.Draft };
            if (index == 1) readyExample = draft.Id;
            db.AddRange(enrollment, draft, new SessionParticipant
            {
                AcademyId = academy, ClassGroupId = planned.ClassGroupId, ClassSessionId = planned.Id,
                StudentId = student.Id, EnrollmentId = enrollment.Id, IsActive = index != 80
            }, new ChargeLine
            {
                AcademyId = academy, MonthlyChargeId = draft.Id, ClassGroupId = planned.ClassGroupId,
                TeachingServiceId = planned.TeachingServiceId, EnrollmentId = enrollment.Id, ClassSessionId = planned.Id,
                SessionDate = planned.OriginDate, Amount = index == 1 ? 15.25m : 12m, BillableMinutes = 60, HourlyRate = index == 1 ? 15.25m : 12m, Description = "Borrador sintético"
            });
        }
        await db.SaveChangesAsync();

        await page.GotoAsync($"{root}/billing/preview?month={volumePeriod:yyyy-MM-dd}");
        await page.GetByRole(AriaRole.Button, new() { Name = "Cobros del mes (80)", Exact = true }).WaitForAsync();
        await page.GotoAsync($"{root}/billing/preview?month=9999-12");
        await page.GetByText("Indica una fecha de mes válida.", new() { Exact = true }).WaitForAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Link, new() { Name = "Cobrar", Exact = true })).ToHaveCountAsync(0);
        await page.GotoAsync($"{root}/billing/preview?month={volumePeriod:yyyy-MM-dd}");
        var table = page.GetByRole(AriaRole.Table, new() { Name = "Cuotas emitidas", Exact = true });
        await Assertions.Expect(table.Locator("tbody tr")).ToHaveCountAsync(10);
        await Assertions.Expect(table.GetByText("Saldada", new() { Exact = true })).ToHaveCountAsync(1);
        await CaptureBillingSectionAsync(page, "cobros-variados");
        await AssertFinanceFiltersAlignedAsync(page);
        var firstSummary = table.Locator("tbody button.billing-detail-link").First;
        await firstSummary.FocusAsync();
        await firstSummary.PressAsync("Enter");
        var issuedDetail = page.GetByRole(AriaRole.Dialog);
        await Assertions.Expect(issuedDetail.GetByRole(AriaRole.Table, new() { Name = "Líneas de cuota emitida" })).ToBeVisibleAsync();
        await Assertions.Expect(page.Locator("tr.records-expanded-row")).ToHaveCountAsync(0);
        await issuedDetail.GetByRole(AriaRole.Button, new() { Name = "Cerrar", Exact = true }).ClickAsync();
        await Assertions.Expect(issuedDetail).ToBeHiddenAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Siguiente", Exact = true }).ClickAsync();
        await Assertions.Expect(table.Locator("tbody tr")).ToHaveCountAsync(10);
        await Assertions.Expect(table.Locator("tr.records-expanded-row")).ToHaveCountAsync(0);
        await page.GetByRole(AriaRole.Searchbox, new() { Name = "Buscar cuota por alumno" }).FillAsync("agata");
        await Assertions.Expect(table.Locator("tbody tr")).ToHaveCountAsync(3);
        await page.EvaluateAsync("document.body.style.zoom = '1.25'");
        Assert.True(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth <= innerWidth + 1"));
        await page.EvaluateAsync("document.body.style.zoom = ''");
        var noDrafts = page.GetByRole(AriaRole.Button, new() { Name = "Preparar cuotas (0)", Exact = true });
        await noDrafts.ClickAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Table, new() { Name = "Preparación por alumno" })
            .GetByText("Emitida", new() { Exact = true })).ToHaveCountAsync(10);

        await page.GotoAsync($"{root}/billing/preview?month={preparationPeriod:yyyy-MM-dd}");
        await Assertions.Expect(page.GetByRole(AriaRole.Button, new() { Name = "Preparar cuotas (80)", Exact = true }))
            .ToHaveAttributeAsync("aria-pressed", "true");
        var calculation = page.GetByRole(AriaRole.Table, new() { Name = "Preparación por alumno" });
        await Assertions.Expect(calculation.Locator(":scope > tbody > tr").First.Locator(":scope > td.amount"))
            .ToHaveTextAsync(new[] { "15,25 €", "15,25 €" });
        var firstPreparation = calculation.Locator("tbody button.billing-detail-link").First;
        await firstPreparation.ClickAsync();
        var preparationDetail = page.GetByRole(AriaRole.Dialog);
        await Assertions.Expect(preparationDetail.GetByText("Borrador desactualizado", new() { Exact = true })).ToBeVisibleAsync();
        await Assertions.Expect(page.Locator("tr.records-expanded-row")).ToHaveCountAsync(0);
        await preparationDetail.GetByRole(AriaRole.Button, new() { Name = "Cerrar", Exact = true }).ClickAsync();
        await Assertions.Expect(preparationDetail).ToBeHiddenAsync();
        await Assertions.Expect(calculation.Locator(":scope > tbody > tr").First.Locator(":scope > td.amount"))
            .ToHaveTextAsync(new[] { "15,25 €", "15,25 €" });
        await Assertions.Expect(calculation.GetByText("Desactualizada", new() { Exact = true })).ToHaveCountAsync(10);
        await Assertions.Expect(page.GetByRole(AriaRole.Button, new() { NameRegex = new System.Text.RegularExpressions.Regex(@"^Emitir \d+ cuota(s)? lista(s)?$") })).ToHaveCountAsync(0);
        await Assertions.Expect(calculation.Locator(":scope > tbody > tr")).ToHaveCountAsync(10);
        await page.GetByRole(AriaRole.Button, new() { Name = "Ver 80 por revisar", Exact = true }).ClickAsync();
        await Assertions.Expect(page.GetByLabel("Estado de la cuota")).ToHaveValueAsync("review");
        await page.GetByLabel("Estado de la cuota").SelectOptionAsync("");
        var calculationPanel = page.Locator(".records-panel").Filter(new() { Has = calculation });
        await calculationPanel.GetByRole(AriaRole.Button, new() { Name = "Siguiente", Exact = true }).ClickAsync();
        await Assertions.Expect(calculation.Locator("tr.records-expanded-row")).ToHaveCountAsync(0);
        var nextStudent = calculation.GetByRole(AriaRole.Button, new() { Name = "Estudiante Paginación 11", Exact = true });
        await nextStudent.ClickAsync();
        await preparationDetail.GetByText($"{preparationPeriod.AddDays(1):dd/MM/yyyy}", new() { Exact = true }).WaitForAsync();
        await preparationDetail.GetByRole(AriaRole.Button, new() { Name = "Cerrar", Exact = true }).ClickAsync();
        await Assertions.Expect(preparationDetail).ToBeHiddenAsync();
        await page.GetByRole(AriaRole.Searchbox, new() { Name = "Buscar por alumno" }).FillAsync("agata");
        await Assertions.Expect(calculation.Locator(":scope > tbody > tr")).ToHaveCountAsync(3);
        await page.GetByRole(AriaRole.Searchbox, new() { Name = "Buscar por alumno" }).FillAsync("Paginación 80");
        var draftOnly = calculation.Locator(":scope > tbody > tr");
        await Assertions.Expect(draftOnly).ToHaveCountAsync(1);
        await Assertions.Expect(draftOnly.GetByText("Desactualizada", new() { Exact = true })).ToBeVisibleAsync();

        var savedLine = await db.Set<ChargeLine>().SingleAsync(x => x.MonthlyChargeId == readyExample);
        var groupName = await db.Set<ClassGroup>().Where(x => x.Id == savedLine.ClassGroupId).Select(x => x.Name).SingleAsync();
        var serviceName = await db.Set<TeachingService>().Where(x => x.Id == savedLine.TeachingServiceId).Select(x => x.Name).SingleAsync();
        savedLine.Description = $"{groupName} · {serviceName}";
        await db.SaveChangesAsync();
        await page.ReloadAsync();
        var issueReady = page.GetByRole(AriaRole.Button, new() { Name = "Emitir 1 cuota lista", Exact = true });
        await Assertions.Expect(issueReady).ToBeVisibleAsync();
        var nextPreparationPage = calculationPanel.GetByRole(AriaRole.Button, new() { Name = "Siguiente", Exact = true });
        for (var pageNumber = 2; pageNumber <= 8; pageNumber++)
        {
            await nextPreparationPage.ClickAsync();
            await Assertions.Expect(calculationPanel.GetByText($"{(pageNumber - 1) * 10 + 1}–{pageNumber * 10} de 80 resultados", new() { Exact = true })).ToBeVisibleAsync();
        }
        await Assertions.Expect(calculation.GetByText("Lista", new() { Exact = true })).ToHaveCountAsync(1);
        await Assertions.Expect(calculation.GetByText("Desactualizada", new() { Exact = true })).ToHaveCountAsync(9);
        await CaptureBillingSectionAsync(page, "preparacion");
        await AssertFinanceFiltersAlignedAsync(page);
        await page.GetByLabel("Estado de la cuota").SelectOptionAsync("Lista");
        await Assertions.Expect(calculation.Locator(":scope > tbody > tr")).ToHaveCountAsync(1);
        await page.GetByLabel("Estado de la cuota").SelectOptionAsync("Desactualizada");
        await Assertions.Expect(calculation.GetByText("Lista", new() { Exact = true })).ToHaveCountAsync(0);
        await issueReady.ClickAsync();
        var issueConfirmation = page.GetByRole(AriaRole.Dialog);
        await issueConfirmation.GetByLabel("Vencimiento común").FillAsync(today.AddDays(10).ToString("yyyy-MM-dd"));
        await issueConfirmation.GetByRole(AriaRole.Button, new() { Name = "Revisar emisión", Exact = true }).ClickAsync();
        await Assertions.Expect(issueConfirmation.GetByText("Cuotas a emitir", new() { Exact = true }).Locator("..").GetByText("1", new() { Exact = true })).ToBeVisibleAsync();
        await db.Set<MonthlyCharge>().Where(x => x.Id == readyExample)
            .ExecuteUpdateAsync(setters => setters.SetProperty(x => x.RequiresReview, true));
        await issueConfirmation.GetByRole(AriaRole.Button, new() { Name = "Confirmar emisión", Exact = true }).ClickAsync();
        await page.GetByText("Cuotas emitidas: 0. Borradores que requieren revisión: 1.", new() { Exact = true }).WaitForAsync();

        await page.GotoAsync($"{root}/closing");
        await page.GetByLabel("Mes a consultar (año)", new() { Exact = true }).SelectOptionAsync(current.Year.ToString());
        await page.GetByLabel("Mes a consultar (mes)", new() { Exact = true }).SelectOptionAsync(current.Month.ToString());
        await page.GetByRole(AriaRole.Button, new() { Name = "Consultar periodo" }).ClickAsync();
        await page.GetByRole(AriaRole.Link, new() { Name = "Cancelaciones pendientes de revisión económica" }).ClickAsync();
        var creditsTab = page.GetByRole(AriaRole.Button, new() { Name = "Compensaciones", Exact = false });
        await Assertions.Expect(creditsTab).ToHaveAttributeAsync("aria-pressed", "true");
        await page.GetByRole(AriaRole.Button, new() { Name = "Ver detalle", Exact = true }).ClickAsync();
        var dialog = page.GetByRole(AriaRole.Dialog);
        await dialog.GetByLabel("Ajuste anterior").SelectOptionAsync("none");
        await dialog.GetByLabel("Motivo de la revisión").FillAsync("Validación sintética");
        await dialog.GetByRole(AriaRole.Button, new() { Name = "Confirmar revisión económica" }).ClickAsync();
        await Assertions.Expect(dialog).ToBeHiddenAsync();

        await page.GotoAsync($"{root}/billing/preview?month={targetPeriod:yyyy-MM-dd}");
        await creditsTab.ClickAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Ver detalle", Exact = true }).ClickAsync();
        await dialog.GetByLabel("Cuota de destino").SelectOptionAsync(target.Id.ToString());
        await dialog.GetByRole(AriaRole.Button, new() { Name = "Confirmar aplicación íntegra" }).ClickAsync();
        await Assertions.Expect(dialog).ToBeHiddenAsync();
        await CaptureBillingSectionAsync(page, "compensaciones");
        await page.GetByRole(AriaRole.Button, new() { Name = "Cobros del mes", Exact = false }).ClickAsync();
        await CheckMetric("Pendiente", "68,00 €");
        await CheckMetric("Compensado", "12,00 €");
        await CheckMetric("Cobrado para las cuotas del mes", "0,00 €");
        await page.GetByLabel("Estado de cobro").SelectOptionAsync("done");
        await CheckMetric("Pendiente", "68,00 €");
        await page.GetByLabel("Estado de cobro").SelectOptionAsync("all");
        await CaptureBillingSectionAsync(page, "cobros");

        await page.GotoAsync($"{root}/billing/annual?start={targetPeriod:yyyy-MM-dd}");
        await page.GetByRole(AriaRole.Searchbox, new() { Name = "Buscar alumno" }).FillAsync("Luis Prueba");
        await Assertions.Expect(page.GetByRole(AriaRole.Link, new() { NameRegex = new(@"Luis Prueba, .*: Pendiente · 68,00 €") })).ToBeVisibleAsync();
        await CheckMetric("Compensado", "12,00 €");
        await CaptureBillingSectionAsync(page, "anual-compensacion-parcial");
        await page.GotoAsync($"{root}/billing/preview?month={targetPeriod:yyyy-MM-dd}");

        await creditsTab.ClickAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Ver detalle", Exact = true }).ClickAsync();
        await dialog.GetByRole(AriaRole.Button, new() { Name = "Anular aplicación errónea" }).ClickAsync();
        await dialog.GetByLabel("Motivo de la anulación").FillAsync("Corrección sintética");
        await dialog.GetByRole(AriaRole.Button, new() { Name = "Confirmar anulación de la aplicación" }).ClickAsync();
        await Assertions.Expect(dialog).ToBeHiddenAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Cobros del mes", Exact = false }).ClickAsync();
        await CheckMetric("Pendiente", "80,00 €");

        await page.GotoAsync($"{root}/students/{studentId}");
        await page.GetByRole(AriaRole.Button, new() { Name = "Ver detalle", Exact = true }).ClickAsync();
        await dialog.GetByRole(AriaRole.Button, new() { Name = "Registrar devolución externa" }).ClickAsync();
        await dialog.GetByLabel("Fecha efectiva").FillAsync(today.ToString("yyyy-MM-dd"));
        await dialog.GetByLabel("Método").SelectOptionAsync("Bizum");
        await dialog.GetByLabel("Motivo de la devolución").FillAsync("Devolución sintética");
        await dialog.GetByRole(AriaRole.Button, new() { Name = "Confirmar devolución realizada" }).ClickAsync();
        await Assertions.Expect(dialog).ToBeHiddenAsync();
        await page.GetByText("Devuelta", new() { Exact = true }).WaitForAsync();
        await page.GotoAsync($"{root}/billing/preview?month={targetPeriod:yyyy-MM-dd}#compensaciones");
        await Assertions.Expect(creditsTab).ToHaveTextAsync("Compensaciones");
        await page.GetByText("Devuelta", new() { Exact = true }).WaitForAsync();
        await CaptureBillingSectionAsync(page, "compensaciones-devuelta");

        var fullTarget = Charge(studentId, volumePeriod.AddMonths(1));
        AddAmount(fullTarget, 12m);
        var secondSession = MakePreparationSession(sourcePeriod.AddDays(1));
        secondSession.Status = ClassSessionStatus.Cancelled;
        var secondLine = new ChargeLine { AcademyId = academy, MonthlyChargeId = source.Id,
            ClassGroupId = line.ClassGroupId, TeachingServiceId = line.TeachingServiceId, EnrollmentId = line.EnrollmentId,
            ClassSessionId = secondSession.Id, SessionDate = secondSession.OriginDate, BillableMinutes = 60,
            Amount = 12m, HourlyRate = 12m, Description = "Segunda clase cancelada" };
        var secondCancellation = new ClassCancellationEvent { Id = Guid.NewGuid(), AcademyId = academy, SessionId = secondSession.Id,
            GroupId = secondSession.ClassGroupId, Date = today.AddDays(-2), CreatedAt = DateTimeOffset.UtcNow, CreatedBy = owner, Reason = "Cancelación sintética" };
        var fullCredit = new CancellationCorrection { AcademyId = academy, CancellationId = secondCancellation.Id, LineId = secondLine.Id,
            SourceChargeId = source.Id, StudentId = studentId, Amount = 12m, Kind = CancellationCorrectionKind.Compensation };
        fullCredit.Applications.Add(new() { AcademyId = academy, CorrectionId = fullCredit.Id, StudentId = studentId,
            ChargeId = fullTarget.Id, Amount = 12m, Date = today, CreatedAt = DateTimeOffset.UtcNow, CreatedBy = owner });
        db.AddRange(fullTarget, secondSession, secondLine, secondCancellation, fullCredit);
        await db.SaveChangesAsync();
        await VerifyAnnualMatrixAsync(page, root, volumePeriod);
        db.Add(new CompensationApplication { AcademyId = academy, CorrectionId = fullCredit.Id, StudentId = studentId,
            Amount = 12m, Date = today, RefundMethod = PaymentMethod.Cash, RefundReason = "Devolución sintética anulada",
            CreatedAt = DateTimeOffset.UtcNow, CreatedBy = owner, ReversedAt = DateTimeOffset.UtcNow, ReversalId = Guid.NewGuid(),
            ReversedBy = owner, ReversalReason = "La devolución no se realizó" });
        await db.SaveChangesAsync();
        await VerifyCashMatrixAsync(page, db, root, academy, owner, today);
        var application = fullCredit.Applications.Single(x => x.ChargeId == fullTarget.Id);
        application.ReversedAt = DateTimeOffset.UtcNow;
        application.ReversalId = Guid.NewGuid();
        application.ReversedBy = owner;
        application.ReversalReason = "Reversión sintética para probar una devolución aislada";
        await db.SaveChangesAsync();
        db.Add(new CompensationApplication { AcademyId = academy, CorrectionId = fullCredit.Id, StudentId = studentId,
            Amount = 12m, Date = secondCancellation.Date, RefundMethod = PaymentMethod.BankTransfer,
            RefundReason = "Devolución aislada", CreatedAt = DateTimeOffset.UtcNow, CreatedBy = owner });
        await db.SaveChangesAsync();
        await page.GotoAsync($"{root}/billing/cash?from={secondCancellation.Date:yyyy-MM-dd}&through={secondCancellation.Date:yyyy-MM-dd}");
        await CheckMetric("Total recibido", "0,00 €");
        await CheckMetric("Neto de alumnos", "-12,00 €");
        await CaptureBillingSectionAsync(page, "caja-neto-negativo");

        ClassSession MakePreparationSession(DateOnly day)
        {
            var start = DateTime.SpecifyKind(day.ToDateTime(new TimeOnly(12, 0)), DateTimeKind.Utc);
            return new ClassSession
            {
                AcademyId = academy, ClassScheduleId = originalSession.ClassScheduleId, ClassGroupId = originalSession.ClassGroupId,
                TeachingServiceId = originalSession.TeachingServiceId, TeacherId = originalSession.TeacherId,
                OriginDate = day, StartsAt = start, EndsAt = start.AddHours(1), Capacity = 80, IsBillable = true
            };
        }

        MonthlyCharge Charge(Guid id, DateOnly month) => new()
        {
            AcademyId = academy, StudentId = id, Year = month.Year, Month = month.Month, Status = MonthlyChargeStatus.Issued,
            IssueDate = today, DueDate = today.AddDays(10), IssuedAt = DateTimeOffset.UtcNow
        };

        void AddAmount(MonthlyCharge charge, decimal amount) => db.Add(new ChargeAdjustment
        {
            AcademyId = academy, MonthlyChargeId = charge.Id, Amount = amount, OperationId = Guid.NewGuid(),
            Reason = "Saldo sintético", CreatedBy = owner, CreatedAt = DateTimeOffset.UtcNow
        });

        Task CheckMetric(string label, string value) => page.GetByText(label, new() { Exact = true })
            .Locator("..").GetByText(value, new() { Exact = true }).WaitForAsync();
    }

    private static async Task VerifyCashMatrixAsync(IPage page, BusinessDb db, string root, Guid academy, string owner, DateOnly today)
    {
        var first = today.AddDays(-1);
        var student = new Student(academy, "Ágata", "Demostración con un nombre largo para la tabla de Caja", first);
        db.Add(student);
        for (var index = 0; index < 12; index++)
        {
            var payment = new Payment { AcademyId = academy, StudentId = student.Id, OperationId = Guid.NewGuid(),
                PaymentDate = first, Amount = 24m, Method = (PaymentMethod)(index % 3), RecordedBy = owner,
                Status = index == 0 ? PaymentStatus.Voided : PaymentStatus.Posted };
            if (index == 0)
                payment.Reversal = new() { AcademyId = academy, StudentId = student.Id, PaymentId = payment.Id,
                    OperationId = Guid.NewGuid(), Reason = "Cobro sintético registrado por error", ReversedBy = owner,
                    ReversedAt = DateTimeOffset.UtcNow, ReversedOn = today };
            db.Add(payment);
        }
        await db.SaveChangesAsync();

        var expected = await db.Set<Payment>().Where(p => p.Status == PaymentStatus.Posted && p.PaymentDate >= first && p.PaymentDate <= today)
            .GroupBy(p => p.Method).ToDictionaryAsync(g => g.Key, g => g.Sum(p => p.Amount));
        var refunds = await db.Set<CompensationApplication>().Where(a => a.RefundMethod != null && a.ReversedAt == null &&
            a.Date >= first && a.Date <= today).GroupBy(a => a.RefundMethod!.Value)
            .ToDictionaryAsync(g => g.Key, g => g.Sum(a => a.Amount));
        Assert.Equal(12m, refunds[PaymentMethod.Bizum]);
        var cashUrl = $"{root}/billing/cash?from={first:yyyy-MM-dd}&through={today:yyyy-MM-dd}";
        await page.GotoAsync(cashUrl);
        var table = page.GetByRole(AriaRole.Table, new() { Name = "Movimientos de alumnos" });
        await Assertions.Expect(table.Locator("tbody tr")).ToHaveCountAsync(10);
        await CaptureBillingSectionAsync(page, "caja-mixta");
        foreach (var width in new[] { 390, 768, 1024, 1440 })
        {
            await page.SetViewportSizeAsync(width, 900);
            var scroll = table.Locator("..");
            Assert.True(await scroll.EvaluateAsync<bool>("el => { el.scrollLeft = el.scrollWidth; return el.lastElementChild.getBoundingClientRect().right <= el.getBoundingClientRect().right + 2; }"));
            if (Environment.GetEnvironmentVariable("ACADEMY_BILLING_SCREENSHOTS") is { } folder)
                await page.ScreenshotAsync(new() { Path = Path.Combine(folder, $"caja-mixta-detalle-{width}.png"), FullPage = true });
            await scroll.EvaluateAsync("el => el.scrollLeft = 0");
        }
        await page.EvaluateAsync("document.body.style.zoom = '1.25'");
        Assert.True(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth <= innerWidth + 1"));
        await page.EvaluateAsync("document.body.style.zoom = ''");
        await page.GetByRole(AriaRole.Button, new() { Name = "Siguiente", Exact = true }).ClickAsync();
        await Assertions.Expect(page.GetByText(new System.Text.RegularExpressions.Regex(@"11–\d+ de \d+ resultados"))).ToBeVisibleAsync();
        var method = page.GetByLabel("Método de pago", new() { Exact = true });
        await method.SelectOptionAsync("Bizum");
        await page.GetByLabel("Movimiento", new() { Exact = true }).SelectOptionAsync("refund");
        await page.GetByLabel("Estado del movimiento").SelectOptionAsync("posted");
        await Assertions.Expect(table.Locator("tbody tr")).ToHaveCountAsync(1);
        var refund = table.GetByText("Ver devolución", new() { Exact = true });
        await refund.PressAsync("Enter");
        await Assertions.Expect(table.GetByText("Devolución sintética", new() { Exact = true })).ToBeVisibleAsync();
        await CaptureBillingSectionAsync(page, "caja-devolucion");
        foreach (var (paymentMethod, label) in new[] { (PaymentMethod.Cash, "Efectivo"), (PaymentMethod.BankTransfer, "Transferencia"), (PaymentMethod.Bizum, "Bizum") })
        {
            var amount = expected.GetValueOrDefault(paymentMethod) - refunds.GetValueOrDefault(paymentMethod);
            var formatted = amount.ToString("N2", CultureInfo.GetCultureInfo("es-ES")) + " €";
            await Assertions.Expect(page.Locator(".cash-methods span").Filter(new() { HasText = label }).Locator("b")).ToHaveTextAsync(formatted);
        }
        await page.GetByLabel("Movimiento", new() { Exact = true }).SelectOptionAsync("receipt");
        await method.SelectOptionAsync("Cash");
        await page.GetByRole(AriaRole.Searchbox, new() { Name = "Buscar por alumno" }).FillAsync("agata");
        await page.GetByLabel("Estado del movimiento").SelectOptionAsync("void");
        await Assertions.Expect(table.GetByText("Cobro sintético registrado por error", new() { Exact = false })).ToBeVisibleAsync();
        await page.GetByLabel("Desde", new() { Exact = true }).FillAsync(today.AddDays(1).ToString("yyyy-MM-dd"));
        await page.GetByRole(AriaRole.Button, new() { Name = "Mostrar movimientos" }).ClickAsync();
        await Assertions.Expect(page.GetByText("Indica una fecha igual o posterior al inicio.", new() { Exact = true })).ToBeVisibleAsync();
    }

    private static async Task VerifyAnnualMatrixAsync(IPage page, string root, DateOnly first)
    {
        await page.GotoAsync($"{root}/billing/annual?start={first:yyyy-MM-dd}");
        var table = page.GetByRole(AriaRole.Table, new() { Name = "Cuotas por alumno", Exact = true });
        var search = page.GetByRole(AriaRole.Searchbox, new() { Name = "Buscar alumno" });
        var debt = page.GetByLabel("Cuotas del periodo");
        var students = page.GetByLabel("Estado del alumno");
        var firstStudent = table.GetByRole(AriaRole.Row).Filter(new() { HasText = "Ágata Paginación 01" });
        await search.FillAsync("paginacion");
        await Assertions.Expect(page.GetByText("1–10 de 80 resultados", new() { Exact = true })).ToBeVisibleAsync();
        await Assertions.Expect(firstStudent.GetByRole(AriaRole.Link).First).ToContainTextAsync("Vencida");
        await Assertions.Expect(table.GetByRole(AriaRole.Row).Filter(new() { HasText = "Ágata Paginación 02" })
            .GetByRole(AriaRole.Link).First).ToContainTextAsync("Pendiente");
        await Assertions.Expect(firstStudent.GetByRole(AriaRole.Img, new() { Name = "Mes futuro" }).First).ToBeVisibleAsync();
        await CaptureBillingSectionAsync(page, "anual-80-alumnos");
        foreach (var width in new[] { 390, 768, 1024, 1440 })
        {
            await page.SetViewportSizeAsync(width, 900);
            var scroll = page.Locator(".annual-book .mud-table-container");
            Assert.True(await scroll.EvaluateAsync<bool>("""
                region => {
                    const row = region.querySelector('tbody tr');
                    const name = row.firstElementChild;
                    const end = row.lastElementChild;
                    region.scrollLeft = region.scrollWidth;
                    return Math.abs(name.getBoundingClientRect().left - region.getBoundingClientRect().left) <= 2
                        && end.getBoundingClientRect().right <= region.getBoundingClientRect().right + 2
                        && document.documentElement.scrollWidth <= innerWidth + 1;
                }
                """));
            if (Environment.GetEnvironmentVariable("ACADEMY_BILLING_SCREENSHOTS") is { } folder)
                await page.ScreenshotAsync(new() { Path = Path.Combine(folder, $"anual-ultima-columna-{width}.png"), FullPage = true });
            await scroll.EvaluateAsync("region => region.scrollLeft = 0");
        }
        await page.GetByRole(AriaRole.Button, new() { Name = "Siguiente", Exact = true }).ClickAsync();
        await Assertions.Expect(page.GetByText("11–20 de 80 resultados", new() { Exact = true })).ToBeVisibleAsync();
        await search.FillAsync("agata");
        await Assertions.Expect(table.Locator("tbody tr")).ToHaveCountAsync(3);
        await students.SelectOptionAsync("active");
        await debt.SelectOptionAsync("late");
        await Assertions.Expect(table.Locator("tbody tr")).ToHaveCountAsync(1);
        foreach (var (label, amount) in new[] { ("Cuotas emitidas y ajustadas", "3.282,00 €"), ("Cobrado de estas cuotas", "4,00 €"),
            ("Compensado", "12,00 €"), ("Pendiente · 79 alumnos", "3.266,00 €") })
        {
            var metric = page.Locator(".metric-card").Filter(new() { Has = page.GetByText(label, new() { Exact = true }) });
            await Assertions.Expect(metric.GetByText(amount, new() { Exact = true })).ToBeVisibleAsync();
        }
        var firstLink = firstStudent.GetByRole(AriaRole.Link).First;
        var lastLink = firstStudent.GetByRole(AriaRole.Link).Last;
        await firstLink.PressAsync("Tab");
        await Assertions.Expect(lastLink).ToBeFocusedAsync();
        Assert.Equal("solid", await lastLink.EvaluateAsync<string>("el => getComputedStyle(el).outlineStyle"));
        await lastLink.PressAsync("Enter");
        await page.GetByRole(AriaRole.Link, new() { Name = "Volver a Control anual" }).ClickAsync();
        await Assertions.Expect(students).ToHaveValueAsync("active");
        await Assertions.Expect(debt).ToHaveValueAsync("late");
        await ExpectMonthAsync(page, "Fecha del mes inicial", first);
        await debt.SelectOptionAsync("settled");
        await Assertions.Expect(table.GetByRole(AriaRole.Link, new() { NameRegex = new(@"Luis Prueba, .*: Saldada · 12,00 €") })).ToBeVisibleAsync();
        await Assertions.Expect(table.GetByRole(AriaRole.Row).Filter(new() { HasText = "Estudiante Paginación 04" })
            .GetByRole(AriaRole.Link).First).ToContainTextAsync("Pagada");
        await CaptureBillingSectionAsync(page, "anual-compensada");
        await page.GetByRole(AriaRole.Button, new() { Name = "Doce meses después" }).ClickAsync();
        await ExpectMonthAsync(page, "Fecha del mes inicial", first.AddYears(1));
        await page.GotoAsync($"{root}/billing/annual?start=2026-09-01");
        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Name = "septiembre 2026 – agosto 2027" })).ToBeVisibleAsync();
        await Assertions.Expect(table.GetByRole(AriaRole.Img, new() { Name = "Sin cuota emitida" }).First).ToBeVisibleAsync();
        await page.EvaluateAsync("document.body.style.zoom = '1.25'");
        Assert.True(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth <= innerWidth + 1"));
        await page.EvaluateAsync("document.body.style.zoom = ''");
    }

    private static async Task VerifyTeacherPaymentOverviewAsync(IPage page, DirectoryDb directory, Guid academy, string owner, string url)
    {
        await using var db = AcademyStore.ForTenant(directory, academy);
        var template = await db.Set<ClassSession>().FirstAsync();
        var local = TimeZoneInfo.ConvertTimeBySystemTimeZoneId(DateTime.UtcNow, "Europe/Madrid");
        var today = DateOnly.FromDateTime(local);
        var period = new DateOnly(today.Year, today.Month, 1).AddMonths(-9);
        var path = $"{url}/academy/{academy}/settlements";
        var exampleNames = new[] { "Ágata Sin tarifa", "Bruno Pendiente", "Clara Pagada", "Diego Por aprobar" };
        for (var index = 0; index < 12; index++)
        {
            var teacher = new Teacher { AcademyId = academy, Name = index < 4 ? exampleNames[index] : $"Docente de muestra {index + 1:D2}" };
            var day = period.AddDays(index);
            var starts = DateTime.SpecifyKind(day.ToDateTime(new TimeOnly(12, 0)), DateTimeKind.Utc);
            var session = new ClassSession { AcademyId = academy, ClassScheduleId = template.ClassScheduleId,
                ClassGroupId = template.ClassGroupId, TeachingServiceId = template.TeachingServiceId, TeacherId = teacher.Id,
                OriginDate = day, StartsAt = starts, EndsAt = starts.AddHours(1), Capacity = 6 };
            decimal? amount = index switch { 0 => null, 1 => 72m, 2 => 100m, 3 => 112m, _ => 0m };
            var approved = index != 0 && index != 3;
            var settlement = new TeacherSettlement { AcademyId = academy, TeacherId = teacher.Id,
                Year = period.Year, Month = period.Month, Currency = "EUR",
                ApprovedAt = approved ? starts.AddMonths(1) : null, ApprovedBy = approved ? owner : null };
            settlement.Lines.Add(new() { AcademyId = academy, SettlementId = settlement.Id, ClassSessionId = session.Id,
                ClassGroupId = session.ClassGroupId, TeachingServiceId = session.TeachingServiceId, SessionDate = day,
                GroupName = "Clase de demostración", Minutes = 60, Payable = amount != 0m, Amount = amount, HourlyRate = amount,
                Issue = amount.HasValue ? TeacherSettlementIssue.None : TeacherSettlementIssue.MissingRate });
            if (index == 2)
                settlement.Payments.Add(new() { AcademyId = academy, SettlementId = settlement.Id, OperationId = Guid.NewGuid(),
                    PaymentDate = day.AddMonths(1), Amount = 100m, Method = PaymentMethod.Bizum, RecordedBy = owner });
            db.AddRange(teacher, session, settlement);
        }
        await db.SaveChangesAsync();

        await page.GotoAsync($"{path}?month={period.AddMonths(-1):yyyy-MM}");
        await page.GetByRole(AriaRole.Button, new() { Name = "Calcular importes", Exact = true }).WaitForAsync();
        await PickMonthAsync(page, "Mes de liquidaciones", period);
        await page.GetByRole(AriaRole.Button, new() { Name = "Consultar mes", Exact = true }).ClickAsync();
        await page.GetByRole(AriaRole.Table, new() { Name = "Liquidaciones del mes", Exact = true }).WaitForAsync();
        await CaptureBillingSectionAsync(page, "pagos-profesores");
        await AssertFinanceFiltersAlignedAsync(page);
        var table = page.GetByRole(AriaRole.Table, new() { Name = "Liquidaciones del mes", Exact = true });
        await Assertions.Expect(table.Locator("tbody tr")).ToHaveCountAsync(10);
        await Assertions.Expect(table.GetByText("Sin saldo", new() { Exact = true }).First).ToBeVisibleAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Siguiente", Exact = true }).ClickAsync();
        await Assertions.Expect(table.Locator("tbody tr")).ToHaveCountAsync(2);
        await page.GetByRole(AriaRole.Searchbox, new() { Name = "Buscar profesor" }).FillAsync("agata");
        await page.GetByLabel("Estado de la liquidación").SelectOptionAsync("Por revisar");
        await Assertions.Expect(table.GetByRole(AriaRole.Link, new() { Name = "Ágata Sin tarifa", Exact = true })).ToBeVisibleAsync();
        foreach (var (label, amount) in new[] { ("Coste calculado (parcial)", "284,00 €"), ("Aprobado por pagar", "72,00 €"),
            ("Pagado de estas liquidaciones", "100,00 €"), ("Profesores por revisar", "1") })
        {
            var metric = page.Locator(".metric-card").Filter(new() { Has = page.GetByText(label, new() { Exact = true }) });
            await Assertions.Expect(metric.GetByText(amount, new() { Exact = true })).ToBeVisibleAsync();
        }
        await table.GetByRole(AriaRole.Link, new() { Name = "Ágata Sin tarifa", Exact = true }).ClickAsync();
        await Assertions.Expect(page.GetByText("Sin tarifa vigente", new() { Exact = true })).ToBeVisibleAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Button, new() { Name = "Aprobar liquidación" })).ToBeDisabledAsync();

        // Reproduce the empty boolean selection with a pending cancelled session, without changing financial records through the UI.
        var sampleTeacher = await db.Set<Teacher>().SingleAsync(t => t.Name == "Ágata Sin tarifa");
        var sampleSettlement = await db.Set<TeacherSettlement>().Include(s => s.Lines).SingleAsync(s => s.TeacherId == sampleTeacher.Id);
        var sampleLine = Assert.Single(sampleSettlement.Lines);
        var sampleSession = await db.Set<ClassSession>().SingleAsync(s => s.Id == sampleLine.ClassSessionId);
        sampleSession.Status = ClassSessionStatus.Cancelled;
        sampleSession.IsTeacherPayable = null;
        sampleSession.CancellationReason = "Cierre de prueba de selección";
        sampleSession.CancelledAt = DateTimeOffset.UtcNow;
        sampleSession.CancelledBy = owner;
        sampleLine.Payable = null;
        sampleLine.SessionStatus = ClassSessionStatus.Cancelled;
        sampleLine.Issue = TeacherSettlementIssue.PendingDecision;
        await db.SaveChangesAsync();
        await page.ReloadAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Decidir remuneración" }).ClickAsync();
        var choice = page.GetByRole(AriaRole.Combobox, new() { Name = "Remuneración", Exact = true });
        await Assertions.Expect(choice).ToHaveValueAsync("");
        await page.GetByLabel("Motivo (obligatorio)").FillAsync("Comprobar selección");
        var confirm = page.GetByRole(AriaRole.Button, new() { Name = "Confirmar", Exact = true });
        await Assertions.Expect(confirm).ToBeDisabledAsync();
        await choice.SelectOptionAsync("no");
        await Assertions.Expect(choice).ToHaveValueAsync("no");
        await Assertions.Expect(confirm).ToBeEnabledAsync();
        await choice.SelectOptionAsync("yes");
        await Assertions.Expect(choice).ToHaveValueAsync("yes");
        await Assertions.Expect(confirm).ToBeEnabledAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Cancelar", Exact = true }).ClickAsync();
        await Assertions.Expect(choice).ToHaveCountAsync(0);
    }

    private static async Task AssertFinanceFiltersAlignedAsync(IPage page)
    {
        await page.SetViewportSizeAsync(1440, 900);
        Assert.True(await page.Locator(".finance-view .records-filters").First.EvaluateAsync<bool>("""
            element => {
                const search = element.querySelector('input[type="search"]').getBoundingClientRect();
                const filter = element.querySelector('select').getBoundingClientRect();
                return Math.abs(search.bottom - filter.bottom) <= 2 && search.right <= filter.left;
            }
            """), "The search field and status filter should share a row on desktop.");
    }

    private static async Task VerifyExpensePeriodsAsync(IPage page, DirectoryDb directory, Guid academy, string owner, string url)
    {
        await using var db = AcademyStore.ForTenant(directory, academy);
        var supplies = await db.Set<ExpenseCategory>().SingleAsync(x => x.Name == "Suministros de prueba");
        var other = new ExpenseCategory { AcademyId = academy, Name = "Viajes", NormalizedName = "VIAJES" };
        db.Add(other);
        var paid = AddExpense(supplies, "Material de marzo", 100m, new DateOnly(2025, 3, 31));
        paid.Payments.Add(new() { AcademyId = academy, ExpenseId = paid.Id, OperationId = Guid.NewGuid(),
            Amount = 100m, PaymentDate = new DateOnly(2025, 4, 1), RecordedBy = owner });
        for (var index = 0; index < 12; index++)
            AddExpense(index == 0 ? other : supplies, $"Material Ágata {index:D2}", 5m, new DateOnly(2024, 12, 27).AddDays(index));
        await db.SaveChangesAsync();

        var path = $"{url}/academy/{academy}/expenses";
        await page.GotoAsync($"{path}?month=2025-03");
        await ExpectMetric("Gastos del periodo", "100,00 €");
        await ExpectMetric("Pendiente de estos gastos (0)", "0,00 €");
        await page.GetByRole(AriaRole.Searchbox, new() { Name = "Buscar gasto" }).FillAsync("sin coincidencia");
        await page.GetByLabel("Estado del gasto").SelectOptionAsync("Pendiente");
        await ExpectMetric("Gastos del periodo", "100,00 €");
        await page.GetByLabel("Mes inicial (mes)", new() { Exact = true }).SelectOptionAsync("4");
        await page.GetByLabel("Mes final (mes)", new() { Exact = true }).SelectOptionAsync("4");
        await page.GetByRole(AriaRole.Button, new() { Name = "Mostrar gastos", Exact = true }).ClickAsync();
        await ExpectMetric("Pagado en el periodo", "100,00 €");
        await page.GetByLabel("Filtrar por fecha de").SelectOptionAsync("Payment");
        var table = page.GetByRole(AriaRole.Table, new() { Name = "Gastos del periodo", Exact = true });
        await Assertions.Expect(table.GetByText("Material de marzo", new() { Exact = true })).ToBeVisibleAsync();
        await Assertions.Expect(table.GetByRole(AriaRole.Columnheader, new() { Name = "Pagos en intervalo" })).ToBeVisibleAsync();
        var marchExpense = table.GetByRole(AriaRole.Row).Filter(new() { HasText = "Material de marzo" });
        await Assertions.Expect(marchExpense.GetByText("01/04/2025", new() { Exact = false })).ToBeVisibleAsync();
        await page.GetByLabel("Pagos del intervalo").SelectOptionAsync("void");
        await Assertions.Expect(marchExpense).ToHaveCountAsync(0);
        await ExpectMetric("Pagado en el periodo", "100,00 €");
        await page.GetByLabel("Pagos del intervalo").SelectOptionAsync("posted");
        await Assertions.Expect(marchExpense).ToBeVisibleAsync();
        await page.GetByLabel("Pagos del intervalo").SelectOptionAsync("");
        await page.GetByLabel("Categoría de gastos", new() { Exact = true }).SelectOptionAsync(other.Id.ToString());
        await Assertions.Expect(table.GetByText("Material de marzo", new() { Exact = true })).ToHaveCountAsync(0);

        var range = page.GetByRole(AriaRole.Button, new() { Name = "Fechas exactas", Exact = true });
        await range.PressAsync("Enter");
        await Assertions.Expect(page.GetByRole(AriaRole.Dialog)).ToHaveCountAsync(0);
        await page.GetByLabel("Desde", new() { Exact = true }).FillAsync("2025-01-08");
        await page.GetByLabel("Hasta (incluido)").FillAsync("2025-01-07");
        await page.GetByRole(AriaRole.Button, new() { Name = "Mostrar gastos", Exact = true }).ClickAsync();
        await Assertions.Expect(page.GetByText("Indica un intervalo válido. Se mantiene la última consulta válida.")).ToBeVisibleAsync();
        await Assertions.Expect(page.GetByText("01/04/2025 – 30/04/2025", new() { Exact = true })).ToBeVisibleAsync();
        await page.GetByLabel("Desde", new() { Exact = true }).FillAsync("2024-12-27");
        await page.GetByRole(AriaRole.Button, new() { Name = "Mostrar gastos", Exact = true }).ClickAsync();
        var dates = page.GetByText("27/12/2024 – 07/01/2025", new() { Exact = true });
        await Assertions.Expect(dates).ToBeVisibleAsync();
        await Assertions.Expect(table.Locator("tbody tr")).ToHaveCountAsync(10);
        await page.GetByRole(AriaRole.Button, new() { Name = "Siguiente", Exact = true }).ClickAsync();
        await Assertions.Expect(table.Locator("tbody tr")).ToHaveCountAsync(2);
        await page.GetByRole(AriaRole.Searchbox, new() { Name = "Buscar gasto" }).FillAsync("agata 00");
        await Assertions.Expect(table.GetByText("Material Ágata 00", new() { Exact = true })).ToBeVisibleAsync();
        await page.GetByRole(AriaRole.Link, new() { Name = "Categorías", Exact = true }).ClickAsync();
        await page.GetByRole(AriaRole.Link, new() { Name = "Gastos recurrentes", Exact = true }).ClickAsync();
        await page.GetByRole(AriaRole.Link, new() { Name = "Movimientos", Exact = true }).ClickAsync();
        await Assertions.Expect(dates).ToBeVisibleAsync();
        await CaptureBillingSectionAsync(page, "gastos-intervalo");
        await page.EvaluateAsync("document.body.style.zoom = '1.25'");
        Assert.True(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth <= innerWidth + 1"));
        await page.EvaluateAsync("document.body.style.zoom = ''");

        Expense AddExpense(ExpenseCategory category, string description, decimal amount, DateOnly day)
        {
            var expense = new Expense { AcademyId = academy, CategoryId = category.Id, CategoryName = category.Name,
                Description = description, Currency = "EUR", Amount = amount, AccrualDate = day, OperationId = Guid.NewGuid() };
            db.Add(expense);
            return expense;
        }

        async Task ExpectMetric(string label, string value)
        {
            var metric = page.Locator(".metric-card").Filter(new() { Has = page.GetByText(label, new() { Exact = true }) });
            await Assertions.Expect(metric.GetByText(value, new() { Exact = true })).ToBeVisibleAsync();
        }
    }

    private static async Task CaptureBillingSectionAsync(IPage page, string section)
    {
        foreach (var width in new[] { 390, 768, 1024, 1440 })
        {
            await page.SetViewportSizeAsync(width, 900);
            await page.EvaluateAsync("window.scrollTo(0, 0)");
            Assert.True(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth <= innerWidth + 1"),
                $"Unexpected overflow in {section} at {width}px.");
            if (Environment.GetEnvironmentVariable("ACADEMY_BILLING_SCREENSHOTS") is { } folder)
                await page.ScreenshotAsync(new() { Path = Path.Combine(folder, $"{section}-{width}.png"), FullPage = true });
        }
    }

    private static async Task VerifyGroupsAndRoomsAsync(IPage page, DirectoryDb db, Guid academy)
    {
        await using var data = AcademyStore.ForTenant(db, academy);
        var service = await data.Set<ClassGroup>().Where(g => g.Name == "Grupo ficticio").Select(g => g.TeachingServiceId).SingleAsync();
        var demoService = new TeachingService { AcademyId = academy, Name = "Apoyo de prueba", NormalizedName = "APOYO DE PRUEBA" };
        var groups = Enumerable.Range(1, 55).Select(index => new ClassGroup
        {
            AcademyId = academy, Name = $"Taller sintético {index:00}", TeachingServiceId = index == 1 ? demoService.Id : service,
            IsActive = index != 55
        }).ToArray();
        var rooms = Enumerable.Range(1, 12).Select(index => new Classroom
        {
            AcademyId = academy, Name = $"Aula sintética {index:00}", Capacity = index + 10, IsActive = index != 12
        }).ToArray();
        data.Add(demoService);
        data.AddRange(groups.Take(4));
        await data.SaveChangesAsync();

        await page.ReloadAsync();
        var groupsPanel = page.GetByRole(AriaRole.Tabpanel);
        await groupsPanel.GetByText("1–5 de 5 resultados", new() { Exact = true }).WaitForAsync();

        data.AddRange(groups.Skip(4));
        data.AddRange(rooms);
        await data.SaveChangesAsync();

        await page.ReloadAsync();
        await groupsPanel.GetByText("1–10 de 55 resultados", new() { Exact = true }).WaitForAsync();
        foreach (var width in new[] { 390, 768, 1024, 1440 })
        {
            await page.SetViewportSizeAsync(width, 900);
            Assert.True(await page.GetByRole(AriaRole.Link, new() { Name = "Horario semanal" }).IsVisibleAsync());
            Assert.True(await page.GetByRole(AriaRole.Button, new() { Name = "Nuevo grupo", Exact = true }).IsVisibleAsync());
            Assert.True(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth <= window.innerWidth + 1"));
            Assert.True(await groupsPanel.Locator(".mud-table-container").EvaluateAsync<bool>("table => table.scrollWidth <= table.clientWidth + 1"));
            if (Environment.GetEnvironmentVariable("ACADEMY_GROUP_SCREENSHOTS") is { } screenshots)
                await page.ScreenshotAsync(new() { Path = Path.Combine(screenshots, $"grupos-{width}.png"), FullPage = true });
        }
        await groupsPanel.GetByRole(AriaRole.Button, new() { Name = "Siguiente", Exact = true }).ClickAsync();
        await groupsPanel.GetByText("11–20 de 55 resultados", new() { Exact = true }).WaitForAsync();
        await groupsPanel.GetByLabel("Filas por página").SelectOptionAsync("50");
        await groupsPanel.GetByText("1–50 de 55 resultados", new() { Exact = true }).WaitForAsync();
        await groupsPanel.GetByLabel("Filtrar por servicio").SelectOptionAsync(demoService.Id.ToString());
        await groupsPanel.GetByText("1–1 de 1 resultados", new() { Exact = true }).WaitForAsync();
        await groupsPanel.GetByRole(AriaRole.Button, new() { Name = "Editar grupo Taller sintético 01" }).WaitForAsync();
        await groupsPanel.GetByLabel("Filtrar por servicio").SelectOptionAsync("");
        await groupsPanel.GetByLabel("Estado de los grupos").SelectOptionAsync("Inactive");
        await groupsPanel.GetByRole(AriaRole.Button, new() { Name = "Editar grupo Taller sintético 55" }).WaitForAsync();
        await groupsPanel.GetByLabel("Estado de los grupos").SelectOptionAsync("All");
        await groupsPanel.GetByLabel("Buscar grupo").FillAsync("Taller sintético 55");
        await groupsPanel.GetByText("1–1 de 1 resultados", new() { Exact = true }).WaitForAsync();

        await page.GetByRole(AriaRole.Tab, new() { Name = "Aulas", Exact = true }).ClickAsync();
        var roomsPanel = page.GetByRole(AriaRole.Tabpanel);
        await roomsPanel.GetByText("1–10 de 12 resultados", new() { Exact = true }).WaitForAsync();
        await page.SetViewportSizeAsync(390, 900);
        Assert.True(await roomsPanel.Locator(".mud-table-container").EvaluateAsync<bool>("table => table.scrollWidth <= table.clientWidth + 1"));
        if (Environment.GetEnvironmentVariable("ACADEMY_GROUP_SCREENSHOTS") is { } roomScreenshots)
            await page.ScreenshotAsync(new() { Path = Path.Combine(roomScreenshots, "aulas-390.png"), FullPage = true });
        await page.SetViewportSizeAsync(1440, 900);
        await roomsPanel.GetByRole(AriaRole.Button, new() { Name = "Capacidad", Exact = true }).ClickAsync();
        await Assertions.Expect(roomsPanel.GetByRole(AriaRole.Columnheader, new() { Name = "Capacidad" })).ToHaveAttributeAsync("aria-sort", "ascending");
        await roomsPanel.GetByLabel("Estado de las aulas").SelectOptionAsync("Inactive");
        await roomsPanel.GetByLabel("Buscar aula").FillAsync("sintética 12");
        await roomsPanel.GetByRole(AriaRole.Button, new() { Name = "Editar aula Aula sintética 12" }).WaitForAsync();
        await page.GetByRole(AriaRole.Tab, new() { Name = "Grupos", Exact = true }).ClickAsync();
        Assert.Equal("Taller sintético 55", await groupsPanel.GetByLabel("Buscar grupo").InputValueAsync());

        data.RemoveRange(groups);
        data.RemoveRange(rooms);
        await data.SaveChangesAsync();
        data.Remove(demoService);
        await data.SaveChangesAsync();
    }


    private static async Task VerifyPlannerAsync(IPage page, DirectoryDb db, Guid academy, DateOnly effectiveDate)
    {
        await using var data = AcademyStore.ForTenant(db, academy);
        var service = await data.Set<ClassGroup>().Where(g => g.Name == "Grupo ficticio").Select(g => g.TeachingServiceId).SingleAsync();
        var science = new ClassGroup { AcademyId = academy, Name = "Ciencias A", TeachingServiceId = service };
        var english = new ClassGroup { AcademyId = academy, Name = "Inglés A", TeachingServiceId = service };
        var laura = new Teacher { AcademyId = academy, Name = "Laura Martín" };
        var pablo = new Teacher { AcademyId = academy, Name = "Pablo Díaz" };
        var room = new Classroom { AcademyId = academy, Name = "Aula 2", Capacity = 8 };
        var first = new ClassSchedule { AcademyId = academy, ClassGroupId = science.Id, TeacherId = laura.Id,
            ClassroomId = room.Id, DayOfWeek = DayOfWeek.Monday, StartTime = new(16, 30), EndTime = new(17, 30),
            Capacity = 8, ValidFrom = effectiveDate, ValidTo = effectiveDate.AddDays(7) };
        var second = new ClassSchedule { AcademyId = academy, ClassGroupId = english.Id, TeacherId = pablo.Id,
            DayOfWeek = DayOfWeek.Monday, StartTime = new(17, 0), EndTime = new(18, 30),
            Capacity = 5, ValidFrom = effectiveDate, ValidTo = effectiveDate.AddDays(7) };
        object[] demoRows = [science, english, laura, pablo, room, first, second];
        data.AddRange(demoRows);
        await data.SaveChangesAsync();

        await page.ReloadAsync();
        await page.GetByLabel("Fecha de referencia").FillAsync(effectiveDate.AddDays(1).ToString("yyyy-MM-dd"));
        await page.GetByLabel("Fecha de referencia").BlurAsync();
        foreach (var width in new[] { 390, 768, 1024, 1440 })
        {
            await page.SetViewportSizeAsync(width, 900);
            var plan = page.GetByRole(AriaRole.Region, new() { Name = width == 390 ? "Horario recurrente del día" : "Calendario semanal" });
            var blocks = new[] { "Ciencias A,", "Inglés A,", "Grupo ficticio," }
                .Select(name => plan.GetByRole(AriaRole.Button, new() { Name = name, Exact = false })).ToArray();
            foreach (var block in blocks) await block.WaitForAsync();
            var bounds = (await Task.WhenAll(blocks.Select(block => block.BoundingBoxAsync())))
                .Select(box => box!).OrderBy(box => box.X).ToArray();
            Assert.True(bounds[0].X + bounds[0].Width <= bounds[1].X);
            Assert.True(bounds[1].X + bounds[1].Width <= bounds[2].X);
            Assert.All(bounds, box => Assert.True(box.Width >= 95));
            if (width > 700)
            {
                var sidebar = (await page.Locator(".academy-sidebar").BoundingBoxAsync())!;
                var heading = (await page.GetByRole(AriaRole.Heading, new() { Name = "Horario semanal" }).BoundingBoxAsync())!;
                Assert.True(heading.X >= sidebar.X + sidebar.Width);
            }
            Assert.True(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth <= window.innerWidth + 1"));
            if (Environment.GetEnvironmentVariable("ACADEMY_PLANNER_SCREENSHOTS") is { } screenshots)
                await page.ScreenshotAsync(new() { Path = Path.Combine(screenshots, $"franjas-{width}.png"), FullPage = true });
        }

        var week = page.GetByRole(AriaRole.Region, new() { Name = "Calendario semanal" });
        var scienceBlock = week.GetByRole(AriaRole.Button, new() { Name = "Ciencias A,", Exact = false });
        var englishBlock = week.GetByRole(AriaRole.Button, new() { Name = "Inglés A,", Exact = false });
        await page.GetByLabel("Filtrar por profesor").SelectOptionAsync(new SelectOptionValue { Label = "Laura Martín" });
        await scienceBlock.WaitForAsync();
        await englishBlock.WaitForAsync(new() { State = WaitForSelectorState.Hidden });
        await page.GetByLabel("Filtrar por profesor").SelectOptionAsync("");
        await page.GetByLabel("Filtrar por grupo").SelectOptionAsync(new SelectOptionValue { Label = "Inglés A" });
        await englishBlock.WaitForAsync();
        await scienceBlock.WaitForAsync(new() { State = WaitForSelectorState.Hidden });
        await page.GetByLabel("Filtrar por grupo").SelectOptionAsync("");
        await page.GetByLabel("Filtrar por aula").SelectOptionAsync(new SelectOptionValue { Label = "Sin aula" });
        await englishBlock.WaitForAsync();
        await scienceBlock.WaitForAsync(new() { State = WaitForSelectorState.Hidden });
        await page.GetByLabel("Filtrar por aula").SelectOptionAsync("");
        await page.GetByLabel("Mostrar fin de semana").CheckAsync();
        await week.GetByText("Domingo", new() { Exact = true }).WaitForAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Por aulas", Exact = true }).ClickAsync();
        await page.GetByRole(AriaRole.Region, new() { Name = "Horario por aulas" }).GetByText("Sin aula", new() { Exact = true }).WaitForAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Por profesores", Exact = true }).ClickAsync();
        var teacherGrid = page.GetByRole(AriaRole.Region, new() { Name = "Horario por profesores" });
        await teacherGrid.GetByRole(AriaRole.Button, new() { Name = "Nueva franja, Laura Martín a las 16:00", Exact = true }).ClickAsync();
        var draft = page.GetByRole(AriaRole.Dialog);
        Assert.Equal(laura.Id.ToString(), await draft.GetByLabel("Profesor", new() { Exact = true }).InputValueAsync());
        Assert.Equal("16:00", await draft.GetByLabel("Hora de inicio").InputValueAsync());
        Assert.True(await draft.GetByLabel("Lunes", new() { Exact = true }).IsCheckedAsync());
        await page.Keyboard.PressAsync("Escape");
        await draft.WaitForAsync(new() { State = WaitForSelectorState.Hidden });

        // The background worker can generate sessions for these temporary schedules.
        await using var cleanup = await data.Database.BeginTransactionAsync();
        await data.Database.ExecuteSqlRawAsync("""LOCK TABLE "ClassSession" IN SHARE ROW EXCLUSIVE MODE""");
        await data.Set<ClassSession>().Where(session => session.ClassScheduleId == first.Id ||
            session.ClassScheduleId == second.Id).ExecuteDeleteAsync();
        data.RemoveRange(first, second);
        await data.SaveChangesAsync();
        data.RemoveRange(science, english, laura, pablo, room);
        await data.SaveChangesAsync();
        await cleanup.CommitAsync();
    }


    private static string AuthenticatorCode(string key)
    {
        const string alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
        var bytes = new List<byte>();
        var value = 0;
        var bits = 0;
        foreach (var character in key.ToUpperInvariant().TrimEnd('='))
        {
            value = (value << 5) | alphabet.IndexOf(character);
            bits += 5;
            if (bits < 8) continue;
            bits -= 8;
            bytes.Add((byte)(value >> bits));
        }
        Span<byte> counter = stackalloc byte[8];
        BinaryPrimitives.WriteInt64BigEndian(counter, DateTimeOffset.UtcNow.ToUnixTimeSeconds() / 30);
        var hash = HMACSHA1.HashData(bytes.ToArray(), counter);
        var code = BinaryPrimitives.ReadInt32BigEndian(hash.AsSpan(hash[^1] & 15, 4)) & int.MaxValue;
        return (code % 1_000_000).ToString("D6", CultureInfo.InvariantCulture);
    }
    private static async Task PickMonthAsync(IPage page, string label, DateOnly month)
    {
        var year = page.GetByLabel($"{label} (año)", new() { Exact = true });
        await year.SelectOptionAsync(month.Year.ToString());
        await Assertions.Expect(year).ToHaveValueAsync(month.Year.ToString());
        await page.GetByLabel($"{label} (mes)", new() { Exact = true }).SelectOptionAsync(month.Month.ToString());
        await ExpectMonthAsync(page, label, month);
    }

    private static async Task ExpectMonthAsync(IPage page, string label, DateOnly month)
    {
        await Assertions.Expect(page.GetByLabel($"{label} (año)", new() { Exact = true })).ToHaveValueAsync(month.Year.ToString());
        await Assertions.Expect(page.GetByLabel($"{label} (mes)", new() { Exact = true })).ToHaveValueAsync(month.Month.ToString());
    }

}
