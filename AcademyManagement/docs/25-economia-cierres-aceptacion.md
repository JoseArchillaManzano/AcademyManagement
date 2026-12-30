# Entrega 12.2 — Rediseño de economía y cierres

Base: `AcademyManagement-Source(20261230-175526).zip`, con la 12.1 validada por el propietario. Nivel B: flujos de interfaz y ampliación de dos proyecciones de lectura. Sin migraciones, cambios de permisos, datos demo ni reglas económicas. Mantiene confirmación explícita, idempotencia, cálculos, histórico y las validaciones anteriores en servidor.

## Recorridos de aceptación (academy_demo)

### 1. Preparar y emitir cuotas

- Cuotas y cobros → Preparar cuotas. Si no existen borradores, prepararlos. Si hay desactualizadas o incidencias, comprobar el número de cuotas que necesitan revisión y el de listas. «Ver N por revisar» restablece búsqueda/página y filtra Revisar y Desactualizada, no las listas. El selector permite cambiar el filtro nuevamente. Abrir un alumno: cálculo actual, borrador, diferencia, estado, causas y tabla de líneas (incluidas las tarifas que faltan). Cerrar: se conserva búsqueda/página. Si falta tarifa, corregirla en su origen; si el borrador quedó desactualizado por cambios de agenda, recalcular el mes. La diferencia cero no implica que la descripción o el cálculo versionado sean iguales.
- Abrir emisión desde la zona de cuotas listas. La propuesta de vencimiento es el último día del mes o hoy si pasó; no se vuelve a seleccionar el mes. Cambiar la fecha, probar fecha vacía y anterior a hoy, volver a editar desde revisión. Se distinguen número de cuotas a emitir, total y excluidas por revisión. Filtros/paginación no limitan la emisión. Confirmar con datos válidos. La cuota pasa a Cobros; ningún pago automático.

### 2. Cuota emitida, ajuste y cobro

- Abrir detalle pulsando un alumno; comprobar que no se expande la fila y se conserva la página al cerrar. Usar tabla desplazable para ver todas las líneas. Si hay una clase cancelada después de emitir y no cobrar (ejemplo 63 € − 7 € = 56 €), debe aparecer marcada como cancelada, el importe original sigue 63 €, ajustes netos −7 €, cuota ajustada 56 €, saldo 56 € si no hubo cobro ni compensación. La etiqueta de clase cancelada se deriva de la corrección activa por línea, no de una estimación de la agenda. Si una corrección se restaura, la marca activa desaparece. La suma de líneas originales no cambia.
- Desde el detalle abrir Ajustes de cuota, Historial de cobros/Cobrar y Cargos por altas posteriores; verificar contextos de vuelta 12.1. En Nuevo ajuste comprobar la cuota actual, el ajuste y la cuota resultante prevista, volver a editar/cancelar. En Registrar cobro completo elegir método y fecha; la confirmación muestra saldo actual, movimiento y saldo previsto; confirmar y volver. Probar cancelación de la revisión sin modificación y cobro registrado/anulado con motivo, manteniendo el historial. No cambiar registros reales para probar.
- Compensaciones: abrir detalle; alumno, fecha de clase, importe afectado, estado y resolución deben ser distinguibles. Seguir las acciones anteriores de aplicación, revisión o devolución externa únicamente con datos de prueba; esta entrega no altera la elegibilidad ni registra devoluciones automáticamente.

### 3. Justificante

- Desde una cuota cobrada, abrir justificante. Comprobar academia, alumno, fecha, método, importe y concepto de cada cuota asociada (mes e importe del registro). La referencia abreviada no es numeración fiscal ni garantía de unicidad; el identificador completo se conserva en «Identificador completo» y como referencia secundaria en impresión. El documento es interno y no se presenta como factura. Imprimir o vista previa: no aparece navegación, botones ni controles de detalle, sí identificación y concepto. Probar retorno a cobros de cuota y, desde Caja, retorno al intervalo de caja. Un registro anulado conserva datos/motivo e impide imprimir según regla anterior.

