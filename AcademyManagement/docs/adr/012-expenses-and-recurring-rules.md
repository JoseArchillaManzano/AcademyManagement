# ADR 012 — Gastos y reglas recurrentes

Estado: aprobado para el bloque 5.2.

## Devengo y pago

Un gasto conserva su categoría, concepto, moneda, importe y fecha local de devengo. El pago es una entidad separada con su fecha efectiva. El MVP admite un pago vigente por todo el importe, mediante efectivo, transferencia o Bizum. La anulación administrativa de un registro erróneo conserva los datos y la fecha efectivos originales, registra motivo, autor e instante y vuelve a dejar el gasto pendiente. El total de pagos efectivos excluye el registro anulado. Las devoluciones reales y los pagos parciales quedan aplazados.

Los gastos generales mantienen su fuente propia. El coste docente procede de las liquidaciones y los desembolsos docentes de sus pagos. La generación de gastos generales no crea registros a partir de liquidaciones y la pantalla dirige al módulo de liquidaciones para gestionar esos pagos.

## Recurrencia

Cada regla tiene una identidad estable y versiones inmutables con fecha de entrada en vigor. Una regla mensual usa el día configurado, recortado al último día cuando el mes es más corto. El valor configurado se conserva. Los cambios se programan con fecha futura y las ocurrencias ya generadas se mantienen intactas.

Al procesar el mes, se conserva la primera obligación que venció durante la vigencia de su versión. Un retraso de Hangfire conserva su fecha, importe y categoría, incluso si ya entró en vigor otra versión. Si la obligación anterior aún no había vencido y el nuevo día del mes ya pasó al entrar en vigor la nueva versión, el devengo se fija en la fecha efectiva del cambio. La misma regla se aplica a la primera ocurrencia cuando la vigencia empieza después del día configurado. Los meses siguientes vuelven al día mensual. El cierre de una regla indica su primer día sin recurrencia y conserva las ocurrencias anteriores.

La restricción única por academia, regla y comienzo del mes protege la generación incluso si coinciden usuarios, procesos de Hangfire o cambios de versión. Las ocurrencias se crean pendientes de pago con los datos vigentes de la versión. La ejecución manual y Hangfire comparten el mismo caso de uso. La tarea diaria y el arranque buscan los meses vencidos sin ocurrencia, desde la primera vigencia, por academia y zona horaria. El propietario configurado se revalida en servidor.

## Corrección, anulación y cierre

El propietario puede corregir o anular un gasto vigente sin pagos vigentes. La corrección permite cambiar categoría, concepto, importe o fecha y exige un motivo. La anulación conserva el gasto y lo excluye de devengo y saldos. Cada operación almacena autor, instante, motivo y fotografía previa y, en una corrección, la nueva. La revisión del gasto y las claves de operación impiden escrituras desactualizadas o reenvíos duplicados.

La corrección de un gasto puntual valida el mes original y el de destino en la misma transacción. La anulación comprueba el mes de devengo. Las ocurrencias recurrentes conservan la asociación a su regla y mes, incluso cuando se anulan. Hangfire cuenta esa clave como ocupada y continúa generando los otros meses. Anular un pago erróneo comprueba su fecha de caja original. Las fotografías del cierre se conservan conforme al [ADR 013](013-financial-period-closing.md).

