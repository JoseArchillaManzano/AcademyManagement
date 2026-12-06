# ADR 009 — Liquidaciones docentes

Fecha: 2026-12-04

Estado: Reglas del bloque 5.1 aprobadas.

## Contexto
Profesor cobra por hora programada aunque no vengan alumnos.

## Decisión
La remuneración se calcula por sesión, según sus minutos programados y la tarifa vigente en la fecha local. Cada línea se redondea a dos decimales con empates alejándose de cero. La suma agrega líneas y ajustes. La asistencia, el número de alumnos y las recuperaciones en la misma sesión quedan fuera del cálculo. El propietario decide si se remunera cada festivo o cancelación. Una decisión pendiente o una tarifa ausente o ambigua bloquean la aprobación.

El propietario puede calcular y revisar borradores durante el mes. La aprobación definitiva exige que haya terminado el mes en la zona horaria de la academia. Las interfaces separan las horas programadas, remunerables, no remunerables y pendientes de decisión.

La aprobación conserva una copia histórica de las líneas, su tarifa exacta y sus importes, los ajustes y el total. El propietario puede incorporar ajustes positivos o negativos motivados mientras la liquidación está en borrador. Una liquidación aprobada sin pagos vigentes puede volver a borrador mediante una revocación motivada. Se mantiene la historia de aprobaciones, revocaciones y ajustes. Una liquidación con un pago vigente no puede volver a borrador. Horarios, calendario y reconciliación protegen el profesor, el servicio, las fechas, la duración y la condición económica de sesiones ya incluidas en una aprobación vigente, también para aprobaciones anteriores al nuevo límite temporal. El cierre contrasta fecha, duración, grupo, servicio, profesor, estado y remunerabilidad con las líneas aprobadas y bloquea las divergencias. La tarifa y el importe aprobados se conservan según su historial.

El pago docente es una entidad independiente vinculada a la liquidación. En el MVP, un pago vigente cubre todo el saldo de una liquidación aprobada en efectivo, transferencia o Bizum. La anulación administrativa de un registro erróneo conserva los datos y la fecha efectiva originales, y guarda motivo, autor e instante de corrección. La anulación devuelve la liquidación a pendiente de pago. Las devoluciones reales, pagos complementarios y pagos parciales quedan aplazados. Los pagos docentes se mantendrán separados del coste devengado y de los cobros de alumnos al integrarlos en el flujo de caja de los bloques posteriores.

El propietario puede activar la consulta docente, desactivada por defecto. El servidor verifica la academia, la ficha docente vinculada, la titularidad y el estado aprobado para cada consulta. Los cambios económicos se verifican transaccionalmente y las operaciones de aprobación, ajustes y pagos admiten reenvíos idempotentes. Se conserva la fecha efectiva del pago y el mes de devengo para el futuro control de cierres.

## Alternativas consideradas
Fichaje diario obligatorio, pago por alumno o por asistencia efectiva.

## Consecuencias
No duplicar coste de recuperación en sesión existente; separar pagos y devengo; no sustituye nómina fiscal.
