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
| Resumen del propietario | Solo su academia | No | No |
| Configuración, usuarios, cierre | Sí | No | No |
| Exportaciones | Según datos autorizados | Solo datos propios autorizados si se habilita | Solo alcance autorizado |

Identidad independiente de ficha de profesor. Usuario puede tener varias membresías/roles, unión de permisos dentro de academia activa. Teacher debe estar asociado a Teacher.Id y a sesión/estudiante accesible (incluidas recuperaciones asignadas). No mostrar contactos personales innecesarios al profesor. El propietario puede habilitar por academia la lectura de liquidaciones propias aprobadas, su desglose y estado de pago. La opción empieza desactivada. El propietario decide, ajusta, aprueba, revoca y registra o anula pagos. Al buscar recuperación en otro grupo, disponibilidad agregada, sin revelar listado ajeno; verificar que estudiante original es propio. El propietario y el profesor responsable del origen pueden gestionar sus reservas, registrar avisos previos y resolver derechos tras una falta a la recuperación. Pueden rehabilitarlos o denegarlos definitivamente con motivo. El propietario confirma incidencias de asistencia que afectan a un aviso previo después del inicio. El docente de destino gestiona la asistencia a su sesión. La corrección que afecte a una recuperación ya asistida requiere confirmación del propietario. Reception no se activa para piloto salvo necesidad. PlatformAdmin separado: alta/suspensión de academias y salud operativa, sin acceso ordinario a datos de clientes. Acceso de soporte excepcional explícito, limitado, auditado.

## Nombres orientativos de permisos
`students.read`, `students.manage`, `teachers.read`, `teachers.manage`, `catalog.manage`, `groups.manage`, `schedules.read`, `schedules.manage`, `enrollments.manage`, `attendance.manage`, `recoveries.manage`, `payments.read`, `payments.manage`, `payments.correct`, `charges.adjust`, `settlements.read`, `settlements.manage`, `finance.read`, `finance.manage`, `periods.close`, `users.manage`, `academy.manage`, `audit.read`, `platform.academies.manage`.

Implementar policies/handlers y autorización por recurso. Ocultar menús no sustituye autorización. Denegar por defecto; no aceptar roles desde formulario. Acciones de profesor limitadas por recurso incluso con permiso. Comprobar membresía activa en operaciones sensibles y gestionar revocación durante circuito. Las cuentas con al menos una membresía activa de propietario requieren MFA. El restablecimiento administrativo local valida una membresía activa de propietario de la academia indicada y deja auditoría sin asignar roles ni crear una sesión. [Procedimiento operativo](13-owner-mfa-recovery.md) Auditar cambios de permisos. Recepción y permisos configurables son diseño base, no necesidad confirmada del piloto.

El permiso teaching.read requiere membresía docente activa. En el área docente, el servidor resuelve la ficha activa del usuario en la academia. La agenda filtra por profesor de la sesión materializada. Mis alumnos comprueba la matrícula y su franja docente vigentes en la fecha local. Dos docentes de un mismo grupo ven únicamente sus asignaciones.

Asistencia requiere attendance.manage. El propietario puede consultar y gestionar las sesiones de su academia. El profesor necesita una ficha activa vinculada y solo puede consultar o gestionar sus sesiones asignadas. Su vista de historial filtra por esas sesiones aunque otro profesor imparta clases del mismo grupo.

### Gestión de acceso docente (12.8)

El propietario con `users.manage` asigna y retira cuentas docentes. Nombre de usuario global, independiente del correo de contacto. Retirar acceso desactiva únicamente el rol Teacher de esa academia y, si está vinculado, desvincula la ficha. Conserva la identidad, las demás membresías y el historial de negocio. La siguiente petición/acción revalida la membresía; si no queda ninguna activa, se invalidan los tickets de acceso y no se permiten nuevos inicios de sesión ni activaciones. Una cuenta retirada no se reasigna automáticamente en esa academia. [ADR 010](adr/010-identity-and-tenant-contexts.md)
