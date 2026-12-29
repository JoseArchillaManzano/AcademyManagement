# Aceptación entrega 10.2 — resolución de avisos y asistencia

Base: AcademyManagement-Source(7).zip (10.1 integrada, 86 pruebas verificadas por Codex). Nivel C: reconciliación transaccional e histórico. No cambia el esquema, las tarifas, la política de recuperación, ni los datos demo.

## Comportamiento esperado

- Una incidencia histórica sin clases faltantes, discrepancias conocidas de listas ni obligaciones económicas bloqueantes permite **Resolver aviso**, incluso si el mes está cerrado. Solo se elimina la entrada de cola comprobada; el cierre, su versión, instantáneas y auditoría económica permanecen intactos. Si existen bloqueos, se conserva el aviso. La comprobación no considera la asistencia sin marcar una discrepancia de planificación por sí sola.
- Se conserva la separación entre las listas de asistencia académica y los avisos de planificación; no se rellenan asistencias retroactivamente.
- La revisión de incidencias usa un selector de mes y año y un único botón Consultar mes. Incidencias y Todas las clases son dos contenidos alternativos del mes consultado. El histórico mantiene las restricciones existentes de generación y cierre. Mantenimiento excepcional conserva sus operaciones.
- Revisar actualización abre una pantalla propia, con recuentos, lista de cambios y diferencias concretas. Se pueden desplegar los datos completos anteriores/posteriores. Cancelar devuelve al mismo contexto de agenda sin guardar. Confirmar vuelve a calcular y compara revisión y huella como en 10.1.
- Anular un cierre que aún no se había aplicado comprueba únicamente los meses afectados. Si no existen modificaciones reales ni clases faltantes, puede eliminar el aviso sin guardar el plan simulado. Comprobar estado realiza esa misma comprobación de avisos actuales/futuros. Resolver aviso en una vista previa vacía también puede eliminar el aviso, siempre que resulte seguro. Si hay clases iniciadas faltantes, revisiones de listas, un periodo cerrado/reabierto o bloqueos conocidos, no se elimina automáticamente. Si el festivo ya se aplicó, la restauración de clases es un cambio real que exige confirmación.
- Pasar lista preselecciona como presentes las participaciones activas sin registro previo y sin plaza liberada cuando la sesión admite edición. No hace ninguna escritura hasta pulsar Guardar asistencia. El recuento incluye los cambios pendientes de guardar. Las ausencias, presencias y otros registros previos se conservan; una recuperación se confirma únicamente al guardar su asistencia. Descartar cambios vuelve al estado registrado. Al guardar no se vuelven a preseleccionar estados. Las reglas de recuperación y permisos siguen en el servidor.
- La decisión de marcar automáticamente todos los días pasados y el procesamiento masivo de asistencia quedan fuera del alcance: no se presume asistencia real sin confirmación. Tampoco se cambia la remuneración de cierres.

## Aceptación manual en una copia de academy_demo

