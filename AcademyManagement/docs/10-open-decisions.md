# Registro de decisiones pendientes y supuestos

Las decisiones confirmadas están en docs/02. Las siguientes no impiden Fase 1, pero las que afectan a una fase deben resolverse antes de habilitarla en producción. No pedir de nuevo lo ya confirmado.

| Tema | Estado / comportamiento provisional | Resolver antes de |
|---|---|---|
| Precio español | Desconocido; servicio sin tarifa, bloquear emisión | Cobros español |
| Descuentos | Desconocidos; override o ajuste manual, no reglas automáticas | Automatizar descuentos |
| Baja a mitad de mes | Ajuste manual. Los ajustes que generen saldo acreedor se bloquean. Las devoluciones efectivas quedan aplazadas y se registrarán aparte como salidas de caja en su fecha efectiva | Cobros reales |
| Cancelación por academia | Festivos/vacaciones no cobrados; otras cancelaciones requieren ajuste/recuperación según caso | Cobros reales |
| Emisión y vencimiento | Aprobados para la emisión manual. El propietario emite los borradores listos y elige una fecha de vencimiento común para el lote. La fecha de emisión es la fecha local de la academia. El día de generación de borradores lo elige cada academia en su configuración. La opción queda desactivada hasta indicarlo. | Configurar antes de activar |
| Redondeo | Confirmado el 5 de diciembre de 2026. Dos decimales por línea, con los empates alejándose de cero. El total suma las líneas redondeadas. | Resuelto |
| Pago parcial/anticipado | Cobros parciales aplazados por el propietario. El flujo actual aplica el importe completo pendiente a una cuota emitida. Anticipos y reparto entre cuotas pendientes de decisión. | Antes de habilitar los flujos aplazados |
| Devoluciones efectivas | Aplazadas. Queda por definir el detalle del flujo. La devolución efectiva se registrará por separado como salida de caja en su fecha real. | Activar devoluciones |
| Compatibilidad educativa | Niveles/subjects configurables; sugerir/validar según academia, excepciones autorizadas; no restringir edad en idiomas | Matrículas |
| Capacidad y aulas | Capacidad por franja/sesión propuesta; aulas opcionales hasta conocer uso | Horarios |
| Remuneración extra/sustitución | Ajustes explícitos; no asumir pago doble ni tarifa real | Liquidaciones |
| Observaciones/tutores | Datos mínimos y permisos limitados; validar necesidad y retención | Piloto |
| Alojamiento | Local o remoto aún no decidido; VPS europeo recomendado | Despliegue |
| RLS PostgreSQL | Evaluar antes de clientes externos; no confiar solo en EF | Comercialización |
| Licencias/paquetes | Verificar versiones .NET 10 y licencias (QuestPDF, MudBlazor, Hangfire storage, validadores, etc.) | Incorporar dependencia |
| RPO/RTO y retención | 24 h / 4 h objetivos propuestos; retención por acordar | Piloto |
| Facturación fiscal | MVP control interno de cobros, no asumir cumplimiento fiscal; revisar si se requiere emisión fiscal | Uso fiscal/comercial |
| Nombre/logotipo | AcademyManagement nombre técnico provisional | Branding |

## Cambios de diseño respecto a propuestas anteriores
- No cuota fija por cuatro semanas ni por asistencia efectiva; confirmado calendario real.
- No tarifa escalonada/bonos en MVP; precio por hora configurable.
- No fichaje diario de profesor; horas programadas remunerables.
- Profesor por franja y por sesión, no exclusivamente por grupo.
- Recuperación separa derecho de reserva; conserva ausencia original.
- Multi-tenant lógico desde inicio, sin suscripciones comerciales.
- PWA instalable sin offline; Interactive Server como propuesta técnica.

## Decisiones técnicas nuevas de esta documentación
Intervalos semiabiertos, claves de origen, OperationId, estado nullable de remuneración pendiente, tipos numeric, estados de reserva y reglas de bloqueo son concreciones de diseño propuestas para que Codex pueda trabajar. Revisarlas en fase correspondiente y documentar cambios; no representan nuevas políticas de negocio aceptadas. El modelo es lógico, no SQL ni migración probada.

## Decisiones adoptadas durante la implementación

