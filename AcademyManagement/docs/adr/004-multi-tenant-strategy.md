# ADR 004 — Multi-tenant lógico

Fecha: 2026-12-04

Estado: Diseño base.

## Contexto
Posible comercialización futura, usuarios en varias academias.

## Decisión
DB compartida con AcademyId, membresía, filtros EF, FK compuestas, autorización por recurso y validación escritura.

## Alternativas consideradas
Esquema o base por academia; instancia aislada por cliente.

## Consecuencias
Aislamiento lógico exige pruebas rigurosas y contexto seguro en jobs; evaluar RLS antes de clientes externos; soporte excepcional auditado.
