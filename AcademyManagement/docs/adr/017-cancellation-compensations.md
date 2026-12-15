# ADR 017 · Compensaciones y restauración de cancelaciones

## Registro de la cancelación

Se guarda un evento por cancelación con la fecha local, usuario y motivo. Cada línea emitida afectada conserva su importe y su vínculo con el evento. Un ajuste de deuda reduce el saldo de la cuota original. Una cuota saldada genera una obligación específica por la clase. Los ajustes negativos anteriores sin vínculo dejan la línea pendiente de revisión, con confirmación y motivo para reconocer la compensación o vincular explícitamente un ajuste por el importe completo. Las cuotas en borrador se recalculan.

## Aplicación y contabilización

El propietario puede aplicar íntegramente cada compensación a una cuota emitida posterior del mismo alumno y academia. El saldo disponible se comprueba dentro de la transacción con la protección de periodos económicos. Varias compensaciones se pueden aplicar a la misma cuota hasta agotar ese saldo. La aplicación y la anulación auditada de una aplicación errónea conservan el registro y son idempotentes. Se mantiene una sola aplicación vigente por compensación.

El devengo se corrige en el mes local de la cancelación. Vincular un ajuste previo conserva su registro y atribuye una sola corrección a la cancelación. Su aplicación posterior reduce la deuda y liquida la obligación sin duplicar el devengo. Caja, cobros y justificantes siguen sus registros originales. Las compensaciones reconocidas se muestran como obligaciones informativas y las revisiones económicas pendientes bloquean el cierre de los periodos de cancelación y de la cuota original. Los saldos de cierre conservan la instantánea del momento de cada cierre.

Las compensaciones sin cuota elegible siguen visibles, incluso tras la baja. Se conserva el aplazamiento de aplicaciones parciales, saldos acreedores generales y devoluciones. El registro de devoluciones externas queda para una decisión separada.

## Restauración

Solo se restauran clases futuras mediante una operación motivada y auditada. Se validan vigencia, horarios, profesor, aula, capacidad, matrículas, liquidaciones y periodos. Se deja constancia de la restauración y se revierten los efectos económicos vinculados en la fecha efectiva que corresponda. Si existe una aplicación vigente se bloquea la restauración hasta revisión económica. Las reservas de recuperación liberadas se conservan en su historial.
