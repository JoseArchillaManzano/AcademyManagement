# Base de datos de demostración y prueba manual

## Preparación inicial en Windows

1. Identifica la base de demostración en pgAdmin, en el servidor local de AcademyManagement. En este equipo es `127.0.0.1:55432`, con el rol `academy`. Si `academy_demo` está vacía, úsala directamente. Si ya tiene la academia `demo-local`, consérvala y utiliza una base vacía con sufijo, por ejemplo `academy_demo_2`. Si necesitas crear esa segunda base, ejecuta `CREATE DATABASE academy_demo_2 OWNER academy;` desde Query Tool conectado a la base de mantenimiento `postgres`, como sentencia independiente.
2. Detén la depuración de Visual Studio. Abre PowerShell en la carpeta de la solución y ejecuta el bloque. Cambia `$demoDatabase` al nombre vacío elegido. El bloque reutiliza los datos de conexión guardados por Visual Studio en esta terminal y solicita solo la contraseña del propietario de la nueva demo.

```powershell
$demoDatabase = 'academy_demo_2'
$secretsPath = Join-Path $env:APPDATA 'Microsoft/UserSecrets/AcademyManagement-local/secrets.json'
$secrets = Get-Content -LiteralPath $secretsPath -Raw | ConvertFrom-Json
$stored = $secrets.'ConnectionStrings:Academy'
if (!$stored) { $stored = $secrets.ConnectionStrings.Academy }
if (!$stored) { throw 'Configura ConnectionStrings:Academy en los secretos de usuario de Academy.Web.' }
$connection = [System.Data.Common.DbConnectionStringBuilder]::new()
$connection.set_ConnectionString($stored)
$connection['Database'] = $demoDatabase
$secret = Read-Host 'Elige la contraseña del propietario demo con mayúscula, minúscula, número y símbolo' -AsSecureString
try {
    $env:ASPNETCORE_ENVIRONMENT = 'Development'
    $env:DOTNET_ENVIRONMENT = 'Development'
    $env:ConnectionStrings__Academy = $connection.get_ConnectionString()
    $env:Bootstrap__Password = [System.Net.NetworkCredential]::new('', $secret).Password
    dotnet build -c Release src/Academy.Web
    if ($LASTEXITCODE -ne 0) { throw 'No compiló' }
    dotnet run -c Release --no-build --no-launch-profile --project src/Academy.Web -- seed-demo
    if ($LASTEXITCODE -ne 0) { throw 'La muestra no se completó' }
} finally {
    Remove-Item Env:Bootstrap__Password,Env:ConnectionStrings__Academy -ErrorAction SilentlyContinue
}
```

El comando admite `academy_demo` o `academy_demo_<sufijo alfanumérico>`, solo en Development y con host local. Rechaza una base que ya tenga cuentas o academias. Si una ejecución falla después de comenzar, conserva el error y genera en otra base demo vacía. El comando sin argumentos prepara la muestra completa. El script anterior `Start-AcademyDemo.ps1` sigue disponible para su muestra básica.

Al acabar copiar o guardar el resumen de importes sintéticos que imprime el comando. Sirve de valores esperados específicos para el día de generación. La fecha real de emisión y cobro se conserva, incluso para cuotas de meses anteriores. Los vencimientos son del día de generación. Las cuotas pendientes pasan a vencidas el día siguiente. No se debe cambiar el reloj del sistema ni editar el histórico para simular vencidos.

## Arrancar con F5 y volver al desarrollo habitual

1. En Visual Studio, haz clic derecho en el proyecto `Academy.Web` y abre **Administrar secretos de usuario**. En `ConnectionStrings:Academy`, apunta `Database=` al nombre que acabas de poblar. Conserva el host, puerto, usuario y contraseña de PostgreSQL.
2. Pulsa **F5** e inicia sesión como `demo-owner@example.invalid` con la contraseña elegida durante la generación. Selecciona **Academia demostración**. Si MFA está habilitado en desarrollo, sigue la configuración habitual.
3. Para volver a los datos habituales, detén la depuración, restaura `Database=academy` en la misma cadena y pulsa F5 de nuevo. Los demás valores de la conexión se conservan.

## Restauración de un escenario

