# Checklist de aceptación de interfaces

Usar los puntos que correspondan a cada cambio y registrar evidencia o una limitación conocida. Las pruebas funcionales siguen la [estrategia de pruebas](../08-testing-strategy.md).

- [ ] La pantalla utiliza el patrón aprobado y reutiliza el tema y los componentes aplicables. La acción principal y la vuelta al contexto se encuentran fácilmente.
- [ ] Búsqueda, filtro, ordenación y paginación operan sobre el conjunto correcto. Probar vacío inicial, cero coincidencias, cambio de tamaño, última página y retorno tras guardar.
- [ ] Se distinguen carga, ausencia de datos, guardado correcto e incidencia. Los mensajes dan una acción concreta cuando hace falta.
- [ ] El formulario muestra errores junto al campo, conserva valores, evita doble envío y aplica confirmación de descarte o de operación según corresponda.
- [ ] La pantalla conserva periodo, filtros y foco en los recorridos de ida y vuelta. Probar cancelación y al menos un error del servidor.
- [ ] Los estados se entienden por el texto y tienen contraste. Los importes, unidades, fechas y vigencias se pueden interpretar.
- [ ] Las acciones funcionan con teclado y lector de pantalla en el recorrido principal. Los diálogos devuelven el foco y ninguna barra lo tapa.
- [ ] Se comprueban 390, 768, 1024 y 1440 px y zoom. La página respeta el ancho del dispositivo y cualquier desplazamiento adicional queda en su región.
- [ ] Se verifican el rol y el permiso del recurso en servidor. En operaciones sensibles, probar reintento, resultado incierto o conflicto concurrente según el riesgo.
- [ ] La compilación Release y las pruebas pertinentes se registran cuando la entrega modifica la aplicación. La documentación se actualiza al aprobar o cambiar un patrón.
- [ ] Se comprueban coincidencias parciales por nombre y apellidos, limpieza de filtros y, cuando se usan, autocompletado y respuestas retrasadas del servidor.
- [ ] Los orígenes habilitados preseleccionan datos válidos y preservan el contexto al completar o cancelar. Las acciones frecuentes están visibles.

- [ ] Las acciones próximas tienen jerarquía por importancia y riesgo; el color no sustituye al texto. El pie de confirmación y cancelación es independiente de los campos.
