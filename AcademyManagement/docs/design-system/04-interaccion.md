# Convenciones de interacción

## Acciones y formularios

- Usar verbos que describan la tarea, por ejemplo «Nueva aula», «Guardar asistencia», «Registrar cobro completo» o «Anular cobro erróneo». Mantener visibles las acciones habituales y dar prioridad visual a una acción principal por contexto.
- Abrir las altas y ediciones ocasionales desde una acción explícita. Usar diálogo para campos sencillos, panel si el contexto del listado ayuda a decidir y página para formularios largos, pasos o relaciones complejas.
- Conservar los valores introducidos cuando falle el guardado. Vincular cada error a su campo y explicar qué corregir. Mostrar una incidencia general cuando la causa afecte a varios campos o requiera revisar otra pantalla.
- Deshabilitar el envío mientras se procesa y comunicarlo. Una protección del navegador complementa la concurrencia e idempotencia ya definidas en el servidor.
- Si hay cambios sin guardar, pedir confirmación al cerrar o cancelar. En el diálogo, devolver el foco al origen o, si la fila desapareció después de guardar, a la acción principal o encabezado del listado.

## Navegación contextual

Permitir varios orígenes para la misma operación. Reutilizar formulario y caso de uso. El origen puede preseleccionar alumno, franja, cuota, sesión o periodo. Validar estos valores y sus permisos en servidor. Conservar academia, pestaña, búsqueda, filtros, selección y periodo pertinentes al completar o cancelar, usando destinos internos conocidos y evitando datos identificativos en la URL.

| Operación | Orígenes previstos |
|---|---|
| Matricular | Ficha del alumno, Matrículas u Horario semanal |
| Registrar un cobro completo | Cuota, Control anual o ficha del alumno |
| Consultar alumnos y plazas | Detalle de una franja semanal, con su referencia explícita |
| Registrar asistencia y gestionar recuperaciones | Sesión concreta |
| Consultar tareas pendientes | Dashboard de la academia |

Aplicar estas conexiones por incrementos, según el alcance aprobado.

## Listados

Aplicar búsqueda, filtros y orden estable antes de paginar. En tablas de mantenimiento preferir 10 filas por defecto y ofrecer 20 y 50 cuando resulte útil. Mostrar total y rango visible. Reiniciar a la primera página al cambiar criterios, y ajustar a la última página válida si cambian los datos. Mantener la pestaña, periodo, filtros y selección en los retornos habituales. Definir los filtros iniciales según el contexto aprobado. Una tabla corta y acotada, como un resumen, puede mostrar todas sus filas.

## Confirmaciones y mensajes

| Situación | Respuesta |
|---|---|
| Guardado correcto | Notificación temporal y anunciada tras confirmar el servidor. Actualizar el dato visible en la misma operación. |
| Campo inválido | Error junto al campo. Tras un intento fallido, llevar el foco al primer error pertinente o a un resumen enlazado cuando haya varios. |
| Incidencia que requiere una decisión | Aviso persistente con causa y siguiente acción. Mantenerlo hasta resolverlo o abandonar el flujo. |
| Operación económica o sensible | Confirmación explícita que indique recurso, fecha, periodo, importe y efecto cuando sean pertinentes. Solicitar motivo donde el flujo lo exige. |
| Descarte de cambios | Preguntar únicamente si cambió el formulario. Enfocar «Seguir editando» como salida segura. |
| Resultado incierto por desconexión | Mantener un mensaje visible. Tras reconectar, consultar el estado antes de reenviar una operación sensible. Reutilizar la protección frente a reintentos del caso de uso. |

Mantener en el historial las acciones que ya se auditan. Una notificación informa del resultado y el historial permite consultarlo después.

## Buscadores y selectores

- Buscar coincidencias parciales y sin distinguir mayúsculas. Cuando la tecnología lo permita, tratar las tildes como equivalentes manteniendo la escritura original en los resultados. Para alumnos, buscar en el nombre y los apellidos juntos.
- Ofrecer una acción visible para limpiar la búsqueda o los filtros. Al limpiar, volver a la primera página y restaurar los filtros iniciales pertinentes.
- Para búsquedas al servidor, esperar una pausa breve tras escribir, alrededor de 300 ms, y cancelar o descartar respuestas superadas. Anunciar carga y ausencia de resultados. La búsqueda en memoria puede reaccionar al escribir.
- Para entidades numerosas, usar autocompletado con etiquetas y teclado. Priorizar el selector de alumnos y conservar la selección válida cuando cambie la consulta. Identificar duplicados con datos necesarios y autorizados.

## Densidad y acciones

Usar agrupaciones y espacio cuando ayuden a leer o actuar. Mantener visibles las acciones frecuentes. Agrupar acciones secundarias en un menú con nombre accesible, teclado y foco de retorno cuando ayude a reducir el ruido. Los detalles secundarios pueden abrirse en un diálogo o una ficha. Conservar accesibles todas las operaciones.