1. Detén la depuración. En pgAdmin, haz clic derecho en la base demo poblada y elige **Backup**. Selecciona **Custom** y guarda el archivo fuera del repositorio. [Documentación de Backup](https://www.pgadmin.org/docs/pgadmin4/latest/backup_dialog.html)
2. Para repetir las pruebas, elige otra base demo vacía. Haz clic derecho en esa base y elige **Restore**. Selecciona el archivo Custom y deja desactivados **Clean before restore** e **Include CREATE DATABASE statement**. [Documentación de Restore](https://www.pgadmin.org/docs/pgadmin4/latest/restore_dialog.html)
3. Apunta Visual Studio a la copia restaurada y pulsa F5. La cuenta, la contraseña y las fechas vuelven al estado de la copia.

La [consulta de comprobación](../scripts/sql/02-comprobar-demo.sql) solo lee datos. Ejecútala sobre la base demo para confirmar el volumen inicial. El generador usa los mismos servicios académicos y económicos que la aplicación.

## Recorrido inicial sin modificar datos

| Vista | Qué comprobar | Resultado esperado |
|---|---|---|
| Alumnos | Buscar Agata, paginar, consultar ficha y filtrar activos | 80 alumnos, dos bajas, cuatro altas recientes. |
| Profesores | Buscar y abrir un profesor | Seis docentes y sus tarifas ficticias de 12 a 17 €/h. |
| Grupos y aulas | Consultar horario semanal | Doce grupos, cuatro aulas, varias clases a la vez lunes y miércoles a partir de las 16:00. |
| Matrículas | Alumno Demo 001 | Dos grupos compatibles. |
| Agenda | Mes anterior, abrir clases pasadas y futuras | Asistencias presentes, ausentes, justificadas y sin registrar. Festivo en el mes más antiguo. |
| Cuotas y cobros | Mes antiguo, actual y siguientes | Emitidas, pagadas, pendientes y borradores. Comparar importes con consola. |
| Control anual | Elegir mes más antiguo, filtrar deuda, abrir cuota | Suma de importes de los meses seleccionados, conserva periodo y selectores. |
| Pagos a profesores | Consultar dos meses anteriores y actual | Aprobadas, pagadas, pendientes y por aprobar, según avance del generador. |
| Gastos | Revisar Movimientos, recurrentes y categorías | Alquiler de 480 €, materiales 35 €, suministros 85 € por mes. |
| Caja | Hoy, buscar y aplicar filtros | Importes del resumen, cobros y devolución, anulación con motivo. |
| Estadísticas | Consultar meses anteriores y actual | Coste y devengo en el mes de obligación. Cobros por fecha efectiva de hoy. |
| Cierre mensual | Mes más antiguo y anterior | Si todas las condiciones están satisfechas, mes más antiguo cerrado. El anterior queda abierto. Si el cierre se bloqueó, el generador muestra los motivos. |

## Escenarios de escritura sobre copia

- Cuotas. Seleccionar una pendiente, registrar el cobro completo y comprobar saldo cero en Control anual. Anular con motivo y confirmar la restauración del saldo y la corrección del día original en Caja.
- Compensaciones. En el mes siguiente hay una clase cancelada con cuotas pagadas y pendientes. Revisar la devolución sintética y las compensaciones sin aplicar. Preparar y emitir una cuota suficiente del mes posterior del mismo alumno, aplicar una compensación y comprobar el saldo sin nuevo cobro.
- Gastos. Crear un gasto de 20,50 €, pulsar guardar y revisar pago, cancelar el segundo paso y verificar que sigue pendiente. Registrar el pago y anularlo. Verificar historial.
- Profesores. Consultar el mes anterior, revisar y aprobar la liquidación que queda en borrador y registrar su pago. Verificar salida en estadísticas, no en Caja de alumnos.
- Recuperaciones. Buscar una falta justificada del mes anterior y reservar plaza compatible futura, si el derecho sigue vigente. Si no hay derechos elegibles, registrar una falta justificada reciente en una clase iniciada.
- Cierre. Probar resolver incidencias del mes anterior. No cerrar el mes actual. Verificar que se puede cobrar una obligación antigua en un periodo de caja abierto. Para anular un cobro de caja cerrada se aplica el flujo de reapertura.

Registrar cada incidencia con vista, fecha, alumno o concepto demo, pasos, resultado esperado y obtenido. Captura solo cuando ayude a explicar un problema. Conservar pruebas automatizadas para garantías críticas.

## Validación de integración

Release compiló sin errores ni avisos. En PostgreSQL 16 temporal, una generación del 22 de diciembre de 2026 creó 80 alumnos, 6 profesores, 12 grupos, 4 aulas, 84 matrículas, 504 sesiones, 80 marcas de asistencia y 12 derechos de recuperación. Se verificaron 226 cuotas emitidas, 160 borradores, 181 cobros vigentes, un cobro anulado, una devolución, 9 gastos, 18 liquidaciones, 5 pagos docentes y un periodo cerrado. Los servicios devolvieron 9.284,50 € recibidos, 4,50 € devueltos y 9.280,00 € netos en Caja para ese día.

La repetición rechazó la base poblada y el comando rechazó un nombre de base ajeno a la demo. Se comprobó una copia Custom con `pg_dump` y su restauración con `pg_restore` en otra base temporal, con los mismos recuentos. La aceptación visual queda para las pruebas manuales del propietario.

## Demo histórica de doce meses

La demo funcional se genera con `seed-demo`. La histórica utiliza `seed-demo historical` y cubre los doce meses completos anteriores al mes de ejecución. El mes en curso sirve de apoyo para probar borradores y actividad pendiente. El comando imprime el intervalo concreto y un resumen mensual para comparar con Estadísticas y Cierre mensual.

1. En pgAdmin, conectado al PostgreSQL local de AcademyManagement, crea `academy_demo_historica` con el mismo propietario que la base de desarrollo. Si la base ya está creada, comprueba que esté vacía. Detén Visual Studio mientras se genera la muestra.
2. En el bloque PowerShell de preparación inicial, usa `$demoDatabase = 'academy_demo_historica'` y sustituye el final de la orden de ejecución por `-- seed-demo historical`. Elige una contraseña para el propietario demo cuando PowerShell la solicite.
3. En **Academy.Web → Administrar secretos de usuario**, cambia únicamente `Database=` de `ConnectionStrings:Academy` a `academy_demo_historica`. Arranca con **F5** e inicia sesión como `demo-owner@example.invalid` con la contraseña que elegiste. El proceso web usa la hora real.
4. Guarda una copia desde pgAdmin antes de hacer pruebas de escritura y utiliza el apartado de restauración para probar desde una copia. Para volver a tu base habitual, restaura en los secretos el nombre anterior y reinicia Visual Studio.

| Escenario | Referencia para la prueba manual |
|---|---|
| Matrículas y ocupación | Ágata Demo 001 y el grupo Refuerzo general 1. Compara con Inglés 4, sin matrículas. Busca Alumno Demo 080 para una matrícula que empieza a mitad de mes y un cambio programado. |
| Asistencia y recuperaciones | Consulta los lunes y miércoles del primer mes y las recuperaciones en la ficha de sus alumnos. Contrasta los datos con julio o agosto en Estadísticas. |
| Caja y compensaciones | Tercer mes de la muestra. Busca la cancelación puntual y la devolución externa con referencia `HIST-DEV-01`. El primer mes incluye un cobro anulado. |
| Cuotas vencidas y cobros posteriores | Compara los dos primeros meses en Control anual y Caja. Usa el mes siguiente al actual para revisar la preparación tras el cambio programado de matrícula. |
| Docentes | Profesor demo 02 y Profesor demo 04 tienen pagos de distintos periodos. Consulta la liquidación de Profesor demo 02 del segundo mes para ver una anulación. |
| Gastos | En el primer mes, busca Material del mes corregido, el Mantenimiento anulado y Electricidad del mes, pagada el mes siguiente. |
| Cierre mensual | Compara los cierres históricos con los dos últimos meses completos. El penúltimo queda abierto y el último conserva una aprobación docente pendiente. |

### Muestra de validación en PostgreSQL 16

Generación de referencia del 22/12/2026, con actividad de diciembre de 2025 a noviembre de 2026. La muestra produjo 919 cuotas emitidas, 743 cobros históricos registrados, 375 derechos de recuperación y diez meses cerrados. En Caja hay efectivo, transferencia y Bizum, un cobro anulado y una devolución externa. Se comprobaron cuatro cobros de un mes anterior y un gasto abonado después del mes de devengo.

- **Octubre de 2026** queda abierto y listo para cerrar. **Noviembre de 2026** contiene una liquidación que bloquea el cierre.
- **Julio y agosto de 2026** tienen un resultado operativo de −524 € y −543 €, respectivamente, con flujo de caja positivo.
- **Enero de 2027** tiene 77 borradores listos y el de **Alumno Demo 080** desactualizado. Compruébalo antes de actualizar la preparación de cuotas.
- En **Recuperaciones** existe una reserva futura, una completada y una pendiente de revisión, además de derechos disponibles.

La demo funcional también se completó en una base aislada. La compilación Release terminó correctamente y las 81 pruebas de regresión sin navegador pasaron. PostgreSQL rechazó 20 casos en la primera ejecución por el límite de conexiones del servidor temporal. Los casos afectados pasaron al repetirlos con mayor capacidad. Se excluyó el recorrido Playwright.

Se comprobó la fecha real con el proveedor normal y se arrancó el perfil Development. La comprobación HTTP de inicio de sesión quedó limitada por los permisos del entorno automatizado sobre el almacén de claves de ASP.NET Core. El PostgreSQL habitual no respondía en el puerto 55432 durante la validación. Los datos se generaron en un servidor temporal y la base de uso manual se prepara con los pasos anteriores.
