# ADR 005 — Cuotas según sesiones programadas

Fecha: 2026-12-04

Estado: Regla de negocio confirmada; materialización propuesta.

## Contexto
Horarios fijos, precio/hora, festivos no cobrados y altas proporcionales.

## Decisión
Materializar sesiones y participantes; sumar minutos facturables del mes local por tarifa vigente.

Las correcciones de tarifas de servicio archivan el registro anterior y guardan el dato corregido en otra fila. Eliminar retira la tarifa de los cálculos y conserva su fila original. Ambas operaciones exigen que la vigencia carezca de cuotas emitidas del servicio y que los periodos económicos afectados estén abiertos. El propietario puede añadir otra tarifa desde una fecha posterior. Si la anterior tenía vigencia abierta y se solapa, termina al empezar la nueva. Quitar una tarifa posterior conserva la fecha de fin ya guardada en la anterior. La comprobación de uso y la escritura son transaccionales y las líneas emitidas conservan sus importes.

## Alternativas consideradas
Cuatro semanas fijas, cuota plana, cobro por asistencia efectiva.

## Consecuencias
Cuota variable; requiere calendario y vigencia correctos, generación idempotente y gestión de cambios; recuperación sin doble cargo.
