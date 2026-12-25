# Aceptación manual · Entrega 08 — Cierre mensual

## Preparación

Conservar la demo histórica usada para las entregas anteriores. No volver a generarla. Las consultas son de lectura, pero las operaciones de cierre y reapertura deben realizarse exclusivamente en una copia de demo restaurable, nunca en producción. Con pgAdmin, crear una copia Custom y restaurarla en una base de demostración distinta; comprobar la conexión de F5 antes de modificar registros. Si no se dispone de una copia, limitarse a las comprobaciones de lectura.

La demo consultada el 22/12/2026 contiene periodos históricos cerrados, octubre abierto y noviembre con una aprobación docente pendiente. Si los datos se han modificado, elegir los meses equivalentes que muestre la aplicación; no forzar un cierre con SQL. Consultar docs/14-demo-manual.md para los datos de referencia.

## A. Cierre mensual: lectura

| Paso | Operación | Resultado esperado |
|---|---|---|
| A1 | Entrar desde el menú | Último mes finalizado seleccionado. Mes y año separados en la página, periodo consultado y estado visibles. |
| A2 | Este mes | Mes actual abierto, botón Cerrar periodo deshabilitado y explicación de que se puede cerrar a partir del mes siguiente. |
| A3 | Consultar noviembre de 2026 | Incidencia pendiente de aprobar liquidaciones y posibles otros bloqueos según datos actuales. Cerrar periodo deshabilitado. Abrir el enlace de la incidencia: la vista de destino corresponde a ese mes. |
| A4 | Consultar octubre de 2026 | Si está libre de bloqueos y abierto, aparece listo para cerrar; avisos de asistencia, recuperaciones y saldos no impiden la acción. |
| A5 | Consultar un mes cerrado, por ejemplo septiembre de 2026 | Periodo cerrado, acción Reabrir periodo diferenciada, importes actuales e historial independientes. Abrir un cierre para ver motivo, autor, fecha y cifras guardadas. No confundir caja con devengo ni saldos vivos con fotografía histórica. |
| A6 | Cambiar el mes en selector sin pulsar Consultar periodo | El estado e importes siguen siendo del periodo consultado; no permite cerrar o reabrir mientras hay otra selección sin consultar. |
| A7 | Revisar a 390/768/1440 px y con teclado | Selector, importes, estado, bloqueos e historial legibles. Sin desbordamiento de la página completa. |

## B. Cierre y reapertura (solo copia de demo)

1. Seleccionar un mes finalizado, abierto y sin bloqueos (octubre de 2026 si conserva la referencia). Anotar devengo, caja y saldos. Abrir Cerrar periodo: la confirmación identifica mes, motivo y consecuencias. Desde la entrega 09, las observaciones son opcionales al cerrar (el motivo sigue siendo obligatorio al reabrir). Cancelar: no cambia el estado ni crea historial; el foco vuelve al botón.
2. Volver a abrir, introducir «Cierre de prueba 08» y confirmar. Debe quedar cerrado y generar una única versión nueva. Expandirla, contrastar todos los importes con los anotados. Actualizar revisión: no crea eventos.
3. Intentar crear un gasto de prueba atribuido al mes cerrado, sin pago. Debe rechazarse, sin introducir una obligación. No modificar una cuota emitida ni un pago real.
4. Si existe un gasto pendiente de ese mes, registrar su pago con fecha efectiva del mes actual abierto. Debe disminuir el saldo vivo del mes cerrado, mantenerse su devengo y su fotografía y aparecer en Caja del mes efectivo. No es requisito que la demo tenga un gasto pendiente: si no existe, omitir el paso e indicar la limitación.
5. Reabrir con motivo «Revisión de prueba 08». El estado vuelve a abierto y queda un evento de reapertura sin borrar la fotografía. Cerrar otra vez con motivo distinto: debe aparecer una nueva versión con número consecutivo, conservando el cierre anterior. Los cambios en saldos se reflejan solo en la nueva fotografía.
6. Opcional si se dispone de dos sesiones del propietario: revisar un mismo periodo abierto en ambas. Desde la primera, cerrar; desde la segunda, confirmar su revisión antigua. Debe rechazarse y deshabilitar la confirmación hasta Actualizar revisión o Consultar periodo. No repetir escrituras si la respuesta es incierta.
7. Si la copia tiene más de diez eventos de cierre y reapertura para un mes, comprobar anterior/siguiente y fotografías. No generar eventos artificiales en la demo habitual solo para probar la paginación.

Al acabar, volver a conectar F5 a la demo original. No eliminar filas con SQL.

## C. Ajustes de Gastos (lectura y diálogos)

- Consultar julio–agosto 2026 con Mes inicial y Mes final, año 2026, Mostrar gastos. Referencia anterior: 3.239,00 € de devengo, 1.040,00 € pagado y 2.199,00 € pendiente (si no se modificaron esos meses).
- Cambiar a Fechas exactas: seleccionar 01/07/2026–15/08/2026. No aparece diálogo. El título indica las dos fechas inclusivas. Volver a Meses completos: aplica meses enteros únicamente al pulsar Mostrar gastos.
- Invertir el intervalo: error visible y datos anteriores intactos. Probar Este mes, Últimos 6 meses y Últimos 12 meses (incluyen el mes actual). Consultar febrero 2028: 29 días.
- Abrir Categorías y Gastos recurrentes y volver a Movimientos: se conserva el intervalo aplicado; los filtros de lista y categoría funcionan como en entrega 07.
- Abrir un gasto pendiente y un pago vigente, sin necesidad de confirmar: acción principal azul; corregir en blanco; anular rojo de contorno y confirmar anulación rojo relleno. Títulos únicos, botones juntos al final. Cancelar no altera datos.
- Abrir una regla programada, y consultar Hosting finalizada (si existe de la revisión anterior): se distingue inicio previsto de cancelación antes de la vigencia; historial intacto.
- Probar interfaz a 390 px con selector, tabla y diálogo. Revisión más completa de operaciones: docs/16-gastos-aceptacion.md.

## D. Comprobaciones automatizadas y límites

Nivel B para los cambios de consulta y confirmación de interfaz. No se modifican dominio, persistencia, permisos, métodos de cierre, idempotencia, reglas de cálculo, jobs ni migraciones. Se adaptan las secciones de cierre y gastos de AccessFlowTests, incluido caso Firefox de febrero bisiesto y rechazo de intervalo invertido; se añade rechazo de motivo vacío y cancelación del cierre (criterio histórico 08, sustituido por la entrega 09; véase su guía).

Compilar Release en la máquina local. Ejecutar las pruebas específicas disponibles y, al cerrar el bloque económico, regresión completa según AGENTS.md; en particular FinancialPeriodTests (cierre, permisos, históricos, idempotencia, concurrencia) y el recorrido de navegador AccessFlowTests. No dar por ejecutada una prueba únicamente por aparecer en esta guía. El entorno de preparación del parche no dispone del SDK .NET ni de navegador de pruebas conectado a la aplicación.

La integración local compiló toda la solución en Release con 0 errores y 0 advertencias en la comprobación final. Pasaron 17 pruebas de `FinancialPeriodTests` y `ExpenseTests` en PostgreSQL 16 aislado. `AccessFlowTests` compiló y se revisaron sus cambios. La ejecución en navegador y la regresión general quedan pendientes para la aceptación manual y el cierre del bloque económico, respectivamente.
