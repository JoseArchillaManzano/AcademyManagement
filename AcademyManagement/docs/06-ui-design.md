# Diseño de interfaz y navegación

Interfaz en español, responsive, MudBlazor, estilo limpio con menú lateral escritorio y menú compacto móvil. Priorizar tareas rápidas, contraste suficiente, texto además de color para estados, teclado y foco en diálogos. Todos los ejemplos son ficticios. No se requieren imágenes externas ni branding definitivo.

El [Design System](design-system/README.md) recoge los fundamentos, componentes reutilizables, patrones y criterios de aceptación. Esta página describe la navegación y los flujos propios de cada módulo. La [auditoría y el plan de adopción](design-system/07-auditoria-y-adopcion.md) guían la revisión progresiva. Las reglas de negocio y los ADR aprobados prevalecen sobre ejemplos visuales y prototipos.

## Propietario (escritorio)
```text
┌──────────────────── Academia / organización ───────────── Mes ▾ · Perfil ┐
│ Inicio             │ Alumnos activos | Cuotas mes | Cobrado | Pendiente   │
│ Alumnos            │ Coste docente   | Gastos     | Resultado previsto    │
│ Profesores         │ Gráfico ingresos/gastos por mes                       │
│ Servicios y grupos │ Próximas sesiones y avisos                             │
│ Calendario         │ Impagos · faltas sin registrar · recuperaciones       │
│ Matrículas         │                                                        │
│ Asistencia         │                                                        │
│ Recuperaciones     │                                                        │
│ Cobros             │                                                        │
│ Liquidaciones      │                                                        │
│ Gastos / Estadísticas / Configuración                                       │
└────────────────────────────────────────────────────────────────────────────┘
```

| Ruta propuesta | Vista y acciones |
|---|---|
| /login | Login, recuperación cuenta, MFA donde proceda |
| / | Dashboard, selector periodo, indicadores y acceso a tareas |
| /students | Tabla nombre/curso/grupos/cuota/estado, búsqueda/filtros, alta |
| /students/{id} | Pestañas datos/tutores, matrículas, pagos, asistencia, observaciones; baja sin borrar |
| /academy/{academyId}/teachers | Listado de profesores y acceso al alta y a las fichas |
| /academy/{academyId}/teachers/new | Alta de profesor con tarifa inicial opcional y cuenta de acceso opcional |
| /academy/{academyId}/teachers/{teacherId} | Datos personales, vinculación de cuenta e historial de tarifas |
| /services | Servicios y tarifa por hora con vigencia; niveles/asignaturas |
| /groups | Tarjetas o tabla, profesor/franjas, ocupación por franja, aula y capacidad |
| /calendar | Semana/día, filtros, colores por servicio, cierres, cancelación/traslado/sustitución |
| /enrollments | Asistente alumno → grupos → días y horas → fecha → resumen importe → confirmar |
| /attendance | Sesiones, filtros, lista esperada y estados; sin registrar visible |
| /recoveries | Créditos pendientes, reservas, completadas, huecos compatibles y botón reservar |
| /billing | Mes/año, total emitido/cobrado/pendiente, filtros todos/pendientes/pagados/vencidos; vista previa/generar/emitir; detalle por sesión |
| /academy/{academyId}/billing/annual | Matriz de alumnos por doce meses desde el mes seleccionado. Filtros por nombre y estado actual. Cada cuota emitida enlaza con su saldo e historial. |
| /academy/{academyId}/billing/cash | Cobros recibidos por fecha, totales por método y relación de movimientos. |
| /academy/{academyId}/billing/payments/{paymentId}/receipt | Justificante interno de un pago. Si está vigente se puede imprimir desde el navegador. Al anularse conserva su referencia y muestra la marca de anulación y el motivo. |
| /settlements | Profesor/mes, horas programadas remunerables, cancelaciones pendientes, importe y aprobación/pago |
| /expenses | Categorías, recurrentes y puntuales, fecha de gasto/pago |
| /statistics | Filtros periodo, ingresos previstos/devengados/cobrados, margen directo, caja, ocupación/asistencia, altas/bajas |
| /settings | Academia, usuarios/roles, calendario académico, políticas y cierre |
| /platform | Administración de organizaciones, restringida |

## Cobro rápido
```text
Cobros | Enero 2027 ▾      [Generar borradores] [Emitir]
Emitido 4.000 € | Aplicado 3.000 € | Pendiente 1.000 €
[Buscar alumno] [Todos | Pendientes | Pagados]
Alumno       Cuota    Abonado    Pendiente    Estado     Acción
Lucía G.     98,00    0,00       98,00        Pendiente  [Cobrar]
Pablo M.     48,00    48,00       0,00        Pagado     [Historial]
```
Diálogo: alumno, cuota emitida, saldo completo, fecha, método efectivo/Bizum/transferencia y acciones para confirmar o cancelar. Mostrar resultado solo tras éxito servidor. Justificante PDF opcional, no factura fiscal. Objetivo de uso habitual ~10 s, no SLA probado. Vista anual con estado sin cuota distinto de pendiente; mes futuro distinto de deuda.

