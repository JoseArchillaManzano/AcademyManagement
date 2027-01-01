# Modelo relacional lógico y contrato de persistencia

No es una migración ejecutada. Los campos y restricciones siguientes son la especificación inicial para EF Core; las decisiones técnicas adicionales se deben validar en Fase 1. Nombres de entidades en singular y propiedades PascalCase; naming SQL consistente (propuesta snake_case). PostgreSQL.

## Convenciones generales
- PK `Id uuid` salvo Identity y tablas puente con clave natural compuesta. Todas las filas de negocio, incluidas asociaciones, tienen `AcademyId uuid NOT NULL`, FK Academy. Usar UNIQUE (AcademyId, Id) en principal y FK compuesta (AcademyId, ForeignId) en dependiente; nunca permitir relaciones cruzadas. Las referencias de usuario global se validan mediante membresía cuando corresponda.
- `date`/DateOnly para vigencias y fechas civiles, `time`/TimeOnly para recurrencias, `timestamptz` para instantes UTC. Guardar zona IANA de academia; calcular meses y horarios en zona local. ValidFrom inclusivo, ValidTo exclusivo (propuesta técnica; fecha de baja efectiva = primer día no activo); null = sin fin. Documentar en UI. Intervalos horarios [inicio, fin), sin sesiones nocturnas que crucen medianoche en MVP salvo decisión posterior.
- `numeric(14,2)` importes, `numeric(12,4)` tarifas, minutos integer positivos. Importes de ajustes con signo, pagos positivos. Moneda de academia fija mientras existan movimientos en MVP. `CreatedAt`, `UpdatedAt` y actor cuando proceda; token de concurrencia en entidades mutables críticas. Estados como enum persistido con valores explícitos y restricciones.
- Campos enumerados abajo son mínimos; `?` nullable. FKs con RESTRICT en histórico; cascada solo en dependientes sin historia (borradores/puentes revisados). No borrar datos financieros emitidos. Estados de baja en personas y catálogos; procesos de privacidad específicos, no soft-delete indiscriminado.

## Organización e identidad
| Entidad | Campos propios (además de convenciones) | Restricciones/índices |
|---|---|---|
| Academy | Name, Slug, Status, TimeZone, Currency, Address?, Phone?, Email?, LogoRef? | Slug único global |
| AcademySettings | AcademyId PK, BillingDay, DueDay, AllowTeacherOwnSettlement, RecoveryPolicy | Días 1–28 propuestos; políticas tipadas, no código ejecutable |
| ApplicationUser | Identity estándar + Name | Identidad global; UserName normalizado único, correo opcional (índice único para valores no nulos). Los propietarios conservan el correo de bootstrap. |
| AccountSignIn | Id, UserId, ExpiresAt | Identificador aleatorio de cada inicio de sesión y vencimiento UTC. FK a la cuenta global e índice por usuario y vencimiento. Cerrar sesión elimina la fila para revocar también los circuitos que la compartían. |
| OwnerMfaReset | Id, AcademyId, UserId, Operator, VerificationReference, Reason, OccurredAt | Auditoría del CLI. FK a la academia y al usuario. Registra el operador, la referencia de la comprobación y el motivo, sin datos de autenticación. |
| AcademyMembership | UserId, RoleId, IsActive | Unique academia/usuario/rol; múltiples roles permitidos |
| Role | Name, AcademyId? | Roles plantilla globales inmutables o locales; plataforma separada; no asignar roles de otra academia |
| RolePermission | RoleId, Permission | Unique rol/permiso |
| AcademicYear | Name, StartDate, EndDate, IsActive | Fechas válidas, sin solapes si solo un curso activo |
| AuditLog | UserId?, Action, EntityType, EntityId, Timestamp, Reason?, Changes?, CorrelationId? | Append-only; índices academia/fecha y entidad; evitar secretos y PII innecesaria |

