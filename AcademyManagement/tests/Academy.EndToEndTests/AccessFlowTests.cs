using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Globalization;
using System.Diagnostics;
using Academy.Infrastructure.Persistence;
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
            info.ArgumentList.Add(Path.Combine(web, "bin", configuration, "net10.0", "Academy.Web.dll"));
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
            await using var browser = await playwright.Chromium.LaunchAsync(new()
            {
                Channel = Environment.GetEnvironmentVariable("ACADEMY_BROWSER_CHANNEL")
            });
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
            await page.GetByLabel("Nombre de la academia").FillAsync("Centro Norte");
            await page.GetByRole(AriaRole.Button, new() { Name = "Guardar nombre" }).ClickAsync();
            await page.GetByRole(AriaRole.Heading, new() { Name = "Centro Norte" }).WaitForAsync();
            const string invitedEmail = "teacher@example.invalid";

            await page.GetByRole(AriaRole.Link, new() { Name = "Catálogos", Exact = true }).ClickAsync();
            await page.GetByLabel("Nombre de la asignatura").FillAsync("Matemáticas");
            await page.GetByRole(AriaRole.Button, new() { Name = "Añadir asignatura" }).ClickAsync();
            await page.GetByText("Asignatura añadida.", new() { Exact = true }).WaitForAsync();
            await page.GetByLabel("Nombre del servicio").FillAsync("Servicio ficticio");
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
            await page.GetByLabel("Nombre del servicio").FillAsync("Tarifas de prueba");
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
            await page.GetByLabel("Nombre del grupo").FillAsync("Grupo ficticio");
            await page.GetByLabel("Servicio educativo").SelectOptionAsync(new SelectOptionValue { Label = "Servicio ficticio" });
            await page.GetByLabel("Matemáticas").CheckAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Crear grupo" }).ClickAsync();
            await page.GetByText("Asignaturas: Matemáticas", new() { Exact = true }).WaitForAsync();
            await page.GetByLabel("Nombre del aula").FillAsync("Aula ficticia");
            await page.GetByLabel("Capacidad del aula").FillAsync("12");
            await page.GetByRole(AriaRole.Button, new() { Name = "Crear aula" }).ClickAsync();
            await page.GetByText("Aula ficticia · 12 plazas", new() { Exact = true }).WaitForAsync();
            await page.GetByRole(AriaRole.Link, new() { Name = "Volver a la academia" }).ClickAsync();
            await page.GetByRole(AriaRole.Link, new() { Name = "Catálogos", Exact = true }).ClickAsync();
            await page.GetByRole(AriaRole.Link, new() { Name = "Editar servicio Servicio ficticio" }).ClickAsync();
            await page.GetByLabel("Nombre de la entrada").FillAsync("Servicio anterior");
            await page.GetByLabel("Entrada activa").UncheckAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Guardar cambios" }).ClickAsync();
            await page.GetByText("Servicio anterior · Inactivo", new() { Exact = false }).WaitForAsync();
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
            await page.GetByLabel("Correo de inicio de sesión").FillAsync(invitedEmail);
            await page.GetByLabel("Tarifa inicial por hora (opcional)").FillAsync("12,50");
            await page.GetByLabel("Válida desde").FillAsync("2026-09-01");
            await page.GetByRole(AriaRole.Button, new() { Name = "Guardar profesor" }).ClickAsync();
            await page.GetByRole(AriaRole.Heading, new() { Name = "Ficha del profesor" }).WaitForAsync();
            await page.GetByRole(AriaRole.Cell, new() { Name = "12,5 por hora" }).WaitForAsync();
            await page.GetByText("Pendiente de activación", new() { Exact = true }).WaitForAsync();
            using (var issue = Start("issue-token", invitedEmail))
            {
                var response = await issue.StandardOutput.ReadToEndAsync();
                await issue.WaitForExitAsync();
                Assert.Equal(0, issue.ExitCode);
                var token = response.Trim().Split('\n')[^1].Trim();
                await using var invitedContext = await browser.NewContextAsync();
                var invited = await invitedContext.NewPageAsync();
                await invited.GotoAsync(url + "/recover");
                await invited.GetByLabel("Correo electrónico").FillAsync(invitedEmail);
                await invited.GetByLabel("Código privado").FillAsync(token);
                await invited.GetByLabel("Nueva contraseña").FillAsync(password);
                await invited.GetByRole(AriaRole.Button, new() { Name = "Guardar contraseña" }).ClickAsync();
                await invited.GetByRole(AriaRole.Heading, new() { Name = "Acceso a la academia" }).WaitForAsync();
                await invited.GetByLabel("Correo electrónico").FillAsync(invitedEmail);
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
            }
            await page.GetByLabel("Importe por hora").FillAsync("13,25");
            await page.GetByLabel("Válida desde").FillAsync("2026-10-01");
            await page.GetByRole(AriaRole.Button, new() { Name = "Guardar tarifa" }).ClickAsync();
            await page.GetByRole(AriaRole.Cell, new() { Name = "01/09/2026 – 01/10/2026" }).WaitForAsync();
            await page.GetByRole(AriaRole.Link, new() { Name = "Volver al listado" }).ClickAsync();
            var teacherRow = page.GetByRole(AriaRole.Row).Filter(new() { HasText = "Docente ficticio" });
            await teacherRow.GetByRole(AriaRole.Cell, new() { Name = "Activo", Exact = true }).WaitForAsync();
            await teacherRow.GetByRole(AriaRole.Cell, new() { Name = "Acceso activo", Exact = true }).WaitForAsync();
            await teacherRow.GetByRole(AriaRole.Link, new() { Name = "Docente ficticio" }).ClickAsync();
            await page.GetByRole(AriaRole.Cell, new() { Name = "13,25 por hora" }).WaitForAsync();
            await page.GetByRole(AriaRole.Link, new() { Name = "Volver al listado" }).ClickAsync();
            await page.GetByRole(AriaRole.Link, new() { Name = "Volver a la academia" }).ClickAsync();
            await page.GetByRole(AriaRole.Link, new() { Name = "Grupos y aulas" }).ClickAsync();
            await page.GetByRole(AriaRole.Link, new() { Name = "Franjas semanales" }).ClickAsync();
            await page.GetByLabel("Grupo", new() { Exact = true }).SelectOptionAsync(new SelectOptionValue { Label = "Grupo ficticio" });
            await page.GetByLabel("Profesor", new() { Exact = true }).SelectOptionAsync(new SelectOptionValue { Label = "Docente ficticio" });
            await page.GetByLabel("Aula (opcional)").SelectOptionAsync(new SelectOptionValue { Label = "Aula ficticia (12 plazas)" });
            await page.GetByLabel("Hora de inicio").FillAsync("16:00");
            await page.GetByLabel("Hora de fin").FillAsync("17:00");
            await page.GetByLabel("Plazas de la franja").FillAsync("10");
            await page.GetByLabel("Válida desde").FillAsync("2026-09-07");
            await page.GetByRole(AriaRole.Button, new() { Name = "Crear franja" }).ClickAsync();
            await page.GetByText("Franja creada.", new() { Exact = true }).WaitForAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Crear franja" }).ClickAsync();
            await page.GetByText("El profesor ya tiene otra franja en ese horario.", new() { Exact = true }).WaitForAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Cambiar franja de Grupo ficticio", Exact = false }).ClickAsync();
            var effectiveDate = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(14);
            await page.GetByLabel("Fecha efectiva del cambio").FillAsync(effectiveDate.ToString("yyyy-MM-dd"));
            await page.GetByLabel("Hora de inicio").FillAsync("17:00");
            await page.GetByLabel("Hora de fin").FillAsync("18:00");
            await page.GetByRole(AriaRole.Button, new() { Name = "Guardar cambio" }).ClickAsync();
            await page.GetByText("Cambio de franja guardado.", new() { Exact = true }).WaitForAsync();
            await page.GetByText("lunes 16:00–17:00", new() { Exact = false }).WaitForAsync();
            await page.GetByText("lunes 17:00–18:00", new() { Exact = false }).WaitForAsync();
            await page.GetByRole(AriaRole.Link, new() { Name = "Volver a grupos y aulas" }).ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Editar aula Aula ficticia" }).ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Guardar aula" }).WaitForAsync();
            await page.GetByLabel("Capacidad del aula").FillAsync("9");
            await page.GetByRole(AriaRole.Button, new() { Name = "Guardar aula" }).ClickAsync();
            await page.GetByText("El nuevo aforo es inferior al de una franja vigente o futura.", new() { Exact = true }).WaitForAsync();
            await page.GetByLabel("Capacidad del aula").FillAsync("15");
            await page.GetByRole(AriaRole.Button, new() { Name = "Guardar aula" }).ClickAsync();
            await page.GetByText("Aula ficticia · 15 plazas", new() { Exact = true }).WaitForAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Editar grupo Grupo ficticio" }).ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Guardar grupo" }).WaitForAsync();
            await page.GetByLabel("Nombre del grupo").FillAsync("Grupo actualizado");
            await page.GetByRole(AriaRole.Button, new() { Name = "Guardar grupo" }).ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Editar grupo Grupo actualizado" }).WaitForAsync();
            await page.GetByRole(AriaRole.Link, new() { Name = "Volver a la academia" }).ClickAsync();
            await page.GetByRole(AriaRole.Link, new() { Name = "Alumnos", Exact = true }).ClickAsync();
            await page.GetByLabel("Nombre", new() { Exact = true }).FillAsync("Ana");
            await page.GetByLabel("Apellidos", new() { Exact = true }).FillAsync("Prueba");
            await page.GetByLabel("Fecha de alta").FillAsync("2026-09-01");
            await page.GetByLabel("Nombre del tutor (opcional)").FillAsync("Tutor de prueba");
            await page.GetByRole(AriaRole.Button, new() { Name = "Registrar alumno" }).ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Editar Ana Prueba" }).ClickAsync();
            await page.GetByLabel("Editar nombre").FillAsync("Elena");
            await page.GetByRole(AriaRole.Button, new() { Name = "Guardar nombre" }).ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Editar Elena Prueba" }).ClickAsync();
            await page.GetByLabel("Fecha de baja").FillAsync("2026-10-01");
            await page.GetByRole(AriaRole.Button, new() { Name = "Registrar baja" }).ClickAsync();
            await page.GetByText("Baja desde 01/10/2026").WaitForAsync();
            await page.GetByLabel("Nombre", new() { Exact = true }).FillAsync("Luis");
            await page.GetByLabel("Apellidos", new() { Exact = true }).FillAsync("Prueba");
            await page.GetByRole(AriaRole.Button, new() { Name = "Registrar alumno" }).ClickAsync();
            foreach (var width in new[] { 390, 768, 1440 })
            {
                await page.SetViewportSizeAsync(width, 900);
                await page.GetByRole(AriaRole.Button, new() { Name = "Editar Luis Prueba" }).WaitForAsync();
                Assert.True(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth <= innerWidth"));
            }
            var sibling = page.GetByRole(AriaRole.Row).Filter(new() { HasText = "Luis Prueba" });
            await sibling.GetByRole(AriaRole.Button, new() { Name = "Editar Luis Prueba" }).ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Buscar tutores existentes" }).ClickAsync();
            await page.GetByLabel("Tutor existente").SelectOptionAsync(new SelectOptionValue { Label = "Tutor de prueba (Elena Prueba)" });
            await page.GetByRole(AriaRole.Button, new() { Name = "Vincular tutor" }).ClickAsync();
            await sibling.GetByText("Tutor de prueba", new() { Exact = false }).WaitForAsync();
            await sibling.GetByRole(AriaRole.Button, new() { Name = "Editar Luis Prueba" }).ClickAsync();
            await page.GetByRole(AriaRole.Link, new() { Name = "Datos de contacto" }).ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Editar tutor Tutor de prueba" }).ClickAsync();
            await page.GetByLabel("Correo de contacto").FillAsync("tutor@example.invalid");
            await page.GetByRole(AriaRole.Button, new() { Name = "Guardar contacto" }).ClickAsync();
            await page.GetByText("tutor@example.invalid", new() { Exact = true }).WaitForAsync();
            await page.GetByRole(AriaRole.Link, new() { Name = "Volver a alumnos" }).ClickAsync();
            await sibling.GetByRole(AriaRole.Button, new() { Name = "Editar Luis Prueba" }).ClickAsync();
            await page.GetByRole(AriaRole.Link, new() { Name = "Historial de nivel" }).ClickAsync();
            await page.GetByLabel("Nombre del curso").FillAsync("Curso de prueba");
            await page.GetByLabel("Fecha de inicio").FillAsync("2026-09-01");
            await page.GetByLabel("Fecha de fin (exclusiva)").FillAsync("2027-07-01");
            await page.GetByRole(AriaRole.Button, new() { Name = "Añadir curso" }).ClickAsync();
            await page.GetByText("Curso añadido.", new() { Exact = true }).WaitForAsync();
            await page.GetByLabel("Nombre del nivel").FillAsync("Nivel ficticio");
            await page.GetByRole(AriaRole.Button, new() { Name = "Añadir nivel" }).ClickAsync();
            await page.GetByText("Nivel añadido.", new() { Exact = true }).WaitForAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Guardar nivel" }).ClickAsync();
            await page.GetByText("Curso de prueba · Nivel ficticio (Escolar)", new() { Exact = true }).WaitForAsync();
            await page.GetByRole(AriaRole.Link, new() { Name = "Volver a alumnos" }).ClickAsync();
            await page.GetByRole(AriaRole.Link, new() { Name = "Volver a la academia" }).ClickAsync();
            await page.GetByRole(AriaRole.Link, new() { Name = "Matrículas", Exact = true }).ClickAsync();
            await page.GetByLabel("Alumno", new() { Exact = true }).SelectOptionAsync(new SelectOptionValue { Label = "Luis Prueba" });
            await page.GetByLabel("Grupo", new() { Exact = true }).SelectOptionAsync(new SelectOptionValue { Label = "Grupo actualizado" });
            await page.GetByLabel("Fecha de inicio").FillAsync("2026-09-07");
            await page.GetByLabel("Fecha de fin (exclusiva, opcional)").FillAsync("2026-10-01");
            await page.GetByLabel("lunes 16:00–17:00", new() { Exact = false }).CheckAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Matricular alumno" }).ClickAsync();
            await page.GetByText("Matrícula guardada.", new() { Exact = true }).WaitForAsync();
            await page.GetByRole(AriaRole.Link, new() { Name = "Tarifa personalizada" }).ClickAsync();
            await page.GetByLabel("Importe personalizado por hora").FillAsync("9,50");
            await page.GetByLabel("Motivo de la tarifa").FillAsync("Acuerdo de prueba");
            await page.GetByRole(AriaRole.Button, new() { Name = "Guardar tarifa personalizada" }).ClickAsync();
            await page.GetByText("Tarifa personalizada guardada.", new() { Exact = true }).WaitForAsync();
            await page.GetByRole(AriaRole.Link, new() { Name = "Volver a matrículas" }).ClickAsync();
            await page.GetByLabel("Alumno", new() { Exact = true }).SelectOptionAsync(new SelectOptionValue { Label = "Luis Prueba" });
            await page.GetByLabel("Grupo", new() { Exact = true }).SelectOptionAsync(new SelectOptionValue { Label = "Grupo actualizado" });
            await page.GetByLabel("Fecha de inicio").FillAsync(effectiveDate.AddDays(7).ToString("yyyy-MM-dd"));
            await page.GetByLabel("lunes 17:00–18:00", new() { Exact = false }).CheckAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Matricular alumno" }).ClickAsync();
            await page.GetByText("Matrícula guardada.", new() { Exact = true }).WaitForAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Editar matrícula de Luis Prueba en Grupo actualizado" }).ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Cerrar matrícula", Exact = true }).ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Confirmar cierre de matrícula" }).ClickAsync();
            await page.GetByText("Matrícula anulada.", new() { Exact = true }).WaitForAsync();
            await page.GetByRole(AriaRole.Link, new() { Name = "Volver a la academia" }).ClickAsync();
            await page.GetByRole(AriaRole.Link, new() { Name = "Calendario", Exact = true }).ClickAsync();
            await page.SetViewportSizeAsync(390, 844);
            await page.GetByLabel("Primer día del cierre").FillAsync("2026-09-07");
            await page.GetByLabel("Último día del cierre (incluido)").FillAsync("2026-09-07");
            await page.GetByLabel("Motivo del cierre").FillAsync("Festivo de prueba");
            await page.GetByRole(AriaRole.Button, new() { Name = "Registrar cierre" }).ClickAsync();
            await page.GetByText("Cierre registrado.", new() { Exact = true }).WaitForAsync();
            await page.GetByText("Sin clase por cierre", new() { Exact = false }).WaitForAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Anular cierre Festivo de prueba" }).ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Confirmar anulación" }).ClickAsync();
            await page.GetByText("Cierre anulado.", new() { Exact = true }).WaitForAsync();
            Assert.Equal(0, await page.GetByText("Sin clase por cierre", new() { Exact = false }).CountAsync());
            await page.GetByRole(AriaRole.Link, new() { Name = "Sesiones del mes" }).ClickAsync();
            await page.GetByLabel("Fecha del mes").FillAsync("2026-09-01");
            await page.GetByRole(AriaRole.Button, new() { Name = "Generar sesiones" }).ClickAsync();
            await page.GetByText("Sesiones nuevas:", new() { Exact = false }).WaitForAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Generar sesiones" }).ClickAsync();
            await page.GetByText("No se han creado sesiones nuevas.", new() { Exact = true }).WaitForAsync();
            var septemberSession = page.GetByRole(AriaRole.Row).Filter(new() { HasText = "07/09/2026" });
            await septemberSession.GetByRole(AriaRole.Link, new() { Name = "Ver asistencia" }).ClickAsync();
            var roster = page.GetByRole(AriaRole.Group, new() { Name = "Asistencia de Luis Prueba" });
            await Assertions.Expect(roster.GetByRole(AriaRole.Button, new() { Name = "Sin registrar" })).ToHaveAttributeAsync("aria-pressed", "true");
            await page.SetViewportSizeAsync(390, 844);
            await page.GetByRole(AriaRole.Button, new() { Name = "Marcar todos presentes" }).ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Guardar asistencia" }).ClickAsync();
            await page.GetByText("Asistencia guardada.", new() { Exact = true }).WaitForAsync();
            await roster.GetByRole(AriaRole.Button, new() { Name = "Ausencia justificada" }).ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Guardar asistencia" }).ClickAsync();
            await page.GetByText("Historial de cambios (2)", new() { Exact = true }).WaitForAsync();
            await page.GetByText("Derecho de recuperación concedido", new() { Exact = true }).WaitForAsync();
            Assert.True(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth <= innerWidth"));
            await page.SetViewportSizeAsync(1440, 900);
            await page.GetByRole(AriaRole.Link, new() { Name = "Volver a sesiones" }).ClickAsync();
            await page.GetByLabel("Fecha del mes").FillAsync("2026-09-01");
            await page.GetByRole(AriaRole.Button, new() { Name = "Actualizar sesiones futuras" }).ClickAsync();
            await page.GetByText("Las sesiones futuras ya están al día.", new() { Exact = true }).WaitForAsync();
            var futureMonth = DateOnly.FromDateTime(DateTime.UtcNow).AddMonths(2);
            await page.GetByLabel("Fecha del mes").FillAsync(futureMonth.ToString("yyyy-MM-dd"));
            await page.GetByRole(AriaRole.Button, new() { Name = "Actualizar sesiones futuras" }).ClickAsync();
            await page.GetByText("Sesiones nuevas:", new() { Exact = false }).WaitForAsync();
            await page.SetViewportSizeAsync(1440, 900);
            await page.GetByRole(AriaRole.Link, new() { Name = "Recuperaciones", Exact = true }).ClickAsync();
            await page.GetByRole(AriaRole.Heading, new() { Name = "Recuperaciones", Exact = true }).WaitForAsync();
            await page.GetByRole(AriaRole.Heading, new() { Name = "Luis Prueba" }).WaitForAsync();
            await using (var teachingContext = await browser.NewContextAsync(new() { ViewportSize = new() { Width = 390, Height = 844 } }))
            {
                var teaching = await teachingContext.NewPageAsync();
                await teaching.GotoAsync(url);
                await teaching.GetByLabel("Correo electrónico").FillAsync(invitedEmail);
                await teaching.GetByLabel("Contraseña", new() { Exact = true }).FillAsync(password);
                await teaching.GetByRole(AriaRole.Button, new() { Name = "Entrar" }).ClickAsync();
                await teaching.GetByRole(AriaRole.Link, new() { Name = "norte" }).ClickAsync();
                await teaching.GetByRole(AriaRole.Heading, new() { Name = "Mi jornada", Exact = true }).WaitForAsync();
                var teachingNav = teaching.GetByRole(AriaRole.Navigation, new() { Name = "Accesos del profesor" });
                await teachingNav.GetByRole(AriaRole.Link, new() { Name = "Recuperaciones" }).ClickAsync();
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

                await teachingNav.GetByRole(AriaRole.Link, new() { Name = "Recuperaciones" }).ClickAsync();
                await teaching.GetByRole(AriaRole.Button, new() { Name = "Buscar sesiones" }).ClickAsync();
                var compatible = teaching.GetByLabel("Sesión de recuperación");
                await compatible.WaitForAsync();
                await compatible.SelectOptionAsync(new SelectOptionValue { Index = 1 });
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
                await teaching.GetByRole(AriaRole.Button, new() { Name = "Confirmar", Exact = true }).PressAsync("Enter");
                await teaching.GetByText("Reserva cancelada.", new() { Exact = true }).WaitForAsync();
            }
            await page.ReloadAsync();
            await page.GetByText("Historial de reservas (1)", new() { Exact = true }).ClickAsync();
            await page.GetByText("Cancelada", new() { Exact = false }).WaitForAsync();
            await page.GetByRole(AriaRole.Link, new() { Name = "Liquidaciones", Exact = true }).ClickAsync();
            await page.GetByLabel("Fecha del mes").FillAsync("2026-09-01");
            await page.GetByRole(AriaRole.Button, new() { Name = "Generar o actualizar borradores" }).ClickAsync();
            await page.GetByText("Borradores actualizados.", new() { Exact = true }).WaitForAsync();
            await page.GetByRole(AriaRole.Link, new() { Name = "Docente ficticio", Exact = true }).ClickAsync();
            await page.GetByRole(AriaRole.Heading, new() { Name = "Liquidación · Docente ficticio" }).WaitForAsync();
            foreach (var label in new[] { "Horas programadas", "Horas remunerables", "Horas no remunerables" })
                await page.GetByText(label, new() { Exact = true }).WaitForAsync();
            foreach (var width in new[] { 1440, 768, 390 })
            {
                await page.SetViewportSizeAsync(width, 900);
                Assert.True(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth <= innerWidth"));
            }
            await page.GetByRole(AriaRole.Button, new() { Name = "Aprobar liquidación" }).ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Confirmar", Exact = true }).ClickAsync();
            await page.GetByText("Aprobada pendiente de pago", new() { Exact = true }).WaitForAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Registrar pago completo" }).ClickAsync();
            await page.GetByLabel("Método de pago").SelectOptionAsync(new SelectOptionValue { Label = "Bizum" });
            await page.GetByRole(AriaRole.Button, new() { Name = "Confirmar", Exact = true }).ClickAsync();
            await page.GetByText("Pagada", new() { Exact = true }).WaitForAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Anular pago erróneo" }).ClickAsync();
            await page.GetByLabel("Motivo (obligatorio)").FillAsync("Anulación de prueba");
            await page.GetByRole(AriaRole.Button, new() { Name = "Confirmar", Exact = true }).ClickAsync();
            await page.GetByText("Aprobada pendiente de pago", new() { Exact = true }).WaitForAsync();
            await page.SetViewportSizeAsync(1440, 900);
            await page.GetByRole(AriaRole.Link, new() { Name = "Volver a liquidaciones", Exact = true }).ClickAsync();
            await page.GetByLabel("Permitir a los profesores consultar sus liquidaciones aprobadas").CheckAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Guardar acceso docente" }).ClickAsync();
            await page.GetByText("Acceso docente actualizado.", new() { Exact = true }).WaitForAsync();
            await using (var financeTeacherContext = await browser.NewContextAsync())
            {
                var financeTeacher = await financeTeacherContext.NewPageAsync();
                await financeTeacher.GotoAsync(url);
                await financeTeacher.GetByLabel("Correo electrónico").FillAsync(invitedEmail);
                await financeTeacher.GetByLabel("Contraseña", new() { Exact = true }).FillAsync(password);
                await financeTeacher.GetByRole(AriaRole.Button, new() { Name = "Entrar" }).ClickAsync();
                await financeTeacher.GetByRole(AriaRole.Link, new() { Name = "norte" }).ClickAsync();
                await financeTeacher.GetByRole(AriaRole.Link, new() { Name = "Mis liquidaciones", Exact = true }).ClickAsync();
                await financeTeacher.GetByLabel("Fecha del mes").FillAsync("2026-09-01");
                await financeTeacher.GetByRole(AriaRole.Button, new() { Name = "Mostrar liquidaciones" }).ClickAsync();
                await financeTeacher.GetByRole(AriaRole.Link, new() { Name = "Docente ficticio", Exact = true }).ClickAsync();
                await financeTeacher.GetByText("Aprobada pendiente de pago", new() { Exact = true }).WaitForAsync();
                Assert.Equal(0, await financeTeacher.GetByRole(AriaRole.Button, new() { Name = "Registrar pago completo" }).CountAsync());
                foreach (var label in new[] { "Horas programadas", "Horas remunerables", "Horas no remunerables" })
                    await financeTeacher.GetByText(label, new() { Exact = true }).WaitForAsync();
            }
            await page.GetByRole(AriaRole.Link, new() { Name = "Gastos", Exact = true }).ClickAsync();
            await page.GetByLabel("Nombre de la categoría").FillAsync("Suministros de prueba");
            await page.GetByRole(AriaRole.Button, new() { Name = "Añadir categoría" }).ClickAsync();
            await page.GetByText("Categoría guardada.", new() { Exact = true }).WaitForAsync();
            await page.GetByLabel("Concepto del gasto").FillAsync("Material sintético");
            await page.GetByLabel("Importe del gasto").FillAsync("20.5");
            await page.GetByRole(AriaRole.Button, new() { Name = "Guardar gasto", Exact = true }).ClickAsync();
            await page.GetByText("Gasto guardado.", new() { Exact = true }).WaitForAsync();
            foreach (var width in new[] { 1440, 768, 390 })
            {
                await page.SetViewportSizeAsync(width, 900);
                Assert.True(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth <= innerWidth"));
            }
            await page.GetByRole(AriaRole.Button, new() { Name = "Registrar pago completo" }).ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Confirmar", Exact = true }).ClickAsync();
            await page.GetByText("Pago registrado.", new() { Exact = true }).WaitForAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Anular pago erróneo" }).ClickAsync();
            await page.GetByLabel("Motivo de anulación").FillAsync("Registro de prueba");
            await page.GetByRole(AriaRole.Button, new() { Name = "Confirmar", Exact = true }).ClickAsync();
            await page.GetByText("Registro de pago anulado.", new() { Exact = true }).WaitForAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Corregir gasto", Exact = true }).ClickAsync();
            await page.GetByLabel("Importe corregido").FillAsync("21.75");
            await page.GetByLabel("Motivo del cambio").FillAsync("Precio en factura corregido");
            await page.GetByRole(AriaRole.Button, new() { Name = "Guardar corrección" }).ClickAsync();
            await page.GetByText("Corrección del gasto guardada.", new() { Exact = true }).WaitForAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Anular gasto", Exact = true }).ClickAsync();
            await page.GetByLabel("Motivo del cambio").FillAsync("Documento duplicado");
            await page.GetByRole(AriaRole.Button, new() { Name = "Confirmar anulación del gasto" }).ClickAsync();
            await page.GetByText("Gasto anulado.", new() { Exact = true }).WaitForAsync();
            await page.GetByText("Historial del gasto (2)", new() { Exact = true }).ClickAsync();
            await page.GetByText("Documento duplicado", new() { Exact = true }).WaitForAsync();
            await page.GetByText("Precio en factura corregido", new() { Exact = true }).WaitForAsync();
            await page.GetByRole(AriaRole.Link, new() { Name = "Reglas recurrentes" }).ClickAsync();
            await page.GetByLabel("Categoría de la regla").SelectOptionAsync(new SelectOptionValue { Label = "Suministros de prueba" });
            await page.GetByLabel("Concepto recurrente").FillAsync("Cuota mensual sintética");
            await page.GetByLabel("Importe recurrente").FillAsync("12.50");
            await page.GetByRole(AriaRole.Button, new() { Name = "Crear regla mensual" }).ClickAsync();
            await page.GetByText("Regla guardada.", new() { Exact = true }).WaitForAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Generar gastos pendientes" }).ClickAsync();
            await page.GetByText("Se ha generado 1 gasto pendiente de pago.", new() { Exact = true }).WaitForAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Generar gastos pendientes" }).ClickAsync();
            await page.GetByText("No hay gastos pendientes de generar.", new() { Exact = true }).WaitForAsync();

            await page.SetViewportSizeAsync(1440, 900);
            await page.GetByRole(AriaRole.Link, new() { Name = "Vista previa de cuotas" }).ClickAsync();
            await page.GetByLabel("Fecha del mes de cuotas").FillAsync("2026-09-01");
            await page.GetByRole(AriaRole.Button, new() { Name = "Calcular vista previa" }).ClickAsync();
            await page.GetByText("Total provisional: 38,00 EUR", new() { Exact = true }).WaitForAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Generar borradores" }).ClickAsync();
            await page.GetByText("Borradores listos: 1. Para revisar: 0. Retirados: 0.", new() { Exact = true }).WaitForAsync();
            await page.GetByText("Luis Prueba · 38,00 EUR", new() { Exact = true }).WaitForAsync();
            await page.ReloadAsync();
            await page.GetByLabel("Fecha del mes de cuotas").FillAsync("2026-09-01");
            await page.GetByRole(AriaRole.Button, new() { Name = "Calcular vista previa" }).ClickAsync();
            await page.GetByText("Luis Prueba · 38,00 EUR", new() { Exact = true }).WaitForAsync();
            var dueDate = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(2);
            await page.GetByLabel("Vencimiento común").FillAsync(dueDate.ToString("yyyy-MM-dd"));
            await page.GetByRole(AriaRole.Button, new() { Name = "Emitir borradores listos" }).ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Confirmar emisión" }).ClickAsync();
            await page.GetByText("Cuotas emitidas: 1. Borradores que requieren revisión: 0.", new() { Exact = true }).WaitForAsync();
            await page.GetByText("Luis Prueba · 38,00 EUR", new() { Exact = true }).ClickAsync();
            await page.GetByText($"Vence el {dueDate:dd/MM/yyyy}", new() { Exact = false }).WaitForAsync();
            await page.GetByRole(AriaRole.Link, new() { Name = "Ajustes de cuota" }).ClickAsync();
            await page.GetByLabel("Importe del ajuste").FillAsync("-3");
            await page.GetByLabel("Motivo del ajuste").FillAsync("Corrección de prueba");
            await page.GetByRole(AriaRole.Button, new() { Name = "Revisar ajuste" }).ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Confirmar ajuste" }).ClickAsync();
            await page.GetByText("Ajuste registrado.", new() { Exact = true }).WaitForAsync();
            await page.GetByText("35,00 EUR", new() { Exact = true }).WaitForAsync();
            await page.GetByRole(AriaRole.Link, new() { Name = "Volver a cuotas" }).ClickAsync();
            await page.GetByText("Luis Prueba · 35,00 EUR", new() { Exact = true }).WaitForAsync();
            await page.GetByText("Luis Prueba · 35,00 EUR", new() { Exact = true }).ClickAsync();
            await page.GetByRole(AriaRole.Link, new() { Name = "Cargos por altas posteriores" }).ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Preparar cargos" }).ClickAsync();
            await page.GetByText("No hay sesiones adicionales pendientes.", new() { Exact = true }).WaitForAsync();
            await page.GetByRole(AriaRole.Link, new() { Name = "Volver a cuotas" }).ClickAsync();
            await page.GetByText("Luis Prueba · 35,00 EUR", new() { Exact = true }).ClickAsync();
            await page.GetByRole(AriaRole.Link, new() { Name = "Registrar cobro completo" }).ClickAsync();
            await page.GetByLabel("Método de cobro").SelectOptionAsync(new SelectOptionValue { Label = "Bizum" });
            await page.GetByRole(AriaRole.Button, new() { Name = "Revisar cobro" }).ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Confirmar cobro" }).ClickAsync();
            await page.GetByText("Cuota saldada.", new() { Exact = true }).WaitForAsync();
            await page.GetByText("Bizum · 35,00 EUR", new() { Exact = false }).WaitForAsync();
            var paymentPage = page.Url;
            var proofLink = await page.GetByRole(AriaRole.Link, new() { Name = "Ver justificante" }).GetAttributeAsync("href");
            await page.GetByRole(AriaRole.Link, new() { Name = "Volver a cuotas" }).ClickAsync();
            await page.GetByText("Luis Prueba · 35,00 EUR", new() { Exact = true }).ClickAsync();
            await page.GetByRole(AriaRole.Link, new() { Name = "Historial de cobros" }).WaitForAsync();
            await page.GetByRole(AriaRole.Link, new() { Name = "Control anual", Exact = true }).ClickAsync();
            await page.GetByLabel("Fecha del mes inicial").FillAsync("2026-09-01");
            await page.GetByRole(AriaRole.Button, new() { Name = "Mostrar 12 meses" }).ClickAsync();
            await page.GetByRole(AriaRole.Link, new() { Name = "Luis Prueba, septiembre 2026: Pagada" }).WaitForAsync();
            await page.SetViewportSizeAsync(390, 844);
            Assert.True(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth <= innerWidth"));
            await page.SetViewportSizeAsync(1440, 900);
            await page.GetByRole(AriaRole.Link, new() { Name = "Caja", Exact = true }).ClickAsync();
            var receipt = page.GetByRole(AriaRole.Row).Filter(new() { HasText = "Luis Prueba" });
            await receipt.GetByRole(AriaRole.Cell, new() { Name = "Bizum", Exact = true }).WaitForAsync();
            await receipt.GetByRole(AriaRole.Cell, new() { Name = "35,00 EUR", Exact = true }).WaitForAsync();
            var cashProof = receipt.GetByRole(AriaRole.Link, new() { Name = "Ver justificante" });
            Assert.Equal(proofLink, await cashProof.GetAttributeAsync("href"));
            await cashProof.ClickAsync();
            var proof = page.GetByRole(AriaRole.Article, new() { Name = "Justificante interno de cobro" });
            await proof.GetByText("35,00 EUR", new() { Exact = true }).WaitForAsync();
            await proof.GetByText("Luis Prueba", new() { Exact = true }).WaitForAsync();
            await page.EvaluateAsync("window.print = () => document.body.dataset.printRequested = 'yes'");
            await page.GetByRole(AriaRole.Button, new() { Name = "Imprimir" }).ClickAsync();
            await Assertions.Expect(page.Locator("body")).ToHaveAttributeAsync("data-print-requested", "yes");
            await page.EmulateMediaAsync(new() { Media = Media.Print });
            Assert.False(await page.GetByRole(AriaRole.Button, new() { Name = "Imprimir" }).IsVisibleAsync());
            Assert.True(await proof.IsVisibleAsync());
            await page.EmulateMediaAsync(new() { Media = Media.Screen });
            await page.GotoAsync(paymentPage);
            await page.GetByRole(AriaRole.Button, new() { Name = "Anular cobro", Exact = true }).ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Confirmar anulación" }).ClickAsync();
            await Assertions.Expect(page.GetByLabel("Motivo de la anulación")).ToHaveAttributeAsync("aria-invalid", "true");
            await page.GetByLabel("Motivo de la anulación").FillAsync("Registro incorrecto de prueba");
            await page.GetByRole(AriaRole.Button, new() { Name = "Confirmar anulación" }).ClickAsync();
            await page.GetByText("Cobro anulado.", new() { Exact = true }).WaitForAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Revisar cobro" }).WaitForAsync();
            await page.GetByRole(AriaRole.Link, new() { Name = "Control anual", Exact = true }).ClickAsync();
            await page.GetByLabel("Fecha del mes inicial").FillAsync("2026-09-01");
            await page.GetByRole(AriaRole.Button, new() { Name = "Mostrar 12 meses" }).ClickAsync();
            await page.GetByRole(AriaRole.Link, new() { Name = "Luis Prueba, septiembre 2026: Pendiente" }).WaitForAsync();
            await page.GetByRole(AriaRole.Link, new() { Name = "Caja", Exact = true }).ClickAsync();
            await receipt.GetByText("Anulado", new() { Exact = true }).WaitForAsync();
            await page.GetByText("Total recibido", new() { Exact = true }).Locator("..").GetByText("0,00 EUR", new() { Exact = true }).WaitForAsync();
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
            await page.GetByLabel("Mes inicial").FillAsync("2026-09-01");
            await page.GetByLabel("Mes final").FillAsync("2026-09-01");
            await page.GetByRole(AriaRole.Button, new() { Name = "Mostrar estadísticas" }).ClickAsync();
            await page.GetByText("septiembre 2026 – septiembre 2026", new() { Exact = true }).WaitForAsync();
            var monthlyStatistics = page.GetByRole(AriaRole.Table, new() { Name = "Evolución económica mensual" });
            await monthlyStatistics.GetByRole(AriaRole.Cell, new() { Name = "35,00 EUR", Exact = true }).WaitForAsync();
            await page.GetByRole(AriaRole.Heading, new() { Name = "Margen directo por servicio" }).WaitForAsync();
            await page.GetByRole(AriaRole.Heading, new() { Name = "Margen directo por grupo" }).WaitForAsync();
            foreach (var width in new[] { 1440, 768, 390 })
            {
                await page.SetViewportSizeAsync(width, 900);
                Assert.True(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth <= innerWidth"));
            }
            await page.SetViewportSizeAsync(1440, 900);
            await page.GetByRole(AriaRole.Link, new() { Name = "Cierre mensual", Exact = true }).ClickAsync();
            await page.GetByRole(AriaRole.Heading, new() { Name = "Cierre mensual", Exact = true }).WaitForAsync();
            await page.GetByLabel("Mes a consultar").FillAsync("2026-08");
            await page.GetByRole(AriaRole.Button, new() { Name = "Consultar periodo" }).ClickAsync();
            await page.GetByRole(AriaRole.Heading, new() { Name = "agosto 2026" }).WaitForAsync();
            await page.GetByText("No hay incidencias bloqueantes.").WaitForAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Cerrar periodo", Exact = true }).ClickAsync();
            await page.GetByLabel("Motivo obligatorio").FillAsync("Cierre del periodo de prueba");
            await page.GetByRole(AriaRole.Button, new() { Name = "Confirmar cierre", Exact = true }).ClickAsync();
            await page.GetByText("Periodo cerrado", new() { Exact = true }).WaitForAsync();
            await page.GetByText("Cierre 1 ·", new() { Exact = false }).ClickAsync();
            await page.GetByRole(AriaRole.Heading, new() { Name = "Valores al cierre 1" }).WaitForAsync();
            foreach (var width in new[] { 1440, 768, 390 })
            {
                await page.SetViewportSizeAsync(width, 900);
                Assert.True(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth <= innerWidth"));
            }
            await page.GetByRole(AriaRole.Button, new() { Name = "Reabrir periodo", Exact = true }).ClickAsync();
            await page.GetByLabel("Motivo obligatorio").FillAsync("Revisión auditada");
            await page.GetByRole(AriaRole.Button, new() { Name = "Confirmar reapertura" }).ClickAsync();
            await page.GetByText("Periodo abierto", new() { Exact = true }).WaitForAsync();
            await page.GetByText("Reapertura del cierre 1 ·", new() { Exact = false }).WaitForAsync();

            await page.GetByRole(AriaRole.Link, new() { Name = "Cambiar de academia" }).ClickAsync();
            await page.SetViewportSizeAsync(390, 844);
            await page.GetByRole(AriaRole.Link, new() { Name = "sur" }).ClickAsync();
            await page.GetByRole(AriaRole.Heading, new() { Name = "Academia Sur" }).WaitForAsync();
            Assert.Equal(0, await page.GetByRole(AriaRole.Heading, new() { Name = "Resumen de la academia" }).CountAsync());
            Assert.True(await page.GetByRole(AriaRole.Navigation, new() { Name = "Accesos del profesor" }).IsVisibleAsync());
            await page.GetByRole(AriaRole.Button, new() { Name = "Abrir menú" }).ClickAsync();
            Assert.Equal(0, await page.GetByRole(AriaRole.Link, new() { Name = "Vista previa de cuotas" }).CountAsync());
            Assert.Equal(0, await page.GetByRole(AriaRole.Link, new() { Name = "Estadísticas" }).CountAsync());
            Assert.Equal(0, await page.GetByRole(AriaRole.Link, new() { Name = "Cierre mensual" }).CountAsync());
            await page.Keyboard.PressAsync("Escape");
            Assert.Equal(0, await page.GetByRole(AriaRole.Button, new() { Name = "Guardar nombre" }).CountAsync());
            await page.GetByRole(AriaRole.Link, new() { Name = "Cambiar de academia" }).ClickAsync();
            await page.GetByRole(AriaRole.Link, new() { Name = "norte" }).ClickAsync();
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
            var saveName = page.GetByRole(AriaRole.Button, new() { Name = "Guardar nombre" });
            await saveName.WaitForAsync();
            var invalidLogout = await page.APIRequest.PostAsync(url + "/account/logout");
            Assert.Equal(400, invalidLogout.Status);

            var academyUrl = url + $"/academy/{north.Id}";
            var sameSession = await page.Context.NewPageAsync();
            await using var separateBrowser = await browser.NewContextAsync();
            var separateSession = await separateBrowser.NewPageAsync();
            await separateSession.GotoAsync(url);
            await SignInOwnerAsync(separateSession, ownerKey);
            await separateSession.GetByRole(AriaRole.Link, new() { Name = "norte" }).ClickAsync();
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
            await separateSession.GetByRole(AriaRole.Heading, new() { Name = "Centro Norte desde otra sesión" }).WaitForAsync();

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
                    await localPage.GetByRole(AriaRole.Button, new() { Name = "Guardar nombre" }).WaitForAsync();
                    await localPage.GotoAsync(localUrl + "/account/security");
                    await localPage.GetByRole(AriaRole.Link, new() { Name = "norte" }).WaitForAsync();
                    await localPage.GetByRole(AriaRole.Button, new() { Name = "Salir" }).ClickAsync();
                    await localPage.GetByLabel("Correo electrónico").FillAsync("other@example.invalid");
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
                await tab.GetByLabel("Correo electrónico").FillAsync(email);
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

            static Task TrySaveFromRevokedPage(IPage tab) => tab.EvaluateAsync("""
                () => Array.from(document.querySelectorAll('button'))
                    .find(button => button.textContent.trim() === 'Guardar nombre')?.click()
                """);
        }
        finally
        {
            if (!server.HasExited) server.Kill(entireProcessTree: true);
            await server.WaitForExitAsync();
        }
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
}