## Profesor (móvil)
```text
Mi jornada                 Perfil
Hoy: 3 clases · 3 h
16:00–17:00 Refuerzo ciencias (7 alumnos) ✓
17:00–18:00 Refuerzo ciencias (8 + 1 rec.) [Pasar lista]
18:00–19:00 Refuerzo ciencias (6 alumnos)
Inicio | Horario | Alumnos | Recuperar
```
Menú adicional Mi horas/Mis liquidaciones si habilitado. Pasar lista: título y fecha, contadores, marcar todos presentes, cada fila nombre/nivel/tipo habitual o recuperación, botones Presente/Ausente/Justificada, sin registrar inicial, guardar con feedback. No confundir no registrado con falta. Recuperación: alumno y minutos pendientes → huecos compatibles → confirmar reserva; mostrar si última plaza ya ocupada y refrescar. Profesor no ve cobros ni salarios ajenos.

## Resumen del propietario

Inicio abre el panel del mes local en curso. El selector permite consultar periodos anteriores. El panel muestra actividad, devengo y deuda, flujo de caja, tareas y próximas sesiones. Las cifras de deuda se refieren a las cuotas del periodo con su saldo vigente. Los enlaces a cuotas, liquidaciones, gastos, Caja y sesiones conservan el mes seleccionado. Próximas sesiones enlaza a las listas de asistencia desde hoy.

## Liquidaciones docentes

Pagos a profesores muestra el mes local y admite enlaces con AAAA-MM o AAAA-MM-DD. Calcular importes y Actualizar cálculo guardan borradores del periodo consultado. El coste parcial excluye liquidaciones por revisar. Los indicadores agrupan por moneda y se refieren a las liquidaciones del periodo, independientemente de la fecha de caja o de los filtros. La acción por profesor lleva a las incidencias, la revisión para aprobar tras finalizar el mes, el registro de un pago ya realizado o el historial. Abrir la ficha con pay=true solo presenta el formulario si el propietario puede pagar una liquidación aprobada con saldo. Toda escritura conserva su confirmación y sus validaciones de servidor.

Configuración → Acceso docente a liquidaciones controla la consulta de las propias liquidaciones aprobadas. Solo el propietario cambia este permiso. Mis liquidaciones conserva la lectura restringida. El selector mensual se comparte con Cuotas y cobros. Las flechas consultan directamente y Consultar mes aplica la entrada escrita.

## Gastos

Movimientos, Gastos recurrentes y Categorías comparten navegación y listados paginados. El mes inicial completo sigue la fecha local de la academia. Se admite un intervalo personalizado. Las pestañas conservan las fechas al volver a Movimientos. Las reglas y categorías se consultan para toda la academia.

Los indicadores corresponden al intervalo y categoría, independientemente de búsqueda, estado, tipo, filtro de pagos, orden y página. Categoría y base de fecha se sitúan antes de los indicadores; el resto son filtros de lista. Los tres listados ofrecen 10, 20 o 50 filas por página y ordenación. El gasto se atribuye al periodo de devengo y el pago a su fecha efectiva. Pendiente suma gastos vigentes de ese periodo sin pago vigente, solo en la vista por fecha de gasto. En la vista por fecha de pago cada fila sigue representando un gasto y muestra en una columna todos sus pagos dentro del intervalo, con fecha, método, importe y vigencia. Se pueden seleccionar gastos con algún pago vigente o anulado en ese intervalo sin alterar los indicadores. El estado del gasto es el actual y no debe confundirse con el estado histórico del pago.

Los formularios se abren a petición. «Guardar y revisar pago» guarda el gasto y abre la confirmación independiente del pago completo. Cancelar ese segundo paso conserva la obligación pendiente. «Ver detalle» reúne historial y correcciones. Generar gastos pendientes abarca todas las reglas vencidas hasta hoy, sin registrar pagos.

El propietario consulta los movimientos por periodo, categoría y fecha de devengo o de pago. Desde Gastos registra categorías, gastos puntuales, pagos completos y anulaciones de registros de pago. Cada gasto vigente sin pagos vigentes ofrece «Corregir gasto» y «Anular gasto» con motivo obligatorio. El historial muestra valores anteriores y corregidos, autor y fecha. La pantalla de reglas recurrentes muestra la vigencia mensual, el historial de versiones bajo su fila resumen y la fecha futura de cambio o finalización. En pantalla estrecha se agrupan categoría y fecha o día del mes dentro del concepto, manteniendo el detalle y las acciones. Los pagos de liquidaciones siguen en el módulo docente.

## Estadísticas

El propietario puede abrir Estadísticas desde el menú económico o desde el resumen con su mes seleccionado. La consulta inicial conserva seis meses; los selectores independientes de mes y año, con nombres de meses, y los accesos rápidos (este mes, últimos 6 y 12 meses) comparten el periodo entre apartados. La moneda seleccionada se aplica a todos los bloques económicos sin mezclar monedas.

- **Resultados** (entrada habitual): ingresos registrados, coste docente aprobado, gastos generales y resultado operativo registrado. Desglose mensual y borradores sin incidencias aparte. No es una previsión completa ni beneficio fiscal.
- **Flujo de caja**: cobros, devoluciones, pagos efectivos y flujo neto por fecha de movimiento, no saldo bancario. Gráfico y desglose por mes.
- **Rentabilidad**: margen directo por grupo y servicio con búsqueda y ordenación por columnas; ambos son desgloses alternativos. Importes sin atribución y coste/pagos docentes por separado.
- **Actividad académica**: estudiantes matriculados a fecha de referencia del último mes, altas y bajas del intervalo, ocupación del último mes, detalle mensual de asistencia, cobertura y recuperaciones. No se suman alumnos matriculados ni pendientes de recuperación de diferentes meses.

