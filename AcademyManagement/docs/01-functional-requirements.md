# Requisitos funcionales

Cada módulo incluye búsquedas, filtros, validación en servidor, estados vacío/cargando/error, y controles de permiso. No borrar registros históricos vinculados.

| ID | Módulo | Requisito y aceptación |
|---|---|---|
| RF-01 | Identidad | Login/logout, alta/invitación administrativa, recuperación segura de cuenta, roles por academia; un usuario puede pertenecer a varias y seleccionar una autorizada. |
| RF-02 | Academia | Crear, configurar y suspender organizaciones; calendario, moneda, zona horaria, datos de contacto y días de cobro. |
| RF-03 | Alumnos | Alta/edición/baja, búsqueda por nombre/curso/estado, tutores y contacto, historial académico, grupos, pagos y asistencia según permiso. |
| RF-04 | Profesores | Ficha, cuenta opcional, horarios, grupos, tarifa con vigencia, estado y liquidaciones. |
| RF-05 | Catálogos | Servicios, asignaturas, niveles escolares y de idioma, años académicos, aulas y tarifas configurables. |
| RF-06 | Grupos | Múltiples asignaturas/niveles, servicio, horarios y profesores por franja, capacidad; filtros y ocupación. |
| RF-07 | Matrículas | Elegir alumno, grupos, días y horas fijos, vigencia y tarifa personalizada opcional; validar conflictos y capacidad; vista previa de primer cargo. |
| RF-08 | Calendario | Semana/día, filtros por alumno/profesor/aula/grupo, festivos y cierres, generación de sesiones, cancelación, traslado y sustitución. |
| RF-09 | Cuotas | Generación mensual idempotente, borradores revisables, emisión conjunta, detalle por sesión, ajustes manuales con motivo y alta a mitad de mes. |
| RF-10 | Pagos | Registro manual de efectivo/Bizum/transferencia, pagos parciales, aplicación a cuotas, correcciones auditadas, justificante interno, vista de deuda mensual/anual y caja por método. |
| RF-11 | Asistencia | Mi jornada, alumnos esperados y recuperaciones, marcar todos presentes y modificar excepciones, estados sin registrar/presente/ausente/justificada, historial. |
| RF-12 | Recuperación | Conceder derecho por ausencia, buscar sesión compatible, reservar plaza, cancelar/reprogramar y completar al asistir; sin nuevo cargo. |
| RF-13 | Liquidaciones | Calcular minutos programados remunerables por profesor, tarifa histórica, revisión/aprobación/ajustes, pago independiente. |
| RF-14 | Gastos | Categorías, gastos recurrentes/puntuales, fecha de devengo y pago, adjunto opcional posterior; evitar duplicar coste docente. |
| RF-15 | Estadísticas | Cuotas previstas, cobros, deudas, costes, margen directo por grupo/servicio, resultado operativo, flujo de caja, ocupación, asistencia, altas/bajas y recuperaciones. |
| RF-16 | Cierre | Cierre mensual con restricciones a modificaciones ordinarias y correcciones excepcionales auditadas. |
| RF-17 | Auditoría | Registrar actor, academia, acción, recurso, fecha, motivo y cambios necesarios en operaciones sensibles; acceso limitado. |
| RF-18 | Importación/exportación | Importar alumnos desde Excel con vista previa y errores por fila; exportar listados autorizados. No inventar cuotas históricas al importar. |
| RF-19 | Operación | Copias externas, recuperación, health checks, tareas programadas y procedimientos documentados. |

## Flujos
- Configuración inicial: academia → calendario/curso → servicios/tarifas → profesores → grupos/aulas → horarios → alumnos/matrículas.
- Alta: datos → selección de grupos y franjas → disponibilidad/conflictos → vista previa → confirmación transaccional → cargo del periodo → pago opcional.
- Inicio de mes: generar sesiones → generar borradores → revisar anomalías → emitir → cobrar. Alta posterior añade únicamente sesiones restantes, con ajuste si cuota ya emitida.
- Cobro: buscar alumno → seleccionar deuda/periodo → importe y método → confirmar → saldo actualizado → justificante opcional. Corrección mediante reversión/ajuste auditado.
- Profesor: mi jornada → sesión → pasar lista → conceder/reservar recuperación si procede. No confirmar horas diariamente.
- Recuperación: ausencia o aviso previo → derecho autorizado → sesión compatible con hueco → reserva → asistencia → completar o revisión/reprogramación.
- Baja/cambio: fecha efectiva → actualizar agenda futura → conservar historia → ajuste del mes decidido manualmente.
- Cierre: revisar deudas, liquidaciones, gastos y anomalías → cerrar periodo → permitir cobro posterior de deuda sin reescribir devengo histórico (propuesta técnica).
