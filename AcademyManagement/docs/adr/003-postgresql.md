# ADR 003 — PostgreSQL y EF Core

Fecha: 2026-12-04

Estado: Diseño base.

## Contexto
Datos relacionados, historial monetario y concurrencia.

## Decisión
PostgreSQL central, EF Core/Npgsql, decimal/numeric, FK/unique/check y transacciones.

## Alternativas consideradas
SQLite monousuario, DB documental, SQL Server.

## Consecuencias
Requiere DB operativa y copias; usar Testcontainers y migraciones revisadas; no usar InMemory para verificar integridad.
