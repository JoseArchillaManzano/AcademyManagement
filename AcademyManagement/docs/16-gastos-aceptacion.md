# Aceptación manual · Gastos 07

Usar la demo histórica ya generada (no ejecutar el generador otra vez). Confirmar en secretos de usuario que F5 apunta a la demo. Las primeras comprobaciones son de lectura. Para probar escrituras, guardar una copia Custom en pgAdmin y restaurarla en una base demo vacía distinta; no usar la base habitual ni reabrir meses históricos para estas pruebas.

## A. Consulta (demo histórica original)

| Paso | Operación | Resultado esperado |
|---|---|---|
| A1 | Entrar en Gastos, consultar julio–agosto de 2026 con Mes inicial/final (desde entrega 08; antes, Cambiar intervalo) | En la generación de referencia (sin modificaciones): gastos 3.239,00 €, pagado 1.040,00 €, pendiente 2.199,00 €. El título coincide con las fechas inclusivas. |
| A2 | Dentro del mismo intervalo, elegir categoría Alquiler | Gastos 1.040,00 €, pagado 1.040,00 €, pendiente 0,00 €. |
| A3 | Quitar categoría, buscar «mantenimiento», filtrar Pendiente o Puntuales | Cambian las filas, no los indicadores. Limpiar búsqueda y selector. |
| A4 | Consultar enero de 2026 por fecha de pago, buscar «Electricidad» | Si la demo se generó el 22/12/2026, aparece Electricidad del mes de diciembre de 2025, pagada el 01/01/2026 por 143,00 €. Su fecha de gasto permanece 01/12/2025. En enero la suma de pagos generales era 663,00 € (incluye alquiler de 520,00 €). El filtro de pagos vigentes/anulados solo afecta a la lista. |
| A5 | Consultar diciembre de 2025 por fecha de gasto | «Material del mes corregido», con historial y razón «Importe rectificado»; «Mantenimiento» anulado con motivo «Duplicado sintético» y cifra que no suma. El primer mes será otro si se generó la demo en otra fecha. |
| A6 | Consultar un intervalo amplio, ordenar por concepto o fecha, 10/20/50 filas; ir a la última página | Orden y paginación coherentes, sin duplicados. Los importes de monedas distintas se ordenan agrupados por moneda, no se suman entre sí. |
| A7 | Abrir Gastos recurrentes y Categorías; volver a Movimientos | Se conserva el intervalo. En reglas: Alquiler, Internet y Limpieza, con historial debajo de la fila y fechas/importe/día visibles. Son reglas, no pagos ni importes generados del mes. |
| A8 | Revisar a 390 px y con teclado | Categoría y fecha/día aparecen junto al concepto. Histórico y acciones accesibles; si la tabla necesita desplazamiento, queda dentro de su región. El periodo y los indicadores se leen sin desplazamiento de toda la página. |

Las cifras de referencia son las de las capturas del 22/12/2026 y de las reglas del generador. Si la demo es diferente, contrastar con Resultados y Flujo de caja de Estadísticas para ese intervalo; no usar el coste docente como parte de Gastos.

## B. Operaciones (solo copia de demo)

Trabajar en un mes de devengo y caja abierto, normalmente el actual. Utilizar la fecha local actual para los pagos, no fechas futuras. Antes de cada operación, anotar los indicadores del intervalo y quitar los filtros.

1. Crear la categoría «Prueba Gastos 07». Crear un gasto puntual «Material de prueba 07» de 20,50 € con fecha de hoy. Pulsar **Guardar y revisar pago** y cancelar el segundo paso. Esperado: gasto y saldo pendiente aumentan 20,50 €; pagado no cambia.
2. Registrar el pago completo por efectivo, con fecha de hoy. Esperado: gastos sin cambios, pendiente disminuye 20,50 €, pagado aumenta 20,50 €. En detalle se muestra el pago con importe, fecha y método.
3. En Ver detalle, elegir Anular pago erróneo. Motivo obligatorio «Pago registrado por error». Confirmar. Esperado: pagado vuelve al valor original, gasto pendiente 20,50 € y pago anulado conservado. En base Pago efectivo, el filtro «Con pago anulado» encuentra el gasto; los totales no incluyen ese registro.
4. Volver a base Gasto, corregir importe a 21,75 € con motivo «Factura rectificada». El historial muestra antes/después, autor, fecha y motivo. Gastos y pendiente aumentan 1,25 €; no hay movimiento de dinero.
5. Anular el gasto con motivo «Prueba duplicada». Queda visible en el filtro Anulado, tachado y con historial. Los indicadores regresan a los valores anteriores al paso 1.
6. Crear regla «Internet prueba 07» por 8,50 €, día de cobro y vigencia de hoy, categoría de prueba. Generar gastos pendientes (acción global). Buscar ese concepto en Movimientos: una ocurrencia pendiente, sin pago. Generar otra vez: no se duplica. Puede haber otros gastos vencidos pendientes en la copia; el mensaje de generación global no implica que todos sean de esta regla.
7. Programar cambio a 9,50 € a partir del primer día del mes siguiente. El historial conserva ambas versiones; la ocurrencia ya generada sigue a 8,50 €. Finalizar regla con fecha de hoy si se quiere probar estado Finalizada: conserva la ocurrencia registrada y no crea nuevas. No cambiar el reloj para verificar generación futura.
8. En Categorías, desactivar «Prueba Gastos 07». Debe seguir disponible como filtro histórico, pero no como opción para crear un gasto ni una regla.
9. En un mes cerrado, intentar registrar un gasto nuevo (sin reabrirlo). Esperado: rechazo por periodo cerrado, sin nueva obligación.

Restaurar la copia de referencia o volver a conectar F5 a la demo original al terminar. No borrar registros directamente con SQL.

## C. Ajustes de otras vistas

- Cuotas y cobros → Preparar cuotas → diciembre de 2026 → Ágata Demo 001: abrir con clic o Enter. La fila resumen sigue arriba con 18 clases y 103,50 € (si se conserva la referencia), cálculo/borrador/estado alineados; el desglose ocupa una fila debajo. Cerrar y abrir otro alumno. Repetir en Cobros del mes para una cuota emitida, comprobar enlaces a ajustes y cargos adicionales y que el paginador cuenta alumnos, no detalles.
- Estadísticas → Resultados → enero–diciembre de 2026: julio, agosto y diciembre negativos se muestran en color de pérdidas, a la izquierda de cero; los demás conservan los importes y signo. El eje cero debe verse incluso si solo se selecciona diciembre. El detalle mensual no cambia.

## Validación de entrega

Se conserva el acceso y mutaciones mediante los servicios existentes. Se adaptan las secciones de Gastos, Cuotas y cobros de AccessFlowTests a los nuevos filtros y filas de detalle. La compilación Release y las comprobaciones manuales deben registrarse en el equipo local; esta guía no acredita por sí sola la integridad económica, concurrencia ni autorización.

La integración local compiló la solución completa en Release con 0 errores y 0 advertencias. Se corrigió el nombre de un valor de `AriaRole` en la prueba de navegador para ajustarlo a la versión instalada. La aceptación funcional y visual queda pendiente de la revisión manual.