Los gráficos conservan el signo y muestran hasta los últimos 12 meses seleccionados; el resultado operativo diferencia pérdidas por color y muestra el eje cero; las tablas e indicadores abarcan la consulta completa. Los detalles mensuales muestran 12 filas por página. Resultados añade la evolución del resultado registrado y separa el cálculo parcial con borradores válidos (resultado registrado + cuotas en borrador − coste docente en borrador); nunca sustituye al registrado. Rentabilidad incluye porcentaje de margen para ingresos atribuibles positivos (guion en otro caso). Actividad incluye evolución de alumnos matriculados. Cálculos de negocio y permisos sin cambios. No se muestran importes estimados como resultados registrados. La aceptación manual se describe en [guía de Estadísticas](15-estadisticas-aceptacion.md).

## Cierre mensual

El propietario abre «Cierre mensual» desde el menú económico. La vista propone el último mes finalizado y separa las incidencias bloqueantes, con enlaces a los módulos operativos, de los avisos informativos y saldos vivos. El historial lleva a los valores conservados en cada versión. Cerrar exige confirmación explícita, con observaciones opcionales; reabrir requiere motivo y confirmación.

## Interacciones generales
Consultar las [convenciones de interacción](design-system/04-interaccion.md) y la [guía responsive y de accesibilidad](design-system/05-responsive-y-accesibilidad.md). Los prototipos ilustran recorridos con datos ficticios.

## Alumnos y Matrículas

El [recorrido conjunto aprobado](design-system/08-recorrido-alumnos-matriculas.md) describe la ficha, los orígenes de matriculación y la navegación futura. El directorio de Alumnos ofrece búsqueda por nombre y apellidos, paginación y alta desde «Nuevo alumno». «Ver ficha» abre una página con datos personales, baja y tutores. Contactos, historial de nivel e historial de asistencia permiten volver a esa ficha. Al volver al directorio se recuperan búsqueda, orden y página desde el contexto protegido de la pestaña, sin incluir el término de búsqueda en la URL.

«Nueva matrícula» abre un formulario propio. Desde la ficha, el alumno queda preseleccionado y la operación vuelve a esa ficha. Desde el listado, el selector busca por nombre y apellidos. Antes de guardar se revisan el grupo, la vigencia y las franjas fijas. El listado permite consultar las franjas y abrir el cambio o el cierre con fecha efectiva, incluida la revisión de recuperaciones cuando el servidor la requiere. Al volver desde una operación o de una tarifa personalizada se conserva el contexto del listado en la pestaña.

## Grupos y aulas

La pantalla de Grupos y aulas abre en la pestaña «Grupos» y mantiene el enlace «Horario semanal» en la cabecera de ambas pestañas. El enlace abre el planificador de horarios recurrentes. La acción principal cambia entre «Nuevo grupo» y «Nueva aula». La edición se abre desde cada fila.

Los formularios aparecen en diálogos MudBlazor, con tamaño compacto para aulas y dos columnas para grupos cuando hay espacio. El diálogo conserva los datos y marca los campos con errores, evita el envío repetido y pide confirmación al salir si hay cambios sin guardar. Tras confirmar el guardado se actualiza el listado.

Cada pestaña conserva sus filtros y orden. Muestran entidades activas por defecto y permiten consultar las inactivas. Las tablas aplican filtros y búsqueda antes de ordenar y paginar en memoria, con tamaños de 10, 20 y 50 filas y total de resultados. Si se reduce el conjunto de datos, la página se mantiene dentro del rango disponible.

El resumen de cada grupo enumera el profesorado y los horarios de las franjas vigentes en la fecha local de la academia. «Alumnos» cuenta alumnos distintos con matrícula vigente y sin anular en esa fecha. Las plazas físicas suman la capacidad de las aulas activas. La ficha de grupo se aplaza. El detalle de plazas y alumnos por franja se consulta en Horario semanal.

La [guía de componentes](design-system/02-componentes.md) describe cómo extender el patrón de listado y mantenimiento a otros módulos.

## Profesores y catálogos

El listado de profesores separa el correo electrónico y el teléfono. Comparte búsqueda tolerante a tildes, filtro por estado, ordenación y paginación. Al volver del alta o de la ficha se recuperan búsqueda, filtro, orden y página en la misma pestaña. La ficha muestra primero los datos guardados y permite abrir la edición y añadir una tarifa mediante un diálogo. El historial conserva sus vigencias y la ficha muestra validaciones junto a los campos. Catálogos reúne Asignaturas, Servicios educativos y Niveles educativos en pestañas. Cada pestaña tiene un único botón de alta, tablas con búsqueda, orden y paginación, y muestra las entradas activas por defecto. Los diálogos de alta y edición conservan la pestaña y los filtros al cerrar. Niveles separa y filtra por categoría y ordena los nombres con números en orden natural. Servicios muestra el importe por hora cuando hay una tarifa vigente única en la fecha local de la academia. Si no hay una vigente o hay varias, indica el estado correspondiente. Al desactivar una entrada se conservan las asociaciones y el historial, y se restringen nuevas asignaciones conforme a las validaciones existentes. Desde cada servicio se accede a su historial de tarifas. Crear, editar y confirmar la retirada sustituyen temporalmente el listado y vuelven a él tras guardar. Los mensajes de validación quedan junto al formulario abierto. Las tarifas retiradas conservan un historial separado y las que afectan a cuotas emitidas muestran el estado histórico.

