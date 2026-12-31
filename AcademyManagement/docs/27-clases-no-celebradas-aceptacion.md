# Entrega 12.4.1 — aceptación de cierres registrados tarde

Usar datos de demostración y una base de pruebas; no alterar la fecha del equipo ni datos reales. Para escenarios históricos, seleccionar una fecha con sesiones ya materializadas cuya hora de inicio haya pasado, dentro del periodo económico abierto y sin liquidación aprobada; si no existen, usar las pruebas de integración con reloj controlado. Conservar evidencia antes/después.

## Recorridos del propietario

1. Desde Agenda → Festivos y cierres, crear un cierre para una fecha anterior o para hoy con al menos una clase ya iniciada. La revisión distingue pasado y futuro. Registrar cierre y abrir impacto: las clases pasadas siguen programadas, las futuras siguen su proceso normal. No hay cancelación económica conjunta de las pasadas.
2. En una clase pasada sin asistencia registrada, abrir «Registrar clase no celebrada». Comprobar grupo, profesor, fecha, importes y detalle económico. No es posible confirmar sin motivo y confirmación explícita. Cancelar el diálogo: nada cambia.
3. Reabrir y confirmar. La clase pasa a «No celebrada», deja de facturarse, queda registrada con su fecha/hora original y su fecha efectiva de corrección, y no automáticamente remunerada. El motivo se conserva. Recalcular/actualizar agenda: se mantiene la cancelación. Decidir posteriormente su remuneración en el cierre. La liquidación en borrador se actualiza sin pago.
4. Si había borrador, comprobar que desaparece el importe correspondiente al no celebrarse. Si había cuota emitida con deuda suficiente, comprobar reducción vinculada, original conservado. Si estaba saldada, comprobar compensación pendiente, justificante intacto y sin devolución. Si hay ajustes genéricos anteriores o saldo parcial incompatible, comprobar revisión económica. No se aplican compensaciones automáticamente.
5. Con asistencia vigente, comprobar que no aparece la acción de confirmar. Consultar asistencia: volver al cierre directamente; no se sugieren presentes. Solo si la marca fue errónea, corregirla a Sin registrar con el procedimiento existente y comprobar historial. Regresar y volver a revisar. Una asistencia real no debe borrarse; desistir. Derechos activos por ausencia o recuperaciones históricas problemáticas bloquean la operación.
6. Si una recuperación estaba reservada con destino a la clase y no llegó a celebrarse, revisar la cantidad y confirmar adicionalmente su liberación. Verificar que la reserva queda cancelada y su derecho disponible; no se crean derechos nuevos. En caso de aviso previo de origen y futura reserva compatible se invalidan ambos. Si se consumió o está pendiente de revisión, no se modifica automáticamente.
7. Si el periodo de origen/registro está cerrado, hay una liquidación aprobada, el cierre está anulado o la clase no pertenece al intervalo, no se puede ejecutar. Probar como profesor y desde otra academia: denegado.
8. En dos sesiones de navegador, modificar asistencia/cuota/recuperación durante la revisión: la confirmación antigua debe rechazarse y pedir recargar. Repetir la confirmación de la misma operación no duplica eventos. Anular después el cierre no restaura la clase histórica ni revierte su efecto económico automáticamente.
9. Probar Edge y Firefox, teclado, 390/768/1440 px, diálogo y retorno a asistencia. Comprobar cancelación futura ordinaria y conjunta, recuperación, cuotas, liquidaciones y cierre mensual sin regresión.

## Validación técnica

Desde la raíz de la solución, con PostgreSQL 16 aislado y configuración de pruebas existente:

- `dotnet build AcademyManagement.sln -c Release`
- `dotnet test tests/Academy.IntegrationTests -c Release --no-build --filter "FullyQualifiedName~SessionCancellationTests|FullyQualifiedName~RecoveryEdgeTests|FullyQualifiedName~TeacherSettlementTests|FullyQualifiedName~FinancialPeriod|FullyQualifiedName~OwnerDashboardTests"`
- `dotnet test AcademyManagement.sln -c Release --no-build` (regresión completa, incluida la prueba de navegador; repetir recorrido manual en los navegadores indicados).

Las pruebas nuevas cubren borrador/emitida sin pagar/emitida cobrada, reintento concurrente, permisos, ámbito, asistencia y revisión obsoleta, periodos cerrados, liquidación aprobada, reserva de destino pendiente/consumida y no restauración histórica. No hay migraciones. La validación de ejecución depende de integrar sobre la instalación .NET; el parche se entrega sin resultados de ejecución fabricados. 12.4.2 queda pendiente.

### Resultado de la integración

- Solución completa compilada en Release con cero errores y advertencias.
- Las 44 pruebas específicas de integración pasaron en PostgreSQL 16 aislado.
- La regresión completa y los recorridos manuales de Edge y Firefox quedan pendientes. Se conservaron los datos de demostración.