## Personas y catálogos
| Entidad | Campos propios | Restricciones/índices |
|---|---|---|
| Student | FirstName, LastName, BirthDate?, Phone?, Email?, Status, JoinedOn, LeftOn?, Notes? | Índice academia/estado/nombre; no asumir nombre único |
| Guardian | Name, Phone?, Email? | Búsqueda por nombre |
| StudentGuardian | StudentId, GuardianId, Relationship | Unique pareja; varios hermanos pueden compartir tutor |
| StudentAcademicRecord | StudentId, AcademicYearId, EducationLevelId | Unique alumno/año (propuesta; nivel actual editable con auditoría) |
| Teacher | UserId?, Name, Phone?, Email?, Status | Unique academia/UserId cuando no null |
| TeacherRate | TeacherId, PricePerHour, ValidFrom, ValidTo? | Tarifa >=0; no solapes por profesor |
| EducationLevel | Name, Category, SortOrder, IsActive | Categorías escolar/idioma/otros; configurable |
| Subject | Name, IsActive | Unique academia/nombre normalizado |
| TeachingService | Name, Description?, IsActive | Unique academia/nombre normalizado |
| HourlyRate | TeachingServiceId, PricePerHour, ValidFrom, ValidTo? | Tarifa >=0, no solapes por servicio |
| ClassGroup | TeachingServiceId, Name, IsActive | Índice servicio/estado |
| ClassGroupEducationLevel | ClassGroupId, EducationLevelId | Unique pareja; vacío = sin restricción explícita |
| ClassGroupSubject | ClassGroupId, SubjectId | Unique pareja |
| Classroom | Name, Capacity, IsActive | Capacidad positiva |

Preconfigurar solo bajo autorización de la academia piloto: refuerzo general 4,50, ciencias 6, inglés 7 EUR/h; español sin tarifa (no crear precio ficticio). Si una academia necesita un grupo con varios precios según alumno, usar override al inicio; no asumir que el grupo determina nivel del alumno.

## Horarios, matrículas y sesiones
| Entidad | Campos propios | Restricciones/índices |
|---|---|---|
| ClassSchedule | ClassGroupId, TeacherId, ClassroomId?, DayOfWeek, StartTime, EndTime, Capacity, ValidFrom, ValidTo? | Fin > inicio, capacidad positiva y <= aula si aplica; no solapes profesor/aula con vigencias comunes |
| CalendarException | StartDate, EndDate, Reason, Type, IsTeacherPayable?, IsCancelled | Intervalo válido; cierre no facturable; remuneración nullable hasta decisión |
| Enrollment | StudentId, ClassGroupId, StartDate, EndDate?, IsCancelled, RegisteredAt? | Sin matrículas activas duplicadas para mismo alumno/grupo y periodo; histórico |
| EnrollmentSchedule | EnrollmentId, ClassGroupId, ClassScheduleId, ValidFrom, ValidTo? | Mismo grupo; vigencia dentro de matrícula/horario; no solapes de franja contratada |
| EnrollmentRateOverride | EnrollmentId, PricePerHour, ValidFrom, ValidTo?, Reason | No solapes, tarifa >=0 |
| ClassSession | ClassGroupId, ClassScheduleId?, OriginDate?, TeachingServiceId, TeacherId, ClassroomId?, StartsAt, EndsAt, Capacity, Status, IsBillable, IsTeacherPayable? | Unique academia/horario/fecha origen si recurrente; índice profesor/fecha y grupo/fecha; fin > inicio |
| SessionParticipant | ClassSessionId, StudentId, EnrollmentId?, IsActive, ReleasedForRecovery | Único por sesión, alumno y tipo de participación; matrícula en la habitual; vínculo de reserva en la recuperación; aviso previo libera aforo y conserva facturación habitual |
| Attendance | SessionParticipantId, Status, Notes?, RecordedBy, RecordedAt | Unique participante; Unrecorded puede ser ausencia de fila, no Absent automático |
| RecoveryCredit | OriginParticipantId, OriginRevision?, Minutes, AdvanceNotice, IsRevoked, GrantedBy, GrantedAt, WithdrawnAt?, WithdrawalReason? | Único por participante de origen; la revisión puede estar vacía para un aviso anterior a la asistencia. La anulación manual tiene fecha UTC y motivo juntos, exige IsRevoked y no se restaura. El autor y las acciones se auditan. |
| RecoveryBooking | CreditId, TargetParticipantId, OperationId, Minutes, Status, BookedBy, BookedAt, DenialReason? | Claves compuestas por academia; minutos positivos; operación única; un vínculo vigente o definitivo por derecho; motivo obligatorio al denegar; historial auditado |

