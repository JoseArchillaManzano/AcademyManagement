# Estrategia de pruebas

xUnit para dominio y casos de uso; Testcontainers con PostgreSQL real para persistencia, restricciones, aislamiento y carreras; Playwright para flujos críticos y tamaños de pantalla. No usar EF InMemory como sustituto de pruebas relacionales. Datos sintéticos, reloj controlable, zona Europe/Madrid y fechas deterministas. Probar migración desde DB vacía y actualización de una versión anterior. Registrar resultados y comandos reales.

| ID | Escenario / reglas | Resultado esperado |
|---|---|---|
| T01 | 8 sesiones de 60 min hasta 2º ESO | 36,00 EUR |
| T02 | 8 sesiones ciencias | 48,00 EUR |
| T03 | 8 sesiones inglés | 56,00 EUR |
| T04 | 8 sesiones ciencias, una festiva | 42,00 EUR |
| T05 | 7 h ciencias + 8 h inglés | 98,00 EUR |
| T06 | Alta con 3 sesiones restantes ciencias | 18,00 EUR |
| T07 | Sesión ciencias 90 min | 9,00 EUR |
| T08 | Mes con diferente número de lunes | Cuota según calendario, no 4 semanas |
| T09 | Falta individual o justificada | Cargo original intacto |
| T10 | Recuperación en otra sesión | Sin cargo adicional; falta original intacta |
| T11 | Baja a mitad de mes | Sin devolución automática; ajustar solo con acción autorizada |
| T12 | Cobros parciales de 40 y 60 sobre cuota de 100 | Caso aplazado. La aceptación vigente comprueba el rechazo de importes inferiores al saldo. |
| T13 | Pago aplicado a varias cuotas del mismo alumno | Suma de aplicaciones <= importe; saldos correctos |
| T14 | Importe inválido, sobreaplicación, alumno ajeno | Rechazo transaccional |
| T15 | Cambio tarifa tras emisión | Historia intacta; nuevos cargos usan vigencia correspondiente |
| T16 | Tarifa inexistente o solapada | Bloqueo de emisión; error explícito |
| T17 | Generar sesiones/cuotas/liquidaciones dos veces | Sin duplicados; no sobrescribir emitidas |
| T18 | Servidor apagado en día de generación | Catch-up idempotente al volver |
| T19 | Dos reservas simultáneas última plaza | Una sola confirmada |
| T20 | Dos reservas del mismo crédito | No exceder minutos disponibles |
| T21 | Cancelar reserva y reprogramar | Libera plaza y minutos; historial conservado |
| T22 | Dos pagos concurrentes sobre saldo | No sobreaplicar ni perder fondos; reintento seguro |
| T23 | Reenvío misma operación de pago | Un solo movimiento por OperationId |
| T24 | Profesor sin asistentes | Remuneración íntegra programada |
| T25 | Recuperación en sesión existente | No suma hora docente |
| T26 | Cancelación sin decisión remuneración | No aprobar liquidación hasta resolver |
| T27 | Sustitución docente | Remunera al asignado; ajuste explícito si ambos cobran |
| T28 | Cambio tarifa profesor | Liquidación histórica intacta |
| T29 | Gasto docente y pago docente | Sin contabilizar dos veces coste |
| T30 | Pago enero de cuota diciembre | Caja enero, saldo diciembre actualizado |
| T31 | Cierre mensual | Edición ordinaria bloqueada; cobro posterior permitido según diseño |
| T32 | Profesor edita asistencia de otro | Denegado incluso con permiso general |
| T33 | Academia A consulta/modifica ID de B | Denegado en detalle/lista/exportación/jobs; FK cruzada rechazada |
| T34 | Usuario cambia/revoca membresía | No reutilizar contexto/cache no autorizado |
| T35 | Solapes horario alumno/profesor/aula | Rechazados; intervalos contiguos permitidos |
| T36 | Matrícula concurrente en última plaza futura | Una sola confirmada incluso fuera horizonte sesiones |
| T37 | Cambio horario futuro tras sesión pasada | Histórico intacto; reconciliación futura |
| T38 | Festivo y vacaciones | Excluidos de factura; remuneración según decisión |
| T39 | Límites de mes, bisiesto y cambio horario DST | Fechas locales correctas y sesiones no duplicadas |
| T40 | Sin pasar lista | No cuenta automáticamente como ausencia |
| T41 | Importación fila errónea | Vista previa/error; no insertar datos inválidos |
| T42 | Restauración copia cifrada | DB y aplicación coherentes, validar saldos y acceso |
| T43 | Redondeo con fracciones de céntimo | Resultado según política aprobada, suma de líneas consistente |
| T44 | Reconexión/doble clic en cobro | Sin duplicados; UI recupera estado servidor |