## Aplicación de los prototipos

La referencia visual está en [Layouts/README.md](Layouts/README.md). Cada incremento adapta las pantallas de su fase usando los casos de uso y los permisos vigentes. El tema compartido está en `AcademyTheme.cs`. El menú se construye a partir del acceso del usuario en la academia seleccionada. A partir de 701 px se muestra el panel lateral. En móvil se abre desde la barra superior y el profesor dispone también de accesos inferiores a Mi jornada, Mi horario y Mis alumnos.

El primer incremento adapta el acceso y la navegación común. El espacio del propietario enlaza con las áreas operativas. Las entradas docentes se ampliarán con los casos de uso de actividad diaria. Los nombres, importes y contadores de los prototipos son ejemplos.

Las vistas académicas utilizan tablas paginadas para alumnos, profesores, grupos, franjas, matrículas y sesiones. El calendario semanal agrupa las clases y cierres por fecha y se presenta como agenda en móvil. Las fichas conservan los formularios y acciones autorizados. En cuotas se muestran tarjetas para el total ajustado, lo cobrado y el saldo. Las cuotas emitidas se buscan por alumno y se paginan antes de abrir el detalle de sus líneas. El propietario puede registrar el cobro completo, revisar los ajustes y preparar cargos adicionales desde el detalle.

La emisión abre un diálogo con vencimiento, mes, número de borradores listos e importe previsto antes de confirmar. El diálogo de cobro completo identifica el alumno, el saldo, la fecha y el método. La anulación muestra el movimiento original, exige motivo y explica que el saldo se vuelve a abrir. Los historiales de cobros y ajustes se consultan en tablas paginadas. Desde Control anual se conserva el mes inicial y el filtro de estado al volver de la cuota. Desde un justificante abierto en Caja se conservan las fechas de cobro al volver.

En el alta de un profesor, el formulario coloca los datos personales en una tarjeta y la remuneración y el acceso en otra. La opción predeterminada es «Sin cuenta por ahora». «Dar acceso al profesor» solicita un nombre de usuario, sin correo obligatorio. El guardado prepara una cuenta pendiente de activación o reutiliza una cuenta admisible, asigna el rol Profesor en la academia y vincula la ficha en la misma transacción. La ficha muestra el estado del acceso. El operador entrega el código de activación por el canal privado de siempre.

Cuando la validación identifica el campo, este muestra el borde de error y un mensaje asociado mediante aria-describedby. Corregir el valor limpia su aviso al salir del campo. Los conflictos que requieren revisar varios datos se comunican en el formulario.

El área docente abre Mi jornada desde el selector de academia. Mi horario y Mis alumnos están en la navegación lateral y en la barra inferior de móvil. La semana pasa a una agenda vertical en móvil. Las sesiones muestran horario local, grupo, aula cuando existe y participantes previstos. Mis alumnos muestra nombre, grupo y nivel del curso vigente cuando consta en la ficha.

El profesor abre Pasar lista desde las tarjetas de Mi jornada o Mi horario y vuelve al día o semana que estaba consultando. El propietario accede desde Agenda de clases y vuelve al mismo contexto de consulta. Sesiones del mes conserva un acceso desde mantenimiento. Pasar lista muestra los cuatro estados, un recuento de la sesión y cuántos cambios están pendientes de guardar. La búsqueda local por nombre y apellidos admite coincidencias parciales y tildes equivalentes. «Marcar todos presentes» se aplica a la sesión completa, incluidas las filas ocultas por la búsqueda y excluidas las plazas liberadas con aviso previo. Al abrir una lista editable se preseleccionan como presentes las participaciones activas sin registro previo y sin plaza liberada; se informa de que no están guardadas y se pueden descartar los cambios. «Guardar asistencia» confirma los cambios. La lista muestra las revisiones y se puede consultar antes de la hora de inicio. Si la lista ha cambiado o el resultado del guardado es incierto, se pide recargar antes de volver a guardar.

El historial del alumno admite filtro por mes y paginación. Su enlace a una sesión conserva el alumno, el mes y la procedencia de la ficha al volver. El recuento de Pasar lista refleja la edición actual y excluye plazas liberadas sin registro. Los indicadores históricos y los permisos siguen las reglas de negocio.

Configuración enlaza con Política de recuperaciones. Desde Pasar lista se puede comprobar el derecho generado y conceder manualmente uno para una ausencia guardada. El botón de concesión usa la revisión vigente de asistencia. El aviso previo se registra desde la lista de una sesión futura y muestra qué plaza se libera. La lista distingue a quienes asisten como recuperación y las plazas liberadas de origen. La ruta `/academy/{id}/recoveries` muestra derechos, sesiones compatibles e historial con confirmación de los cambios. También se accede desde la navegación móvil del profesor.

### Horario semanal

