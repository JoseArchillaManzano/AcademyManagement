# Instrucciones permanentes para agentes de desarrollo

## Fuente de verdad y alcance
Leer README.md y docs/ antes de implementar. Las reglas con identificadores de docs/02-business-rules.md y las decisiones de docs/10-open-decisions.md son el contrato funcional. Las reglas de negocio y los ADR aprobados prevalecen sobre ejemplos visuales y prototipos. No inventar tarifas, políticas de devoluciones, remuneraciones o permisos. Las propuestas técnicas pueden ajustarse justificadamente mediante ADR; cambios funcionales necesitan aprobación. No avanzar a otra fase sin autorización. Mantener el roadmap y documentos sincronizados con lo realmente implementado.

## Convenciones
- Código, clases, propiedades, tablas y mensajes técnicos en inglés; interfaz y documentación funcional en español. Nullable reference types habilitados, async/await y CancellationToken donde proceda, estilo consistente, dependencias centralizadas.
- .NET 10, Blazor Web App Interactive Server + MudBlazor, PostgreSQL con EF Core/Npgsql e Identity. Comprobar versiones y licencias compatibles antes de añadir paquetes. No añadir microservicios, Redis, broker, repositorio genérico ni Unit of Work redundante.
- Dominio independiente de EF, web y Hangfire. Casos de uso por funcionalidad; lecturas proyectadas, escrituras transaccionales. Mapeo explícito por defecto; MediatR/AutoMapper opcionales, no obligatorios.
- DbContext de corta duración por operación, mediante factory apropiada al tenant; no compartir entre operaciones concurrentes ni conservar durante el circuito Blazor.
- No confiar en identificadores de academia, permisos ni importes enviados por UI. Validar en servidor membresía, recurso y tenant. Filtros EF + FKs compuestas + validación de escrituras. Jobs con tenant explícito. No desactivar filtros en flujos ordinarios.
- Usar decimal/numeric para dinero, minutos enteros y fechas locales para vigencias; instantes UTC para sesiones, zona de academia para periodos. No usar double para cálculos monetarios. No destruir historia de tarifas, sesiones, matrículas, cuotas, pagos ni liquidaciones.
- No hacer cobros, reservas ni generación de cuotas mediante check-then-insert sin protección concurrente. Usar restricciones únicas, transacciones y bloqueos/reintentos cuando proceda.
- No guardar secretos, datos reales de menores ni credenciales en Git. No registrar información personal innecesaria en logs. Migraciones revisables; nunca borrar DB ni ejecutar migraciones destructivas en producción sin autorización.

## Convenciones de UI/UX
Antes de implementar o modificar cualquier interfaz de usuario:
- Consulta obligatoriamente el [diseño de interfaz y navegación](docs/06-ui-design.md) y el [Design System](docs/design-system/README.md). Aplica sus convenciones al alcance aprobado y usa el [checklist de aceptación](docs/design-system/06-checklist.md) para verificar las interfaces.
- Sigue los fundamentos visuales y los patrones de página aprobados. Consulta la [auditoría y el plan de adopción](docs/design-system/07-auditoria-y-adopcion.md) al preparar un incremento.
- Reutiliza los componentes compartidos existentes antes de introducir otros nuevos.
- Mantén la coherencia con las pantallas de referencia aprobadas.
- Evita los formularios de creación visibles de forma permanente para operaciones ocasionales.
- Asegúrate de que las listas crecientes admitan paginación, filtrado y búsqueda.
- Preserva la accesibilidad, el comportamiento adaptativo y la validación del lado del servidor.
- No introduzcas nuevos patrones visuales o dependencias sin justificación.
- No modifiques las reglas de negocio únicamente para simplificar la interfaz de usuario.
- Actualiza la documentación del sistema de diseño cuando cambie un patrón de diseño aprobado.

Traducción realizada con la versión gratuita del traductor DeepL.com

## Control de versiones
- Antes de empezar una funcionalidad, comprobar el estado del repositorio y la rama activa con `git status --short --branch`. Revisar los cambios locales antes de crear o cambiar de rama.
- Reservar `main` para versiones estables y verificadas y `develop` para integrar trabajo en desarrollo. Usar `feature/*` para nuevas funcionalidades y `fix/*` para correcciones.
- Preparar commits pequeños y coherentes con mensajes descriptivos en inglés según Conventional Commits. Revisar el contenido preparado antes de confirmar cada commit.
- Excluir del repositorio credenciales, secretos, información personal y copias de bases de datos.
- Compilar, ejecutar las pruebas correspondientes y actualizar la documentación y los ADR afectados antes de dar por completada una funcionalidad.
- Requerir autorización explícita para hacer push o merge a `main`. El force push está prohibido.

## Flujo de trabajo
1. Leer documentación y código relevante; identificar fase y reglas afectadas.
2. Presentar plan y supuestos; pedir decisión si una regla pendiente afecta a dinero o permisos. Esperar aprobación de fase.
3. Implementar una funcionalidad vertical pequeña (dominio, aplicación, persistencia, UI, pruebas).
4. Ejecutar restore/build/test cuando sea posible; comprobar migraciones y pruebas PostgreSQL reales. Informar comandos, resultados y bloqueos; nunca afirmar que pasó una prueba no ejecutada.
5. Revisar aislamiento, concurrencia, errores, accesibilidad y ausencia de secretos. Actualizar docs/roadmap y ADR si procede. Resumir archivos cambiados, decisiones y trabajo pendiente.

## Definition of done
Compila, pruebas relevantes superadas (o limitaciones explícitas), autorización del lado servidor, validación de entradas, migración si cambia el esquema, mensajes de error comprensibles, ausencia de regresiones y documentación actualizada. No marcar tareas como completadas por el mero hecho de generar código. No realizar commits/push/despliegues externos sin aprobación.
