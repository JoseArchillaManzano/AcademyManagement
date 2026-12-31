# Entrega 12.3 — Recuperaciones, historial de nivel y administración

Base exacta: `AcademyManagement-Source(20261230-230551).zip`. 12.2 validada por el propietario. Cambios de presentación, navegación y consultas de lectura con permisos existentes. No añade migraciones, nuevos roles, operaciones de seguridad ni cambios de reglas.

## Recorridos de aceptación en academy_demo

### Recuperaciones

- Abrir Recuperaciones. El buscador y el filtro «Estado de la recuperación» tienen márgenes y alineación comunes. «Recuperaciones por reservar» cuenta las disponibles; el resto de indicadores conserva sus estados. Cambiar filtro, buscar por alumno/grupo y limpiar búsqueda.
- Buscar sesiones de una recuperación disponible: comprobar listado paginado con fecha, grupo, profesor y plazas, en orden cronológico; el buscador local restringe por fecha/grupo/profesor y no altera la reserva. Abrir «¿Qué sesiones aparecen y por qué?». El algoritmo exige servicio educativo idéntico, misma duración, grupo activo, sesión futura programada distinta de la original, sin cierre vigente, nivel compatible cuando el grupo lo exige, ausencia de participación activa y conflictos con matrícula/otras reservas y plaza libre. No exige mismo profesor. Solo busca sesiones ya generadas, sin un horizonte adicional en la consulta. La autorización se aplica al derecho original según el ámbito del usuario.
- Elegir una sesión, cambiar la elección y verificar resumen y botón Confirmar. Volver sin guardar. Reabrir y reservar, consultar historial, reprogramar o cancelar. Si la plaza deja de estar disponible, debe rechazarse al confirmar; una reserva anterior se conserva si el cambio no resulta válido. Si no existen opciones, debe decirlo sin selección ni confirmación.
- Probar como propietario y profesor autorizado, y a 390/768/1440 px. No cambiar las reglas de concesión ni las reservas existentes al consultar.

### Historial de nivel

- Alumnos → ficha → Historial de nivel. La tabla y «Registrar nivel» están en una sola vista; no hay formulario permanente ni creación global de catálogos. Abrir registro: solo cursos activos aún no asignados, nivel activo. Cancelar y comprobar que no cambia nada.
- Pulsar «Corregir nivel» en una fila: diálogo con alumno, curso fijo y nivel anterior; «Guardar nivel» no habilitado hasta elegir nivel distinto. Guardar y comprobar que solo cambia ese curso. Si otro usuario cambia el registro antes de guardar, se rechaza por versión previa y se vuelve a consultar.
- «Gestionar cursos y niveles de la academia» abre Configuración → Organización académica. Crear curso con fechas válidas y nivel (probar campos vacíos y fin no posterior al inicio). Se conserva la fecha de fin exclusiva. El catálogo es global de la academia; no promueve ni asigna automáticamente a alumnos. Existe enlace a Catálogos para editar o desactivar niveles. «Volver al historial de nivel» devuelve al mismo alumno. Registrar nivel del nuevo curso y comprobar los anteriores.

### Configuración y usuarios

- Inicio contiene únicamente el dashboard (o jornada docente). Configuración y Usuarios tienen rutas independientes y accesos del menú. Configuración separa los datos de academia, organización académica, recuperaciones, permisos económicos y mantenimiento. Guardar nombre y volver a inicio; no cambia ninguna otra academia. Los enlaces previos con fragmentos se redirigen cuando se abre la página desde una sesión de propietario.
- Política de recuperaciones: comparar las tres opciones por ausencia justificada/no justificada, ejemplos, descartar cambios, guardar y volver. Manual: ambas requieren autorización; automática solo justificadas: justificadas generan derecho y no justificadas necesitan autorización; automática ambas: las dos generan derecho según condiciones vigentes. No recalcula derechos existentes.
- Consulta de pagos por profesores: comprobar explicaciones de activado/desactivado. Guardar y comprobar como profesor acceso (o no) a sus propias liquidaciones aprobadas y pagos. No concede acceso a borradores, importes ajenos ni edición/aprobación/pago. Volver a configuración.
- Usuarios: buscar nombre/correo de inicio de sesión, filtrar estado de acceso; distinguir ficha activa/inactiva de cuenta sin vincular/pendiente de activación/activa/desactivada. Un profesor sin cuenta: Dar acceso abre su ficha en edición; guardar correo por el flujo existente, volver a Usuarios y comprobar estado. Abrir ficha vinculada y volver. Los pasos de activación y códigos privados no cambian.
- Las cuentas docentes asignadas sin ficha aparecen en sección independiente; usar el mismo correo desde una ficha para vincular. La asignación directa ya existente queda en una opción secundaria; no se añade revocación, reinicio de contraseña, edición de roles ni cambio de cuenta vinculada. Nuevo profesor dirige al flujo existente.
- Acceso directo como profesor sin permisos a /settings, /settings/academic y /users: denegado sin exponer catálogo ni cuentas. Una cuenta de otra academia no aparece por pertenecer a otra academia; una cuenta compartida solo se muestra si está vinculada o tiene asignación docente en la academia consultada. Comprobar desafiliación o revocación con los recorridos existentes.

## Validación técnica

1. `dotnet build AcademyManagement.sln -c Release`
2. `dotnet test tests/Academy.IntegrationTests -c Release --no-build --filter "FullyQualifiedName~TenantTests|FullyQualifiedName~RecoveryEdgeTests|FullyQualifiedName~TeacherActivityTests|FullyQualifiedName~TeacherSettlementTests"`
3. `dotnet test tests/Academy.EndToEndTests -c Release --no-build --filter FullyQualifiedName~OwnerChangesAcademyAndRevocationIsEnforcedInOpenPage`. Incluye rutas independientes, rechazo directo docente, registro/corrección en diálogo, búsqueda/reserva de sesiones y revocación en página abierta. Repetir con `ACADEMY_BROWSER_CHANNEL` en `msedge` y `firefox`. Probar teclado, filtros y anchuras indicadas.
4. Conservar los datos de demostración y la base existente. La validación de integración de la entrega 12.3 se limita a estas pruebas específicas.

La aceptación visual manual sigue pendiente. Las proyecciones nuevas de catálogo y cuentas sin ficha son de solo lectura y aplican control de acceso en el servidor. La revisión económica retrospectiva del bloque 12.4 queda pendiente de acuerdo.

### Resultados de integración de la entrega 12.3

- Compilación Release de la solución completa con 0 errores y 0 advertencias.
- PostgreSQL 16 aislado: 22 pruebas de integración superadas.
- Edge: recorrido específico superado tras asociar explícitamente la etiqueta «Nivel» con su selector.
- Firefox: el primer intento se bloqueó al cambiar el tamaño de la ventana al volver a la ficha del alumno. Se sincronizó esa comprobación con la navegación. El segundo intento agotó el límite de ocho minutos del ejecutor y la validación en Firefox sigue pendiente.
- Datos de demostración conservados. Validación limitada a las pruebas específicas acordadas.
