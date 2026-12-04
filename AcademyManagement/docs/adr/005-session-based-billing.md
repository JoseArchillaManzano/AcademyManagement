# ADR 005 — Cuotas según sesiones programadas

Fecha: 2026-12-04

Estado: Regla de negocio confirmada; materialización propuesta.

## Contexto
Horarios fijos, precio/hora, festivos no cobrados y altas proporcionales.

## Decisión
Materializar sesiones y participantes; sumar minutos facturables del mes local por tarifa vigente.

## Alternativas consideradas
Cuatro semanas fijas, cuota plana, cobro por asistencia efectiva.

## Consecuencias
Cuota variable; requiere calendario y vigencia correctos, generación idempotente y gestión de cambios; recuperación sin doble cargo.
