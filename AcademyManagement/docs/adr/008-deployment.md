# ADR 008 — Despliegue portable

Fecha: 2026-12-04

Estado: Diseño base; alojamiento pendiente.

## Contexto
Acceso local o remoto aún no decidido; futuro SaaS.

## Decisión
Docker Compose con web/PostgreSQL/Caddy, backup externo; VPS UE recomendado, alternativa LAN. Hangfire en host web inicialmente.

## Alternativas consideradas
Servicios cloud independientes desde inicio, aplicación solo en PC, Kubernetes.

## Consecuencias
Operación sencilla pero servidor único no HA; pruebas de recuperación, conexión y dimensionamiento necesarias; coste orientativo.