Enums orientativos: Student/Teacher Active, Inactive; Enrollment Active, Ended, Suspended (vigencia es fuente temporal); Session Scheduled, Completed, Cancelled, Rescheduled (si se mueve mantener clave origen o relación explícita); ParticipationType Regular, Recovery, Additional; ReservationStatus Active, Cancelled; Attendance Present, Absent, Excused, Unrecorded; RecoveryCredit Open, Exhausted, Revoked; Booking Reserved, Completed, Cancelled, NeedsReview, ReleasedAfterReview, DeniedAfterReview. No cambiar estados arbitrariamente. Rescheduled puede representarse por edición de una sesión futura auditada, preservando su origen; decisión de implementación en fase de calendario.

Calendario: generar por fecha local y horario vigente, incluir representaciones de cierres si necesarias para remuneración pendiente. Generación idempotente por clave de origen aunque se traslade la sesión. Materializar participantes esperados en horizonte móvil (~60 días) y garantizar mes objetivo completo antes de facturar. Reconciliar futuros participantes al cambiar matrícula, no borrar asistencias ni cargos históricos. Proteger filas de sesiones/horarios en orden determinista al reservar, contar plazas activas y validar capacidad dentro de transacción. En matrículas comprobar capacidad recurrente en vigencias solapadas, incluso más allá del horizonte materializado; serializar cambios concurrentes de franjas. Validar conflictos de tiempo también con recuperaciones. No asumir que índice único por sí solo protege capacidad.

```mermaid
erDiagram
    ACADEMY ||--o{ STUDENT : posee
    STUDENT ||--o{ STUDENT_GUARDIAN : tiene
    GUARDIAN ||--o{ STUDENT_GUARDIAN : tutela
    STUDENT ||--o{ STUDENT_ACADEMIC_RECORD : historial
    TEACHING_SERVICE ||--o{ HOURLY_RATE : tarifa
    TEACHING_SERVICE ||--o{ CLASS_GROUP : agrupa
    CLASS_GROUP ||--o{ CLASS_SCHEDULE : ofrece
    TEACHER ||--o{ CLASS_SCHEDULE : imparte
    TEACHER ||--o{ TEACHER_RATE : tarifa
    STUDENT ||--o{ ENROLLMENT : contrata
    CLASS_GROUP ||--o{ ENROLLMENT : recibe
    ENROLLMENT ||--o{ ENROLLMENT_SCHEDULE : selecciona
    CLASS_SCHEDULE ||--o{ ENROLLMENT_SCHEDULE : corresponde
    ENROLLMENT ||--o{ ENROLLMENT_RATE_OVERRIDE : personaliza
    CLASS_SCHEDULE o|--o{ CLASS_SESSION : genera
    CLASS_GROUP ||--o{ CLASS_SESSION : contiene
    TEACHER ||--o{ CLASS_SESSION : imparte
    CLASS_SESSION ||--o{ SESSION_PARTICIPANT : espera
    STUDENT ||--o{ SESSION_PARTICIPANT : participa
    ENROLLMENT o|--o{ SESSION_PARTICIPANT : origina
    SESSION_PARTICIPANT ||--o| ATTENDANCE : registra
    SESSION_PARTICIPANT ||--o| RECOVERY_CREDIT : origina
    RECOVERY_CREDIT ||--o{ RECOVERY_BOOKING : utiliza
    SESSION_PARTICIPANT ||--o| RECOVERY_BOOKING : destino
```

