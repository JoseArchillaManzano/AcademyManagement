# ADR 017 · Compensaciones y restauración de cancelaciones

## Registro de la cancelación

Se guarda un evento por cancelación con la fecha local, usuario y motivo. Cada línea emitida afectada conserva su importe y su vínculo con el evento. Un ajuste de deuda reduce el saldo de la cuota original. Una cuota saldada genera una obligación específica por la clase. Los ajustes negativos anteriores sin vínculo dejan la línea pendiente de revisión, con confirmación y motivo para reconocer la compensación o vincular explícitamente un ajuste por el importe completo. Las cuotas en borrador se recalculan.

## Aplicación y contabilización

El propietario puede aplicar íntegramente cada compensación a una cuota emitida posterior del mismo alumno y academia. El saldo disponible se comprueba dentro de la transacción con la protección de periodos económicos. Varias compensaciones se pueden aplicar a la misma cuota hasta agotar ese saldo. La aplicación y la anulación auditada de una aplicación errónea conservan el registro y son idempotentes. Se mantiene una sola aplicación vigente por compensación.

El devengo se corrige en el mes local de la cancelación. Vincular un ajuste previo conserva su registro y atribuye una sola corrección a la cancelación. Su aplicación posterior reduce la deuda y liquida la obligación sin duplicar el devengo. Caja, cobros y justificantes siguen sus registros originales. Las compensaciones reconocidas se muestran como obligaciones informativas y las revisiones económicas pendientes bloquean el cierre de los periodos de cancelación y de la cuota original. Los saldos de cierre conservan la instantánea del momento de cada cierre.

Las compensaciones sin cuota elegible siguen visibles, incluso tras la baja. Se conserva el aplazamiento de aplicaciones parciales, saldos acreedores generales y devoluciones ajenas a estas compensaciones.

## Restauración

Solo se restauran clases futuras mediante una operación motivada y auditada. Se validan vigencia, horarios, profesor, aula, capacidad, matrículas, liquidaciones y periodos. Se deja constancia de la restauración y se revierten los efectos económicos vinculados en la fecha efectiva que corresponda. Si existe una aplicación o devolución vigente se bloquea la restauración hasta revisión económica explícita. Las reservas de recuperación liberadas se conservan en su historial.

## Devoluciones externas

El propietario registra una devolución íntegra ya realizada fuera de la aplicación. La operación conserva fecha efectiva entre la cancelación y hoy, importe derivado de la compensación, método, referencia opcional y motivo obligatorio. La aplicación a cuota y la devolución comparten una restricción de una sola resolución vigente por compensación. La devolución activa genera una salida en Caja y en el flujo de caja en su fecha efectiva. El devengo y el justificante original se conservan.

La anulación se reserva a errores de registro y conserva el motivo, fecha y autor. Retira la salida del día original y vuelve a dejar pendiente la compensación. Los periodos cerrados exigen reapertura autorizada. Una devolución real vigente impide la restauración ordinaria hasta que se revise explícitamente su tratamiento económico.

## Aplicación conjunta de cierres (entrega 11)
La cancelación por cierre que alcance líneas de cuotas emitidas no se aplica implícitamente desde la reconciliación. El propietario revisa el impacto y confirma un lote transaccional que reutiliza la operación de cancelación individual y la clasificación de correcciones vigente. Cada cancelación conserva su propio evento, correcciones y auditoría; no se crean devoluciones ni pagos. La anulación del cierre no revierte esos eventos explícitos: la restauración sigue el procedimiento individual. El lote de remuneración valida la versión revisada, el tenant, el periodo y aprobación, y conserva decisiones auditadas por sesión. La revisión previa es de solo lectura y su huella incluye las líneas, saldos y estados de sesión relevantes. No requiere migración.