## Ejecución según el impacto

Aplicar la [clasificación de AGENTS.md](../AGENTS.md#flujo-de-trabajo-según-el-impacto). Empezar por el proyecto y las pruebas relacionadas con el cambio, usando `--filter` cuando acote bien el escenario. Ejecutar la suite completa al finalizar el bloque funcional aprobado, antes de integrar una versión estable y cuando el cambio sea crítico o transversal.

- Si las dependencias y los artefactos de restauración siguen vigentes, compilar con `--no-restore`. Volver a restaurar si cambian las dependencias o faltan esos artefactos.
- Usar `--no-build --no-restore` cuando los binarios y el contenido de pruebas pertenecen a la revisión y configuración que se va a verificar. Compilar Release antes de la regresión de cierre si esa compilación aún no es válida.
- Preferir el resumen y el detalle del fallo. Ampliar los logs o activar trazas cuando hagan falta para reproducirlo, sin incluir secretos. Informar de pruebas ejecutadas, omitidas y bloqueadas por infraestructura.

## Base persistente para aceptación manual

El comando local `seed-demo` prepara una academia sintética en una base PostgreSQL dedicada. Usar migraciones y servicios de aplicación para crear registros coherentes. El propietario puede recorrer las vistas sin iniciar un contenedor o Playwright por cada entrega. Las pruebas existentes siguen usando sus bases aisladas. Los datos se pueden restaurar a partir de una copia de la demostración inicial, nunca desde producción. Consultar [guía de demostración](14-demo-manual.md). Los casos de autorización, idempotencia, concurrencia y cálculos críticos mantienen su validación automatizada.

## Propuesta para reducir el coste de las pruebas

La fixture compartida arranca un contenedor PostgreSQL por instancia cuando usa Testcontainers. El modo local ya disponible reutiliza un servidor dedicado y crea una base aislada por fixture. Los escenarios aplican migraciones de directorio y negocio al preparar su base. El recorrido general de navegador inicia la web y encadena escenarios de varios módulos, así que repetirlo para verificar un único ajuste repite también la preparación y los pasos previos.

Si la aplicación de desarrollo está abierta, usa una salida de compilación independiente con `--artifacts-path` y configura `ACADEMY_TEST_WEB_DLL` con la ruta absoluta de la DLL web de esa compilación. Pasa el mismo `--artifacts-path` a `dotnet test`. Los recorridos de navegador usarán ese binario y su propia instancia de PostgreSQL.

1. Medir por separado arranque del contenedor o servidor, creación de base, migraciones, arranque de la web y tiempo de navegador. Comparar el mismo conjunto con Docker y PostgreSQL dedicado, y registrar duración y fallos de arranque o conexiones.
2. Valorar un servidor o contenedor por colección, con una base nueva por escenario o fixture aislada según su contrato. Probar límites de conexiones, limpieza después de fallos y ausencia de datos cruzados. Evaluar una plantilla de esquema migrado únicamente para flujos que no verifican migraciones y conservar las pruebas desde cero y desde versiones anteriores.
3. Separar progresivamente el recorrido general de Playwright en escenarios seleccionables por módulo con preparación sintética propia. Mantener la cobertura de revocación, reinicios y flujos completos. Reutilizar el proceso de navegador cuando sea seguro, con contextos separados por usuario y escenario. Comparar duración y estabilidad antes de cambiar la suite predeterminada.

Estas mejoras son propuestas para revisión. La configuración, el aislamiento de las bases y la cobertura vigentes siguen aplicándose.

## Pruebas de aceptación de UI
Propietario: alta alumno y dos grupos, ver primera cuota, emitir mes, registrar un cobro completo, consultar anual, ajustar baja, revisar liquidación y gastos. Profesor: login móvil, jornada, marcar todos presentes y excepción, reservar recuperación con plaza, confirmar asistencia. Comprobar navegación teclado, foco en diálogos, contraste y estados de carga/error/ausencia de datos. Probar permisos tanto en UI como invocación directa de caso de uso.

## Aceptación de la Fase 4

| Verificación | Cobertura automatizada |
|---|---|
| Duración y concesión | Pruebas unitarias de minutos enteros y de las tres configuraciones de concesión. Presente y sin registrar quedan fuera de la concesión automática. |
| Aislamiento y permisos (T32–T34) | Profesor de origen, profesor de destino, propietario y otra academia en consultas y escrituras. Revocación de membresía y claves compuestas en PostgreSQL. |
| Concurrencia e idempotencia (T19–T21) | Dos derechos por la última plaza, dos solicitudes distintas del mismo derecho, reenvío simultáneo de la misma operación y conservación de la reserva anterior tras una reprogramación rechazada. |
| Asistencia y aviso previo (T35, T40) | Guardado desde el inicio, historial de revisiones, exclusión de solapamientos, plaza liberada en origen, reversión sujeta a aforo y rehabilitación tras una falta a la recuperación. |
| Persistencia de derechos existentes | La actualización desde el esquema de concesión calcula los minutos y conserva el derecho, la revisión de origen y los datos de concesión. |
| Regresión económica (T09, T10, T25) | Se conserva el cálculo de cuotas y la condición de remuneración programada durante el aviso y la reserva. La prueba web conserva la emisión, el cobro, la anulación y su reflejo en Caja y control anual. |
| Interfaz en Edge | Profesor con sesión iniciada, lista propia, corrección con teclado, reserva y cancelación. Comprobación de anchura a 390, 768 y 1440 px. El propietario consulta el historial de la reserva. |

## Casos límite de recuperación

Los casos de `RecoveryEdgeTests` usan una base y datos sintéticos por escenario. Cubren el cierre del origen, cambios y baja de matrícula, cambio de servicio, confirmación del propietario tras consumo, reversión ordinaria tras el inicio, corrección auditada en la lista, solapamiento con una ocurrencia concreta cancelada y denegación motivada concurrente. La prueba de una modificación de franja con matrícula activa verifica que la protección anterior ya rechaza el cambio y conserva la reserva. El caso de solapamiento prepara el estado de la ocurrencia directamente en la base de pruebas para aislar una cancelación concreta del cierre de todo el día.

## Aceptación de liquidaciones docentes

- PostgreSQL verifica la tarifa de vigencia por sesión, el redondeo por línea, la decisión obligatoria de festivos y la tarifa pendiente. Una sesión sin alumnos sigue contando cuando es remunerable.
- Se comprueban ajustes con signo, pago completo, protección de liquidaciones pagadas y recuperación del saldo tras anular un pago erróneo. Los reenvíos simultáneos de aprobación, pago y anulación producen una única operación con auditoría.
- Revocar una aprobación y recalcular cambia el borrador y conserva el desglose aprobado en el historial. La consulta del profesor empieza desactivada y queda acotada a liquidaciones propias aprobadas incluso al abrir una URL directa.
- En Edge se comprueba el recorrido de generación, aprobación, pago y anulación, la consulta docente al habilitar el acceso y la interfaz a 390, 768 y 1440 px.

## Aceptación de gastos

- PostgreSQL verifica los meses cortos, el día configurado en los meses siguientes, la vigencia futura y la fecha efectiva cuando falta la ocurrencia y el nuevo día ya pasó. Una ocurrencia existente conserva su concepto, importe y fecha.
- Dos ejecuciones simultáneas generan una sola ocurrencia por regla y mes. Se auditan los cambios de versión, la finalización, la generación y los pagos. Un reinicio real de Hangfire recupera el mes anterior y el actual desde las reglas persistidas.
- El devengo y el pago completo se comprueban entre dos meses. Los reenvíos simultáneos de un pago y su anulación producen una sola escritura por operación. La anulación conserva el desembolso original como historial y lo excluye del total efectivo. Se prueba el rechazo de importes parciales, la autorización por rol y el aislamiento entre academias.
- El recorrido de propietario en Edge cubre categoría, gasto puntual, registro y anulación de pago, alta de regla y generación repetida. Se comprueba la anchura del módulo a 390, 768 y 1440 px.

## Aceptación del dashboard del propietario

- Los datos de PostgreSQL cubren alumnos con varias matrículas, altas y bajas en meses anteriores y matrículas que dejaron de estar vigentes. Se comprueba que las correcciones usan la última revisión, las ausencias justificadas cuentan como registradas, las sesiones futuras no afectan la asistencia y la ocupación excluye cancelaciones, cierres y plazas liberadas.
- La reconstrucción histórica en PostgreSQL distingue un derecho reservado al cierre del mes aunque luego se reprograme. La prueba cubre revisión, rehabilitación, consumo, una confirmación registrada el mes siguiente, revocación, denegación y la fecha local de un evento registrado cerca del cambio de mes.
- Se concilian cuotas emitidas, saldo tras un cobro posterior, gastos, coste docente y pagos efectivos entre dos meses. Una anulación actualiza el saldo de la cuota y la caja de su día original. Se prueba el aislamiento y la autorización del propietario.
- En Edge se selecciona un mes histórico, se comprueban cifras y el enlace a Caja, se valida la anchura del panel a 390, 768 y 1440 px y se comprueba que el rol docente conserva su propia jornada.

## Aceptación de estadísticas

PostgreSQL comprueba la conciliación de grupos con servicios, el tratamiento separado de ajustes y gastos generales, el devengo frente a cobros y pagos posteriores, meses vacíos y el aislamiento entre academias. La regresión incluye la migración de líneas ya guardadas y confirma que un cambio posterior del servicio de la sesión conserva la atribución. Se comparan las series de actividad y recuperaciones con el resumen para el mismo mes. En Edge se verifican filtros, tablas de margen y el diseño a 390, 768 y 1440 px.

## Aceptación del cierre económico mensual

- PostgreSQL comprueba los bloqueos antes de que existan borradores o gastos generados. También verifica el rechazo del mes en curso, permisos de propietario, aislamiento entre academias, motivo de reapertura y reintentos concurrentes.
- Una creación de gasto y un cierre concurrentes compiten por el mismo mes. Si la escritura se confirma antes, el propietario debe revisar la versión nueva. Si vence el cierre, el gasto se rechaza.
- Las pruebas pagan cuotas, gastos y liquidaciones de un mes cerrado desde otro mes abierto. Verifican los saldos vivos, el devengo conservado, el bloqueo de las tres anulaciones por la fecha de caja original y la reapertura con nuevo cierre explícito. Se comprueba que las fotografías anteriores se conservan y que PostgreSQL rechaza su actualización directa.
- Hangfire se reinicia desde un mes cerrado, recupera sesiones, borradores y gastos pendientes de los meses abiertos y conserva el cierre. En Edge se prueba la navegación del propietario, la revisión, el cierre y la reapertura a 390, 768 y 1440 px.

## Revisión final de Finanzas

- Las pruebas previas a la corrección reprodujeron la aprobación antes de terminar el mes, dos cambios de sesión tras una aprobación anterior, la omisión de divergencias en el cierre y el reemplazo incorrecto de un gasto recurrente ya vencido.
- PostgreSQL comprueba borradores del mes en curso y de meses futuros, aprobación de meses finalizados, cambios de calendario y horario sobre sesiones aprobadas, detección de discrepancias y bloqueo ya existente de decisiones de remuneración en una sesión aprobada.
- La corrección de un gasto puntual entre meses exige ambos periodos abiertos. Las pruebas comprueban devengo, saldos, Estadísticas y fotografías anteriores. También comprueban inmutabilidad, permisos, reenvíos y la carrera entre anulación y pago, tanto en el mismo mes como con fechas de devengo y caja en meses distintos.
- Se verifica que una ocurrencia recurrente anulada conserva su clave y los meses siguientes siguen generándose. Al recuperar una ejecución atrasada se conserva la obligación vencida con la versión anterior, y el mes siguiente usa la versión nueva.
- La migración preserva gastos y pagos previos. En Edge se verifica la corrección y anulación del propio gasto con sus motivos e historial y el desglose de horas de ambos roles.

## Seguridad del piloto

Edge y PostgreSQL comprueban que una cuenta de propietario recién autenticada con contraseña solo puede configurar el autenticador. Se comprueba el rechazo de solicitudes de cierre de sesión sin token antifalsificación, la revocación en dos pestañas del mismo navegador y la conservación de un inicio de sesión separado de la misma cuenta. Una revocación por cambio del sello de Identity impide guardar desde una pestaña abierta.

El recorrido de MFA ejecuta el comando con una academia en la que el usuario solo es profesor, cancela un restablecimiento antes de confirmarlo, comprueba los datos de auditoría y vuelve a entrar con otro autenticador. Se comprueban las sesiones revocadas, el bloqueo de la academia hasta el alta nueva y el rechazo de los códigos de recuperación anteriores. El ensayo usa cuentas y claves sintéticas.

## Planificador de franjas semanales

Las pruebas de distribución cubren la anchura completa de una franja aislada, la reutilización de columnas en intervalos consecutivos, duraciones distintas, solapamientos de más de tres franjas y vigencia con fecha final exclusiva. PostgreSQL verifica la creación de varios días, el rechazo completo ante un conflicto en uno de ellos y el aislamiento entre academias.

El recorrido en Edge comprueba las vistas y filtros, la consulta histórica y futura, la apertura desde un hueco libre y el cambio de vigencia. A 390, 768, 1024 y 1440 px, comprueba tres clases simultáneas, la anchura mínima de los bloques y que el desplazamiento horizontal queda dentro del calendario. La validación en Release completó 62 pruebas sin fallos ni omisiones con PostgreSQL 16 temporal y Edge.

## Grupos y aulas

El recorrido de Edge cubre las pestañas, estados vacíos, 5 y 56 grupos, filtros por nombre, servicio y estado, paginación, ordenación de aulas, diálogos, conservación del formulario al cancelar el descarte y errores de aforo. Comprueba el acceso al horario y el diseño a 390, 768, 1024 y 1440 px. La integración con PostgreSQL verifica la vigencia de franjas y matrículas, profesores distintos en el mismo grupo y aislamiento entre academias. La regresión en Release pasó 63 pruebas sin fallos ni omisiones con PostgreSQL 16 temporal y Edge.

## Primer incremento de Alumnos

La regresión Release con PostgreSQL 16 temporal y Microsoft Edge superó 63 pruebas sin omisiones. En Edge se verificaron estado vacío, alta y descarte sin guardar, errores de campo, búsqueda conjunta de «ALVARO SINTETICO», limpieza, conservación de búsqueda al registrar y tamaños de 10, 20 y 50 filas. El recorrido conserva edición, baja, tutor, contactos e historial de nivel. La comprobación de adaptación abarca 390, 768, 1024 y 1440 px. La autorización del alta se conserva en el caso de uso y la regresión incluye las pruebas de aislamiento existentes.

Quedan para la revisión de accesibilidad las comprobaciones manuales con lector de pantalla, zoom y contraste. El piloto utiliza búsqueda y paginación en memoria en este directorio. El autocompletado de alumnos y las entradas contextuales pertenecen a los incrementos de ficha y Matrículas.

## Ficha del alumno

El recorrido de Edge verifica la entrada desde el directorio, el cambio de nombre y de fecha de baja, la vinculación de un tutor existente, la vuelta desde Contactos, Nivel y Asistencia y la recuperación de la búsqueda y la segunda página del directorio. Se revisó la vista de la ficha a 390, 768, 1024 y 1440 px. La prueba de integración verifica consulta por identificador y versión, tutores y rechazo de accesos cruzados entre academias. Release compiló con cero errores y avisos y pasaron las 63 pruebas con PostgreSQL 16 temporal y Edge.

El retorno usa el contexto protegido de la pestaña y recupera el estado al pulsar «Volver a alumnos». Si no hay estado disponible, el listado abre con sus valores iniciales. La revisión manual con lector de pantalla, zoom y contraste sigue pendiente.

## Directorio y formularios de Matrículas

El recorrido de Edge comprueba el alta desde la ficha con el alumno preseleccionado y el retorno a la ficha, la búsqueda por nombre y apellidos desde el listado, la validación del grupo, la revisión de franjas y vigencia, la vuelta desde tarifa personalizada con el filtro conservado, el guardado de franjas y el cierre confirmado. El formulario se revisa a 390, 768, 1024 y 1440 px. La regresión de PostgreSQL cubre las reglas existentes de vigencia, aforo, solapamientos, aislamiento e incidencias de recuperaciones. Release compiló con cero errores y avisos y la suite de 63 pruebas pasó con PostgreSQL 16 temporal y Edge. Las cinco pruebas de navegador volvieron a pasar tras el ajuste final del autocompletado.

El autocompletado usa los datos autorizados del piloto en memoria. La revisión manual con lector de pantalla, zoom y contraste sigue pendiente.

## CI propuesta
Restore → build Release → unit tests → integration tests (Docker) → E2E cuando exista entorno → publicar artefacto/imagen solo tras éxito. Sin secretos en logs; no desplegar automáticamente al piloto sin aprobación. Cobertura prioritaria en cálculos, invariantes y permisos, sin porcentaje arbitrario. Documentar fallos de infraestructura y no confundirlos con pruebas superadas.

## Plazas y matrícula desde Horario semanal

La prueba de integración con PostgreSQL 16 comprueba una franja antes de su vigencia, con plaza libre, completa y después del fin exclusivo de matrícula y de franja. Verifica el rechazo a un profesor sin permiso, a un usuario de otra academia y la ausencia de resultados al buscar el identificador de otra academia desde la propia.

El recorrido de Edge abre el detalle desde Listado, comprueba el estado vacío, cancela un alta y vuelve al mismo detalle. Reabre el formulario y verifica los valores preseleccionados, guarda y comprueba la lista de alumnos y la reducción de plazas libres. Comprueba el ancho del diálogo y del formulario a 390, 768, 1024 y 1440 px. La regresión Release con PostgreSQL temporal y Edge pasó 64 pruebas sin omisiones. El recorrido volvió a pasar en Edge tras añadir la comprobación de que se conserva el filtro de grupo. La revisión manual con lector de pantalla, zoom y contraste sigue pendiente.

## Adopción de Cobros

El recorrido de navegador cubre la emisión con validación del vencimiento, el ajuste, el cobro completo con validación de método, el justificante, la anulación y su conciliación con Caja y Control anual. Comprueba búsqueda parcial y tolerante a tildes en Caja, retorno al periodo desde Control anual y desde el justificante, y ancho del diálogo de cobro a 390, 768, 1024 y 1440 px. La impresión se comprueba mediante la llamada del navegador y los estilos de impresión.

Release compiló sin errores ni avisos. La ejecución completa con PostgreSQL 16 temporal y Edge superó 63 de 64 pruebas. El recorrido general completó Cobros y agotó la espera en el acceso posterior a una academia. La repetición de ese recorrido en Edge pasó de principio a fin con la misma compilación.

Queda pendiente la comprobación manual con lector de pantalla, zoom e impresión física. Los filtros de fechas y de estado de Control anual se conservan en los retornos verificados. Las búsquedas de texto se reinician al navegar entre páginas.

## Adopción de Asistencia

El recorrido de Edge cubre la búsqueda parcial con tildes equivalentes, el estado sin coincidencias, el marcado masivo con teclado cuando hay filas ocultas, los cambios pendientes, el guardado y la corrección por el profesor. Comprueba el regreso al mes de Sesiones y el retorno desde una sesión al historial filtrado del alumno. Se verifica el ancho de Pasar lista a 390, 768, 1024 y 1440 px. La regresión de integración verifica el bloqueo antes de que comience la clase, la autorización por recurso, el aislamiento, los reintentos, la concurrencia y la trazabilidad.

La compilación Release terminó sin errores ni avisos. Pasaron 64 pruebas con PostgreSQL 16 temporal y Edge, incluidas 42 de integración y cinco de navegador.

Quedan para la revisión manual el lector de pantalla y el zoom. El listado de sesiones y el historial conservan el periodo en los recorridos de vuelta. Las búsquedas de texto y la página del listado se reinician al navegar entre pantallas.

## Catálogos en el Design System

El recorrido de Edge cubre las pestañas de asignaturas y servicios, alta en diálogo, validación de nombre, vuelta desde Tarifas, importe vigente, búsqueda tolerante a tildes y desactivación desde el diálogo de edición. Comprueba el acceso de solo lectura al historial de tarifas del servicio desactivado. La regresión de integración cubre el aislamiento, el rechazo de una versión obsoleta y la conservación de asociaciones tras desactivar entradas.

Release compiló sin errores ni avisos. Pasaron 64 pruebas con PostgreSQL 16 temporal y Edge, incluidas 42 de integración y cinco de navegador.

Quedan para la revisión manual los niveles con varias categorías, la paginación con catálogos grandes, el lector de pantalla y el zoom.

## Agenda de clases, Día y Listado

El recorrido de navegador consulta una clase guardada en la fecha elegida, abre Pasar lista y vuelve al mismo día. Comprueba el acceso a Listado, su búsqueda y el ancho de Día a 390, 768, 1024 y 1440 px. La generación y la actualización manual siguen cubiertas. Las capturas se pueden exportar con `ACADEMY_AGENDA_SCREENSHOTS`, apuntando a una carpeta existente fuera del repositorio.

Release compiló sin errores ni avisos. La regresión completa pasó 64 pruebas con PostgreSQL 16 temporal y Edge, incluidas 42 de integración y cinco de navegador. Tras compactar los indicadores en móvil, se volvieron a comprobar los cuatro tamaños y a capturar Día y Listado.

Los filtros estructurados forman parte de la vuelta desde Pasar lista. El texto de búsqueda y la página de la tabla se reinician al navegar. Quedan pendientes la revisión manual con lector de pantalla y zoom.

## Agenda de clases, Semana, Mes y Festivos

El recorrido de navegador registra un festivo en diálogo, consulta su marca en el mes, abre Día desde la celda, anula el festivo y comprueba su historial. Con sesiones guardadas abre el detalle desde la cuadrícula semanal y regresa a la misma semana después de consultar la asistencia. Las capturas incluyen Semana en escritorio, Mes en escritorio y móvil y el historial de festivos en móvil.

La prueba de integración prepara una semana entre dos meses. Comprueba que estén ambas sesiones, que la reconciliación de un cierre conserve la identidad de la sesión y la deje cancelada y no facturable, y que la anulación mantenga el cierre en el historial y permita recuperar la clase futura al reconciliar. La consulta de cierres rechaza al propietario de otra academia. Se mantienen los bloqueos existentes por recuperaciones y liquidaciones aprobadas.

Release compiló sin errores ni avisos. Pasaron 65 pruebas con PostgreSQL 16 temporal y Edge, incluidas 43 de integración y cinco de navegador. La ejecución final amplió el límite de conexiones de la instancia temporal tras detectar que el recorrido general agotaba el límite anterior.

Quedan pendientes el zoom y el lector de pantalla en revisión manual.

## Agenda de clases, automatización e incidencias

Las pruebas específicas con PostgreSQL 16 comprueban que un alta múltiple con conflictos se revierte junto con la tarea pendiente, que los cambios se agrupan por academia y mes y que las solicitudes concurrentes no se pierden. Cubren la autorización, el horizonte, el tratamiento de periodos reabiertos y el bloqueo de la actualización automática cuando afecta a cuotas emitidas. El recorrido con Hangfire simula cambios mientras el proceso está detenido y verifica que el reinicio recupera sesiones, borradores y gastos pendientes y vacía la cola.

La compilación Release terminó sin errores ni avisos. EF Core confirmó que el modelo de negocio coincide con la última migración. Pasaron las 68 pruebas de regresión, incluidas 46 de integración y cinco de navegador, con una instancia temporal de PostgreSQL 16 y Edge local. La aceptación con Docker y la revisión manual con lector de pantalla siguen pendientes.

## Agenda de clases, gestión y cancelación puntual

Las pruebas específicas verifican el guardado con motivo, los reintentos concurrentes, la autorización, los bloqueos por cuotas emitidas, liquidaciones aprobadas y periodos cerrados, y el recálculo de borradores. También comprueban que una cancelación puntual sobreviva a la reconciliación, que se anulen las reservas de la clase cancelada, que se invaliden sus avisos anticipados y que se conserve el histórico si la clase o una recuperación ya ha comenzado.

En Edge se verifica la revisión de consecuencias, la vuelta al detalle, el motivo obligatorio, la confirmación, la conservación de la fecha y la consulta del motivo guardado. Se comprueba el ancho del diálogo a 390, 768, 1024 y 1440 px.

Pasaron primero las cinco pruebas específicas y después las 73 de regresión, incluidas 51 de integración y cinco de navegador, en PostgreSQL 16 temporal y Edge. Release terminó sin errores y EF Core confirmó que el modelo coincide con la última migración. El compilador notificó cuatro avisos NuGet de auditoría de las dependencias Identity 10.0.15. Docker y la comprobación manual con lector de pantalla siguen pendientes.

## Revisión final de Agenda

Se ejecutaron tres reproducciones temporales de integración en PostgreSQL 16. Las pruebas comprobaron el comportamiento actual y se retiraron de la suite para evitar fijar como esperado el defecto de matrícula.

- **Cuota emitida.** Se emitió una cuota, se aplicó un ajuste negativo por el importe de la clase y se intentó cancelar. La operación siguió bloqueada porque la línea original permanece emitida y el ajuste carece de vínculo con la sesión.
- **Matrícula de última hora.** Con una clase ya materializada, se registró la matrícula antes del inicio y se simuló el paso de la hora de inicio antes de ejecutar el procesador que invoca Hangfire. La tarea desapareció, el alumno quedó fuera de Pasar lista y la reconciliación manual ordinaria tampoco lo añadió.
- **Recuperación histórica.** Se reabrió un mes anterior con obligaciones pendientes y se invocó la recuperación automática. Se repitió la llamada desde el mes que guardaría el job como nuevo punto de avance. Se conservó la incidencia. Generar sesiones manualmente retiró el aviso y dejó pendiente el borrador, que se obtuvo en el paso de facturación por separado. La prueba simula el punto de avance en la llamada al almacén; no modifica ni ejecuta los jobs de Hangfire.

Las tres reproducciones pasaron en Release. La configuración de Hangfire y su aceptación en Compose se registran en [Despliegue](09-deployment.md#automatización-de-agenda-con-hangfire).

## Seguimiento de Agenda y parche de dependencias

El parche a 10.0.16 deja la auditoría NuGet sin paquetes vulnerables en los orígenes configurados. El recorrido de Edge de cambio de academia y control de acceso pasó con login, MFA, revocación y recuperación administrativa. El runtime corregido está disponible en Windows. La comprobación de la imagen de producción se conserva en las tareas de aceptación de Compose.

Las pruebas específicas de la corrección verifican el alta, cambio y finalización de matrículas sobre sesiones ya materializadas. Simulan la llegada de Hangfire después de comenzar la clase y comprueban que se conserva al alumno actualizado a tiempo o la incidencia si llegó tarde. Al verificar que la lista se ha corregido, el aviso se retira. El escenario histórico verifica que la incidencia sobrevive al nuevo punto de avance, que generar sesiones deja visible la revisión económica y que validar las obligaciones resueltas permite retirar ese aviso.

Release compiló sin errores ni avisos y EF Core confirmó que el modelo coincide con la última migración. La herramienta instalada de EF Core informó que su versión 10.0.15 es inferior a la versión de las bibliotecas 10.0.16.

La primera regresión detectó dos supuestos desactualizados en las pruebas. Aislamiento esperaba que la reconciliación manual actualizara una lista que ya se había actualizado al guardar la matrícula. El reinicio con Hangfire agotó su espera después de un conflicto de serialización y antes del reintento programado. Se adaptó la primera comprobación para exigir que la reconciliación no tenga trabajo adicional y se amplió la espera de la segunda a dos minutos, conservando las comprobaciones del resultado. Ambas pruebas pasaron por separado después del ajuste.

La regresión final pasó las 76 pruebas, incluidas 54 de integración y cinco de extremo a extremo, con PostgreSQL 16 temporal y Edge.

## Cancelaciones con cuotas emitidas, compensaciones y restauración

Las comprobaciones de PostgreSQL cubren el ajuste de deuda de una cuota emitida, la compensación de cuotas pagadas, el devengo de cancelación y la conservación de Caja y del justificante original. Verifican varias aplicaciones íntegras a la misma cuota, competencia por saldo insuficiente, repetición idempotente, autorización, anulación auditada y restauración. Se comprueba que las reservas liberadas conservan su historial y que solo las revisiones económicas bloquean el cierre del periodo de cancelación o de la cuota original. Una obligación pendiente reconocida queda registrada en la instantánea del cierre.

Release compiló sin errores ni avisos y EF Core confirmó que el modelo coincide con la última migración. Pasaron las ocho pruebas específicas de cancelaciones y las diez pruebas de cancelaciones y cierre de la última comprobación acotada. Los recorridos de Edge de la regresión cubren la navegación habitual de Agenda, Cobros y Alumnos. La comprobación manual con lector de pantalla y la aceptación en Compose siguen pendientes.

La regresión completa pasó las 79 pruebas, incluidas 57 de integración y cinco de extremo a extremo, con PostgreSQL 16 temporal y Edge.

## Devoluciones externas y revisión del flujo de Agenda

Las pruebas específicas verifican el importe derivado de la compensación, el acceso exclusivo del propietario, el rechazo a un propietario ajeno y a un docente, la fecha efectiva, los reintentos, la competencia con una aplicación a cuota y la conservación del cobro. Comprueban la salida en Caja y el flujo neto, el devengo original, el bloqueo de la reversión en periodo cerrado y la restauración después de corregir un registro erróneo.

La revisión recorre cancelación de clase, ajuste de cuota emitida, compensación reconocida, aplicación o devolución exclusiva, reversión auditada, impacto en cierre y restauración. En el recorrido ordinario, una devolución real vigente bloquea la restauración y remite a revisión económica. No hay un procedimiento aprobado para volver a cobrar una devolución real tras decidir que la clase debe restaurarse. Queda fuera del recorrido de aceptación ordinaria y debe resolverse antes de aplicar ese caso con datos reales.

La validación local usa PostgreSQL 16 temporal. La aceptación del flujo en Compose y la restauración real de una copia siguen pendientes. Al comprobar Docker Desktop, el motor Linux no estaba accesible en el entorno de verificación.

Release compiló sin errores ni avisos. EF Core confirmó la sincronización de la migración. Pasaron las 80 pruebas de regresión, incluidas 58 de integración y cinco de extremo a extremo con Edge, y la repetición específica de concurrencia entre aplicación y devolución.

## Profesores en el Design System

En Edge se comprueba el alta a 390, 768 y 1440 px, la validación junto al campo y la conservación de la cuenta vinculada. A 390 px se comprueban la apertura y validación del diálogo de tarifa, el regreso del foco al botón y el retorno desde una ficha abierta en la segunda página de una búsqueda tolerante a tildes. El listado y el diálogo conservan el ancho del documento.

Release compiló sin errores ni avisos. Pasaron 79 pruebas en la regresión general y se repitió con éxito el recorrido actualizado de Profesores en una compilación aislada, con Edge y PostgreSQL 16 temporal. La revisión manual con lector de pantalla sigue pendiente.
