# AcademyManagement

Aplicación de gestión académica y económica para una academia piloto de 50–100 alumnos. La Fase 1 incorpora identidad, selección de academia, administración básica y aislamiento de datos. El estado de aceptación está en [el roadmap](docs/07-development-roadmap.md).

## Ejecución local en Windows

Ejecuta los comandos desde la carpeta que contiene AcademyManagement.sln. Requiere el SDK indicado en global.json y PostgreSQL 16. Para el flujo con contenedores, inicia Docker Desktop con un motor Linux disponible. Si el cliente está instalado por usuario y falta en PATH, añade a la sesión el directorio resources/bin de esa instalación.

En una **instalación nueva** de desarrollo, prepara una credencial aleatoria para el volumen. Para reutilizar un volumen, conserva su credencial original. El puerto local es 5433.

```powershell
$env:POSTGRES_PASSWORD = [Guid]::NewGuid().ToString('N') + [Guid]::NewGuid().ToString('N')
docker compose -p academymanagement-dev up -d --wait postgres
dotnet user-secrets set 'ConnectionStrings:Academy' "Host=127.0.0.1;Port=5433;Database=academy;Username=academy;Password=$env:POSTGRES_PASSWORD" --project src/Academy.Web
dotnet tool restore
dotnet restore
dotnet build -c Release
dotnet run -c Release --no-build --project src/Academy.Web -- migrate
```

También puedes configurar ConnectionStrings:Academy en user-secrets para apuntar a una base PostgreSQL local dedicada. El comando migrate aplica las migraciones de directorio y negocio en orden. La aplicación web arranca sin modificar el esquema.

### Base local con datos de demostración

Para validar entregas manualmente con matrículas, sesiones y escenarios económicos, usa la [guía de la demostración completa](docs/14-demo-manual.md). Los pasos siguientes describen el script de demostración básica.

En PostgreSQL local, crea una base vacía dedicada. En pgAdmin puedes ejecutar `CREATE DATABASE academy_demo;` desde la base `postgres`. Usa un rol con permisos para migrar esa base.

Desde la raíz de la solución, ejecuta el script y facilita las dos contraseñas cuando se soliciten.

```powershell
.\scripts\Start-AcademyDemo.ps1
# Si tu PostgreSQL escucha en otro puerto o usas otro rol:
.\scripts\Start-AcademyDemo.ps1 -Port 55432 -DatabaseUser academy
```

El script compila, aplica las migraciones, prepara la academia `demo-local` y arranca la web en `http://localhost:5258`. Entra con `propietario@example.invalid` y la contraseña de propietario elegida. Puedes indicar otro correo con `-OwnerEmail` al preparar una base nueva. Repetir el script conserva los datos y la contraseña existentes. Usa `-PrepareOnly` si vas a lanzar la web desde Visual Studio.

Para guardar la conexión de forma persistente en Visual Studio, usa **Administrar secretos de usuario** sobre `Academy.Web` y añade `ConnectionStrings:Academy` con tu host, puerto, base, usuario y contraseña. El script usa variables de proceso temporales. La carga sintética solo admite PostgreSQL local en Development y una base cuyo nombre termine en `_demo`.

La demo incluye 80 alumnos, cuatro meses con cuotas pagadas, pendientes y vencidas, meses sin cuota, movimientos en Caja, tres profesores y doce gastos. En Control anual selecciona un mes inicial anterior si quieres ver los cuatro meses en un mismo periodo. Las liquidaciones, las compensaciones y la agenda quedan disponibles para probar sus flujos desde la aplicación.

## Primera academia y propietario

En PowerShell, introduce la contraseña de la nueva cuenta de forma oculta. Reemplaza el correo de ejemplo por el del destinatario autorizado. Para nuevas academias se usa EUR y Europe/Madrid.

```powershell
$credential = Get-Credential -UserName 'propietario@example.invalid' -Message 'Primera cuenta de la academia'
$env:Bootstrap__Password = $credential.GetNetworkCredential().Password
try {
    dotnet run -c Release --no-build --project src/Academy.Web -- bootstrap piloto 'Academia piloto' $credential.UserName
} finally {
    Remove-Item Env:Bootstrap__Password
}
dotnet run -c Release --no-build --project src/Academy.Web --launch-profile https
```

