# Reglas de negocio

**C** = confirmada por el usuario; **D** = diseño base propuesto en conversaciones; **P** = política pendiente. No confundir D con una política comercial confirmada.

## Tarifas
| ID | Estado | Regla |
|---|---|---|
| TAR-01 | C | Refuerzo hasta 2º ESO: 4,50 EUR/h; 3º–4º ESO: 6 EUR/h; inglés: 7 EUR/h. Español sin precio conocido. |
| TAR-02 | D | Catálogo de servicios y tarifas editable por academia, nunca constantes en código. |
| TAR-03 | D | Tarifa con vigencia, sin intervalos solapados. |
| TAR-04 | D | Cambios no reescriben importes históricos. |
| TAR-05 | D | Precio personalizado por matrícula, con vigencia y motivo, prevalece sobre tarifa base. |
| TAR-06 | P | Descuentos desconocidos; no automatizar; ajuste manual o precio personalizado. |
| TAR-07 | D | Duración en minutos, no limitar a sesiones de 60 minutos. |

## Matrículas y calendario
| ID | Estado | Regla |
|---|---|---|
| MAT-01 | C | Alumno en varios grupos simultáneamente. |
| MAT-02 | C | Grupo puede abarcar varios cursos/asignaturas; idiomas cualquier edad. |
| MAT-03 | D | Grupo pertenece a servicio educativo. |
| MAT-04 | C | Días y horas fijos por alumno y grupo. |
| MAT-05 | D | Inicio y fin de matrícula. |
| MAT-06 | D | Vigencia histórica de horarios contratados. |
| MAT-07 | D | Capacidad por franja y sesión; habituales y recuperaciones reservadas cuentan. |
| MAT-08 | D | Comprobar conflictos temporales de alumno, profesor y aula. |
| MAT-09 | D | Baja sin borrado de historia. |
| MAT-10 | C | Alta a mitad de mes: clases restantes. |
| SES-01 | D | Generar sesiones desde horario semanal recurrente. |
| SES-02 | D | Fecha e intervalo temporal concreto. |
| SES-03 | C | Festivos y vacaciones no facturables. |
| SES-04 | D | Cancelar, trasladar y añadir sesiones; conservar origen. |
| SES-05 | D | Sustitución docente por sesión. |
| SES-06 | D | Facturación y remuneración independientes. |
| SES-07 | D | Cambios futuros no alteran histórico. |

## Cobros
| ID | Estado | Regla |
|---|---|---|
| COB-01 | C | Cuota mensual = suma de horas programadas facturables × tarifa vigente; no cuatro semanas fijas. |
| COB-02 | C | Importe variable según mes. |
| COB-03 | C | Excluir festivos/vacaciones. |
| COB-04 | D | Falta individual no reduce automáticamente cuota. |
| COB-05 | D | Recuperación sin segundo cobro. |
| COB-06 | C | Pago a principios de mes. |
| COB-07 | C | Efectivo, transferencia, Bizum; registro manual. |
| COB-08 | D | Pagos parciales y aplicación a varias cuotas del mismo alumno, aplazados. El flujo vigente cubre el saldo completo de una cuota emitida. |
| COB-09 | D | Conservar deuda histórica. |
| COB-10 | C | Baja a mitad de mes: decisión manual sobre devolución/ajuste. |
| COB-11 | D | Cuota emitida no se edita silenciosamente; ajustes auditados. |
| COB-12 | D | Generación idempotente, también tras interrupciones. |
| COB-13 | D | Conservar tarifas, minutos e importes originales por sesión. |

### Algoritmo
Para cada alumno y mes local: seleccionar matrículas/horarios vigentes en la fecha de cada sesión; contar participantes habituales facturables, excluir cierres y recuperaciones; resolver tarifa personalizada vigente o tarifa del servicio; si falta precio, bloquear emisión y mostrar error, no usar cero. Importe por línea = minutos / 60 × precio/hora. Redondear cada línea a dos decimales, con los empates alejándose de cero (aprobado el 5 de diciembre de 2026). El total suma las líneas redondeadas y los ajustes. No usar asistencia como criterio de cargo. Ejemplo: 7 h ciencias × 6 + 8 h inglés × 7 = 98 EUR. Alta con 3 horas restantes de ciencias = 18 EUR.