La vista principal muestra el horario recurrente de lunes a viernes, con opción de fin de semana. En móvil se consulta un día a la vez. Las vistas por aulas y profesores muestran la planificación diaria, incluidas las franjas sin aula. La fecha de referencia determina qué reglas están vigentes y el listado permite incluir versiones históricas y futuras.

Los intervalos simultáneos se distribuyen en columnas dentro del día o recurso. Una columna vuelve a estar disponible al terminar su franja, aunque otra comience a la misma hora. Se conserva un ancho mínimo y el desplazamiento horizontal queda dentro del calendario. El bloque identifica al profesor mediante el nombre y un color consistente.

«Nueva franja» y los huecos libres abren el mismo diálogo. El alta de varios días utiliza la validación existente y persiste todas las franjas en una única transacción. Los detalles dan acceso al cambio de vigencia con las restricciones existentes. También muestran plazas libres, ocupadas y alumnado con matrícula y asignación a la franja vigentes en la fecha de referencia. El aforo corresponde al horario recurrente. Desde una franja vigente o futura con plaza, «Matricular en esta franja» abre el formulario habitual con grupo, franja y fecha de inicio preseleccionados. Cancelar o guardar vuelve al mismo detalle y conserva los filtros y la vista. Al guardar se vuelve a validar el aforo para toda la vigencia.

### Agenda de clases

La navegación del propietario da acceso directo a Agenda de clases. Día abre en la fecha local de la academia y muestra las sesiones concretas en orden cronológico, con aula, profesor, capacidad, participantes y asistencia pendiente. Una clase iniciada con plazas habituales o de recuperación sin registrar queda pendiente. Una plaza liberada por aviso previo queda fuera de ese recuento. El acceso a Pasar lista y el regreso conservan fecha, vista y filtros estructurados.

Listado permite consultar, buscar, ordenar y paginar las clases guardadas del mes. Los filtros de grupo, profesor, aula, alumno y estado son compartidos con Día. El panel de Inicio conserva el resumen económico. Semana muestra las sesiones guardadas de lunes a domingo, incluso cuando la semana cruza de mes. Reutiliza el posicionamiento, los carriles de solapamiento y los colores por profesor de Horario semanal. Los bloques muestran su estado y abren el detalle, con la vuelta a la misma semana desde Pasar lista. Mes muestra recuentos por día y abre Día al elegir una fecha.

Festivos y cierres tiene listado por mes, historial y diálogos de alta y anulación. Los cierres vigentes se muestran también en Día, Semana y Mes. La ruta anterior de calendario lleva al historial de cierres. La generación y reconciliación manual siguen accesibles desde Configuración → Mantenimiento de clases. Agenda y Festivos y cierres comparten pestañas; se conserva fecha, vista y filtros al volver. Festivos y cierres permite consultar mes y año sin seleccionar un día concreto. Los cierres se guardan por separado de las sesiones, por lo que un cambio puede requerir actualizar las clases futuras. La anulación conserva el historial y no reproduce automáticamente reservas previas ni modifica documentos económicos emitidos. El gestor muestra las incidencias de recuperación y liquidaciones que devuelven las operaciones existentes. La comprobación de sesiones futuras y el efecto económico siguen en sus flujos respectivos.

Agenda muestra avisos al haber cambios pendientes o incidencias de reconciliación. Cada aviso identifica el mes y la incidencia. Para un mes actual o futuro elegible, «Revisar actualización» abre una pantalla propia con una vista previa de solo lectura con clases nuevas, canceladas, retiradas y modificadas, horario, profesor, aula, participantes y efectos de recuperación. «Confirmar actualización» vuelve a calcular dentro de la transacción y rechaza una vista previa obsoleta; aplica únicamente ese periodo con las protecciones de la reconciliación automática, aunque esta esté desactivada. No modifica sesiones iniciadas ni aplica cambios incompatibles con cuotas emitidas, revisiones de listas, liquidaciones o cierre. Los demás avisos enlazan al flujo de resolución o mantenimiento explícito. «Comprobar estado» comprueba y retira únicamente avisos elegibles actuales o futuros que no tienen cambios reales ni faltantes; anular un cierre realiza la misma comprobación en sus meses. Los datos completos antes/después están disponibles bajo cada cambio. La vuelta conserva el contexto.

Cuando una matrícula afecta a una clase que ya comenzó, el aviso de lista pendiente se conserva. Para un mes histórico, tras generar las sesiones aparece la revisión económica con acceso a facturación y cierre. «Revisar incidencia» muestra primero las clases faltantes y las discrepancias conocidas de listas, junto con las obligaciones económicas bloqueantes. El selector mensual actualiza Incidencias o Todas las clases según la pestaña elegida. Un histórico abierto o cerrado con aviso elegible, sin diferencias verificables ni obligaciones bloqueantes, permite resolver únicamente el aviso sin generar sesiones, modificar importes ni reabrir el cierre. No se interpreta el horario actual como evidencia de cambios retroactivos. «Comprobar obligaciones» conserva el aviso mientras haya incidencias bloqueantes.

