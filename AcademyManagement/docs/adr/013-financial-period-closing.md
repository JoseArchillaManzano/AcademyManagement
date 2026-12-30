# ADR 013 — Cierre económico mensual

Estado: aprobado para el bloque 5.5.

## Periodo y autorización

El propietario puede cerrar un mes que ya haya terminado en la zona horaria de la academia. El propietario puede reabrirlo indicando el motivo. Ambas acciones requieren confirmación explícita, se auditan con actor, instante y motivo, y son idempotentes por academia y clave de operación. Tras reabrir y corregir, el siguiente cierre requiere una confirmación nueva. En un cierre ordinario o posterior las observaciones son opcionales; si no se indican, se registra el texto de auditoría «Cierre mensual (sin observaciones)» antes de comprobar la idempotencia. La reapertura mantiene motivo obligatorio. No cambia el esquema ni la inmutabilidad de las fotografías.

## Validación antes de cerrar

El cierre vuelve a comprobar las sesiones que deberían estar materializadas y calcula las obligaciones de facturación y remuneración aunque todavía carezcan de borrador. Bloquean las cuotas sin emitir, los suplementos legitimados por las reglas de facturación que quedan por emitir, las tarifas o decisiones de remuneración pendientes y las liquidaciones sin aprobar y las discrepancias con las características económicas de las sesiones ya liquidadas. La comprobación de gastos recurrentes comparte el cálculo de las ocurrencias con el generador. La deuda, los pagos pendientes a profesores y proveedores, la asistencia y las recuperaciones se muestran como avisos informativos.

## Fotografía económica y fechas de escritura

Cada cierre añade un número secuencial al historial del mes. El evento guarda devengo, caja y saldos de las obligaciones del mes agrupados por moneda tal como constan al cerrar. PostgreSQL y el contexto de persistencia protegen esas filas frente a cambios y eliminaciones. La pantalla muestra el historial y los saldos vivos por separado.

Cuotas, cargos complementarios, ajustes, liquidaciones y gastos respetan el mes al que se atribuye el devengo. Los cobros de alumnos y los pagos a profesores y proveedores respetan el mes de su fecha efectiva de caja, incluso para obligaciones de un mes cerrado. La anulación de un registro erróneo comprueba el mes de caja del pago original. El devengo y las fotografías históricas se conservan. Se mantienen aplazados los cobros parciales, los saldos acreedores y las devoluciones efectivas.

## Concurrencia y recuperación

Las escrituras financieras y el cierre usan la misma fila de academia y mes dentro de una transacción serializable de PostgreSQL. Las operaciones que cambian el periodo abierto avanzan su versión. La confirmación del propietario incluye la versión revisada y el servidor recalcula las obligaciones y los importes dentro de la transacción. Si otra escritura cambia primero esa versión, se vuelve a consultar antes de confirmar. Si el cierre confirma primero, el escritor debe respetar el nuevo estado. Las restricciones únicas de la base de datos impiden registrar dos veces una misma operación o versión.

Hangfire continúa con los meses abiertos. La generación de cuotas omite periodos cerrados y conserva su progreso para seguir con los siguientes. Los gastos recurrentes no generados quedan pendientes hasta que su mes esté abierto. La generación de sesiones protege los cambios históricos que afectarían al devengo. El propietario puede revisar el periodo reabierto y ejecutar manualmente la generación de sesiones o de borradores cuando corresponda.