## Cobros
| Entidad | Campos propios | Restricciones/índices |
|---|---|---|
| MonthlyCharge | StudentId, Year, Month, IssueDate?, IssuedAt?, DueDate?, Status | Unique academia/alumno/año/mes; mes 1–12; estado Draft/Issued/Voided |
| ChargeLine | MonthlyChargeId, EnrollmentId, ClassSessionId, BillableMinutes, HourlyRate, Amount, Description, SupplementalAt? | Unique cuota/matrícula/sesión; snapshot de minutos y precio; las líneas emitidas se conservan |
| ChargeAdjustment | MonthlyChargeId, Amount, Reason, CreatedBy, CreatedAt, OperationId | Importe distinto de cero, motivo requerido, operación única por academia, historial de solo adición |
| Payment | StudentId, Amount, PaymentDate, Method, Status, RecordedBy, Reference?, Notes?, OperationId | Amount >0; unique academia/OperationId para reintentos; métodos Cash, Bizum, BankTransfer; estado Posted/Voided |
| PaymentAllocation | PaymentId, MonthlyChargeId, Amount | Unique pago/cuota (o varias líneas con ID de operación, justificar); importe >0; mismo alumno y tenant |

Ajustes negativos no borran pagos. Si dejan saldo acreedor, representar explícitamente crédito y bloquear devoluciones automáticas hasta definir política. Corrección de pagos: conservar original, estado/reversión auditada y efecto en saldo/caja; no cambiar historia cerrada sin procedimiento. Si se admiten pagos adelantados, conservar importe no aplicado y mostrarlo claramente; no asignar a cuotas inexistentes ni perder fondos. Fase 3 definirá el flujo definitivo de devolución/reversión y fechas contables. Bloquear cuotas y pagos afectados en orden estable al aplicar dinero; suma aplicaciones vigentes <= importe del pago, no sobreaplicar al saldo. Operación idempotente con clave de solicitud. Usar transacciones PostgreSQL y reintentos controlados.

```mermaid
erDiagram
    STUDENT ||--o{ MONTHLY_CHARGE : debe
    STUDENT ||--o{ PAYMENT : abona
    MONTHLY_CHARGE ||--o{ CHARGE_LINE : contiene
    ENROLLMENT ||--o{ CHARGE_LINE : contrata
    CLASS_SESSION ||--o{ CHARGE_LINE : origina
    MONTHLY_CHARGE ||--o{ CHARGE_ADJUSTMENT : ajusta
    PAYMENT ||--o{ PAYMENT_ALLOCATION : distribuye
    MONTHLY_CHARGE ||--o{ PAYMENT_ALLOCATION : recibe
```

Las tarifas de servicio conservan las versiones retiradas mediante `HourlyRate.IsArchived`. El índice por academia, servicio y fecha inicial se aplica solo a las tarifas no retiradas. Las revisiones usan `xmin` para rechazar una edición que quedó desactualizada.

