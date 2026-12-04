# ADR 001 — Blazor + MudBlazor

Fecha: 2026-12-04

Estado: Frontend confirmado; modo de render y PWA son diseño base.

## Contexto
Una interfaz para PC y móvil, experiencia C# y administración centralizada.

## Decisión
Blazor Web App Interactive Server y MudBlazor, responsive e instalable PWA sin offline.

## Alternativas consideradas
WPF (Windows), MAUI (nativo), React/TypeScript (otra pila), WASM (más complejidad inicial).

## Consecuencias
Dependencia de conexión/circuito; gestionar reconexión, Identity y contextos EF por operación. Revisar compatibilidad de paquetes.