Borrador regenerable hasta emisión; después, añadir cargos no duplicados y ajustes compensatorios con motivo. Estado de emisión (Draft, Issued, Voided) separado de estado de saldo (Pending, Partial, Paid, Credit si procede). Saldo = líneas + ajustes − aplicaciones de pagos vigentes. No permitir aplicación superior al saldo ni al importe disponible del pago; devoluciones y saldos acreedores requieren flujo explícito (pendiente de detalle), nunca descartar dinero. Pago y aplicación independientes. Una anulación de un cobro registrado por error conserva el pago y su aplicación como historial. El importe se excluye del saldo aplicado y del total de Caja en el día original. Se registra el motivo, el autor y la fecha de corrección. La devolución efectiva de dinero queda pendiente de una política específica. Vencimiento configurable; impago vencido distinto de pendiente aún no vencido.

## Asistencia y recuperación
| ID | Estado | Regla |
|---|---|---|
| ASI-01 | D | Profesor registra asistencia de sesiones autorizadas. |
| ASI-02 | C | Presente, ausente, ausencia justificada y sin registrar. Una lista sin registrar no genera ausencias. |
| ASI-11 | C | La lista se puede consultar antes de la sesión. Los cambios se guardan desde la hora de inicio. |
| ASI-03 | C | Con la política aprobada, una ausencia justificada concede automáticamente un derecho. En una ausencia no justificada el profesor responsable o el propietario pueden concederlo manualmente. El derecho es único por participante de origen y carece de caducidad automática. La política se guarda por academia. |
| ASI-04 | C | Preferencia por justificada, flexibilidad. |
| ASI-05 | C | Profesor puede reservar directamente. |
| ASI-06 | C | Debe haber plaza libre. |
| ASI-07 | C | La sesión de recuperación debe tener la misma duración que el derecho, expresada en minutos enteros. Las recuperaciones parciales quedan aplazadas. Se consume el derecho al confirmar asistencia. |
| ASI-08 | D | Conservar falta original. |
| ASI-09 | D | Recuperación no genera otro cargo. |
| ASI-10 | C | Un aviso antes del inicio libera únicamente la plaza de la sesión original y permite reservar su recuperación. Se conservan la matrícula, el horario recurrente y el vínculo entre sesiones. La asistencia queda sin registrar hasta pasar lista. Revertir el traslado por la vía ordinaria exige que la sesión original aún sea futura y tenga plaza y horario compatibles. Una vez iniciada, el propietario registra la incidencia como corrección de asistencia y conserva el registro del aviso. |
| ASI-12 | C | El propietario puede anular definitivamente una recuperación disponible o con reserva futura, con motivo obligatorio y auditoría. Sin caducidad automática. |

El profesor responsable de la sesión original o el propietario pueden reservar y reprogramar. El destino debe tener el mismo servicio, nivel compatible y plaza libre. Puede impartirlo cualquier profesor y los grupos sin restricciones de nivel admiten cualquier nivel compatible con el servicio. La búsqueda muestra disponibilidad agregada. El servidor comprueba solapamientos del alumno, duración y aforo al confirmar. Una ocurrencia concreta cancelada o retirada queda fuera de la comprobación de solapamiento aunque mantenga su horario recurrente.

