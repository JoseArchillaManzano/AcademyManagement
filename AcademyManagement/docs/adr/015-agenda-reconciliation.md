# ADR 015 · Reconciliación pendiente de Agenda de clases

## Decisión

Mantener en PostgreSQL una fila pendiente por academia y mes. El cambio académico y el registro de la tarea se confirman juntos. Las franjas, las matrículas, los cierres de calendario y los cambios de grupo que afectan a sesiones solicitan reconciliación desde su fecha efectiva dentro del horizonte vigente.

Cada solicitud renueva la revisión de la fila. Hangfire consulta la cola al arrancar y cada minuto para cada academia configurada. Comparte el bloqueo distribuido de mantenimiento de sesiones y vuelve a comprobar la autorización del propietario configurado. La reconciliación futura y la retirada de su revisión pendiente ocurren en una transacción serializable. Una revisión nueva queda disponible para otra ejecución si llega durante una reconciliación.

## Protecciones y operación

Se conserva el horizonte de 60 días más el resto de su último mes. La tarea diaria conserva su punto de avance y recupera sesiones faltantes de meses abiertos. La actualización por cambios académicos actúa sobre sesiones futuras. El motor conserva las asistencias, liquidaciones, reservas y demás reglas vigentes. Una actualización automática que cambie el servicio, las horas, la facturabilidad o la matrícula incluida en una cuota emitida, o retire su sesión, queda pendiente de revisión. Los periodos cerrados quedan protegidos. Reconstruir meses anteriores al primer arranque automatizado y actuar sobre periodos reabiertos requiere revisión explícita y una acción manual del propietario. La generación programada de borradores también respeta esa revisión.

Agenda muestra los meses pendientes y distingue incidencias de negocio de fallos transitorios reconocidos. Los conflictos remiten a la operación que requiere revisión. La generación y reconciliación manual permanecen disponibles en Mantenimiento avanzado. Resolver un conflicto puede requerir revisar recuperaciones, liquidaciones o cierre económico antes de aplicar cambios.

El alta, el cambio y el fin de matrícula actualizan en la misma transacción las listas de las clases futuras ya materializadas. Conservan las protecciones de capacidad, recuperaciones, cobros y estados de clase. Cuando una clase ya comenzó o una protección impide aplicar un cambio, la incidencia de matrícula se conserva aunque luego se completen otras tareas del mes. Las listas iniciadas requieren una corrección autorizada del histórico. Mantenimiento no modifica automáticamente una lista iniciada.

La generación manual de sesiones de un mes histórico con incidencia completa el paso técnico. Si quedan obligaciones, Agenda mantiene visible la revisión económica. El propietario puede comprobarlas nuevamente desde Agenda o completar el cierre una vez resueltas. Ambas operaciones reutilizan las validaciones del cierre, que incluyen los casos sin borradores generados. Una incidencia de lista iniciada se conserva aunque se complete la revisión económica si persiste una discrepancia conocida. Desde 10.2, un histórico sin diferencias ni bloqueos puede resolver el aviso incluso estando cerrado: se comprueba y elimina exclusivamente la revisión de cola bajo transacción serializable, sin tocar la versión financiera ni el historial. En periodos actuales/futuros elegibles, la comprobación de avisos residuales reutiliza el planificador con guardado diferido, descarta el contexto sin guardar y elimina la revisión únicamente si no hay cambios ni faltantes. Se conserva cualquier aviso con trabajo real o bloqueo.

El alcance es automatizar la preparación de la agenda. La reconciliación respeta las cancelaciones puntuales registradas en el [ADR 016](016-session-cancellation.md).
