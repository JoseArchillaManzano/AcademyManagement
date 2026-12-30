# Entrega 12.1 — Correcciones de aceptación (bloque 1)

Base: entrega 12 integrada, `AcademyManagement-Source(10).zip`. Alcance B: corregir comportamientos de interfaz y validación de formato, más proyecciones de lectura y navegación. No se cambian reglas sobre liquidaciones, cobros, cuotas, restauración de clases, permisos, datos demo ni migraciones.

## Prueba manual en academy_demo

1. **Selector de periodo.** En Festivos y cierres, seleccionar 2027 una sola vez (sin pulsar Consultar mes todavía): comprobar que sigue mostrando 2027; seleccionar enero, consultar y verificar encabezado. Volver a 2026, diciembre. Repetir en Cuotas, Pagos a profesores, Control anual, Gastos (inicial/final), Estadísticas y Cierre mensual (respetan su límite de fecha). Probar cambio de año/mes con teclado, saltos de diciembre/enero, y periodo futuro permitido.
2. **Remuneración.** En Pagos a profesores, abrir enero 2027 y un profesor por revisar (si no existe, preparar una clase futura cancelada con remuneración pendiente mediante la agenda). La fila explica que se trata de clase cancelada, muestra motivo registrado o cierre vigente que cubre la fecha cuando corresponda, y tiene columna Acciones separada. Pulsar Decidir remuneración: si pendiente, elegir explícitamente; confirmar deshabilitado sin elección y motivo. Seleccionar No remunerar y después Remunerar; ambos valores permanecen. Cancelar y verificar que no cambió la fila; repetir, elegir y confirmar con motivo. Comprobar el cálculo en borrador, sin aprobar ni pagar. Volver a pagos a profesores conserva mes. La prueba automatizada comprueba ambas selecciones y cancelación, y las pruebas de integración de liquidaciones cubren la escritura.
3. **Teléfonos.** Editar un tutor y alumno: `gfgfd` debe producir error junto al campo y no guardar; probar `+34 600 123 456`, vacío y prefijo internacional. Repetir en alta y edición de Profesor. Un teléfono es opcional, 7–15 dígitos en formato razonable; se conserva formato introducido (recortado). La comprobación no acredita su existencia ni elimina valores antiguos; se valida cuando se guardan esos datos.
4. **Regreso al cierre.** Festivos y cierres → Ver impacto de un cierre vigente → Consultar cuotas y compensaciones. Comprobar mes y botón Volver al impacto del cierre; cambiar mes, consultar y volver sin perder el origen. En cuotas emitidas, abrir Historial de cobros, Ajustes de cuota o Cargos por altas posteriores; Volver a cuotas debe conservar el contexto de regreso al cierre. El estado de cobro y tamaño/página de listado sin búsqueda se conservan; búsqueda libre no viaja en URL para evitar datos personales.
5. **Justificante.** En cobros de una cuota, abrir un justificante existente; Volver a cobros de cuota debe regresar al mismo detalle sin abrir el formulario automáticamente. Volver a cuotas conserva el mes y, si venía de Control anual, su contexto. Desde Caja, el mismo justificante conserva Ir a caja y su intervalo. Un enlace directo sin origen conserva el regreso a Caja. El retorno a cuota solo se ofrece si el pago tiene aplicación a esa cuota. No se modifique ningún saldo por navegar. Verificar justificante anulado e impresión existente.
6. **Pruebas negativas.** Un retorno externo, de otra academia, a otra clase de ruta o a un cobro que no corresponde al justificante no debe usarse. Los permisos actuales siguen aplicándose al destino y a toda lectura/escritura.

## Validación técnica

- Compilar `dotnet build AcademyManagement.sln -c Release`.
- `dotnet test tests/Academy.Domain.Tests -c Release --no-build --filter FullyQualifiedName~ContactPhoneTests`
- `dotnet test tests/Academy.IntegrationTests -c Release --no-build --filter "FullyQualifiedName~TenantTests|FullyQualifiedName~TeacherSettlementTests|FullyQualifiedName~PaymentReversalTests"` (PostgreSQL 16 aislado).
- `dotnet test tests/Academy.EndToEndTests -c Release --no-build --filter "FullyQualifiedName~FinanceNavigationTests|FullyQualifiedName~OwnerChangesAcademyAndRevocationIsEnforcedInOpenPage"` (según configuración de navegador y PostgreSQL del proyecto).
- Como la selección de periodo y el retorno afectan a varios módulos, ejecutar la regresión una vez tras las pruebas específicas si todas pasan y antes de consolidar versión estable, no repetirla por cada ajuste visual. Seguir AGENTS.md.

**Estado:** preparado y comprobado estáticamente; el entorno de creación del parche carece de SDK .NET. Reproducción en navegador del fallo original, compilación Release, ejecución de las pruebas y aceptación manual pendientes; no se ha verificado el comportamiento en ejecución. No ejecutar contra datos reales. Conservar configuración y datos demo existentes.

## Pendiente, fuera de 12.1

- Rediseño de detalles de cuotas, ajustes, emisión, cobros y justificantes; acciones y tabla de remuneración colectiva; visualización y anulación de cierres.
- Recuperaciones, historial de nivel, páginas independientes de Configuración y Usuarios.
- Corrección retrospectiva y restauración económica de festivos anulados, con reglas y casos críticos por acordar. No se elimina ninguna protección actual.

### Verificación local de la integración

El parche se aplicó sin conflictos sobre la entrega 12. La solución compiló en Release con 0 errores y 0 advertencias. Pasaron 13 casos de formato telefónico, 10 pruebas de integración con PostgreSQL 16 aislado y 6 pruebas de navegación. En el recorrido de navegador se ajustó el selector de la prueba de remuneración para localizar el control por su rol y nombre accesibles, conservando las aserciones. La repetición de ese recorrido pasó en Edge con el tramo opcional de Firefox habilitado.

La regresión completa se aplazó por indicación del propietario. Se conservaron los datos de demostración. La aceptación visual manual sigue pendiente.
