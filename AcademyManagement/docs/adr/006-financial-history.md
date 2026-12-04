# ADR 006 — Preservar historial económico

Fecha: 2026-12-04

Estado: Diseño base.

## Contexto
Tarifas, pagos y matrículas pueden cambiar; necesidad de conciliación.

## Decisión
Snapshots por línea, borradores regenerables, emitidas con ajustes auditados, pagos y aplicaciones separados, liquidaciones y pagos docentes separados.

## Alternativas consideradas
Booleano IsPaid, recalcular historia con precio actual, borrado de pagos.

## Consecuencias
Mayor número de entidades pero trazabilidad; transacciones, cierre y correcciones explícitas; política de devoluciones pendiente.
