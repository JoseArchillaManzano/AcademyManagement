# ADR 011 — Correcciones de cobros registrados por error

Estado: aprobado para el flujo de corrección de la fase 3.

El propietario confirma la anulación desde el historial de la cuota e indica un motivo. La operación requiere el permiso `payments.correct` y valida la academia, el pago y su vínculo con la cuota. El registro conserva importe, método, fecha, autor y aplicaciones originales. La fila de corrección guarda su autor, motivo e instante. El cambio de estado, la corrección y su auditoría se confirman juntos. Una clave única por pago y otra por operación protegen el reintento y el envío simultáneo.

El propietario eligió corregir el día original en Caja. El registro anulado queda visible como historial en ese día y su importe sale de los totales. La fecha de corrección queda registrada en el historial. El saldo mensual y anual se calculan con pagos vigentes. La referencia del justificante sigue accesible y la aplicación comprueba el estado antes de imprimirlo.

Los ajustes negativos son válidos cuando el total ajustado sigue cubriendo los pagos vigentes aplicados. El sistema rechaza un ajuste que produzca saldo acreedor. Las devoluciones efectivas y los pagos parciales siguen aplazados. Una devolución efectiva se registrará por separado como salida de caja en su fecha real. La corrección exige que el mes de caja original esté abierto. El propietario puede reabrirlo con motivo y auditoría conforme al [ADR 013](013-financial-period-closing.md).
