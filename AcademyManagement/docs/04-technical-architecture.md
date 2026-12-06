# Arquitectura técnica

## Stack
.NET 10, ASP.NET Core, Blazor Web App Interactive Server + MudBlazor, EF Core/Npgsql, PostgreSQL, ASP.NET Core Identity, Hangfire (almacenamiento PostgreSQL compatible a verificar), Caddy, Docker Compose. xUnit, Testcontainers PostgreSQL, Playwright. ILogger + Serilog opcional, ClosedXML para Excel, QuestPDF previa revisión de licencia, validadores propios o FluentValidation previa revisión de licencia/versión. GitLab CI o GitHub Actions según repositorio. Verificar SDK y compatibilidades con documentación oficial al implementar; no fijar versiones inventadas.

## Estructura
```text
AcademyManagement.sln (o .slnx si se acuerda)
src/
  Academy.Domain/         Common, Academies, Students, Teachers, Academic, Scheduling, Enrollments, Attendance, Billing, Finance
  Academy.Application/    Abstractions, Common, Features/<módulo>/<caso de uso>
  Academy.Infrastructure/ Persistence/Configurations, Migrations, Identity, Tenancy, BackgroundJobs, Documents
  Academy.Web/            Components/Layout, Pages, Shared, Authorization, Endpoints, wwwroot
 tests/
  Academy.Domain.Tests/
  Academy.Application.Tests/
  Academy.IntegrationTests/
  Academy.EndToEndTests/
 docs/ deploy/ docker-compose.yml Directory.Build.props Directory.Packages.props .editorconfig .gitignore
```
```mermaid
flowchart TD
  Web --> Application
  Web --> Infrastructure
  Infrastructure --> Application
  Infrastructure --> Domain
  Application --> Domain
  Infrastructure --> PostgreSQL
```

Un único host desplegable; un DbContext de negocio inicialmente; Identity puede integrarse o usar contexto separado en misma DB, documentar decisión. Dominio sin dependencia de infraestructura. CQRS ligero por casos de uso (queries proyectadas a DTOs; commands con invariantes). No exponer entidades EF directamente a UI. Interfaces de aplicación para servicios externos, reloj, tenant y persistencia cuando aporten valor; evitar repositorio genérico. MediatR y AutoMapper opcionales, eventos solo si aportan valor. No microservicios, Redis, broker, event sourcing, API gateway, Kubernetes. API REST solo cuando cliente externo lo requiera; Blazor consume casos de uso en servidor.

## Tenancy y autorización
Identidad global, membresía por academia/rol. Contexto de academia validado por servidor al iniciar/cambiar selección; invalidar estado y consultas del circuito anterior al cambiar. No usar AcademyId arbitrario del cliente. Filtros EF parametrizados por contexto de tenant, factory scoped o diseño equivalente seguro, no factory singleton capturando tenant; contexto por operación y no compartir operaciones paralelas. Aplicar comprobaciones a comandos, consultas, exportaciones, archivos y jobs. FKs compuestas y validación de cambios para impedir asignar recursos externos. No confiar solo en filtros (raw SQL, IgnoreQueryFilters y operaciones masivas requieren revisión específica). RLS a evaluar antes de clientes externos, con rol de aplicación no propietario y pruebas si se adopta. Administrador de plataforma sin acceso normal a datos privados; soporte excepcional autorizado y auditado. Consultar docs/05.

## Servicios/casos de uso principales
- EnrollStudent, ChangeEnrollmentSchedule, EndEnrollment: validación, vista previa, operación transaccional y reconciliación futura.
- GenerateSessions, ReconcileParticipants: calendario local, vigencia y excepciones, clave de origen.
- CalculateMonthlyCharge (función de dominio pura), GenerateDraftCharges, IssueCharges, AddChargeAdjustment, RecordPayment, ReversePayment: importes calculados en servidor, idempotencia, auditoría.
- RecordAttendance, GrantRecovery, BookRecovery, CancelRecovery, CompleteRecovery: permisos, compatibilidad, saldo y capacidad transaccional.
- CalculateTeacherSettlement, ApproveSettlement, RecordTeacherPayment, RegisterExpense, CloseFinancialPeriod.
- Queries: StudentDetails, WeeklyCalendar, TeacherToday, MonthlyCollections, AnnualCollections, FinancialDashboard.

## Procesos automáticos
Hangfire dentro del mismo host inicialmente; almacenamiento duradero; job por tenant explícito, nunca dependencia de sesión UI. Generación diaria de sesiones para horizonte ~60 días (asegurar mes completo); borradores de cuotas al inicio del mes local (día configurable), liquidaciones al cierre del mes, gastos recurrentes mensual, comprobaciones consistencia diaria. Copias mediante proceso de infraestructura independiente. Idempotencia en DB, no solo locks del scheduler. Catch-up por periodos pendientes al volver a arrancar; no emitir automáticamente si hay error de tarifa ni sobreescribir emitidas. Reintentos acotados, alertas y dashboard Hangfire restringido. No ejecutar automatismos reales hasta que esté configurada academia.

## Interfaz y calidad
Layout por rol, renderizado servidor interactivo, páginas de autenticación con mecanismo compatible con Identity/cookies (ver plantilla oficial). Manejar reconexión y error de circuito; evitar doble envío con clave de operación servidor. Manifest/iconos para instalación PWA, sin prometer offline; no cachear datos personales ni respuestas autenticadas en service worker. Validación servidor y UI, paginación, proyecciones AsNoTracking, evitar N+1, cancelación de operaciones. Accesibilidad teclado, foco, contraste y estados explícitos. Logs estructurados con correlación y tenant, no PII innecesaria. Health checks, métricas básicas, secretos fuera de Git.

La recuperación manual de sesiones se puede ejecutar por academia mediante [el comando de mantenimiento](../README.md#recuperación-de-sesiones-tras-una-interrupción). Usa la zona horaria de la academia y las mismas comprobaciones, restricciones y reintentos que la generación ordinaria. La programación duradera con Hangfire también está disponible si se habilita expresamente para la academia.

La automatización de sesiones se registra al arrancar bajo configuración explícita. Hangfire.AspNetCore 1.8.25 y Hangfire.PostgreSql 1.21.1 usan LGPL 3.0. El proveedor guarda la cola y el avance por academia en el esquema hangfire. Cada ejecución adquiere un bloqueo por academia y vuelve a comprobar el permiso de horarios antes de escribir. El avance se registra después de completar los meses. La versión de Newtonsoft.Json se fija en 13.0.4 para sustituir la versión vulnerable que restauraba Hangfire por defecto. La aplicación no publica el dashboard de Hangfire en este incremento.

La tarea mensual de borradores usa la misma generación transaccional que la acción manual. Conserva un avance separado por academia en Hangfire, registra el periodo inicial antes de generar y avanza el mes pendiente después de guardar. La comprobación diaria usa el día local elegido por la academia. La emisión sigue siendo una operación del propietario.