Cancelar anticipadamente libera la plaza y vuelve a habilitar el derecho. Faltar a la recuperación deja el derecho pendiente de revisión. El profesor responsable del origen o el propietario pueden rehabilitarlo o denegarlo definitivamente con motivo obligatorio y auditoría. El derecho denegado se distingue del consumido. Un cierre, una modificación incompatible de la sesión futura o la retirada de su matrícula invalidan el derecho de aviso previo y cancelan la reserva futura en la misma transacción, con auditoría. Si el alumno ya asistió a la recuperación, se requiere revisión y confirmación del propietario. Pasar lista de la sesión original después de un aviso conserva el derecho existente. Las operaciones mantienen la cuota y la remuneración programada, y conservan la asistencia y el historial de derechos, reservas, cancelaciones y correcciones. La anulación manual se distingue de cancelar una reserva, de la revocación por corrección del origen y de la denegación tras una falta a la recuperación. Si existe una reserva futura, la confirmación identifica esa reserva y libera su plaza dentro de la misma transacción; si ha cambiado, se exige nueva revisión. No se aplica a recuperaciones iniciadas, consumidas o pendientes de revisión ni a avisos previos de origen todavía futuro (se usa el procedimiento de revisión del aviso). Se mantiene el historial, el motivo y la fecha real de anulación, sin modificar la falta de origen, el aviso histórico, cuotas ni remuneración. Una corrección posterior de asistencia no restablece una recuperación anulada y el alta manual tampoco puede reactivarla. La métrica de pendientes excluye el derecho desde la fecha real de anulación, sin alterar los cierres de meses anteriores.

## Profesores
| ID | Estado | Regla |
|---|---|---|
| PRO-01 | C | Remuneración por hora; tarifa configurable por profesor. |
| PRO-02 | C | Horas programadas, no asistencia ni fichaje diario. |
| PRO-03 | C | Cobra aunque no asista ningún alumno. |
| PRO-04 | C | No depende del número de alumnos. |
| PRO-05 | C | El propietario decide si se remunera cada festivo o cancelación. Una decisión pendiente bloquea la aprobación. |
| PRO-06 | D | Recuperación en sesión existente sin coste adicional. |
| PRO-07 | D | Sesión extraordinaria puede ser remunerable. |
| PRO-08 | D | Historial de tarifas. |
| PRO-09 | C | Ajustes manuales positivos y negativos, motivados y auditados en borrador. Aprobación solo para meses locales finalizados, con historial congelado. La revocación es autorizada y motivada si no hay pagos vigentes. |
| PRO-10 | C | Liquidación y pago independientes. Pago completo del saldo aprobado por efectivo, transferencia o Bizum. Anulación administrativa auditada de registros erróneos. |

El desglose distingue horas programadas, remunerables, no remunerables y por decidir. Las programadas suman las tres últimas categorías. Durante el mes se pueden actualizar borradores. La aprobación impide cambiar profesor, fecha, duración, servicio o condición de remuneración de una sesión incluida. Para despejar una incidencia se aplica la revocación auditada prevista. El cierre identifica divergencias con las líneas aprobadas.

Cada línea de liquidación redondea a dos decimales los minutos remunerables divididos entre 60 por la tarifa docente vigente. Los empates se redondean alejándose de cero. La liquidación suma las líneas redondeadas y los ajustes. Si no se conoce remuneración de cancelación, mantener decisión pendiente y bloquear aprobación, no asumir gratis ni remunerada. Si hay sustitución, evitar duplicación; si ambos deben cobrar, ajuste explícito. Gastos laborales adicionales se registran aparte; no calcular nómina legal.

## Gastos

El propietario registra gastos puntuales o reglas mensuales. El devengo y el pago efectivo se consultan por sus fechas respectivas. Las reglas se versionan por fecha efectiva futura, generan gastos pendientes y mantienen las ocurrencias ya registradas. Una regla solo puede generar una ocurrencia por academia y mes. Si el día no existe, se usa el último día. Si una ocurrencia ya venció antes del cambio de versión, se recupera con su fecha e importe originales aunque Hangfire todavía no la hubiera generado. Cuando la obligación anterior aún no había vencido y el día nuevo ya pasó al entrar en vigor, la ocurrencia se fija en la fecha efectiva del cambio. Otras periodicidades quedan aplazadas.