## Liquidaciones y gastos
| Entidad | Campos propios | Restricciones/índices |
|---|---|---|
| TeacherSettlement | TeacherId, Year, Month, Currency, Version, ApprovedAt?, ApprovedBy? | Única por academia, profesor y mes. Aprobada cuando tiene aprobación vigente; saldo derivado de líneas, ajustes y pagos vigentes |
| TeacherSettlementLine | SettlementId, ClassSessionId, SessionDate, Minutes, Payable?, HourlyRate?, Amount?, Issue, SessionStatus | Única por liquidación y sesión. La tarifa mantiene cuatro decimales y el importe se redondea por línea. Los datos se conservan al aprobar |
| TeacherSettlementAdjustment | SettlementId, OperationId, Amount, Reason, Actor, OccurredAt | Ajuste inmutable de borrador, importe con signo, motivo obligatorio e idempotencia |
| TeacherPayment | SettlementId, Amount, PaymentDate, Method, Status, OperationId, RecordedBy | Relación uno a muchos; un único pago vigente por el saldo completo en el MVP. Separado de los cobros de alumnos y de los gastos |
| TeacherPaymentReversal | PaymentId, Reason, ReversedBy, ReversedAt, OperationId | Una anulación auditada por pago, sin salida de dinero por devolución |
| TeacherSettlementEvent | SettlementId, Approved, Snapshot?, Reason?, Actor, OccurredAt, OperationId, ExpectedVersion | Eventos inmutables de aprobación y revocación. Conservan líneas e importes aprobados aunque cambie el borrador posterior |
| TeacherSessionPayDecision | ClassSessionId, Payable, Reason, DecidedBy, DecidedAt | Decisión motivada e inmutable para festivos y cancelaciones |
| ExpenseCategory | Name, NormalizedName, IsActive, Version | Única por academia y nombre normalizado |
| Expense | CategoryId, CategoryName, Description, Currency, Amount, AccrualDate, OperationId?, RecurringExpenseId?, RecurringExpenseVersionId?, OccurrenceMonth?, Revision, IsVoided | Importe positivo, revisión concurrente y estado vigente o anulado. Clave de operación para puntuales e índice único por academia, regla y mes, incluidas las ocurrencias anuladas. |
| ExpenseChange | ExpenseId, OperationId, Number, Before, After?, Reason, Actor, OccurredAt | FK compuesta por academia y gasto. Claves únicas por operación y por revisión. Los valores anteriores y corregidos se guardan en JSONB. Un evento sin valores posteriores representa anulación. PostgreSQL impide modificar o eliminar estos eventos. |
| ExpensePayment | ExpenseId, Amount, PaymentDate, Method, Status, OperationId, RecordedBy | Relación uno a muchos; un pago vigente que cubre todo el gasto en el MVP, sin compartir registros con pagos docentes |
| ExpensePaymentReversal | PaymentId, Reason, ReversedBy, ReversedAt, OperationId | Una anulación auditada por pago, con motivo obligatorio |
| RecurringExpense | CreationOperationId, Version, EndsOn? | Identidad estable de la regla mensual. Fin exclusivo y generación idempotente |
| RecurringExpenseVersion | RuleId, Revision, EffectiveFrom, DayOfMonth, CategoryId, CategoryName, Description, Currency, Amount, OperationId | Versiones inmutables con día 1–31. La ocurrencia conserva la versión utilizada |
| FinancialPeriod | Month, IsClosed, Version? | Clave compuesta academia/primer día de mes local. La versión cambia al modificar un periodo abierto y al cerrar o reabrir. |
| FinancialPeriodEvent | Month, OperationId, ExpectedVersion?, Closed, ClosingNumber, Reason, Actor, OccurredAt, Snapshot? | FK compuesta al periodo. Operación única por academia y una entrada por academia, mes, número y acción. Motivo obligatorio. Los cierres guardan devengo, caja y saldos por moneda en JSONB. Las reaperturas apuntan al número del cierre sin sustituir sus cifras. PostgreSQL impide actualizar o eliminar estas entradas. |

```mermaid
erDiagram
    TEACHER ||--o{ TEACHER_SETTLEMENT : recibe
    TEACHER_SETTLEMENT ||--o{ TEACHER_SETTLEMENT_LINE : contiene
    CLASS_SESSION ||--o{ TEACHER_SETTLEMENT_LINE : remunera
    TEACHER_SETTLEMENT ||--o{ TEACHER_ADJUSTMENT : ajusta
    TEACHER_SETTLEMENT ||--o{ TEACHER_PAYMENT : abona
    EXPENSE_CATEGORY ||--o{ EXPENSE : clasifica
    EXPENSE_CATEGORY ||--o{ RECURRING_EXPENSE : clasifica
    RECURRING_EXPENSE ||--o{ RECURRING_EXPENSE_VERSION : versiona
    RECURRING_EXPENSE_VERSION o|--o{ EXPENSE : genera
    EXPENSE ||--o{ EXPENSE_CHANGE : conserva
    EXPENSE ||--o{ EXPENSE_PAYMENT : salda
    EXPENSE_PAYMENT ||--o| EXPENSE_PAYMENT_REVERSAL : anula
    FINANCIAL_PERIOD ||--o{ FINANCIAL_PERIOD_EVENT : registra
```

