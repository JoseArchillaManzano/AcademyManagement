# Plan técnico propuesto de la Fase 5 — Finanzas

Estado: bloques 5.1 a 5.5 autorizados.

## Alcance y dependencias

Mantener el monolito modular, Blazor y MudBlazor, los permisos por academia y recurso, y las transacciones PostgreSQL. Reutilizar `ClassSession`, la tarifa docente con vigencia, cuotas y cobros, Caja, auditoría y configuración de zona y moneda. Las entidades de liquidaciones, gastos y periodos del modelo lógico se crearán por incrementos. Los cobros parciales de alumnos, las devoluciones efectivas y los saldos acreedores seguirán aplazados. La liquidación de profesores es un control interno de remuneración. [Modelo de datos](03-database-design.md#liquidaciones-y-gastos) · [Reglas económicas](02-business-rules.md#finanzas) · [ADR 006](adr/006-financial-history.md) · [ADR 009](adr/009-teacher-settlement.md) · [ADR 011](adr/011-payment-record-corrections.md)

Los cinco bloques comparten la definición de mes local, la moneda de la academia y las consultas de devengo y caja. Se identificará el periodo y la fecha afectada en cada operación económica desde el diseño de 5.1. La protección persistente de periodos se incorpora en 5.5. Cada bloque termina con migración revisada si procede, compilación Release, pruebas PostgreSQL y verificación de sus pantallas en escritorio, tableta y móvil.

## 5.1. Liquidaciones de profesores

1. Crear la liquidación mensual por academia y profesor, con líneas por sesión y ajustes auditados. Calcular minutos programados remunerables y resolver la tarifa vigente en la fecha local de la sesión. Guardar identificador de sesión, minutos, tarifa e importe por línea. Contar una sola vez cada sesión existente, con independencia de alumnos presentes o recuperaciones.
2. Exponer las sesiones con remuneración pendiente para que el propietario resuelva cada festivo o cancelación. Mostrar como incidencias una tarifa ausente o ambigua y una decisión pendiente. Permitir revisar y regenerar borradores. En la aprobación, revalidar el cálculo y la versión dentro de la transacción y conservar los importes aprobados. Registrar ajustes con importe, motivo, usuario y fecha según la política que se apruebe.
3. Registrar los pagos docentes por liquidación, importe, método, fecha efectiva y clave de operación. Derivar el saldo y alimentar Caja desde esos pagos. La consulta docente se habilita por academia y empieza desactivada. El servidor permite al profesor consultar sus propias liquidaciones aprobadas, su desglose y estado de pago. [Prototipo de liquidaciones](Layouts/settlements.html) · [Detalle](Layouts/settlement-detail.html) · [Vista docente](Layouts/teacher-settlements.html)

**Aceptación.** Sesión sin asistentes, cambio de tarifa dentro del mes, recuperación en sesión existente, festivo con remuneración pendiente, aprobación concurrente, reenvío del pago y acceso entre academias.

## 5.2. Gastos

1. Crear categorías, gastos puntuales y reglas recurrentes. Persistir por separado la fecha de devengo y la fecha efectiva de pago. Identificar cada ocurrencia mediante academia, regla y fecha para que la generación pueda repetirse sin duplicados. Mantener el historial cuando una regla cambie.
2. Exponer alta, consulta, filtro y registro de pago en el área del propietario. El coste docente procede de liquidaciones y su salida de caja de pagos al profesorado. Los gastos generales mantienen su fuente propia. [Prototipo de gastos](Layouts/expenses.html)

**Aceptación.** Dos ejecuciones generan una sola ocurrencia. Un gasto devengado en un mes y pagado en otro aparece en cada vista en la fecha correcta. Un pago al profesorado se suma una vez.

## 5.3. Dashboard del propietario

1. Incorporar lecturas por academia y periodo de alumnos activos, sesiones, cuotas, cobros y deuda. Separar previsión de borradores, cuotas emitidas, saldo pendiente y cobros recibidos.
2. Añadir gastos, remuneraciones, resultado operativo por devengo y flujo de caja por fecha efectiva. Mostrar asistencia, ocupación y recuperaciones pendientes con definiciones explícitas. Reutilizar las consultas conciliadas que alimentarán Estadísticas y enlazar los indicadores con sus módulos. [Prototipo de resumen](Layouts/dashboard.html)

**Aceptación.** Comparar cada total con el detalle. Un cobro posterior por deuda anterior cambia Caja en la fecha efectiva y el saldo actual de la cuota. Una lista sin registrar queda distinguida de una ausencia.

## 5.4. Estadísticas

1. Reutilizar las lecturas financieras del dashboard para la evolución mensual de ingresos y gastos y el coste docente. Calcular el margen directo de grupo y servicio con las líneas atribuibles y el coste de sus sesiones. Mostrar aparte los ajustes sin atribución y los gastos generales.
2. Añadir alumnos, ocupación, asistencia y recuperaciones con filtros por periodo. Definir los estados y las bases de cálculo compartidas con Dashboard para que un filtro equivalente produzca el mismo total. [Prototipo de estadísticas](Layouts/statistics.html)

**Aceptación.** Conciliación de grupos con servicios y totales del periodo. Comparar un periodo vacío, uno con cobro de deuda anterior y otro con cancelaciones y recuperaciones. Verificar límites de mes en la zona de la academia.

## 5.5. Cierre económico mensual

1. Persistir el estado por academia y mes local y auditar cada cierre y reapertura con autor, fecha y motivo. Revalidar las incidencias y el estado del periodo en la misma transacción de escritura. Cubrir cuotas, ajustes, cobros, anulaciones, gastos, liquidaciones y pagos; contrastar los periodos de devengo y caja afectados.
2. Proteger los históricos ante las escrituras ordinarias. Un cobro de deuda anterior cambia el saldo pendiente y entra en Caja en su fecha efectiva. La cuota original conserva su devengo. Anular un cobro erróneo de un día cerrado requiere la reapertura autorizada y auditada de dicho periodo. Tras la autorización, se aplica el ADR 011 y se conserva la trazabilidad del justificante.
3. Incorporar el flujo de revisión, cierre y reapertura para el propietario. La documentación visual actual aporta referencias de Caja, control anual y configuración. La pantalla de cierre se diseñará con los componentes existentes.

**Aceptación.** Carrera entre cierre y registro, dos cierres simultáneos, reapertura autorizada, denegación sin permiso, cobro de deuda antigua, intento de anulación en periodo cerrado y anulación después de reapertura. Comprobar Caja, saldo, histórico y justificante.

## Decisiones de negocio confirmadas

| Bloque | Decisión aprobada |
|---|---|
| 5.1 | Confirmado el redondeo por sesión a dos decimales, con empates alejándose de cero. Cada festivo o cancelación mantiene su decisión individual. Se admiten ajustes motivados en borrador, revocación auditada de aprobaciones sin pagos vigentes y pago completo por efectivo, transferencia o Bizum. La anulación de un error conserva el pago original. La visibilidad docente es opcional, desactivada por defecto y limitada a liquidaciones propias aprobadas. |
| 5.2 | Recurrencia mensual con último día en meses cortos, vigencias futuras y una ocurrencia por regla y mes. Si falta la ocurrencia y el nuevo día ya pasó, se usa la fecha efectiva del cambio. Pago completo mediante métodos existentes, con anulación auditada de errores. |
| 5.3 | Confirmados la fecha de referencia, el recuento por matrícula vigente, las tasas de asistencia y ocupación y el desglose de recuperaciones a la fecha de referencia. Ver fórmulas en las reglas de negocio. |
| 5.4 | Aplicar las definiciones confirmadas del resumen a los filtros comparables y conciliar el margen directo de grupo y servicio con sus líneas atribuibles. |
| 5.5 | Solo el propietario cierra meses finalizados y los reabre con motivo y auditoría. Cada cierre es explícito y guarda su versión histórica. Se bloquean obligaciones por generar, tarifas o decisiones docentes sin resolver y liquidaciones sin aprobar. La deuda y los pagos pendientes son avisos. Los cobros y pagos de deuda anterior se registran en caja abierta. La anulación exige abrir el mes de caja original. [ADR 013](adr/013-financial-period-closing.md) |

