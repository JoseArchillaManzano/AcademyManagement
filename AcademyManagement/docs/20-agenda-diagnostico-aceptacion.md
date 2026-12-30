# Aceptación entrega 10.1 — diagnóstico de agenda y vista previa

Base: entrega 10 validada con 84 pruebas, ZIP AcademyManagement-Source(6).zip. Nivel C por la confirmación transaccional y la revisión histórica. No hay migraciones, nuevas dependencias, cambios a fórmulas económicas ni cambios de datos demo.

## Comportamiento

- «Revisar actualización» obtiene una vista previa sin SaveChanges, sin actualizar la cola, sin auditar ni bloquear/escribir el periodo financiero. Reutiliza el planificador de sesiones (incluidas las protecciones de cuotas emitidas, sesiones iniciadas, recuperaciones, liquidaciones y periodos cerrados/reabiertos). Las modificaciones rastreadas viven solo en el contexto de lectura, que se descarta.
- La confirmación recalcula el plan dentro de la transacción serializable, bajo las protecciones existentes; comprueba revisión de cola y huella de cambios, incluyendo identidades de participantes y estados de recuperación, no solo el total. Si difieren, rechaza sin guardar; consultar otra vez. El plan puede quedar obsoleto incluso sin cambio de revisión, por ejemplo si una clase comienza. Se conserva el proceso automático existente.
- Un bloqueo muestra la primera clase identificable y el motivo; no promete un listado exhaustivo de bloqueos simultáneos. No se registra una incidencia nueva en cola desde la lectura; sigue visible el mes pendiente.
- Diagnóstico histórico: faltantes según vigencia de franjas y claves materializadas (misma comprobación que cierre mensual), listas con discrepancias conocidas registradas en cola y bloqueos económicos del periodo. No compara retrospectivamente las clases celebradas con horarios actuales ni presume que su asistencia es correcta. El propietario puede consultar todas las sesiones si lo necesita.
- «Completar revisión» solo está disponible si el periodo histórico está abierto, la incidencia es elegible, no faltan clases, no hay listas pendientes y el cierre no tiene bloqueos; revalida en servidor. No cierra el periodo, no genera clases ni modifica importes. Un periodo cerrado no se reabre automáticamente.
- Las operaciones excepcionales antiguas de Configuración siguen disponibles con sus confirmaciones previas; el enlace Revisar incidencia no ofrece reconciliación manual como atajo de bloqueos económicos. En un histórico abierto con faltantes, permite generar sesiones después de revisar las filas; conserva el comportamiento manual existente y sus protecciones. La vista previa transaccional nueva se limita al flujo habitual de Agenda, no a estas operaciones excepcionales.
- No se calculan importes previstos de cierre masivo ni se añade remuneración masiva. Este alcance corresponde a entrega 11.

## Pruebas manuales en copia de academy_demo

| Caso | Acciones | Resultado esperado |
|---|---|---|
| A1 | Agenda, expandir filtros a 1440, 768 y 390 px, buscar un alumno y seleccionarlo, limpiar. | El campo no tiene doble borde; etiqueta alineada, altura comparable, sin desbordamientos. Sigue funcionando búsqueda, selección y limpieza. |
| A2 | Revisar incidencia de diciembre 2025 y enero 2026. | Se ven primero los faltantes y discrepancias conocidas, sus datos y obligaciones concretas. No se muestran todas las clases por defecto. No inventar resultados: dependen de la base de demostración. |
| A3 | Consultar todas las sesiones desde la revisión y volver desde una lista afectada. | La tabla aparece solo a petición; el regreso conserva el periodo y la revisión. |
| A4 | En un histórico sintético abierto sin faltantes ni obligaciones bloqueantes, completar revisión. Probar también un histórico con faltantes o bloqueos. | Solo desaparece el aviso elegible; las sesiones y los importes se mantienen. No se permite completar cuando existen bloqueos. |
| A5 | Registrar festivo futuro en un mes con sesiones generadas. Abrir «Revisar actualización» y revisar cambios, buscar una clase, cancelar. | Antes de confirmar se ven las clases concretas, estado anterior/posterior, motivo del festivo, participantes y recuentos. Cancelar no escribe. |
| A6 | Abrir de nuevo y confirmar. | Los cambios coinciden con la vista previa; la tabla de clases refleja el resultado. Si quedan incidencias se mantiene aviso. |
| A7 | Abrir vista previa en dos pestañas; en la otra, modificar el horario/festivo y volver a confirmar la anterior. | Se rechaza la vista obsoleta y se solicita revisar otra vez; no aplica el nuevo plan sin confirmación. |
| A8 | Revisar un cambio que afecta a una cuota emitida, recuperación o liquidación aprobada. | Si la operación no es compatible con los guardas, se muestra bloqueo y primera clase identificable; no permite confirmar ni modifica los documentos. |
| A9 | Consultar el mismo mes sin cambios reales. | Recuento cero explícito; se puede confirmar únicamente si elegible para comprobar si se resuelve el aviso. |
| A10 | Probar tablas de vista previa y diagnóstico con más de diez filas, móvil, foco y teclado. | Paginación y búsqueda operables, sin desplazamiento global horizontal. |

## Validación automatizada pendiente

Compilar Release con el SDK indicado en global.json. Ejecutar SchedulePlannerTests, EnrollmentAgendaTests, SessionCancellationTests, FinancialPeriodTests, TeacherSettlementTests, HangfireRecoveryTests y AccessFlowTests con PostgreSQL 16 aislado y Edge/Firefox; después regresión completa. Se añadieron casos de vista previa sin escrituras, huella estable para IDs nuevos, rechazo de versión obsoleta, permisos, efecto de cierre, diagnóstico histórico y comprobación de filtro/vista previa en navegador. No alterar los datos demo para pasar las pruebas.

En preparación del ZIP solo se realizó revisión estática y verificación de aplicación del parche; el SDK .NET no está instalado. La compilación, ejecución de pruebas y aceptación de navegador siguen pendientes.

### Verificación local de la integración

El parche se aplicó sin conflictos sobre la entrega 10. La solución compiló en Release con 0 errores y 0 advertencias. Pasaron 32 pruebas específicas de integración. La prueba reforzada verificó que la vista previa conserva la cola, la auditoría y los periodos financieros, estabiliza la huella al planificar un participante nuevo y aplica los cambios previstos al confirmar. Se cubrieron también el rechazo de confirmaciones obsoletas, el diagnóstico histórico y los bloqueos económicos.

La primera ejecución de navegador pasó Hangfire y detectó una espera insuficiente entre editar la fecha y cambiar a la vista Mes. Se corrigió la sincronización de AccessFlowTests, conservando las aserciones. La regresión final pasó 86 de 86 pruebas, sin omisiones, con PostgreSQL 16 aislado, Edge y el tramo opcional de Firefox. La prueba de navegador comprobó el filtro de alumno a 390, 768, 1024 y 1440 px. La aceptación visual manual sigue pendiente. Se conservaron los datos de demostración.