Un gasto pendiente se paga por completo en efectivo, transferencia o Bizum. La anulación administrativa de un pago erróneo conserva el registro original y requiere motivo y auditoría. El coste docente y sus pagos se obtienen del módulo de Liquidaciones. Las devoluciones y los pagos parciales quedan aplazados. [ADR 012](adr/012-expenses-and-recurring-rules.md)

El propietario puede corregir categoría, concepto, importe y fecha de un gasto vigente sin pagos vigentes, o anularlo con motivo. La corrección y la anulación conservan los datos anteriores, el usuario y el instante. Un gasto puntual que cambia de mes requiere ambos meses de devengo abiertos. Una ocurrencia recurrente mantiene el mes y la identidad de su regla. Si se anula, deja de computar en devengo y saldos y sigue ocupando su clave mensual. El historial de pagos anulados se conserva. [ADR 012](adr/012-expenses-and-recurring-rules.md)

## Finanzas
Ingresos previstos = cuotas netas emitidas (distinguir borradores). Cobros de periodo = pagos recibidos por fecha; saldo de cuotas del periodo = cargos netos menos aplicaciones, incluso de pagos posteriores. Resultado operativo = ingresos devengados menos gastos devengados y coste docente; para previsión usar cargos previstos y etiquetar. Flujo caja = cobros menos desembolsos por fecha. Margen directo por grupo = cargos atribuibles − coste docente de sus sesiones; gastos generales no imputados por defecto. Recuperaciones ocupan plaza pero no generan ingreso adicional. Ajustes no atribuibles se muestran separados.

### Cierre económico mensual

| ID | Estado | Regla |
|---|---|---|
| FIN-01 | C | Solo el propietario puede cerrar un mes local finalizado y reabrirlo. El cierre y la reapertura se confirman de forma explícita y se auditan. El cierre y los cierres posteriores admiten observaciones opcionales (máximo 500 caracteres); la reapertura exige motivo. Cada cierre posterior crea una nueva versión. |
| FIN-02 | C | Bloquean el cierre las sesiones programadas sin materializar, las cuotas por emitir y los cargos complementarios pendientes, las tarifas o decisiones de remuneración sin resolver, las liquidaciones por aprobar, las sesiones que difieren de una línea aprobada y las ocurrencias de gastos recurrentes sin generar. Se comprueban las obligaciones esperadas aunque aún carezcan de borrador. |
| FIN-03 | C | La deuda y los pagos pendientes a profesores y proveedores son informativos, igual que las asistencias sin registrar y las recuperaciones pendientes. |
| FIN-04 | C | Cada versión conserva el devengo, la caja y los saldos pendientes de las obligaciones del mes tal como constan al cerrar, agrupados por moneda. La consulta muestra también los saldos vivos, que incluyen los pagos posteriores. |
| FIN-05 | C | Se pueden cobrar cuotas o pagar gastos y liquidaciones de meses cerrados en una fecha efectiva de caja abierta. Para anular un cobro o pago por error debe estar abierto el mes de caja de su fecha original. |
| FIN-06 | C | Las escrituras que afectan al devengo del mes y las automatizaciones respetan su cierre. La comprobación de estado y el cambio económico se confirman en la misma transacción. |

La cuenta de resultados del cierre usa las cuotas emitidas, los gastos devengados y las liquidaciones docentes aprobadas. La caja descuenta los pagos de gastos y al profesorado de los cobros recibidos por fecha efectiva. El saldo pendiente del mes se calcula con las aplicaciones y pagos vigentes al momento de la consulta o del cierre. Una reapertura conserva la versión histórica y exige una nueva confirmación para volver a cerrar. [ADR 013](adr/013-financial-period-closing.md)

### Estadísticas y margen directo

Los filtros abarcan meses locales completos, incluidos el inicial y el final. Las series mensuales usan las mismas fuentes y fórmulas que el resumen del propietario. El coste docente muestra por separado las liquidaciones aprobadas del periodo y los pagos docentes cuya fecha efectiva cae en él.

