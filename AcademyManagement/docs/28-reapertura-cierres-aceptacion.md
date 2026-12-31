# Entrega 12.4.2 — aceptación de reapertura de cierres

Usar la base de demostración o una base aislada. Elegir clases **futuras** dentro de un mes abierto con matrícula y tarifa; no cambiar el reloj del equipo. No usar datos de alumnos reales. Guardar evidencia de los importes antes y después.

## 1. Cuota emitida antes de registrar el cierre

1. Emitir una cuota de un alumno con dos o más clases futuras. Crear un festivo que afecte a una clase, aplicar las cancelaciones económicas y verificar la reducción de deuda (por ejemplo, original 63 €, cancelación −7 €, saldo 56 €).
2. Cobrar el importe reducido (56 €). Ir a Festivos y cierres, anular el cierre y comprobar que el diálogo informa de las clases y no propone deshacer cobros. Confirmar. La cuota permanece saldada de momento.
3. En el cierre anulado, entrar en «Revisar reapertura». Abrir «Revisar restauración» de la clase futura cancelada individualmente. Revisar la deuda a recuperar (7 €), escribir motivo y confirmar que debe impartirse; la cancelación podría ser independiente. Cancelar el diálogo primero para comprobar que nada cambia.
4. Confirmar. La clase vuelve a estar programada si la franja sigue disponible; la cuota vuelve a 63 € con 56 € cobrados y 7 € pendientes. El justificante original mantiene los 56 €. No aparece otro cargo por esa clase. Reintentar no duplica.
5. Con cuota pagada antes de cancelar, revisar compensación pendiente: al restaurar, desaparece la obligación pendiente sin tocar el cobro. Si se aplicó a otra cuota o se devolvió realmente, debe quedar bloqueado. No anular una devolución real para permitir la acción.

## 2. Cuota emitida mientras el festivo estaba vigente

1. Registrar el cierre antes de emitir. Actualizar Agenda y preparar cuotas; emitir una cuota que incluya otras sesiones, pero no la festiva. Opcionalmente cobrarla.
2. Anular el cierre antes de la hora de inicio de la clase. Entrar en su revisión: aparece «Por reprogramar» si aún no se actualizó la agenda. No debe subir el importe por anular.
3. Actualizar Agenda, regresar a «Revisar reapertura» y pulsar «Actualizar revisión». La clase pasa a Programada. En Cuotas con cargos por revisar debe aparecer el alumno; también se indica «Revisar cargos» en Cuotas y cobros.
4. Abrir la revisión de cargos; pulsar Preparar cargos. Comprobar fecha, clase, motivo «Clase reincorporada tras cierre», tarifa/importe y total adicional. Cerrar/volver sin confirmar: el saldo no cambia. Preparar y confirmar: la cuota original y su vencimiento siguen intactos; se añade la línea, aumentando el saldo si estaba pagada. Justificante y Caja conservan el cobro original.
5. Repetir preparación: no se ofrece de nuevo la línea. Si cambió el cálculo o se registró otro cierre con la revisión abierta, la confirmación obsoleta no debe emitir. Si aún no existía cuota emitida, comprobar preparación normal del borrador.
6. La factura complementaria de clases reincorporadas pendientes debe contabilizarse entre las incidencias del cierre económico. Un cierre antiguo sin auditoría de creación, una franja o matrícula cambiada después de emitir o una causa no acreditada no generan un cargo por este flujo; se muestran para comprobar cuando falta una línea.

## 3. Protecciones y navegación

- Otro cierre vigente: no reprogramar/restaurar la clase. Clase pasada, incluida No celebrada de 12.4.1: no restaurar ni inferir celebración. Periodo cerrado, liquidación aprobada o conflicto de agenda: no confirmar restauración hasta resolver. Comprobar profesor y otro tenant sin permisos. Probar reintentos y cambios de revisión en dos pestañas.
- En la tabla de cierres anulados, acceder a reapertura y volver. Desde el cargo abierto por el cierre, volver al impacto; desde Cuotas y cobros, volver a sus cuotas. Comprobar Edge/Firefox, teclado y anchuras habituales. Mantener el recorrido de alta posterior ya existente.
- Si falta tarifa, marcar la línea pendiente; no inventar importe. Si se acerca la hora de inicio, comprobar revalidación servidor. No modificar cuotas, caja, pagos o compensaciones al consultar.

## Verificación técnica

1. `dotnet build AcademyManagement.sln -c Release`
2. `dotnet test tests/Academy.IntegrationTests -c Release --no-build --filter "FullyQualifiedName~SessionCancellationTests|FullyQualifiedName~TenantTests|FullyQualifiedName~FinancialPeriod|FullyQualifiedName~RecoveryEdgeTests|FullyQualifiedName~TeacherSettlementTests"`
3. `dotnet test tests/Academy.EndToEndTests -c Release --no-build --filter FullyQualifiedName~OwnerChangesAcademyAndRevocationIsEnforcedInOpenPage`
4. `dotnet test AcademyManagement.sln -c Release --no-build` en la base de pruebas aislada. Regresión completa por impacto económico. Repetir navegadores según configuración existente.

Se añaden pruebas de restaurar deuda de cuota ya cobrada, otros cierres, reintento, permisos y revisión obsoleta, complementos de cuotas con y sin cobro, cierre mensual, ausencia de evidencia, devolución vigente y clase pasada. Se amplía el recorrido de navegador. Sin migraciones. La validación de rendimiento y la aceptación visual manual quedan pendientes.

### Resultado de la integración

- Solución completa compilada en Release con cero errores y advertencias.
- Las 47 pruebas específicas de integración pasaron en PostgreSQL 16 aislado.
- El recorrido automatizado específico de Edge pasó. La comprobación manual en Edge y Firefox queda pendiente.
- Datos de demostración conservados. La regresión completa queda fuera de esta validación, siguiendo el alcance de la entrega anterior.