### 4. Festivos y cierres y remuneración

- Nuevo cierre → Revisar impacto. A 1440/1024 px, comprobar distribución horizontal y tratamiento económico separado; a 390/768 px, comprobar adaptación y que solo la tabla necesita desplazamiento horizontal. Cuando existan clases iniciadas o celebradas, el aviso indica su cantidad y la protección no cambia. Revisar clases afectadas, volver a editar y registrar un cierre futuro de prueba.
- Ver impacto: Agenda y Cuotas y compensaciones aparecen en zonas con acciones consistentes, «Actualizar revisión» como acción secundaria aparte. Los bloqueos de cancelación económica y actualización de agenda conservan su comportamiento. Volver de Cuotas a impacto conserva origen 12.1.
- Con varias clases canceladas y remuneración pendiente, la barra está justo encima de la tabla y la revisión debajo. Elegir Remunerar todas las pendientes, comprobar cada selección, cambiar una fila a No remunerar y revisar el resumen. Probar una búsqueda/página diferente: las acciones masivas afectan a todas las pendientes del cierre (incluidas las ocultas) y reemplazan su selección provisional, nunca una decisión previamente guardada salvo edición individual expresa. Limpiar selección no guarda; verificar mismo estado. Repetir y confirmar con motivo: decisiones auditadas y liquidaciones en borrador, sin aprobación/pago. Probar volver desde confirmación sin guardar y decidir individualmente.
- Anular cierre: diálogo compacto, diferencia entre clases futuras que pueden reprogramarse y acciones que necesitan revisión posterior. Confirmar o cancelar; cierre permanece en historial. No se revierten automáticamente las correcciones, cuotas, pagos o recuperaciones ni se cancela una clase iniciada. Los escenarios económicos retrospectivos son 12.4, no resueltos en este bloque.

## Validación técnica

1. `dotnet build AcademyManagement.sln -c Release`
2. `dotnet test tests/Academy.IntegrationTests -c Release --no-build --filter "FullyQualifiedName~SessionCancellationTests|FullyQualifiedName~TenantTests|FullyQualifiedName~PaymentReversalTests"` (PostgreSQL 16 aislado). Incluye marca en línea cancelada/restaurada, asociación del justificante, revocación y separación de academias, y lote/remuneración del cierre.
3. `dotnet test tests/Academy.EndToEndTests -c Release --no-build --filter FullyQualifiedName~OwnerChangesAcademyAndRevocationIsEnforcedInOpenPage` (configuración de pruebas del proyecto). Se actualizan selectores del detalle y emisión; se comprueba tabla sin filas expandidas, filtro de revisión, vencimiento sugerido, efecto de cobro, concepto e impresión, cuadrícula horizontal. Probar paginación, búsqueda, retorno y foco de cierre de diálogo con teclado. Como se modifican varios flujos y proyecciones, ejecutar regresión una vez tras las pruebas específicas y antes de consolidar versión estable.

**Estado:** verificación estática y aplicación del parche a la base limpia. El entorno de preparación carece de SDK .NET (sin compilación, ejecución de tests, navegador o inspección de impresión reales). Aceptación técnica/visual pendiente en el equipo del propietario. No se añadieron dependencias ni migraciones.

### Verificación local de la integración

El parche se aplicó sin conflictos sobre la entrega 12.1. La solución compiló en Release con 0 errores y 0 advertencias. Pasaron 11 pruebas específicas de integración con PostgreSQL 16 aislado.

La primera ejecución de navegador se quedó en el ancho de escritorio tras comprobar la cuadrícula de impacto y buscó luego un texto exclusivo de móvil. Se corrigió la prueba para volver a 390 px, conservando ambas comprobaciones. La repetición de AccessFlowTests pasó con Edge y el tramo opcional de Firefox, sin omisiones.

La regresión completa se aplazó por indicación del propietario. Se conservaron los datos de demostración. La aceptación visual y de impresión manual sigue pendiente.