| Área | Decisión aplicada | Referencia |
|---|---|---|
| Prototipos | Se adoptó la paleta compartida de MudBlazor, navegación por rol y adaptación progresiva de las pantallas con funcionalidad disponible. Los mensajes de validación identifican el campo cuando se conoce. | [Diseño de interfaz](06-ui-design.md) |
| Gastos y liquidaciones | Se permiten correcciones y anulaciones auditadas de gastos sin pagos vigentes. La ocurrencia recurrente anulada conserva su clave y la vencida antes de un cambio de versión conserva sus datos. La aprobación docente definitiva se reserva para meses finalizados. | [ADR 009](adr/009-teacher-settlement.md) y [ADR 012](adr/012-expenses-and-recurring-rules.md) |
| Cierre mensual | El propietario debe reabrir con motivo el mes de caja original para anular un cobro o pago de un periodo cerrado. Las versiones históricas quedan disponibles tras la reapertura y se exige un nuevo cierre explícito con observaciones opcionales. | [ADR 013](adr/013-financial-period-closing.md) |
| Alta de profesores | Listado, alta y ficha en rutas independientes. La tarifa inicial es opcional, con importe y fecha obligatorios si se informa. La ficha y su tarifa inicial se guardan juntas. | [Diseño de interfaz](06-ui-design.md) |
| Acceso docente | El propietario puede asignar y retirar acceso desde la ficha. El usuario puede ser un alias sin correo o un identificador de correo compatible con las cuentas anteriores. La retirada desactiva la membresía Teacher local y desvincula la ficha, sin eliminar la identidad; la cuenta retirada no se reutiliza automáticamente. El operador conserva la entrega del código privado. | [ADR 010](adr/010-identity-and-tenant-contexts.md) |
| Facturación inicial | Emisión manual con vencimiento común, redondeo por línea y cobro completo. El propietario aplazó la introducción de pagos parciales y el reparto de un pago entre cuotas. | [Reglas de negocio](02-business-rules.md) y tabla de esta página |
| Control anual | Ventana de doce meses desde el mes elegido. Al abrir se usa enero del año local de la academia. Solo las cuotas emitidas cuentan como deuda. Se incluye a los alumnos con una cuota emitida dentro del periodo aunque estén de baja. Se muestra saldo parcial si ya existe un pago y queda saldo tras un ajuste. | [Diseño de interfaz](06-ui-design.md) |
| Caja de cobros | Periodo inicial desde el primer día del mes local hasta hoy. El rango incluye ambas fechas. Se agrupan pagos contabilizados por su fecha de recepción y método, una vez por pago. | FIN y COB en [Reglas de negocio](02-business-rules.md) |
| Justificante interno | Se imprime desde el navegador. El importe, la fecha y el método provienen del registro original. Si el cobro se anula, el justificante muestra el estado, el motivo y la fecha de corrección. La referencia identifica ese pago. Los nombres se consultan al abrir el justificante. | [Diseño de interfaz](06-ui-design.md) |
| Entorno local | PostgreSQL 16 nativo fue la alternativa usada para verificar migraciones, integración y navegador cuando Docker Desktop no pudo completar el arranque. La aceptación de Docker sigue registrada por separado. | [Roadmap](07-development-roadmap.md) y [README](../README.md) |
| Recuperación de sesiones | Comando de operador por academia con verificación de membresía y permiso de horarios. El inicio histórico se indica expresamente. Se preparan meses completos hasta el mes de la fecha local más 60 días. Cada mes se guarda en una transacción independiente que admite repetir el comando. | [README](../README.md) y [Roadmap](07-development-roadmap.md) |
| Programación de sesiones | Hangfire gratuito con PostgreSQL. Habilitación explícita por academia y revalidación del permiso del propietario configurado. Una tarea diaria a las 02:00 UTC y otra al arrancar. Se guarda el último mes local confirmado en el esquema de Hangfire. | [README](../README.md#programación-diaria-de-sesiones) |
| Borradores programados | Activación explícita mediante DraftDay entre 1 y 28. Se comprueba el día en la zona de la academia y se guarda el primer mes pendiente en PostgreSQL. La primera ejecución comienza en el mes en curso. Los periodos anteriores se pueden calcular manualmente. | [README](../README.md#programación-mensual-de-borradores) |
| Anulación de cobro erróneo | Confirmado por el propietario. El importe deja de contar en Caja en su fecha original. La corrección conserva motivo, autor, instante UTC y fecha local. La cuota recupera el saldo pendiente, y el justificante queda marcado como anulado. | [ADR 011](adr/011-payment-record-corrections.md) |
| Cierre funcional de la Fase 3 | El propietario aprobó su cierre funcional y la entrada en Fase 4. Se mantienen aplazados los cobros parciales y las devoluciones efectivas. Los ajustes que generen saldo acreedor siguen bloqueados. La aceptación con Docker debe completarse antes de producción. | [Roadmap](07-development-roadmap.md) |
| Hora de registro de asistencia | El propietario confirmó que la lista se puede consultar con antelación y que los cambios se guardan a partir de la hora de inicio de la sesión. | [Reglas de negocio](02-business-rules.md) |
| Concesión de derechos de recuperación | La configuración inicial concede el derecho al guardar una ausencia justificada y permite autorizarlo manualmente para una no justificada. La configuración se guarda por academia. La política se aplica al registrar o corregir una ausencia. Los registros anteriores se pueden regularizar desde la lista. | [ADR 007](adr/007-recovery-and-capacity.md) |
| Duración, compatibilidad y avisos previos | Se reserva una sesión existente de duración exacta, del mismo servicio y nivel compatible, con aforo y sin solapamiento. Una ocurrencia cancelada no bloquea la recuperación. El aviso previo libera la plaza de origen y permite reservar sin marcar ausencia antes del inicio. Las recuperaciones parciales quedan aplazadas. | [ADR 007](adr/007-recovery-and-capacity.md) |
| Estadísticas | Las series comparten las cifras del resumen. Las líneas económicas guardan la atribución por grupo y servicio. Los ajustes sin atribución y los gastos generales se muestran fuera del margen directo. | [Reglas de negocio](02-business-rules.md#estadísticas-y-margen-directo) |
| Dashboard del propietario | Actividad y recuperaciones según la fecha local de referencia. Alumnos únicos con matrícula vigente, asistencia sobre marcas registradas, cobertura aparte y ocupación según las plazas asignadas. Las recuperaciones pendientes se reconstruyen a la fecha de referencia. Devengo, deuda actual, borradores y caja por fecha efectiva se muestran por separado. | [Reglas de negocio](02-business-rules.md#indicadores-del-resumen-del-propietario) |
| Gastos generales | Recurrencia mensual con historial y fecha efectiva futura. Una ocurrencia por academia, regla y mes. Pago completo con los métodos de Caja y anulación motivada. Hangfire recupera ocurrencias vencidas. Los movimientos docentes conservan su fuente separada. | [ADR 012](adr/012-expenses-and-recurring-rules.md) |
| Liquidaciones docentes | Redondeo por sesión a dos decimales, empates alejándose de cero. Ajustes motivados solo en borrador, revocación auditada sin pagos vigentes, pago completo en efectivo, transferencia o Bizum y anulación de errores sin devolución. El propietario puede habilitar la lectura de liquidaciones propias aprobadas. | [ADR 009](adr/009-teacher-settlement.md) |
| Incidencias de recuperaciones | Tras una falta a la recuperación se puede rehabilitar o denegar definitivamente con motivo. Los cambios incompatibles del origen anulan la reserva futura y exigen confirmación del propietario si ya se realizó la recuperación. La plaza original solo puede recuperarse por la vía ordinaria antes del inicio. | [ADR 007](adr/007-recovery-and-capacity.md) |
| Anulación de recuperaciones (12.7) | Propietario, motivo obligatorio; derecho disponible o reserva futura identificada, liberada en la misma transacción. No reactiva por asistencia ni concede caducidad automática. Si el aviso original es futuro, se revisa el aviso primero; iniciadas, consumidas y pendientes de revisión usan los flujos existentes. | [ADR 007](adr/007-recovery-and-capacity.md) |

## Compensaciones por cancelación de clase

Se aprobó aplicar íntegramente las compensaciones a cuotas posteriores del mismo alumno y academia, conservar obligaciones sin caducidad para bajas y alumnos sin cuota elegible y revisar antes de vincular ajustes anteriores. El flujo y el tratamiento del devengo están en el [ADR 017](adr/017-cancellation-compensations.md).

Se aprobó el registro por el propietario de devoluciones externas íntegras con fecha efectiva, método, referencia opcional y motivo. Se mantienen aplazados los pagos parciales, las devoluciones generales y los saldos acreedores generales. [ADR 017](adr/017-cancellation-compensations.md)