El margen directo atribuye las líneas emitidas al grupo y servicio guardados al calcular la cuota. Resta las líneas de liquidación aprobadas atribuidas a las sesiones del mismo grupo o servicio. Los ajustes sin atribución y los gastos generales se muestran por separado. El margen total por grupos coincide con el de servicios para cada moneda. Al añadir los ajustes de cuotas y restar los ajustes docentes y los gastos generales se obtiene el resultado operativo registrado.

### Indicadores del resumen del propietario

- La fecha de referencia es el último día local de un mes pasado o la fecha local actual para el mes en curso. Alumnos activos cuenta alumnos únicos con al menos una matrícula vigente y una ficha activa en esa fecha. Las altas y bajas de ficha se muestran por separado dentro del intervalo.
- Ocupación programada es plazas asignadas divididas por capacidad de las sesiones programadas del mes. Incluye la participación habitual y las recuperaciones con plaza y descuenta las plazas liberadas con aviso previo. Las sesiones canceladas, retiradas y los días de cierre del calendario se excluyen.
- Asistencia es presentes divididos por presentes, ausentes y ausencias justificadas según la última revisión. Cobertura es registros sobre participantes esperados en sesiones que ya han comenzado. Se muestran aparte las asistencias sin registrar. Un aviso previo sin marca no cuenta como falta de registro. Si el propietario confirma una corrección de asistencia, la marca cuenta y se conserva la plaza liberada en la ocupación. Las tasas se muestran como «Sin datos» cuando su denominador es cero.
- Recuperaciones pendientes cuenta una vez cada derecho disponible, reservado o pendiente de revisión en la fecha de referencia. Se excluyen consumidos, revocados y denegados. Para meses anteriores se reconstruye el estado con la auditoría. Las recuperaciones completadas se muestran por separado en el mes local en el que se confirmó la asistencia. Si se confirma el mes siguiente, el derecho permanece en el estado que tenía al cierre anterior y el consumo se cuenta en el mes de la confirmación.
- La deuda del mes es el importe neto de sus cuotas emitidas menos sus cobros aplicados vigentes, incluidos los que se recibieron después. El resultado operativo registrado resta de esas cuotas los gastos generales devengados y las liquidaciones docentes aprobadas. Los borradores calculados se muestran aparte. El flujo de caja utiliza fechas de pago efectivas y se calcula como cobros vigentes menos pagos de gastos y pagos docentes vigentes. Los importes se agrupan por moneda.

## Actualización automática de la Agenda

La planificación recurrente y las matrículas actualizan la Agenda dentro del horizonte de 60 días más el resto del último mes. Tras una interrupción se pueden generar sesiones faltantes de meses abiertos desde el primer arranque automatizado, conservando el historial de asistencia. Los meses anteriores al primer arranque y los periodos reabiertos requieren intervención explícita del propietario. Los periodos cerrados permanecen protegidos y los conflictos con cuotas emitidas, liquidaciones aprobadas o recuperaciones quedan pendientes de revisión.

## Cancelación puntual de clases

El propietario puede cancelar una sesión concreta antes de su hora de inicio. Debe revisar las consecuencias y registrar un motivo. La clase y su historial se conservan; la franja semanal y las matrículas siguen vigentes. La clase deja de ser facturable y se recalculan los borradores afectados. Una cuota emitida exige la corrección económica vinculada; una liquidación aprobada o un periodo cerrado bloquean el guardado. Un ajuste manual genérico carece de vínculo con la clase y por sí solo no resuelve la operación.

Las reservas de recuperación con destino a la clase cancelada se anulan y dejan disponible su derecho. Los avisos que tenían origen en la clase cancelada se invalidan con sus reservas futuras. Si una recuperación vinculada ya empezó, se consumió o está pendiente de revisión, se exige resolver la incidencia histórica. La cancelación no concede derechos a alumnos habituales. El propietario puede decidir la remuneración o dejarla pendiente para Liquidaciones. [ADR 016](adr/016-session-cancellation.md)

