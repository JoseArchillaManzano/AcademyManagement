# Aceptación de la entrega 10 — Agenda y gestión diaria

Usar una copia de la academia sintética. Se mantienen los permisos, las reglas de cálculo, los datos de demostración y las operaciones de cancelación, restauración y festivos existentes. No hay migraciones. Nivel C por reutilizar la reconciliación automática desde un botón explícito; requiere pruebas específicas y regresión completa.

## Recorrido manual

| Caso | Acciones | Resultado esperado |
|---|---|---|
| A1 | Agenda, con automatización desactivada: consultar un mes futuro con cambios pendientes. Pulsar Actualizar clases y cancelar. Volver a abrir y confirmar. | Antes de confirmar no cambia nada. Solo se reconcilia el mes elegido; se informa de clases/participantes nuevos, actualizados o retirados y de avisos restantes. La fecha, vista y filtros de la agenda se mantienen. |
| A2 | Consultar un mes histórico pendiente, una incidencia de cuota emitida, lista o liquidación, o un periodo cerrado. Pulsar Comprobar estado. | No hay actualización directa en esas incidencias. Comprobar estado no escribe. Se explica el siguiente paso y se ofrece el acceso oportuno. No reabrir meses reales ni modificar cuotas como parte de esta prueba. |
| A3 | Aplicar un cambio de planificación futuro que afecte a una cuota emitida. Confirmar Actualizar clases desde la agenda antes de que se haya procesado automáticamente. | Se conserva la clase y la cuota, se registra la incidencia de facturación y se ofrece revisar cuotas. No continuar mediante mantenimiento histórico como atajo. |
| A4 | Día y Listado: abrir una clase futura; consultar alumnos y avisos previos y volver. Abrir una clase iniciada con asistencia pendiente y pasar lista. | Acciones separadas: futuras solo Ver clase en lista; iniciadas Pasar lista/Ver asistencia y Ver clase. Retorno al contexto de la agenda. El registro de asistencia solo se habilita desde el inicio. |
| A5 | Abrir una clase futura desde Semana y cancelar; revisar los datos, el motivo vacío y las tres opciones de remuneración. Volver al detalle sin confirmar. | Información estructurada, motivo obligatorio en español, consecuencias y decisión de remuneración visibles; volver no altera la clase. |
| A6 | En tres clases sintéticas futuras sin bloqueos, cancelar indicando un motivo y elegir respectivamente Sí, No y Decidir más adelante. | La decisión queda registrada: remunerable, no remunerable o pendiente, respectivamente. Revisar la liquidación docente; la aprobación sigue disponible al terminar el mes y exige resolver pendientes. No se registra ningún pago. |
| A7 | Consultar una cancelación con cuota emitida o recuperaciones; revisar el impacto antes de confirmar. Probar restauración de una clase cancelada futura. | Se muestran las consecuencias y bloqueos existentes. Motivo y confirmación de restauración; conserva el historial. No se cambia la regla económica de cancelación. |
| A8 | Desde una semana de enero con filtros, ir a Festivos y cierres, seleccionar febrero y consultar; volver por Agenda. Repetir sin cambiar de mes. | Pestañas alineadas. No aparece Sesiones del mes. Al cambiar de mes se vuelve al mes elegido con la misma vista y filtros; sin cambio de mes se conserva también el día original. |
| A9 | Crear/anular un cierre sintético en Festivos y cierres. Consultar agenda y avisos posteriores. | El historial del cierre y los efectos vigentes se conservan; se indica dónde comprobar los cambios. La operación masiva no adquiere nuevas reglas económicas en esta entrega. |
| A10 | Configuración → Mantenimiento de clases. Seleccionar un mes; abrir Generar sesiones y Actualizar sesiones futuras, cancelar ambas confirmaciones. Después probar en un mes sintético sin incidencias. | Se explica la diferencia: generar añade las que falten (incluidas pasadas); actualizar reconcilia las futuras. Ninguna escribe hasta confirmar y se muestran resultados. Es una operación excepcional, no el camino habitual. Conserva las reglas previas de mantenimiento manual. |
| A11 | Comprobar 390, 768 y 1440 px, teclado, foco, diálogos y botones. | Sin desbordamiento de página; acciones separadas, jerarquía clara, motivo legible y controles operables. |

No utilizar el mantenimiento explícito para eludir una incidencia de facturación: los casos de cierres masivos con cuotas emitidas y su flujo económico se revisarán en entrega 11.

## Validación automatizada pendiente

- Compilar Release con el SDK indicado en global.json.
- Ejecutar SchedulePlannerTests (incluye la nueva ruta de actualización manual de un periodo, aislamiento y protección ante cuotas emitidas), EnrollmentAgendaTests, SessionCancellationTests, FinancialPeriodTests, TeacherSettlementTests y HangfireRecoveryTests.
- Ejecutar AccessFlowTests, especialmente la pestaña Festivos y cierres, confirmaciones, retorno a la agenda y diálogo de cancelación; repetir tramo Firefox opcional si está disponible.
- Ejecutar la regresión completa con PostgreSQL aislado. No modificar datos demo para pasar las pruebas.
- Registrar resultados reales y cualquier ajuste de integración, sin cambiar las reglas aprobadas. No hacer commit ni push.

La preparación del parche se verificó estáticamente. Este entorno no dispone del SDK .NET, por lo que la compilación, pruebas y aceptación de navegador quedan pendientes.

### Verificación local de la integración

La solución completa compiló en Release con 0 errores y 0 advertencias. Pasaron las 30 pruebas específicas de integración y los dos recorridos de Hangfire y navegador, con Edge y el tramo opcional de Firefox. La regresión completa pasó 84 de 84 pruebas, sin omisiones, con PostgreSQL 16 aislado.

El parche se aplicó sin conflictos y no requirió correcciones de integración. La aceptación visual queda pendiente. Se conservaron los datos de demostración.
