# AcademyManagement

Especificación inicial v1.0 — 2026-12-04. Repositorio de documentación para iniciar el desarrollo con Codex. No contiene todavía código ejecutable.

Aplicación de gestión académica y económica para una academia piloto de 50–100 alumnos, preparada para comercializarse como SaaS. Interfaz española, responsive, con acceso de propietario y profesores. Stack: .NET 10, Blazor Web App Interactive Server, MudBlazor, EF Core/Npgsql, PostgreSQL, Identity, Docker Compose.

## Inicio con Codex
1. Descomprimir en una carpeta local, abrirla en Codex y ejecutar `git init` si aún no es un repositorio.
2. Leer `AGENTS.md` y todos los documentos de `docs/`.
3. Solicitar revisión de inconsistencias y un plan de Fase 1; aprobarlo antes de implementar.
4. Codex deberá comprobar SDK, Docker y herramientas disponibles; crear la solución y compilar/probar localmente. No instalar servicios ni desplegar sin autorización.

Prompt sugerido: «Lee AGENTS.md y docs/. Revisa las decisiones confirmadas y pendientes. Propón un plan de Fase 1 con criterios de aceptación. No escribas código hasta que apruebe el plan. Después implementa por incrementos verificables, sin avanzar de fase sin aprobación».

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
