# Entrega 12.6 — Matrículas por grupo y disponibilidad anticipada

Base exacta: AcademyManagement-Source(20270101-160743).zip. Alcance B. No hay migraciones ni cambios en cálculos económicos, permisos, políticas de recuperación, cuentas de acceso o reglas de matrícula.

## Validación manual (academia de demostración)

1. Abrir Matrículas desde el menú. Por defecto «Por grupo». Ver nombre, servicio, niveles asociados, alumnos distintos vigentes y ocupación por franja. Un alumno con dos franjas cuenta una sola vez en Alumnos y una en cada franja. Comparar una franja con Horario semanal en la misma fecha; no comparar con ocupación de una sesión puntual que puede incluir recuperaciones. Un grupo activo vacío permite matricular.
2. Cambiar fecha, servicio, nivel del grupo y estado. Probar sin coincidencias, nivel no asociado, grupo con varios niveles (sin duplicarse), matrículas programadas y finalizadas, paginación y búsqueda tolerante a tildes. Las cifras de ocupación vigente corresponden a la fecha de referencia y no cambian por el filtro de estado; el recuento de matrículas según filtro y el detalle sí.
3. Abrir Ver matrículas de un grupo. Revisar únicamente sus matrículas; alta con grupo preseleccionado. Cancelar y volver con grupo/fecha/filtros intactos. Probar edición o tarifa personalizada y retornar; volver a grupos conserva búsqueda y página. Cambiar a Por alumno y buscar un alumno con matrículas en varios grupos. Desde la ficha del alumno se conserva su listado individual.
4. Nueva matrícula: elegir un alumno nuevo para el grupo, periodo válido y un grupo con una franja llena y otra libre. La completa muestra motivo, fecha de conflicto y no admite selección; la libre indica plazas habituales mínimas y se puede seleccionar. Confirmar solo la libre y revisar la ocupación. En otra prueba, una matrícula futura llena una franja la semana siguiente: vigencia corta sin esa clase disponible; ampliarla hasta incluirla, comprobar bloqueo y aviso de desmarcado. Acortar de nuevo y comprobar que la plaza vuelve a aparecer.
5. Probar franja con fecha de vigencia insuficiente, solapamiento del alumno con otro grupo y una sesión futura cuyo aforo se cubre por recuperaciones reservadas. Deben bloquearse con una razón visible, incluso sin pasar el ratón. Cambiar alumno/fechas y comprobar que solo se aplican los resultados de la última consulta. Sin fecha válida no se ofrece selección hasta comprobarla. Probar reintentar si la consulta falla.
6. Simular dos propietarios en el último hueco: ambos pueden ver disponibilidad inicialmente pero solo una matrícula debe confirmarse; el segundo recibe el error de servidor y vuelve a comprobar las plazas. El resumen no reserva plaza. La modificación/cierre de matrículas existentes sigue el procedimiento anterior.
7. Probar con teclado, lectores de pantalla y Edge/Firefox a 390/768/1024/1440 px, zoom, listas largas y varias franjas por grupo. Revisar que el motivo no depende del color o tooltip y que las tablas no desbordan la página.

## Validación técnica

- `dotnet build AcademyManagement.sln -c Release`
- `dotnet test tests/Academy.IntegrationTests -c Release --no-build --filter "FullyQualifiedName~EnrollmentAgendaTests|FullyQualifiedName~RecoveryEdgeTests|FullyQualifiedName~SchedulePlannerTests|FullyQualifiedName~TenantTests"`
- `dotnet test tests/Academy.EndToEndTests -c Release --no-build --filter FullyQualifiedName~OwnerChangesAcademyAndRevocationIsEnforcedInOpenPage`
- Regresión completa antes de consolidar versión estable.

Se añaden pruebas de aforo habitual futuro, franja libre, techo exclusivo, cancelación que libera plaza, proyección de grupos, acceso entre academias y aforo puntual cubierto por recuperaciones. El recorrido de navegador incluye detalle por grupo, alta contextual, opción llena deshabilitada, alternativa libre, cancelación, retorno con filtros y vista por alumno.

Integración verificada con la solución completa en Release, con 0 errores y 0 advertencias, y 32 pruebas específicas superadas en PostgreSQL 16 aislado. Se conservaron los datos de demostración. El recorrido de navegador y la regresión completa quedan para la validación conjunta.
