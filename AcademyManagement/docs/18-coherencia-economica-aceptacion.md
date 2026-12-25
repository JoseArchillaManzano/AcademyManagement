# Aceptación de la entrega 09 — coherencia económica

Alcance: pulido transversal de pantallas económicas previamente recorridas. Nivel C por el cambio de validación del cierre; pruebas específicas y regresión completa antes de considerar validada la entrega. No hay migraciones ni cambios a cálculos, permisos, automatización, saldos ni fotografías históricas.

Usar únicamente una copia de la academia sintética. Las cifras de ejemplo de octubre y noviembre corresponden al recorrido del 24/12/2026 y pueden haber cambiado debido a acciones de prueba posteriores. No reabrir un mes real para probar.

| Caso | Acciones | Resultado esperado |
|---|---|---|
| A1 | Cierre mensual: abrir un mes finalizado sin bloqueos; abrir confirmación y cancelar. Volver a abrir y confirmar con observaciones vacías. | Cancelar no cambia el estado; el cierre guarda autor, instante, nueva fotografía y texto de auditoría «Cierre mensual (sin observaciones)». |
| A2 | Reabrir ese mes: intentar confirmar con el motivo vacío o espacios; completar un motivo y confirmar. Cerrar de nuevo con observaciones si se desea. | Se exige motivo en español solo en reapertura. El historial conserva ambos cierres y su reapertura. El nuevo cierre registra las observaciones si existen. |
| A3 | Consultar diciembre de 2026 antes del 1 de enero de 2027, y otro mes con incidencias. | Cierre deshabilitado. Los bloqueos siguen impidiendo cerrar aunque las observaciones sean opcionales. |
| A4 | Consultar octubre ya cerrado, después de registrar un pago de 95 € con fecha efectiva de diciembre, si conserva el escenario. | Gasto devengado de octubre intacto; saldo vivo de gastos 317 €, fotografía previa 412 €; salida de caja en diciembre. No repetir el pago si ya existe. |
| A5 | Pagos a profesores: abrir un borrador de 216 €. Añadir ajuste económico: probar +25 € y luego -20 €, sin guardar. | Vista previa muestra 241 € y 196 € respectivamente. Horas y tarifas intactas; no registra pago. Cancelar conserva 216 €. |
| A6 | Probar ajuste cero, más de dos decimales, importe resultante negativo y motivo vacío. Opcionalmente guardar un ajuste válido en un borrador sintético. | No permite confirmar ajuste inválido. El ajuste válido conserva importe, motivo, usuario e historial; la aprobación y el pago siguen siendo operaciones separadas. |
| A7 | Cuotas, Pagos a profesores y Control anual: elegir mes y año, consultar, navegar hacia delante/atrás y volver a este mes donde exista la acción. Comparar con Gastos, Estadísticas y Cierre mensual. | Mismo patrón mes/año, periodo correcto, enlaces y retorno coherentes. Control anual conserva filtros. Probar febrero de 2028 y cambio de año. Caja conserva fechas completas. |
| A8 | Listas de cuotas emitidas, preparación y liquidaciones: cambiar entre 10, 20 y 50 filas, combinar filtros, búsqueda y páginas; consultar desglose de sesiones. | Recuento y página correctos, los filtros siguen funcionando y no alteran los totales globales. |
| A9 | Revisar acciones a 1440, 768 y 390 px, teclado y zoom. Abrir confirmaciones de pago, anulaciones, ajustes, emisión, cierre y reapertura sin registrar datos innecesarios. | Acción principal azul, secundarias neutras, acciones de riesgo diferenciadas y cancelar de baja prioridad. Sin cortes ni desbordamiento de página. |

## Validación automatizada

1. Compilar Release con el SDK indicado en global.json.
2. Ejecutar `FinancialPeriodTests`, `TeacherSettlementTests` y el recorrido `AccessFlowTests` (incluye la nueva selección del periodo y los estados de cierre y ajuste).
3. Ejecutar la regresión completa tras pasar los casos específicos y activar también el recorrido Firefox opcional (`ACADEMY_BILLING_FIREFOX=1`) para comprobar el selector.
4. Informar comandos, errores/avisos, número de pruebas superadas y omitidas, y cualquier incidencia de PostgreSQL, navegadores o entorno. No modificar datos de la demo para hacer pasar pruebas automatizadas.

En la preparación del parche solo se verificaron los cambios estáticamente; no se ejecutó .NET ni Playwright. La aceptación visual y los resultados de la regresión están pendientes.

### Verificación local de la integración

La solución compiló en Release con 0 errores y 0 advertencias. Pasaron 13 pruebas específicas de cierres y liquidaciones docentes con PostgreSQL 16 aislado.

La ejecución de regresión abarcó 82 pruebas. Pasaron 81 y falló el recorrido de navegador. Tras corregir la sincronización de navegación, la limpieza de sesiones de prueba generadas por Hangfire y las aserciones del desglose y la paginación, `AccessFlowTests` pasó en la repetición con Edge y el tramo opcional de Firefox habilitado. Un fallo intermitente de foco en el alta de alumnos no se reprodujo al repetir el recorrido y se conservó su aserción. La repetición se limitó al caso fallido. Los datos de demostración se conservaron.