Abre la dirección HTTPS que muestra el host. Usa el correo y la contraseña del bootstrap y elige una academia. El propietario puede editar su nombre y asignar profesores. Repetir el bootstrap con la misma academia y propietario preserva la contraseña.

## Sesiones de acceso

La sesión dura ocho horas desde que se inicia. El botón «Salir» revoca ese inicio de sesión en las pestañas que lo comparten. Recuperar la contraseña invalida los inicios de sesión anteriores de la cuenta. Ambos cambios se aplican en la siguiente petición o acción de cada pestaña. Antes de actualizar, aplica las migraciones `AccountSignIns` y `OwnerMfaRecoveryAudit` con el comando habitual `migrate`, e inicia sesión de nuevo. Fuera de desarrollo, las cookies de acceso requieren HTTPS.

En Development, el acceso usa usuario (o el correo de inicio de sesión existente) y contraseña para facilitar las pruebas. Para probar también el autenticador en Development, activa `Authentication__RequireMfaInDevelopment=true` antes de arrancar la aplicación. En los demás entornos, el propietario debe configurar un autenticador y guardar sus códigos de recuperación. Si pierde ambos, un operador local autorizado puede iniciar el restablecimiento según el [procedimiento operativo de MFA](docs/13-owner-mfa-recovery.md).

## Activación y recuperación

El operador local verifica la identidad del destinatario, ejecuta el comando siguiente en una terminal privada y entrega el código por el canal privado acordado. La emisión es una operación sobre la identidad global y requiere acceso local de operador. El código caduca en una hora y queda invalidado tras un cambio de contraseña. El usuario abre **Activar o recuperar mi cuenta** en la página de acceso e introduce el mismo nombre de usuario (o el correo de inicio de sesión existente). No es necesario crear un correo para cada profesor. El operador solo emite códigos para cuentas con alguna membresía activa. Evita redirigir la salida del comando a registros.

```powershell
dotnet run -c Release --no-build --project src/Academy.Web -- issue-token maria.garcia
```

## Recuperación de sesiones tras una interrupción

Con PostgreSQL iniciado, ejecuta el comando desde la carpeta de la solución. Usa el identificador de la academia, el correo de un propietario con acceso vigente y, si falta un periodo anterior, el primer mes que necesite recuperación en formato AAAA-MM.

```powershell
dotnet run -c Release --project src/Academy.Web -- catch-up-sessions piloto propietario@example.invalid 2026-09
```

Si omites el mes inicial, el comando empieza en el mes local actual. Prepara meses completos hasta el que contiene la fecha local de hoy más 60 días. Añade sesiones pasadas que falten y actualiza las futuras. Cada mes se confirma por separado. Tras resolver un error o interrumpir la ejecución, repite el comando con los mismos argumentos. El resultado muestra los cambios por mes.

## Programación diaria de sesiones

La programación está deshabilitada por defecto. Con la base de desarrollo migrada, activa el servicio y configura la academia y el correo de un propietario con acceso vigente. El identificador de la academia es el GUID de la URL después de /academy/. Usa valores de tu entorno en los comandos siguientes.

```powershell
dotnet user-secrets set 'SessionAutomation:Academies:0:AcademyId' 'GUID-DE-LA-ACADEMIA' --project src/Academy.Web
dotnet user-secrets set 'SessionAutomation:Academies:0:OwnerEmail' 'propietario@example.invalid' --project src/Academy.Web
dotnet user-secrets set 'SessionAutomation:Enabled' 'true' --project src/Academy.Web
```

Reinicia la aplicación. Hangfire registra una ejecución diaria a las 02:00 UTC y pone una ejecución en cola al arrancar. PostgreSQL conserva la cola y el último mes local confirmado de cada academia. A partir de ese mes se recuperan las sesiones que puedan faltar y se prepara el horizonte habitual. Para cubrir meses anteriores a la primera ejecución o revisar meses reabiertos, usa el mantenimiento manual. Hangfire también revisa al arrancar y cada minuto las tareas pendientes que se registran con cambios académicos. Agenda muestra el mes pendiente y las incidencias, incluso si la automatización está desactivada. [Reconciliación de Agenda](docs/adr/015-agenda-reconciliation.md)

