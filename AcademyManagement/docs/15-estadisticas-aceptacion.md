# Aceptación manual · Caja y Estadísticas

Usar la demo completa preparada con la guía 14. No ejecutar el generador de nuevo si ya hay una muestra válida. Arrancar con F5 y confirmar que la conexión apunta a una base de demostración, no a `academy`. Estas comprobaciones son de lectura. Para probar cobros o anulaciones, utilizar una copia restaurable de la demo.

## Caja (entrega 05)

| Paso | Operación | Resultado esperado |
| --- | --- | --- |
| 1 | Entrar en Caja y pulsar Hoy | Solo movimientos del día efectivo. Con la demo recién creada se muestran los cobros y devoluciones de generación si se consulta ese día. |
| 2 | Seleccionar un intervalo con movimientos | Neto = recibido − devuelto. Efectivo + transferencia + Bizum netos = neto de alumnos. |
| 3 | Filtrar alumno, método, movimiento y estado | Cambia la lista, no los indicadores del intervalo. Limpiar los filtros. |
| 4 | Consultar un cobro anulado y una devolución vigente | El anulado se conserva tachado y no suma. La devolución resta del neto del método en su fecha efectiva. Abrir detalle y comprobar historial. |
| 5 | Pasar de página y seleccionar 20 filas | El número de registros no cambia; no aparecen duplicados. |
| 6 | Seleccionar un periodo sin movimientos | Indicadores cero, lista vacía con mensaje. |

## Estadísticas (entregas 06 y 06.1)

Las cifras concretas dependen de la fecha en que se generó o modificó la demo. Usar el resumen de generación y las vistas operativas como referencia. Las estadísticas consultan los registros actuales; las fotografías de periodos cerrados se consultan en Cierre mensual.

| Paso | Operación | Resultado esperado |
| --- | --- | --- |
| 1 | Entrar en Estadísticas | Resultados, último semestre incluyendo el mes actual. Selección de moneda si hay varias. Cuatro indicadores, gráfico y detalle, sin otras tablas de entrada. |
| 2 | Pulsar Este mes, Últimos 6 meses, Últimos 12 meses | Periodos incluidos de 1, 6 y 12 meses respectivamente; todos terminan en el mes local actual. |
| 3 | Elegir mes y año inicial/final mediante listas, seleccionar un mes anterior y Mostrar estadísticas | El título y las cifras corresponden al mes elegido. Cambiar de apartado conserva periodo y moneda. |
| 4 | Intentar seleccionar un intervalo invertido; revisar meses futuros no seleccionables | Aviso claro; no se presenta el periodo inválido como consultado. El título sigue indicando los datos previamente cargados. |
| 5 | Resultados: comparar detalle e indicadores | Ingresos registrados − gastos generales − coste docente aprobado = resultado registrado. Sumar cada columna de todas las páginas si hay paginación. Los borradores válidos están separados; el resultado con borradores es un cálculo parcial y no se suma al registrado. Puede haber ajustes de cancelación en meses diferentes de la cuota original. |
| 6 | Abrir Flujo de caja | Cobros − devoluciones − pagos generales − pagos docentes = flujo neto. Para el mismo mes, comparar cobros menos devoluciones de alumnos con Caja (mes completo); contrastar pagos con Gastos por fecha de pago y pagos docentes por fecha efectiva. No confundir caja de alumnos con flujo neto general. |
| 7 | Rentabilidad: consultar grupos y servicios | Margen de cada fila = ingresos atribuibles − coste docente. Suma de márgenes de grupos = suma de servicios; no sumar ambas tablas. Margen total + ajustes de cuotas − ajustes docentes − gastos generales = resultado registrado. |
| 8 | Buscar grupo/servicio y profesor; ordenar por importe, ir a página siguiente | Solo cambian las filas relevantes; los indicadores siguen mostrando el periodo completo. No se pierde el periodo. |
| 9 | Actividad académica | Alumnos matriculados a fecha de referencia del último mes, no suma de alumnos de todos los meses. Altas/bajas abarcan el periodo. Ocupación = plazas asignadas / capacidad del mes; sin capacidad aparece Sin datos. Asistencia y cobertura diferenciadas. |
| 10 | Consultar un mes anterior a los datos | Sin importes registrados en las series vacías, valores económicos cero cuando no existen registros; tasas sin denominador indican Sin datos. |
| 11 | Seleccionar un intervalo de más de 12 meses | Gráfico de los últimos 12 meses de esa selección, detalle e indicadores de todo el intervalo. Se muestran 12 filas por página en los detalles mensuales; ver segunda página cuando corresponda. |
| 12 | Revisar a 390 px, 768 px y escritorio; usar Tab e Intro | Indicadores legibles, apartado activo visible, sin desplazamiento horizontal de la página completa. Las tablas anchas se desplazan dentro de su región. |

Si está disponible un mes cuyo ingreso registrado sea negativo, comprobar que el gráfico representa ese importe a la izquierda de cero y que el valor exacto mantiene el signo. No introducir datos financieros directamente por SQL para provocar el caso.

Registrar discrepancias con academia demo, periodo, apartado, cifra esperada, cifra mostrada y pasos. No hace falta capturar todas las resoluciones si no hay problema.


### Comprobaciones específicas 06.1 (demo histórica de enero a diciembre de 2026)

- En Firefox, elegir julio y agosto de 2026, pulsar Mostrar estadísticas y comprobar que el título, ambas gráficas y el detalle se limitan a esos dos meses. Según las capturas del 22/12/2026, antes de modificar la demo: ingresos 3.564,00 €, coste docente 1.392,00 €, gastos 3.239,00 €, resultado −1.067,00 €.
- Elegir diciembre de 2026: resultado registrado −654,00 €, borradores de cuotas 4.108,50 €, borradores docentes 1.326,00 € y cálculo parcial con borradores 2.128,50 €. No debe sustituirse el resultado registrado.
- Seleccionar los últimos 12 meses: las tablas mensuales muestran los doce meses sin paginar; el gráfico del resultado sitúa julio y agosto a la izquierda de cero. Cambiar a Actividad académica: el gráfico refleja alumnos matriculados al cierre de cada mes o a la fecha actual.
- En Rentabilidad buscar «ingles»: Inglés 4 tiene ingreso cero y margen negativo; el porcentaje debe aparecer como guion, no como 0 % ni infinito. Comprobar un grupo con ingresos positivos.
- Cambiar de apartado, usar los accesos rápidos, invertir el intervalo y corregirlo. Validar en Firefox y en otro navegador de escritorio; revisar 390 px.
- La demo puede no cubrir todos los estados de recuperaciones o ajustes sin atribución. No se dan por validados por mostrar ceros.

La integración local de 06.1 compiló la solución completa en Release con 0 errores y 0 advertencias. La aceptación funcional y visual queda pendiente de la revisión manual. La base de demostración se conservó.