Las líneas emitidas de una clase cancelada se corrigen mediante ajustes vinculados o compensaciones cuando la cuota está saldada. La revisión de un posible ajuste anterior requiere confirmación del propietario y deja constancia de su decisión. El devengo se corrige en el mes local de cancelación. El propietario puede aplicar cada compensación íntegramente a una cuota posterior del mismo alumno y academia con saldo suficiente, incluso si se aplica junto a otras. La cuota puede quedar saldada sin movimiento de efectivo. Las obligaciones reconocidas no bloquean el cierre. Las revisiones pendientes sí. Las compensaciones siguen pendientes si no existe cuota elegible. El propietario puede restaurar una clase futura válida con motivo y revisión de sus efectos. Véase [ADR 017](adr/017-cancellation-compensations.md).

Una devolución externa íntegra reconocida por el propietario liquida la compensación y genera una salida de Caja en la fecha efectiva. La anulación motivada corrige ese día y devuelve el estado pendiente a la compensación. Se conservan cobro, justificante, devengo e historial.


### Excepción controlada: clase no celebrada bajo un cierre vigente

La cancelación ordinaria y la aplicación automática del cierre siguen limitadas a clases futuras. Si se omitió registrar un festivo/cierre y la hora de inicio de una clase materializada ya pasó, el propietario podrá registrar expresamente que no se celebró. La fecha y hora originales se conservan; el evento se fecha en el instante real de registro. La revisión es individual y exige motivo y confirmación; no presupone que una clase iniciada se celebró ni que no lo hizo. Asistencias vigentes, derechos de ausencia activos, recuperaciones consumidas o históricas sin resolver, liquidaciones aprobadas y periodos cerrados bloquean la corrección. Solo se corrigen las asistencias si fueron erróneas, dejando su historial. Reservas de destino pendientes y avisos previos compatibles requieren confirmación explícita de su liberación/invalidez. Se reutilizan las reglas de ajustes, compensaciones y borradores; no se anulan cobros ni se registran devoluciones o pagos. La remuneración queda pendiente. La anulación del festivo no restaura automáticamente esta corrección retrospectiva. [ADR 019](adr/019-historical-closure-class-correction.md).

### Reapertura de un festivo o cierre anulado

Anular un cierre elimina la excepción de calendario, no deshace por sí solo las cancelaciones explícitas ni sus correcciones económicas. Las clases futuras canceladas solo por calendario se reprograman mediante Agenda si las reglas de disponibilidad y otros cierres lo permiten. Una cancelación individual se revisa y restaura por separado, con motivo y confirmación de que debe impartirse: su mera coincidencia con el intervalo no demuestra que la causara ese cierre. No se restauran clases pasadas ni se revierten automáticamente devoluciones, compensaciones aplicadas, asistencia o reservas históricas. Las restricciones de liquidaciones y periodos siguen vigentes.

Si la línea de cuota original existía, la restauración válida revierte el efecto económico de su cancelación sin duplicar la línea ni alterar los cobros. Si la cuota se emitió durante el cierre sin la línea de una clase que vuelve a estar programada y es facturable, se propone un cargo adicional vinculado a la sesión. Debe acreditarse por el historial del cierre, matrícula anterior a la emisión y ausencia de cambios posteriores detectados que invaliden esa atribución; no basta con una línea ausente. El cierre debe haberse anulado antes del inicio de la clase. Los casos con evidencia insuficiente se muestran para comprobar, sin crear cargos. El propietario revisa y confirma la facturación complementaria con las tarifas vigentes de la sesión, sin registrar cobros, conservando el importe original y vencimiento. Si todavía no hay cuota emitida, se usa la preparación ordinaria. [ADR 020](adr/020-closure-reopening-billing.md).