| Caso | Acciones | Resultado esperado |
|---|---|---|
| A1 | Agenda, revisar diciembre de 2025 si sigue pendiente. | Si las comprobaciones indican cero diferencias y cero obligaciones, aparece Resolver aviso incluso cerrado. Al pulsarlo desaparece el aviso sin reabrir el cierre. Comparar historial de cierres y sus valores. |
| A2 | Consultar enero 2026 u otro histórico. Cambiar entre Incidencias y Todas las clases y consultar otro mes. Volver de una lista. | Selector de mes/año, una sola consulta; tabla o diagnóstico del mes elegido, sin doble paso. Regreso conserva mes y pestaña desde la lista. |
| A3 | Revisar histórico con faltantes, discrepancias conocidas o bloqueo económico. | Se ven los motivos y filas; no aparece Resolver aviso si no procede. No se regeneran clases pasadas automáticamente. |
| A4 | Registrar festivo futuro con clases generadas. Desde agenda revisar actualización, buscar un grupo y abrir detalles. Cancelar. | Pantalla independiente con solo diferencias, recuentos y detalle anterior/posterior. Agenda vuelve a la misma fecha, vista y filtros. Las clases siguen programadas. |
| A5 | Anular ese mismo festivo sin confirmar cambios. | Si el plan vuelve a coincidir, desaparece el aviso del mes. Los demás avisos con trabajo real se mantienen. Si queda un aviso residual, Comprobar estado o Resolver aviso lo comprueba sin alterar clases. |
| A6 | Registrar un festivo; confirmar actualización, anular, revisar de nuevo. | La segunda revisión muestra cambios de vuelta a programada y requiere confirmación. No elimina el aviso mientras haya trabajo real. |
| A7 | Abrir una vista previa en dos pestañas; modificar la planificación en otra y confirmar la primera. | El servidor rechaza la vista obsoleta; no aplica el nuevo plan sin confirmación. |
| A8 | Abrir Pasar lista de clase iniciada con alumnos sin registro y algunos registrados. | Propuesta de presentes solo en pendientes sin registro previo y sin plaza liberada. No hay escritura al entrar. Marcar una ausencia, guardar y comprobar historial. Volver a abrir: se conservan los estados. |
| A9 | Abrir otra lista, descartar cambios o regresar sin guardar; abrir una clase futura y una cancelada. | Descartar restaura los valores registrados; salir sin guardar no crea asistencias ni consume recuperaciones. Las clases futuras o canceladas no reciben propuestas. |
| A10 | Repetir vista previa, selector y lista a 390, 768 y 1440 px, teclado y zoom. Comprobar filtro alumno. | No hay expansión dentro de la lista de avisos ni desplazamiento horizontal de página. Acciones, búsqueda y paginación accesibles. |

## Validación automatizada

- Compilar Release con el SDK de global.json. Ejecutar primero SchedulePlannerTests (incluye resolución de histórico cerrado y anulación futura sin cambios, autorización, ausencia de escrituras económicas y restauración real), EnrollmentAgendaTests, SessionCancellationTests, FinancialPeriodTests, TeacherSettlementTests y RecoveryEdgeTests.
- Ejecutar HangfireRecoveryTests y AccessFlowTests con PostgreSQL 16 aislado y Edge/Firefox; comprobar vista independiente de actualización, regreso al contexto y propuesta de asistencia, descarte y guardado. Después ejecutar una sola regresión completa por el impacto C.
- No cambiar datos demo ni relajar aserciones. Registrar resultados reales, omisiones, incidencias y correcciones.
- En la preparación de la entrega se verifica el parche y se revisa estáticamente el código. No se dispone del SDK .NET en el entorno de creación: compilación, ejecución de las pruebas, validación de navegador y aceptación manual pendientes.

### Verificación local de la integración

El parche se aplicó sin conflictos sobre la entrega 10.1. La solución compiló en Release con 0 errores y 0 advertencias. Pasaron 46 pruebas específicas de integración y los dos casos de Hangfire y navegador, con Edge y el tramo opcional de Firefox, en PostgreSQL 16 aislado.

La única regresión completa pasó 87 de 88 pruebas, sin omisiones. Falló AccessFlowTests al cambiar de fecha y pulsar Mes durante la consulta. Se mantuvieron operables los selectores de vista para que el componente pueda aplazar el cambio hasta que termine la consulta. La primera repetición avanzó hasta la cancelación puntual y detectó una espera insuficiente al volver al detalle y abrir otra vez las consecuencias. Se sincronizó esa comprobación sin quitar aserciones. La repetición final de AccessFlowTests pasó con Edge y el tramo opcional de Firefox. La compilación final volvió a pasar con 0 errores y 0 advertencias. La aceptación visual manual sigue pendiente. Se conservaron las reglas aprobadas y los datos de demostración.