El propietario abre el mismo detalle desde Día, Semana y Listado. Mes lleva al día correspondiente. El detalle conserva la fecha y filtros. Las clases futuras ofrecen «Ver clase» y, dentro del detalle, consulta de alumnos y avisos previos. Desde el inicio de la clase se ofrece «Pasar lista» o «Ver asistencia» separado de «Ver clase». Una clase programada que aún no ha comenzado permite abrir la revisión de cancelación. El diálogo presenta el impacto económico, las recuperaciones afectadas, el motivo obligatorio y tres opciones explícitas de remuneración (remunerar, excluir o decidir más adelante). Después de guardar se vuelve a la agenda y el detalle muestra el motivo registrado.

Las cancelaciones con efecto económico se consultan en Vista previa de cuotas y en la ficha del alumno. Los listados muestran la baja, la ausencia de cuota posterior elegible y el estado de cada revisión, compensación y aplicación. El detalle permite confirmar la aplicación íntegra, vincular ajustes anteriores y anular una aplicación errónea con motivo. La Agenda permite restaurar una clase futura desde su detalle y presenta los efectos antes de la confirmación.

El propietario confirma desde el detalle de una compensación que la devolución externa ya ocurrió. El mismo detalle en la ficha del alumno y Cobros ofrece la anulación de registros erróneos. Caja separa las salidas por devoluciones de los cobros recibidos y conserva los registros anulados.

## Cuotas y cobros

La pantalla reúne Cobros del mes, Preparar cuotas y Compensaciones. Al consultar un mes, se abre Cobros si existen cuotas emitidas y Preparar cuotas si todavía no hay emisión. «Consultar mes» confirma también la entrada escrita cuando el navegador presenta un campo de texto. El selector consulta datos y las operaciones de preparación y emisión requieren su propia acción. Si falla el cambio de mes, la pantalla retira las acciones del periodo anterior y permite seleccionar otro mes.

Preparar cuotas reúne cálculo, borrador y estado en una fila por alumno. La comparación usa las mismas líneas que la emisión y excluye discrepancias del recuento y del envío. La emisión vuelve a comprobar sesiones y versiones en servidor. El contador de Compensaciones incluye revisiones y compensaciones pendientes de todos los meses. Cobros y Preparar cuotas paginan sus listados y mantienen el desglose de cada alumno plegado inicialmente. Los filtros de Cobros conservan los totales del mes y las búsquedas de Preparar cuotas no alteran el conjunto de borradores listos para emitir. La confirmación indica el mes, vencimiento, cantidad e importe. Compensaciones se puede abrir desde Cierre mensual y refresca los saldos al registrar una operación.

En Cobros y Preparar cuotas, el nombre del alumno abre un desglose independiente debajo de su fila resumen, sin mover verticalmente los importes ni el estado de la fila. El detalle conserva las acciones y líneas originales.

## Control anual de cobros

La matriz muestra doce meses a partir del mes elegido, inicialmente enero del año local. Los indicadores suman cuotas emitidas con ajustes, cobros vigentes, compensaciones y saldo pendiente del periodo completo. El saldo junto al alumno corresponde a sus cuotas de esos doce meses. La lista prioriza vencidos y después otros saldos pendientes. Admite búsqueda sin tildes y filtros de actividad actual y situación económica. Sin cuotas emitidas y con todas las cuotas saldadas son grupos distintos.

Cada enlace muestra el saldo si queda deuda o el total de la cuota si está saldada. Abre el recorrido existente de cobros. El retorno conserva el inicio del periodo y ambos selectores. La búsqueda y la página se reinician. La columna del alumno permanece visible durante el desplazamiento horizontal.

## Caja de alumnos

Caja reúne cobros y devoluciones externas por fecha efectiva. Abre desde el primer día del mes hasta hoy según la fecha local de la academia. Admite un día concreto, intervalos inclusivos y enlaces históricos. La vuelta desde un justificante conserva las fechas y reinicia filtros y página.

El neto de alumnos resta las devoluciones vigentes a los cobros vigentes. Efectivo neto es la parte de ese resultado correspondiente al efectivo. Cada método se calcula por separado. Estas cifras excluyen compensaciones sin movimiento de dinero, gastos y pagos docentes. La lista muestra también anulaciones con motivo e importes tachados. La búsqueda y los filtros de tipo, estado y método afectan solo a las filas. Los justificantes permanecen en el flujo de cobro.

### Entrega 08 — Cierre mensual y coherencia de Gastos

Cierre mensual utiliza selector de mes y año en página, muestra el estado y la posibilidad de cerrar antes de los importes, separa bloqueos de avisos y conserva las fotografías de cada cierre en un historial paginado de diez eventos. La revisión se invalida en caso de conflicto o resultado incierto: es necesario consultar de nuevo. La confirmación identifica mes, motivo y consecuencias. Gastos emplea un único selector de meses inicial/final con accesos rápidos y alternativa de fechas exactas en línea; la consulta inválida conserva el último resultado. Se aplica la jerarquía de acciones de riesgo y los pies de confirmación a estas vistas sin cambiar el dominio.

### Festivos y cierres – revisión de impacto (entrega 11)
El alta de un cierre incluye un paso de revisión sin escritura antes de confirmar. El detalle independiente «Ver impacto» muestra el resumen y una tabla buscable/paginada de las clases en las fechas del cierre, con estado académico, exposición económica y remuneración. Las correcciones de cuotas emitidas requieren confirmación explícita independiente de la actualización de agenda; las decisiones docentes permiten selección individual o conjunta de pendientes, motivo y confirmación. Se preserva el estado de navegación al volver a los festivos. Ver [aceptación](22-festivos-impacto-aceptacion.md).

