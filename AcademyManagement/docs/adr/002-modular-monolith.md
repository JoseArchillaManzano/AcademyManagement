# ADR 002 — Monolito modular

Fecha: 2026-12-04

Estado: Diseño base.

## Contexto
Academia de 50–100 alumnos y equipo pequeño; coherencia transaccional.

## Decisión
Un host, módulos por funcionalidad, capas Domain/Application/Infrastructure/Web, CQRS ligero.

## Alternativas consideradas
Microservicios, arquitectura distribuida, repositorio genérico obligatorio.

## Consecuencias
Despliegue simple y transacciones locales; vigilar acoplamiento; separar servicios solo con necesidad demostrada.