## Atribución de estadísticas

Las líneas de cuota y liquidación docente guardan el identificador de servicio con la sesión. La migración toma el servicio de la sesión materializada para las líneas anteriores. Una vez guardada la atribución, los nuevos cambios del servicio de la sesión no reclasifican una línea ya emitida o aprobada. Las estadísticas agrupan por identidad de grupo o servicio y muestran sus nombres de catálogo. Los ajustes de cabecera conservan sus propios importes y se muestran fuera del margen directo.

## Vigencias académicas implementadas

La vigencia de matrícula y de cada franja usa fin exclusivo. Guardar un cambio cierra los tramos vigentes en la fecha efectiva y conserva sus periodos anteriores. Cerrar una matrícula acorta sus asignaciones futuras. Anularla desde su fecha inicial, antes de que empiece, conserva el registro y sus enlaces como historial y los excluye de la ocupación. La vista semanal calcula horarios y plazas a partir de las franjas y matrículas vigentes. Los cierres se guardan con fin exclusivo y la interfaz recibe el último día incluido. La anulación conserva el registro del cierre. Los contactos de alumno y tutor son opcionales y se consultan con permisos de propietario.

## Generación mensual de sesiones

La generación manual registra cada franja recurrente por academia, franja y fecha local. Persiste inicio y fin en UTC, añade las matrículas vigentes como participantes de sesiones ordinarias y registra las fechas con cierre como canceladas. Un cierre queda fuera de facturación y conserva pendiente la decisión sobre remuneración. Generar conserva las filas ya registradas. La actualización explícita del mes aplica cambios solo a sesiones futuras. Las franjas que dejan de corresponder se guardan como retiradas y los participantes que dejan de estar previstos se inactivan. Las sesiones ya iniciadas conservan su horario, estado y participantes. Las sesiones extraordinarias quedan para incrementos posteriores. El horizonte automático abarca 60 días más el resto de su último mes. Una hora ambigua o inexistente al cambiar la hora oficial detiene la generación de ese mes hasta que se revise la franja.

AgendaReconciliation guarda una fila por academia y mes con su revisión y, cuando existe, el código de incidencia. Se escribe en la transacción del cambio académico. Hangfire reconcilia las sesiones futuras y retira la revisión procesada en la misma transacción, según el ADR 015.

La fila de sesión distingue una cancelación puntual mediante el motivo, el identificador de usuario y el instante. Generación y reconciliación conservan esa fila aunque después cambie su origen recurrente. La sesión, las reservas afectadas, las decisiones docentes y los borradores se actualizan en la misma transacción, coordinada con el bloqueo del periodo económico. [ADR 016](adr/016-session-cancellation.md)

ClassCancellationEvent conserva la identidad, fecha efectiva, motivo y autor de cada cancelación y restauración. CancellationCorrection vincula la línea emitida original al evento, con una sola corrección por línea y cancelación. CompensationApplication vincula la compensación con una cuota posterior del mismo alumno y academia mediante claves compuestas. Solo puede existir una aplicación vigente por compensación. La anulación conserva operación, autor, instante y motivo. El devengo se lee de las fechas del evento y el efecto sobre la deuda se deriva de las correcciones y aplicaciones vigentes. [ADR 017](adr/017-cancellation-compensations.md)


## Vista previa de cuotas

