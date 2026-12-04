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
| ApplicationUser | Identity estándar + Name | Identidad global, email normalizado único según configuración |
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
| CalendarException | StartDate, EndDate, Reason, Type, IsTeacherPayable? | Intervalo válido; cierre no facturable; remuneración nullable hasta decisión |
| Enrollment | StudentId, ClassGroupId, StartDate, EndDate?, Status | Sin matrículas activas duplicadas para mismo alumno/grupo y periodo; histórico |
| EnrollmentSchedule | EnrollmentId, ClassScheduleId, ValidFrom, ValidTo? | Mismo grupo; vigencia dentro de matrícula/horario; no solapes de franja contratada |
| EnrollmentRateOverride | EnrollmentId, PricePerHour, ValidFrom, ValidTo?, Reason | No solapes, tarifa >=0 |
| ClassSession | ClassGroupId, ClassScheduleId?, OriginDate?, TeacherId, ClassroomId?, StartsAt, EndsAt, Capacity, Status, IsBillable, IsTeacherPayable? | Unique academia/horario/fecha origen si recurrente; índice profesor/fecha y grupo/fecha; fin > inicio |
| SessionParticipant | ClassSessionId, StudentId, EnrollmentId?, ParticipationType, ReservationStatus | Unique sesión/alumno; regular requiere matrícula; recuperación requiere vínculo de reserva; cancelados no ocupan plaza |
| Attendance | SessionParticipantId, Status, Notes?, RecordedBy, RecordedAt | Unique participante; Unrecorded puede ser ausencia de fila, no Absent automático |
| RecoveryCredit | OriginalParticipantId, GrantedMinutes, Status, GrantedBy, GrantedAt, Reason? | Unique participante origen; minutos >0; conceder/revocar auditable |
| RecoveryBooking | RecoveryCreditId, TargetParticipantId, ReservedMinutes, Status, BookedBy, BookedAt | Unique participante destino; minutos >0; saldo no negativo; historial de cancelación |

Enums orientativos: Student/Teacher Active, Inactive; Enrollment Active, Ended, Suspended (vigencia es fuente temporal); Session Scheduled, Completed, Cancelled, Rescheduled (si se mueve mantener clave origen o relación explícita); ParticipationType Regular, Recovery, Additional; ReservationStatus Active, Cancelled; Attendance Present, Absent, Excused, Unrecorded; RecoveryCredit Open, Exhausted, Revoked; Booking Reserved, Completed, Cancelled, Missed. No cambiar estados arbitrariamente. Rescheduled puede representarse por edición de una sesión futura auditada, preservando su origen; decisión de implementación en fase de calendario.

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
| MonthlyCharge | StudentId, Year, Month, IssueDate?, DueDate, Status | Unique academia/alumno/año/mes; mes 1–12; estado Draft/Issued/Voided |
| ChargeLine | MonthlyChargeId, EnrollmentId, ClassSessionId, BillableMinutes, HourlyRate, Amount, Description | Unique cuota/matrícula/sesión; snapshot de minutos y precio; no modificar emitida |
| ChargeAdjustment | MonthlyChargeId, Amount, Reason, CreatedBy, CreatedAt, RelatedChargeLineId? | Importe distinto de cero; motivo requerido |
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

## Liquidaciones y gastos
| Entidad | Campos propios | Restricciones/índices |
|---|---|---|
| TeacherSettlement | TeacherId, Year, Month, Status, ApprovedAt?, ApprovedBy? | Unique profesor/mes; Draft/Approved/Voided; saldo derivado |
| TeacherSettlementLine | SettlementId, ClassSessionId, PayableMinutes, HourlyRate, Amount | Unique liquidación/sesión; snapshot |
| TeacherAdjustment | SettlementId, Amount, Reason, CreatedBy, CreatedAt | Importe con signo, motivo obligatorio; horas extra manuales si procede |
| TeacherPayment | SettlementId, Amount, PaymentDate, Method, Status, OperationId | Importe positivo; idempotencia; no duplicar en Expense |
| ExpenseCategory | Name, IsActive | Unique academia/nombre |
| Expense | CategoryId, Description, Amount, ExpenseDate, PaymentDate?, RecurringExpenseId?, OccurrenceDate?, Status, AttachmentRef? | Importe positivo; unique origen/ocurrencia si recurrente; pago nullable si no pagado |
| RecurringExpense | CategoryId, Description, Amount, Frequency, ValidFrom, ValidTo?, DayOfMonth? | Generación idempotente por ocurrencia; mensual inicialmente |
| FinancialPeriod | Year, Month, Status, ClosedAt?, ClosedBy? | Unique academia/año/mes; Open/Closed |

```mermaid
erDiagram
    TEACHER ||--o{ TEACHER_SETTLEMENT : recibe
    TEACHER_SETTLEMENT ||--o{ TEACHER_SETTLEMENT_LINE : contiene
    CLASS_SESSION ||--o{ TEACHER_SETTLEMENT_LINE : remunera
    TEACHER_SETTLEMENT ||--o{ TEACHER_ADJUSTMENT : ajusta
    TEACHER_SETTLEMENT ||--o{ TEACHER_PAYMENT : abona
    EXPENSE_CATEGORY ||--o{ EXPENSE : clasifica
    EXPENSE_CATEGORY ||--o{ RECURRING_EXPENSE : clasifica
    RECURRING_EXPENSE o|--o{ EXPENSE : genera
```

## Integridad avanzada y migraciones
- Exclusion constraints con rangos PostgreSQL (si disponibles y verificadas) o bloqueo de entidad padre + validación transaccional para vigencias de tarifas, horarios y matrículas. No confiar solo en validación UI.
- Índices por AcademyId y claves de búsqueda; índices compuestos según consultas reales (alumnos activos, sesiones por fecha/profesor, cuotas por periodo, pagos por fecha, recuperaciones abiertas). Crear índices FK no cubiertos y revisar planes de consultas.
- Concurrencia optimista para ediciones de formularios; pesimista/serializable cuando se protejan invariantes de agregados (plazas, pagos, créditos). Probar dos contextos/conexiones reales.
- Preparar migraciones reproducibles y datos de prueba separados. No ejecutar migraciones destructivas automáticamente al arrancar producción. Las primeras migraciones pueden ser incrementales por fase.
- Este modelo no incorpora aún facturación fiscal, múltiples monedas, adjuntos obligatorios ni nómina; no añadirlos implícitamente.
