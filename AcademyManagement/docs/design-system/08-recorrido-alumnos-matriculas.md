# Recorrido conjunto de Alumnos y Matrículas

Alumnos y Matrículas forman un bloque funcional. Cada incremento tiene una entrega y validación propias.

| Paso | Recorrido previsto |
|---|---|
| Alta de alumno | Desde Alumnos, «Nuevo alumno» abre el formulario con nombre, apellidos, fecha de alta y tutor opcional. Al confirmar se actualiza el listado y se conserva la búsqueda. |
| Consulta de ficha | Desde el listado se abre la ficha. Reúne datos personales, contactos, tutores y nivel. Ofrece navegación a matrículas y sus horarios, cuotas, asistencia y recuperaciones según permisos. |
| Matriculación | «Nueva matrícula» admite un alumno preseleccionado desde su ficha. El listado de Matrículas permite elegirlo. Se seleccionan grupo, franjas y vigencia y se revisa el resultado antes de confirmar. |
| Modificación y finalización | Desde la matrícula vigente, mostrar las franjas y fechas actuales. El cambio o la finalización usan fecha efectiva y las validaciones existentes. Al volver se conserva la ficha del alumno o el listado de origen. |
| Consulta de horarios y plazas | Desde la matrícula se consultan sus franjas fijas. Horario semanal abre el detalle de una franja con alumnos y plazas referidos a una vigencia o fecha explícita, e iniciar una matrícula con grupo y franja preseleccionados. Las plazas de una sesión concreta mantienen su propio contexto. |
| Cuotas, asistencia y recuperaciones | Desde la ficha se abre el módulo correspondiente con el alumno y, cuando proceda, el periodo preseleccionados. Cada acción usa el mismo formulario, caso de uso y autorización que desde su módulo. |

## Entregas

1. **Alumnos, incremento 1 · validado por el propietario.** Directorio con búsqueda conjunta por nombre y apellidos, ordenación, paginación y un diálogo de alta. Mantener el acceso a la consulta y edición actual. Los listados, el título, los mensajes por campo y el diálogo aprovechan el patrón existente. La búsqueda funciona en memoria con la carga del directorio del piloto.
2. **Alumnos, incremento 2 · ficha validada por el propietario.** Abrir una ficha propia desde el directorio, con datos personales, baja, tutores y accesos existentes a contacto, nivel y asistencia. Cada consulta vuelve a la misma ficha. Desde la ficha se vuelve al directorio conservando búsqueda, orden y página cuando el contexto está disponible. Los accesos nuevos a Matrículas, cuotas, horarios y recuperaciones se incorporan en los siguientes incrementos autorizados.
3. **Matrículas · directorio y formularios.** El listado permite buscar, ordenar y paginar. El alta se abre en una página propia con autocompletado o alumno preseleccionado desde su ficha. La revisión identifica alumno, grupo, franjas y vigencia antes de guardar. La edición y el cierre muestran la vigencia actual y piden una fecha efectiva. Las operaciones reutilizan la autorización y las validaciones existentes. El propietario validó esta entrega.
4. **Horario semanal · plazas y alta contextual · validado por el propietario.** El detalle muestra capacidad, plazas libres y ocupadas y alumnos a la fecha de referencia. La acción exige permiso de matrículas, grupo activo y disponibilidad en una fecha actual o futura. El formulario preselecciona grupo, franja y fecha. El regreso conserva vista, filtros y franja abierta. La consulta de plazas de sesiones concretas sigue en Calendario.

El propietario prueba y valida cada entrega antes de pasar a la siguiente. La ficha detallada del grupo sigue aplazada.

5. **Matrículas · gestión agrupada y disponibilidad (12.6).** Vista por grupo por defecto, con grupos vacíos visibles y aforo habitual por franja a una fecha explícita. Detalle paginado y alta con grupo preseleccionado. Alternativa por alumno y ficha individual. La selección de franjas en nueva matrícula consulta disponibilidad durante toda la vigencia; motivos visibles, opciones no válidas deshabilitadas y revalidación al confirmar. Pendiente de validación.
