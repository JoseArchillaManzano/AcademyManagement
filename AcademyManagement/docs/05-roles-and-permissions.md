# Roles y permisos

| Acción | Owner | Teacher | Reception (previsto) |
|---|---|---|---|
| Alumnos leer | Todos de academia | Propios | Todos |
| Alumnos/tutores crear/editar/baja | Sí | No | Sí |
| Matrículas gestionar | Sí | No | Sí |
| Profesores, servicios, precios gestionar | Sí | No | No |
| Grupos/aulas gestionar | Sí | No | No |
| Calendario consultar | Todos | Propio + huecos compatibles | Todos |
| Horarios habituales editar | Sí | No | Opcional |
| Asistencia registrar | Sí | Sesiones asignadas | Opcional |
| Recuperaciones conceder/reservar | Sí | Propios, plaza libre | Sí |
| Cobros consultar/registrar | Sí | No | Sí |
| Corregir pagos o ajustar cuota | Sí | No | No |
| Remuneraciones consultar | Todas | Propia si habilitada | No |
| Liquidar/pagar profesores | Sí | No | No |
| Gastos, beneficios y caja global | Sí | No | No |
| Configuración, usuarios, cierre | Sí | No | No |
| Exportaciones | Según datos autorizados | Solo datos propios autorizados si se habilita | Solo alcance autorizado |

Identidad independiente de ficha de profesor. Usuario puede tener varias membresías/roles, unión de permisos dentro de academia activa. Teacher debe estar asociado a Teacher.Id y a sesión/estudiante accesible (incluidas recuperaciones asignadas). No mostrar datos económicos ni contactos personales innecesarios al profesor. Al buscar recuperación en otro grupo, disponibilidad agregada, sin revelar listado ajeno; verificar que estudiante original es propio. Reception no se activa para piloto salvo necesidad. PlatformAdmin separado: alta/suspensión de academias y salud operativa, sin acceso ordinario a datos de clientes. Acceso de soporte excepcional explícito, limitado, auditado.

## Nombres orientativos de permisos
`students.read`, `students.manage`, `teachers.read`, `teachers.manage`, `catalog.manage`, `groups.manage`, `schedules.read`, `schedules.manage`, `enrollments.manage`, `attendance.manage`, `recoveries.manage`, `payments.read`, `payments.manage`, `payments.correct`, `charges.adjust`, `settlements.read`, `settlements.manage`, `finance.read`, `finance.manage`, `periods.close`, `users.manage`, `academy.manage`, `audit.read`, `platform.academies.manage`.

Implementar policies/handlers y autorización por recurso. Ocultar menús no sustituye autorización. Denegar por defecto; no aceptar roles desde formulario. Acciones de profesor limitadas por recurso incluso con permiso. Comprobar membresía activa en operaciones sensibles y gestionar revocación durante circuito. Owner con MFA antes de producción. Auditar cambios de permisos. Recepción y permisos configurables son diseño base, no necesidad confirmada del piloto.
