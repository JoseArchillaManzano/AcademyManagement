# Estrategia de pruebas

xUnit para dominio y casos de uso; Testcontainers con PostgreSQL real para persistencia, restricciones, aislamiento y carreras; Playwright para flujos críticos y tamaños de pantalla. No usar EF InMemory como sustituto de pruebas relacionales. Datos sintéticos, reloj controlable, zona Europe/Madrid y fechas deterministas. Probar migración desde DB vacía y actualización de una versión anterior. Registrar resultados y comandos reales.

| ID | Escenario / reglas | Resultado esperado |
|---|---|---|
| T01 | 8 sesiones de 60 min hasta 2º ESO | 36,00 EUR |
| T02 | 8 sesiones ciencias | 48,00 EUR |
| T03 | 8 sesiones inglés | 56,00 EUR |
| T04 | 8 sesiones ciencias, una festiva | 42,00 EUR |
| T05 | 7 h ciencias + 8 h inglés | 98,00 EUR |
| T06 | Alta con 3 sesiones restantes ciencias | 18,00 EUR |
| T07 | Sesión ciencias 90 min | 9,00 EUR |
| T08 | Mes con diferente número de lunes | Cuota según calendario, no 4 semanas |
| T09 | Falta individual o justificada | Cargo original intacto |
| T10 | Recuperación en otra sesión | Sin cargo adicional; falta original intacta |
| T11 | Baja a mitad de mes | Sin devolución automática; ajustar solo con acción autorizada |
| T12 | Cuota 100, pago 40 y luego 60 | Saldo 60 y después 0; parcial y pagada |
| T13 | Pago aplicado a varias cuotas del mismo alumno | Suma de aplicaciones <= importe; saldos correctos |
| T14 | Importe inválido, sobreaplicación, alumno ajeno | Rechazo transaccional |
| T15 | Cambio tarifa tras emisión | Historia intacta; nuevos cargos usan vigencia correspondiente |
| T16 | Tarifa inexistente o solapada | Bloqueo de emisión; error explícito |
| T17 | Generar sesiones/cuotas/liquidaciones dos veces | Sin duplicados; no sobrescribir emitidas |
| T18 | Servidor apagado en día de generación | Catch-up idempotente al volver |
| T19 | Dos reservas simultáneas última plaza | Una sola confirmada |
| T20 | Dos reservas del mismo crédito | No exceder minutos disponibles |
| T21 | Cancelar reserva y reprogramar | Libera plaza y minutos; historial conservado |
| T22 | Dos pagos concurrentes sobre saldo | No sobreaplicar ni perder fondos; reintento seguro |
| T23 | Reenvío misma operación de pago | Un solo movimiento por OperationId |
| T24 | Profesor sin asistentes | Remuneración íntegra programada |
| T25 | Recuperación en sesión existente | No suma hora docente |
| T26 | Cancelación sin decisión remuneración | No aprobar liquidación hasta resolver |
| T27 | Sustitución docente | Remunera al asignado; ajuste explícito si ambos cobran |
| T28 | Cambio tarifa profesor | Liquidación histórica intacta |
| T29 | Gasto docente y pago docente | Sin contabilizar dos veces coste |
| T30 | Pago enero de cuota diciembre | Caja enero, saldo diciembre actualizado |
| T31 | Cierre mensual | Edición ordinaria bloqueada; cobro posterior permitido según diseño |
| T32 | Profesor edita asistencia de otro | Denegado incluso con permiso general |
| T33 | Academia A consulta/modifica ID de B | Denegado en detalle/lista/exportación/jobs; FK cruzada rechazada |
| T34 | Usuario cambia/revoca membresía | No reutilizar contexto/cache no autorizado |
| T35 | Solapes horario alumno/profesor/aula | Rechazados; intervalos contiguos permitidos |
| T36 | Matrícula concurrente en última plaza futura | Una sola confirmada incluso fuera horizonte sesiones |
| T37 | Cambio horario futuro tras sesión pasada | Histórico intacto; reconciliación futura |
| T38 | Festivo y vacaciones | Excluidos de factura; remuneración según decisión |
| T39 | Límites de mes, bisiesto y cambio horario DST | Fechas locales correctas y sesiones no duplicadas |
| T40 | Sin pasar lista | No cuenta automáticamente como ausencia |
| T41 | Importación fila errónea | Vista previa/error; no insertar datos inválidos |
| T42 | Restauración copia cifrada | DB y aplicación coherentes, validar saldos y acceso |
| T43 | Redondeo con fracciones de céntimo | Resultado según política aprobada, suma de líneas consistente |
| T44 | Reconexión/doble clic en cobro | Sin duplicados; UI recupera estado servidor |

## Pruebas de aceptación de UI
Propietario: alta alumno y dos grupos, ver primera cuota, emitir mes, registrar pago parcial/completo, consultar anual, ajustar baja, revisar liquidación y gastos. Profesor: login móvil, jornada, marcar todos presentes y excepción, reservar recuperación con plaza, confirmar asistencia. Comprobar navegación teclado, foco en diálogos, contraste y estados de carga/error/ausencia de datos. Probar permisos tanto en UI como invocación directa de caso de uso.

## CI propuesta
Restore → build Release → unit tests → integration tests (Docker) → E2E cuando exista entorno → publicar artefacto/imagen solo tras éxito. Sin secretos en logs; no desplegar automáticamente al piloto sin aprobación. Cobertura prioritaria en cálculos, invariantes y permisos, sin porcentaje arbitrario. Documentar fallos de infraestructura y no confundirlos con pruebas superadas.