La vista previa utiliza sesiones guardadas y participantes activos. Cada sesión conserva el identificador de su servicio. La migración rellena ese identificador para las sesiones anteriores a este cambio a partir del servicio asociado a su grupo en el momento de migrar. La tarifa de matrícula vigente tiene prioridad sobre la del servicio. Una tarifa ausente o solapada deja la línea y el total pendientes. La vista previa y el borrador usan la misma aritmética decimal. Se redondea cada línea a dos decimales con empates alejándose de cero, y el total suma esas líneas. Al generar borradores se completa el mes y se actualizan las sesiones futuras en la misma transacción. Los borradores en revisión conservan las líneas calculables y su total figura como pendiente. La emisión manual requiere un vencimiento común igual o posterior a la fecha local de emisión. Antes de emitir se contrasta la versión revisada y el contenido de cada borrador con el cálculo vigente. Las cuotas emitidas conservan importes, líneas y fechas en las regeneraciones.

El propietario puede registrar un ajuste a nivel de cuota emitida, positivo o negativo, con dos decimales y motivo obligatorio. El total ajustado suma las líneas emitidas y su historial de ajustes. Mientras se define el saldo acreedor, se rechazan los ajustes que dejan el total por debajo de cero. La vinculación a una línea concreta y los flujos de crédito/devolución quedan pendientes.

### Cargos por altas posteriores

Tras emitir la cuota, se pueden confirmar líneas adicionales de matrículas registradas después de la emisión. Solo se incluyen sesiones facturables del mismo mes que empezaron después del alta efectiva o en ese momento, con matrícula y participante vigentes. Se conserva el vencimiento original. Una tarifa ausente bloquea la confirmación y un cambio entre la vista previa y la confirmación requiere una nueva revisión. Una sesión ya incluida en la cuota queda excluida aunque cambie la matrícula asociada. Para las cuotas emitidas antes de guardar el instante de emisión, se usa su fecha local como referencia y se exigen matrículas con instante de registro disponible. Las matrículas anteriores a esta migración conservan ese dato vacío.

### Cobro completo

El registro manual guarda el pago y su aplicación a una cuota emitida en una sola transacción. Dos claves foráneas compuestas exigen que pago y cuota pertenezcan al mismo alumno y academia. El servidor relee el saldo antes de guardar y exige que coincida con el importe revisado. La fecha del cobro va desde la emisión hasta hoy en la zona de la academia. Los ajustes negativos posteriores respetan el importe ya cobrado mientras se decide cómo tratar créditos y devoluciones. Los cobros parciales y el reparto entre cuotas quedan aplazados.

## Integridad avanzada y migraciones
- Exclusion constraints con rangos PostgreSQL (si disponibles y verificadas) o bloqueo de entidad padre + validación transaccional para vigencias de tarifas, horarios y matrículas. No confiar solo en validación UI.
- Índices por AcademyId y claves de búsqueda; índices compuestos según consultas reales (alumnos activos, sesiones por fecha/profesor, cuotas por periodo, pagos por fecha, recuperaciones abiertas). Crear índices FK no cubiertos y revisar planes de consultas.
- Concurrencia optimista para ediciones de formularios; pesimista/serializable cuando se protejan invariantes de agregados (plazas, pagos, créditos). Probar dos contextos/conexiones reales.
- Preparar migraciones reproducibles y datos de prueba separados. No ejecutar migraciones destructivas automáticamente al arrancar producción. Las primeras migraciones pueden ser incrementales por fase.
- Este modelo no incorpora aún facturación fiscal, múltiples monedas, adjuntos obligatorios ni nómina; no añadirlos implícitamente.

PaymentReversal conserva el motivo, la clave de operación, el autor y el instante de corrección, además de la fecha local. La clave por academia y pago limita la anulación a una fila. Una FK compuesta asegura que el pago original y el alumno pertenecen a la misma academia. Se conservan las aplicaciones originales. Las lecturas de saldo computan las aplicaciones de pagos contabilizados. Véase [ADR 011](adr/011-payment-record-corrections.md).

Asistencia por revisiones. AttendanceMark guarda academia, participante, revisión, estado, autor e instante UTC. La clave compuesta garantiza una revisión por participante y número dentro de la academia. La FK compuesta protege el vínculo con SessionParticipant. La última revisión es el estado vigente. Una lista sin cambios guardados sigue sin registrar. Una corrección a Sin registrar conserva las revisiones anteriores.
