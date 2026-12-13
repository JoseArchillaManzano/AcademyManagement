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
| RF-10 | Pagos | Registro manual de efectivo/Bizum/transferencia, cobro del saldo completo aplicado a una cuota emitida, correcciones auditadas, justificante interno, vista de deuda mensual/anual y caja por método. Cobros parciales y reparto entre cuotas aplazados. |
| RF-11 | Asistencia | Mi jornada, alumnos esperados y recuperaciones, marcar todos presentes y modificar excepciones, estados sin registrar/presente/ausente/justificada, historial. |
| RF-12 | Recuperación | Conceder derecho por ausencia o aviso previo, buscar sesión compatible, reservar, cancelar o reprogramar. Consumir al asistir o resolver la falta mediante rehabilitación o denegación motivada. Corregir las incidencias del origen con historial y revisión del propietario cuando proceda. Sin nuevo cargo. |
| RF-13 | Liquidaciones | Mostrar horas programadas, remunerables, no remunerables y por decidir. Calcular con tarifa histórica por sesión. Admitir borradores y ajustes durante el mes y aprobar solo un mes finalizado. Preservar las características económicas de las sesiones de liquidaciones aprobadas y registrar el pago por separado. |
| RF-14 | Gastos | Gestionar categorías y gastos puntuales o recurrentes. Separar devengo y pago, corregir o anular gastos sin pagos vigentes con motivo e historial, y conservar el vencimiento de las ocurrencias atrasadas cuya versión ya estaba en vigor. |
| RF-15 | Estadísticas | Cuotas previstas, cobros, deudas, costes, margen directo por grupo/servicio, resultado operativo, flujo de caja, ocupación, asistencia, altas/bajas y recuperaciones. |
| RF-16 | Cierre | El propietario cierra meses finalizados tras resolver las incidencias bloqueantes y puede reabrirlos con motivo y auditoría. Cada confirmación del cierre guarda una versión histórica de devengo, caja y saldos junto a la consulta independiente de los saldos vivos. |
| RF-17 | Auditoría | Registrar actor, academia, acción, recurso, fecha, motivo y cambios necesarios en operaciones sensibles; acceso limitado. |
| RF-18 | Importación/exportación | Importar alumnos desde Excel con vista previa y errores por fila; exportar listados autorizados. No inventar cuotas históricas al importar. |
| RF-19 | Operación | Copias externas, recuperación, health checks, tareas programadas y procedimientos documentados. |

## Flujos
- Configuración inicial: academia → calendario/curso → servicios/tarifas → profesores → grupos/aulas → horarios → alumnos/matrículas.
- Alta: datos → selección de grupos y franjas → disponibilidad/conflictos → vista previa → confirmación transaccional → cargo del periodo → pago opcional.
- Inicio de mes: generar sesiones → generar borradores → revisar anomalías → emitir → cobrar. Alta posterior añade únicamente sesiones restantes, con ajuste si cuota ya emitida.
- Cobro: buscar alumno → seleccionar deuda/periodo → importe y método → confirmar → saldo actualizado → justificante opcional. Corrección mediante reversión/ajuste auditado.
- Profesor: mi jornada → sesión → pasar lista → conceder/reservar recuperación si procede. No confirmar horas diariamente.
- Recuperación: ausencia o aviso previo → derecho autorizado → sesión compatible con hueco → reserva → consumo al asistir o revisión de la falta con rehabilitación o denegación definitiva. La plaza original se puede recuperar por la vía ordinaria antes del inicio.
- Baja/cambio: fecha efectiva → actualizar agenda futura → conservar historia → ajuste del mes decidido manualmente.
- Cierre: revisar deudas, liquidaciones, gastos y anomalías → cerrar periodo → permitir cobro posterior de deuda sin reescribir devengo histórico (propuesta técnica).
