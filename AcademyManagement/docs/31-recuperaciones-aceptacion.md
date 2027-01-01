# Entrega 12.7 — Recuperaciones agrupadas, anulación y reserva visual

Base exacta: AcademyManagement-Source(20270101-162714).zip.

Alcance B para interfaz y C para autorización, escritura transaccional, auditoría y nueva migración. La interfaz mantiene los permisos de origen; la anulación es exclusiva del propietario. No hay caducidad automática.

## Integración y migración

Sobre una copia de desarrollo o academia de demostración, preservar cambios locales, hacer copia de seguridad de PostgreSQL, compilar y revisar la migración `20270101163000_RecoveryWithdrawal`. Su Up añade dos columnas opcionales al derecho (fecha UTC y motivo, máximo 500 caracteres) y una restricción: ambos campos nulos para registros anteriores o ambos informados con IsRevoked. No elimina ni rellena datos antiguos. Se mantiene la auditoría existente con actor y fecha. No ejecutar Down tras registrar anulaciones (perdería su identificación y el motivo). No ejecutar la migración en producción sin validación y autorización.

```powershell
dotnet build AcademyManagement.sln -c Release
dotnet run -c Release --no-build --project src/Academy.Web -- migrate
```

La web no modifica automáticamente el esquema al arrancar. No recrear ni sembrar de nuevo la base persistente de demostración.

## Validación manual

1. Abrir Recuperaciones. «Por alumno» aparece seleccionado por defecto. Un alumno con varias faltas figura una vez, con contadores por estado y grupos. Dos alumnos con el mismo nombre no se mezclan. Buscar por alumno/grupo, filtrar por estado, paginar y limpiar; abrir «Gestionar» y comprobar derechos de ese alumno. Volver a alumnos conserva búsqueda y página. «Por sesión» conserva el detalle anterior. Abrir sesión original y regresar: mismo modo, alumno y estado.
2. En un derecho disponible, Buscar sesiones: fila completa pulsable, radio nativo accesible con teclado, resumen de la sesión elegida, ancho completo sin columna vacía; la selección no reserva plaza. Confirmar y comprobar reserva. Cancelarla: vuelve a Disponible. Reprogramar y comprobar el historial y la validación del destino.
3. Como propietario, elegir Anular recuperación disponible. Probar motivo vacío (confirmación deshabilitada), cancelar sin cambios y confirmar con motivo. Estado Anulada, fecha/motivo en Ver anulación e historial, reducción de pendientes. La asistencia, cuota y movimientos de caja no cambian. Intentar conceder de nuevo desde la ficha de asistencia o modificar su justificación: no se restaura.
4. Si existe reserva futura y la sesión de origen ya comenzó, el aviso indica qué reserva se cancelará y libera su plaza al confirmar. Verificar historial, plaza libre y ausencia de nueva reserva para el derecho. En una segunda pestaña, simular una reserva/reprogramación concurrente tras abrir el diálogo: la operación obsoleta no debe cancelar una reserva no revisada.
5. Con un aviso previo cuyo origen sigue futuro no aparece la anulación directa y se informa de revisar el aviso. Una reserva iniciada, una recuperación asistida o pendiente de revisión no admite anulación ordinaria; se mantienen rehabilitación, denegación y revisión existentes.
6. Acceder como profesor autorizado: solo ve los derechos de sus propios orígenes, puede reservar, reprogramar y cancelar según reglas existentes, pero no puede anular definitivamente una recuperación. El histórico de la anulación es consultable por usuarios autorizados a ese derecho.
7. Probar listado agrupado, detalle y reserva en escritorio y móvil; teclado y foco en radio, motivo, confirmación y cierre. Verificar recuentos, selección persistente entre páginas de opciones y error si la última plaza se ocupa mientras se revisa. No usar datos de alumnos reales.

## Validación automatizada

- `dotnet build AcademyManagement.sln -c Release`
- `dotnet test tests/Academy.IntegrationTests -c Release --no-build --filter "FullyQualifiedName~RecoveryEdgeTests|FullyQualifiedName~TeacherActivityTests|FullyQualifiedName~OwnerDashboardTests|FullyQualifiedName~TenantTests"`
- `dotnet test tests/Academy.EndToEndTests -c Release --no-build --filter FullyQualifiedName~OwnerChangesAcademyAndRevocationIsEnforcedInOpenPage`
- Validar migración de base existente y base limpia, comprobar ausencia de cambios de modelo pendientes y ejecutar regresión completa antes de dar por consolidada esta entrega C.

Se añaden pruebas específicas para anular derecho disponible, motivo, autorización, ausencia de efectos económicos, irreversibilidad tras corrección de asistencia, anulación idempotente, reserva futura cancelada atómicamente, carrera reservar/anular, reserva comenzada o asistida, caso pendiente de revisión y reconstrucción del histórico mensual. Se ajusta el recorrido de navegador para agrupación, selección de filas, revisión de anulación sin guardar y permisos de profesor.

## Resultados de integración

- Release: 0 errores y 0 advertencias.
- PostgreSQL 16 aislado: actualización desde el esquema anterior y 27 pruebas específicas superadas. EF confirmó que el modelo coincide con la última migración.
- La base de demostración se conservó intacta. La migración de esa base queda pendiente antes de probar la entrega. Navegador y regresión completa quedan para la validación conjunta.
