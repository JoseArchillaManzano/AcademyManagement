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
| COB-08 | D | Pagos parciales y aplicación a varias cuotas del mismo alumno. |
| COB-09 | D | Conservar deuda histórica. |
| COB-10 | C | Baja a mitad de mes: decisión manual sobre devolución/ajuste. |
| COB-11 | D | Cuota emitida no se edita silenciosamente; ajustes auditados. |
| COB-12 | D | Generación idempotente, también tras interrupciones. |
| COB-13 | D | Conservar tarifas, minutos e importes originales por sesión. |

### Algoritmo
Para cada alumno y mes local: seleccionar matrículas/horarios vigentes en la fecha de cada sesión; contar participantes habituales facturables, excluir cierres y recuperaciones; resolver tarifa personalizada vigente o tarifa del servicio; si falta precio, bloquear emisión y mostrar error, no usar cero. Importe por línea = minutos / 60 × precio/hora. Propuesta: redondear cada línea a 2 decimales con midpoint away from zero (pendiente de validar); total = suma de líneas + ajustes. No usar asistencia como criterio de cargo. Ejemplo: 7 h ciencias × 6 + 8 h inglés × 7 = 98 EUR. Alta con 3 horas restantes de ciencias = 18 EUR.

Borrador regenerable hasta emisión; después, añadir cargos no duplicados y ajustes compensatorios con motivo. Estado de emisión (Draft, Issued, Voided) separado de estado de saldo (Pending, Partial, Paid, Credit si procede). Saldo = líneas + ajustes − aplicaciones de pagos vigentes. No permitir aplicación superior al saldo ni al importe disponible del pago; devoluciones y saldos acreedores requieren flujo explícito (pendiente de detalle), nunca descartar dinero. Pago y aplicación independientes. Anular pago mediante operación auditada, no borrado. Vencimiento configurable; impago vencido distinto de pendiente aún no vencido.

## Asistencia y recuperación
| ID | Estado | Regla |
|---|---|---|
| ASI-01 | D | Profesor registra asistencia de sesiones autorizadas. |
| ASI-02 | D | Present, Absent, Excused, Unrecorded. |
| ASI-03 | D | Ausencia puede originar derecho de recuperación. |
| ASI-04 | C | Preferencia por justificada, flexibilidad. |
| ASI-05 | C | Profesor puede reservar directamente. |
| ASI-06 | C | Debe haber plaza libre. |
| ASI-07 | D | No consumir dos veces mismos minutos de ausencia. |
| ASI-08 | D | Conservar falta original. |
| ASI-09 | D | Recuperación no genera otro cargo. |
| ASI-10 | D | Admitir traslado previo por aviso, conservando vínculo con sesión de origen. |

Derecho por minutos y reserva separados; reservar descuenta disponibilidad del crédito, completar consume; cancelar libera reserva, no consume. No caducidad automática inicialmente; falta a recuperación requiere revisión. Compatibilidad de servicio/nivel y cambio de profesor permitidos como propuesta. No revelar alumnos de otros grupos a profesores al buscar huecos; mostrar disponibilidad agregada. Si se corrige una ausencia con reserva existente, resolver conflicto explícitamente.

## Profesores
| ID | Estado | Regla |
|---|---|---|
| PRO-01 | C | Remuneración por hora; tarifa configurable por profesor. |
| PRO-02 | C | Horas programadas, no asistencia ni fichaje diario. |
| PRO-03 | C | Cobra aunque no asista ningún alumno. |
| PRO-04 | C | No depende del número de alumnos. |
| PRO-05 | P | Festivos/cancelaciones: decisión individual del propietario. |
| PRO-06 | D | Recuperación en sesión existente sin coste adicional. |
| PRO-07 | D | Sesión extraordinaria puede ser remunerable. |
| PRO-08 | D | Historial de tarifas. |
| PRO-09 | D | Revisión y ajustes de liquidación. |
| PRO-10 | D | Liquidación y pago independientes. |

Liquidación = suma minutos programados remunerables / 60 × tarifa docente vigente + ajustes. Si no se conoce remuneración de cancelación, mantener decisión pendiente y bloquear aprobación, no asumir gratis ni remunerada. Si hay sustitución, evitar duplicación; si ambos deben cobrar, ajuste explícito. Gastos laborales adicionales se registran aparte; no calcular nómina legal.

## Finanzas
Ingresos previstos = cuotas netas emitidas (distinguir borradores). Cobros de periodo = pagos recibidos por fecha; saldo de cuotas del periodo = cargos netos menos aplicaciones, incluso de pagos posteriores. Resultado operativo = ingresos devengados menos gastos devengados y coste docente; para previsión usar cargos previstos y etiquetar. Flujo caja = cobros menos desembolsos por fecha. Margen directo por grupo = cargos atribuibles − coste docente de sus sesiones; gastos generales no imputados por defecto. Recuperaciones ocupan plaza pero no generan ingreso adicional. Ajustes no atribuibles se muestran separados. Cierre bloquea edición ordinaria de devengos; corrección posterior auditada y pago de deuda anterior permitidos según diseño a validar.
