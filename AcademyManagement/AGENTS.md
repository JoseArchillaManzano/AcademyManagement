# Instrucciones permanentes para agentes de desarrollo

## Fuente de verdad y alcance
Usar el [índice del proyecto](README.md#índice) y los índices de [ADR](docs/adr/README.md) y [Design System](docs/design-system/README.md) para localizar solo la documentación, reglas de negocio, decisiones, componentes y casos de uso relacionados con la tarea. Reutilizar el contexto ya suficiente y vigente. Volver a consultar la fuente si cambió o falta un detalle que afecta la decisión.

Las reglas con identificadores de docs/02-business-rules.md y las decisiones de docs/10-open-decisions.md son el contrato funcional. Las reglas de negocio y los ADR aprobados prevalecen sobre ejemplos visuales y prototipos. No inventar tarifas, políticas de devoluciones, remuneraciones o permisos. Las propuestas técnicas pueden ajustarse justificadamente mediante ADR. Las decisiones funcionales nuevas requieren aprobación. No avanzar a otra fase sin autorización. Mantener el roadmap y documentos sincronizados con lo realmente implementado.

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
Al modificar una interfaz de usuario:
- Consulta las secciones pertinentes del [diseño de interfaz y navegación](docs/06-ui-design.md) y del [Design System](docs/design-system/README.md). Aplica los puntos relevantes del [checklist de aceptación](docs/design-system/06-checklist.md). Abre los prototipos concretos que aporten una referencia útil.
- Sigue los fundamentos visuales y los patrones de página aprobados. Consulta la [auditoría y el plan de adopción](docs/design-system/07-auditoria-y-adopcion.md) al preparar un incremento.
- Reutiliza los componentes compartidos existentes antes de introducir otros nuevos.
- Mantén la coherencia con las pantallas de referencia aprobadas.
- Evita los formularios de creación visibles de forma permanente para operaciones ocasionales.
- Asegúrate de que las listas crecientes admitan paginación, filtrado y búsqueda.
- Preserva la accesibilidad, el comportamiento adaptativo y la validación del lado del servidor.
- No introduzcas nuevos patrones visuales o dependencias sin justificación.
- No modifiques las reglas de negocio únicamente para simplificar la interfaz de usuario.
- Actualiza la documentación del sistema de diseño cuando cambie un patrón de diseño aprobado.

## Búsquedas
- Empezar por el módulo afectado con `rg` o `git grep`. Respetar `.gitignore` y mostrar primero coincidencias pertinentes, rutas y fragmentos acotados.
- Excluir de las búsquedas ordinarias `bin/`, `obj/`, `.vs/`, `.playwright/`, `TestResults/`, `.artifacts/`, binarios y archivos generados. Consultar migraciones de EF Core cuando la tarea afecte a persistencia o esquema y prototipos históricos cuando hagan falta como referencia. Conservar las migraciones. La optimización de búsquedas solo afecta al alcance de la consulta.
- Ampliar la búsqueda cuando aparezcan dependencias o riesgos que lo justifiquen. Leer archivos completos cuando haga falta para comprender su comportamiento.

## Control de versiones
- Antes de empezar una funcionalidad, comprobar el estado del repositorio y la rama activa con `git status --short --branch`. Revisar los cambios locales antes de crear o cambiar de rama.
- Reservar `main` para versiones estables y verificadas y `develop` para integrar trabajo en desarrollo. Usar `feature/*` para nuevas funcionalidades y `fix/*` para correcciones.
- Preparar commits pequeños y coherentes con mensajes descriptivos en inglés según Conventional Commits. Revisar el contenido preparado antes de confirmar cada commit.
- Excluir del repositorio credenciales, secretos, información personal y copias de bases de datos.
- Compilar, ejecutar las pruebas correspondientes y actualizar la documentación y los ADR afectados antes de dar por completada una funcionalidad.
- Requerir autorización explícita para hacer push o merge a `main`. El force push está prohibido.

## Flujo de trabajo según el impacto

Clasificar por el efecto real sobre el comportamiento, los datos y las garantías existentes.

| Nivel | Alcance | Trabajo y validación |
|---|---|---|
| A · Pequeño | Estilo, texto, alineación y correcciones locales sin impacto funcional. | Implementar directamente con alcance claro. Compilar y ejecutar comprobaciones específicas cuando proceda. Una regresión completa o un ADR requieren una razón adicional. |
| B · Funcional | Flujos de interfaz, navegación, funciones académicas y operaciones de negocio no críticas. | Revisar los módulos afectados y presentar un plan breve si la complejidad lo justifica. Ejecutar las pruebas unitarias, de integración y de navegador pertinentes. Ampliar a la suite completa ante impacto transversal y al cerrar el bloque funcional aprobado. |
| C · Crítico | Dinero, autorización, aislamiento multi-tenant, concurrencia, migraciones, automatización, cierre económico e histórico. | Revisar seguridad, transacciones, idempotencia, concurrencia e histórico según el riesgo. Acordar las decisiones funcionales nuevas antes de implementarlas y ejecutar pruebas específicas más la regresión completa. Documentar decisiones y limitaciones. |

Mantener las aprobaciones de fase y las decisiones de negocio pendientes. Una tarea ya aprobada avanza con esa autorización. Seguir la [estrategia de pruebas](docs/08-testing-strategy.md#ejecución-según-el-impacto) para reutilizar compilaciones válidas, elegir la primera verificación y registrar resultados reales. Actualizar solo la documentación afectada y crear un ADR cuando haya una decisión arquitectónica o funcional relevante que registrar.

## Criterios de finalización

Comprobar el resultado, compilar y verificar según el nivel, e informar de resultados reales y limitaciones. Revisar cuando aplique autorización en servidor, validación, aislamiento, concurrencia, errores, accesibilidad, migraciones y ausencia de secretos. Para una tarea pequeña basta con indicar el cambio, la validación y las incidencias relevantes. No realizar commits/push/despliegues externos sin aprobación.