### Usabilidad general (entrega 12)
Recuperaciones adopta el patrón de listado paginado con búsqueda y filtro de estado, indicadores sobre el ámbito visible y diálogos de reserva/reprogramación/cancelación/revisión/historial. El retorno desde la sesión original conserva el filtro de estado. Historial de nivel presenta los cursos asignados en tabla, corrección explícita de un registro y alta ocasional de catálogo mediante diálogo. Datos de contacto diferencia alumno y tutores; los editores de contacto y alta se abren en diálogo. Configuración agrupa datos de academia, políticas, permisos, mantenimiento y accesos. Se aclaran preparación, emisión y cobro de cuotas y aprobación de liquidaciones sin alterar sus reglas. [Guía de aceptación](23-usabilidad-aceptacion.md).

### Correcciones de aceptación (entrega 12.1)
El selector de mes y año conserva las opciones por su valor y calcula el horizonte de selección desde el periodo consultado, no el año todavía sin aplicar. En liquidaciones se distingue estado y acción; una remuneración pendiente no tiene opción preseleccionada, y se indica el motivo de la cancelación si consta o un cierre vigente que cubre la fecha sin atribuirlo a una cancelación individual. Los teléfonos opcionales se validan con el mismo criterio en los formularios y en el servidor. La navegación desde impacto del cierre a cuotas y desde estas a cobros, ajustes, cargos adicionales y justificantes conserva el origen mediante rutas locales permitidas, el mes y, cuando corresponde, el estado y la paginación sin búsqueda libre. El justificante desde Caja mantiene su intervalo. No se incluyen nombres buscados en URLs. [Aceptación](24-correcciones-aceptacion.md).

**Entrega 12.2 — economía y cierres.** En Cuotas y cobros, el nombre del alumno abre un diálogo amplio de detalle (sin expandir filas) con cálculo/importe guardado o conciliación de importe original, altas, ajustes, cobros, compensaciones y saldo. Las líneas históricas conservan sus importes y se identifican las que tienen una cancelación económica activa. Las acciones de preparación/revisión y emisión distinguen sus poblaciones: el acceso «Ver … por revisar» filtra los dos estados de incidencia e inicia la lista sin búsqueda previa; solo las cuotas listas son candidatas a emisión. El vencimiento se propone como el último día del mes consultado o la fecha local actual si el mes ya terminó, y puede editarse. Se mantiene la confirmación y revalidación en servidor. Los diálogos de cobro/ajuste hacen visible el efecto previsto antes de confirmar. El justificante interno incluye las cuotas asociadas y una referencia abreviada; el identificador íntegro sigue disponible en pantalla y en el pie impreso (sin nueva numeración). En Festivos y cierres, la revisión usa cuatro indicadores por fila en pantalla amplia y dos en pantallas estrechas; la remuneración agrupa acciones masivas, decisiones por clase, resumen y confirmación dentro del mismo bloque. Aplicación en Agenda, consulta de Cuotas y actualización de revisión tienen zonas distintas. La anulación conserva exactamente las restricciones existentes. [Guía de aceptación](25-economia-cierres-aceptacion.md).

### Revisión 12.3: académico y administración

- Recuperaciones: filtro alineado y selección de sesiones por tabla paginada con búsqueda, criterios explícitos y resumen de la sesión elegida.
- Historial de nivel: tabla con registro/corrección en un diálogo contextual; gestión de catálogo global en Configuración → Organización académica, con vuelta al alumno.
- Inicio, Configuración y Usuarios son destinos separados. Usuarios distingue ficha docente de cuenta y conserva el flujo existente de vinculación. Las políticas muestran sus efectos concretos.
- Mantener la autorización de servidor, estados y procedimientos de activación existentes; los cambios históricos económicos se tratan en un bloque posterior.

### Cierres registrados tarde (12.4.1)

El impacto distingue las clases futuras, las de hora de inicio pasada y las ya corregidas como «No celebrada». Las pasadas no se incluyen en las acciones conjuntas. En el cierre vigente se permite abrir un diálogo individual con resumen de clase, profesor, fecha, borradores, importe emitido y correcciones previstas. Se exige motivo, confirmación de no celebración y, cuando proceda, de los efectos sobre reservas. Si hay asistencia registrada se ofrece navegación directa a Pasar lista con retorno al cierre, sin preseleccionar presentes. Los bloqueos se indican en la fila. Después de guardar, la clase aparece como No celebrada y se puede decidir su remuneración junto a la tabla. No se propone restauración histórica.

### Reapertura de festivos anulados (12.4.2)

El diálogo de anulación muestra recuentos de reprogramación, cancelaciones individuales, otros cierres y clases históricas. En el directorio, el enlace de los cierres anulados pasa a «Revisar reapertura». El impacto presenta las tareas de Agenda y Cuotas, una tabla de clases con estados reales, revisión individual motivada de las cancelaciones y resumen de efectos económicos. Se distinguen los cargos adicionales de clases reincorporadas pendientes en cuotas emitidas, con retorno contextual al cierre, de las líneas sin causa acreditada que solo admiten consulta. La facturación complementaria presenta una tabla con motivo, fecha, duración e importe y una confirmación explícita. La etiqueta general «Cargos adicionales» sustituye «Altas posteriores».

