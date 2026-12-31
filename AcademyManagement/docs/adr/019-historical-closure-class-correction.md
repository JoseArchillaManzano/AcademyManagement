# ADR 019 · Registro retrospectivo de clase no celebrada

Estado: decisión aprobada para la entrega 12.4.1; aceptación técnica y visual pendiente. Complementa ADR 016 y 017 sin sustituir sus flujos ordinarios.

## Decisión

Desde el impacto de un cierre vigente, únicamente el propietario puede corregir una clase materializada todavía programada cuya hora de inicio ya pasó y que confirma que no se celebró. Registrar el cierre no corrige automáticamente estas clases. No se crean retroactivamente sesiones inexistentes. La operación es individual, con motivo y revisión de consecuencias. Una clase cuya asistencia refleja hechos reales nunca debe convertirse en una clase no celebrada.

Se comprueban las marcas vigentes de todos sus participantes, incluidos inactivos; si hubo un error, la corrección a Sin registrar usa Asistencia y conserva sus revisiones. Derechos activos originados por ausencia, destinos consumidos o en revisión y avisos anticipados de origen con reserva ya iniciada/consumida/en revisión bloquean la operación. Las reservas pendientes de destino se liberan devolviendo el derecho; los avisos anticipados de origen compatibles se invalidan con sus reservas futuras. Ambas situaciones requieren confirmación adicional.

El servidor revalida pertenencia, autorización, cierre vigente, impacto, cronología, liquidación y periodos dentro de la transacción serializable, y usa los eventos existentes, la protección de concurrencia y una auditoría específica de la corrección. El identificador de operación evita repetir efectos. Se guardan los efectos económicos según ADR 017 (líneas originales intactas, reducción de deuda, compensación pendiente o revisión). La fecha efectiva es la actual de la academia; no se retrofecha el devengo. Se actualizan borradores, no se realizan cobros, reintegros, aplicaciones de compensación, aprobaciones ni pagos. La remuneración queda sin decidir y se decide posteriormente mediante el flujo existente.

La restauración de una clase futura mantiene sus requisitos y no admite esta corrección histórica. Anular el cierre no la deshace. La entrega 12.4.2 (restauración y regularización económica de festivos anulados) queda fuera del alcance. No se modifica el modelo persistente.