En el primer arranque habilitado, el proveedor crea o actualiza su esquema separado hangfire. La conexión debe tener los permisos necesarios para preparar ese esquema. Usa la misma configuración en las réplicas que compartan la base de datos. Para detener la automatización, establece SessionAutomation:Enabled en false y reinicia. Los cambios de lista se aplican al reiniciar un host con el servicio habilitado.

## Programación mensual de borradores

Si la automatización ya está habilitada para la academia, establece el día elegido del mes local. El valor puede ser del 1 al 28 para que exista en todos los meses. Este ejemplo usa el día 5 para la academia del índice 0.

```powershell
dotnet user-secrets set 'SessionAutomation:Academies:0:DraftDay' '5' --project src/Academy.Web
```

Reinicia la aplicación. Hangfire comprueba si hay meses pendientes al arrancar y cada día a las 02:00 UTC. El primer mes elegible es el mes local de la primera ejecución con esta opción activa. Si se detuvo el host, se procesan los meses vencidos desde el último avance registrado. Se generan borradores en la vista previa de cuotas. El propietario revisa las tarifas, elige el vencimiento y confirma la emisión.

Para pausar solo esta tarea, elimina DraftDay de la configuración de esa academia y reinicia. Si la vuelves a activar, el servicio retoma el primer mes pendiente. Para revisar un mes anterior a la habilitación inicial, usa Generar borradores en la vista previa de cuotas.

## Generación mensual de gastos recurrentes

Desde **Económica → Gastos → Reglas recurrentes**, el propietario puede generar las ocurrencias pendientes. Para programarlas mediante Hangfire, habilita la automatización y añade esta opción a la entrada de la academia que ya tiene configurados `AcademyId` y `OwnerEmail`. El ejemplo usa el índice 0.

```powershell
dotnet user-secrets set 'SessionAutomation:Academies:0:ExpensesEnabled' 'true' --project src/Academy.Web
```

Al arrancar y cada día a las 02:00 UTC se generan los gastos vencidos en la zona de la academia. La tarea se puede repetir y conserva una ocurrencia por regla y mes. Para pausar solo esta generación automática, retira la opción de la academia y reinicia. El propietario conserva el botón para generación manual.

## Verificación

Las pruebas de integración y navegador crean sus propias bases y datos sintéticos. De forma predeterminada usan Testcontainers y PostgreSQL 16. Para ejecutarlas con PostgreSQL local, configura ACADEMY_TEST_POSTGRES con la conexión a una instancia de pruebas con permiso de crear bases. Cada prueba crea y elimina exclusivamente su propia base de nombre aleatorio.

```powershell
# Usar Microsoft Edge instalado para Playwright
$env:ACADEMY_BROWSER_CHANNEL = 'msedge'
dotnet test -c Release --no-build
```

Como alternativa, instala el Chromium de Playwright con el script playwright.ps1 del directorio de compilación de Academy.EndToEndTests y deja ACADEMY_BROWSER_CHANNEL sin definir. Las pruebas cubren migración desde cero, bootstrap repetido, altas, activación, permisos, escritura concurrente desactualizada, FK cruzada, cambio de academia, revocación en página abierta y cierre de sesión.

## Índice
- [Visión y alcance](docs/00-project-overview.md)
- [Requisitos funcionales](docs/01-functional-requirements.md)
- [Reglas de negocio](docs/02-business-rules.md)
- [Modelo de datos](docs/03-database-design.md)
- [Arquitectura](docs/04-technical-architecture.md)
- [Permisos](docs/05-roles-and-permissions.md)
- [Interfaz](docs/06-ui-design.md)
- [Roadmap](docs/07-development-roadmap.md)
- [Pruebas](docs/08-testing-strategy.md)
- [Despliegue](docs/09-deployment.md)
- [Decisiones pendientes](docs/10-open-decisions.md)
- [ADR](docs/adr/README.md)

Las reglas confirmadas tienen prioridad sobre propuestas técnicas. Si hay contradicciones, no resolverlas silenciosamente: documentarlas y consultar al propietario del proyecto. Los ejemplos no son datos reales ni tarifas adicionales confirmadas.