### Correcciones de aceptación 12.5

Historial de asistencia usa mes/año, consulta explícita, periodo aplicado visible y opción para todos los meses; el regreso desde la sesión conserva el mes aplicado. Nueva matrícula utiliza selección de alumno en diálogo con búsqueda tolerante a tildes, recuento y paginación de todo el conjunto autorizado. Las entradas desde ficha conservan el alumno preseleccionado; el grupo y las franjas preseleccionados desde Horario semanal no cambian. La revisión identifica alumno, grupo, vigencia de matrícula y franjas en tabla, y separa el pie de acciones. La ficha de profesor distingue etiquetas y valores en una cuadrícula; muestra la tarifa vigente en la fecha local y el historial con estados Programada, Vigente y Finalizada (fin exclusivo). Si no hay tarifa vigente se avisa; no se crean tarifas ni se altera la liquidación. Horario semanal mantiene las acciones de detalle visibles mediante altura limitada y desplazamiento interno. La barra base de filtros compartidos tiene márgenes y disposición adaptable, respetando variantes de página.


### Entrega 12.6 — Matrículas por grupo y disponibilidad anticipada

La entrada general a Matrículas muestra por defecto un listado paginado de grupos: servicio y niveles asociados (no el nivel individual del alumno), alumnos distintos con matrícula vigente y ocupación habitual por franja a la fecha de referencia. Los grupos activos sin alumnos son visibles con el filtro Todos o Vigentes. Los filtros de servicio, nivel, fecha y estado de matrícula se conservan; el estado se interpreta a la fecha de referencia. Las cifras de ocupación no se suman entre franjas ni incluyen reservas de recuperación puntuales. El filtro de estado afecta al número de matrículas y al detalle, no a las cifras de ocupación vigente. «Ver matrículas» abre el detalle paginado del grupo, con edición, tarifa y alta contextual con grupo preseleccionado. «Por alumno» conserva el listado individual; desde la ficha se mantiene el listado de ese alumno. El retorno tras cancelar o guardar conserva el modo, grupo, filtros, búsqueda y página en la pestaña.

En nueva matrícula, cuando se indican grupo y fechas válidas, la consulta autorizada comprueba cada franja para todo el periodo (fin exclusivo). Se muestra el mínimo de plazas habituales disponibles, el primer día con aforo completo si existe, y el motivo visible si no cubre toda la vigencia, se solapa con el horario o una reserva del alumno o una sesión futura tiene aforo cubierto por recuperaciones. Las franjas no disponibles quedan deshabilitadas. Cambiar alumno, grupo o fechas actualiza la consulta; una selección incompatible se desmarca y se avisa. Si la consulta falla se permite reintentar. El formulario no reserva plazas: se conserva la validación transaccional del conjunto completo del lado servidor durante el alta. No se altera el flujo de cambio o cierre de matrículas existentes. Ver [aceptación 12.6](30-matriculas-aceptacion.md).


### Entrega 12.7 — Recuperaciones agrupadas y anulación

La entrada general agrupa por identidad del alumno, no por nombre, con grupos asociados, contadores de disponibles, reservadas, en revisión e historial. Los contadores son totales del alumno y el filtro determina alumnos coincidentes y derechos visibles al gestionar uno. Se reutilizan búsqueda tolerante a tildes y paginación. «Gestionar» abre su detalle individual y «Por sesión» mantiene el listado previo. Volver a alumnos conserva búsqueda y página del listado durante el recorrido; al consultar la sesión original se conserva modo, alumno y filtro de estado.

En reserva o reprogramación se selecciona una sola sesión pulsando su fila o su radio accesible por teclado. La fila seleccionada se resalta y la sesión elegida se resume antes de confirmar. La tabla ocupa el diálogo completo con desplazamiento interno de filas; se conserva el paginador y el pie de acciones. No se reserva al seleccionar: la validación transaccional se realiza al confirmar.

«Anular recuperación» se ofrece exclusivamente al propietario cuando procede. El diálogo identifica la sesión original, la reserva futura si existe, la pérdida definitiva del derecho, la liberación de la plaza de reserva y el motivo obligatorio. No cambia la asistencia ni la cuota. El filtro «Anulada» y el historial muestran fecha y motivo. Se diferencia de Cancelar reserva y de Denegar derecho tras una falta. El aviso previo de origen futuro exige revisar la sesión original y no permite anulación directa. Consultar [aceptación 12.7](31-recuperaciones-aceptacion.md).

### Entrega 12.8 — Acceso docente

La ficha separa Datos personales de Cuenta de acceso. Muestra identificador y estado sin confundir correo de contacto y usuario de la aplicación. «Dar acceso» abre un diálogo con un campo de usuario; «Retirar acceso» exige confirmar el alcance de la operación. Usuarios enlaza directamente a la gestión contextual de la ficha, distingue cuentas docentes aún sin ficha de cuentas desactivadas y permite retirar accesos de cuentas sin ficha. El historial de cuentas desactivadas queda plegado por defecto. Inicio de sesión y recuperación admiten el identificador de usuario y mantienen compatibilidad con los correos de inicio de sesión existentes. El código privado sigue a cargo del operador.
