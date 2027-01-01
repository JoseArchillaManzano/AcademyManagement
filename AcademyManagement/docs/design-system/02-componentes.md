# Componentes compartidos

Usar MudBlazor directamente cuando resuelva la interacción. Extraer un componente propio cuando una segunda pantalla necesite el mismo contrato. Los componentes visuales reciben datos y eventos. Las páginas y los casos de uso conservan las reglas, el guardado y la autorización.

| Necesidad | Reutilizar hoy | Propuesta de adopción |
|---|---|---|
| Cabecera | `ViewHeading` | Mantener título, vuelta contextual opcional y acciones. Enlace para navegar y botón para ejecutar. |
| Búsqueda y filtros | `RecordsTable.FilterContent`, etiqueta de búsqueda y selector de periodo del módulo | Colocar búsqueda y filtros en una barra adaptable. Extraer solo estilos o un pequeño selector de periodo cuando coincidan su formato, rango y comportamiento. |
| Tabla paginada | `RecordsTable<TItem>` sobre `MudSimpleTable` | Activar 10/20/50, total y ordenación en los listados adoptados. Mantener búsqueda, filtros y orden sobre todo el conjunto antes de paginar. Usar `MudTable` con carga en servidor cuando el volumen lo justifique. Cada ruta conserva su consulta y contexto. |
| Estado | Clases existentes de estado, `AttendanceText`, `TeacherAccessLabel`, `TeacherSettlementText` | Unificar las variantes visuales a partir de `MudChip` o las clases compartidas. Etiqueta y severidad se reciben del módulo. Evitar un catálogo global de estados de negocio. |
| Editor | `MudDialog`, `IDialogService`, `GroupClassroomDialog` como referencia | Conservar formularios tipados por caso de uso. Reutilizar el patrón de botones, tamaño, validación y foco. Usar el proveedor en el ámbito interactivo apropiado. Mantener el diálogo nativo de Horario semanal como referencia de comportamiento. |
| Confirmación | `MudDialog` y confirmación de descarte de Grupos y aulas | Para una pregunta breve, usar un mensaje o diálogo nativo de MudBlazor. Si requiere motivo, resumen o datos, usar un diálogo dedicado al caso de uso. Conservar la acción de cancelar accesible. |
| Carga y vacío | `MudProgressLinear`, texto de carga, vacío de `RecordsTable` | Diferenciar primera carga, refresco, falta de datos y ausencia de coincidencias. Aprovechar el vacío de la tabla y usar contenido local para agendas y fichas. |
| Avisos y validación | `MudAlert`, `FieldErrors` y `FieldError` | `MudSnackbar` para éxitos breves después de guardar. `MudAlert` persistente para incidencias accionables. Usar errores de MudBlazor o los existentes según el control y compartir las pautas de foco y texto. |
| Resumen | `MetricCard` y `FinancialClosingAmounts` | Usar `MetricCard` para una cifra con etiqueta y contexto. Mantener el componente de finanzas cuando la agrupación de cifras ya sea específica del dominio. |
| Calendario | `ScheduleGrid`, `SchedulePlannerLayout`, `TeacherAgenda` y `TeacherSessionCard` | Compartir la distribución temporal, el bloque visual o el selector de día cuando encajen. Mantener modelos separados para franjas recurrentes y sesiones fechadas. |
| Importes y fechas | `PaymentMethodText`, `TeacherSettlementText`, `BillingText` | Cobros comparte el formato de importes y fechas. Reutilizar etiquetas existentes de método. Mantener reglas de redondeo, precisión de tarifas y moneda donde ya se aplican. |

## Presentación de datos

- Usar convenciones españolas para lectura. Mostrar fecha `dd/MM/yyyy`, hora de 24 horas y mes con nombre donde ubique al usuario.
- Usar la fecha y zona horaria de la academia cuando representen una jornada o periodo local. Mostrar la zona si se publica un instante de auditoría en UTC. Respetar en pantalla la semántica de fechas de fin exclusivas.
- Alinear importes y cantidades a la derecha y usar cifras tabulares. Indicar la moneda del dato en la columna, el resumen o junto al importe si hay varias. Mantener la precisión de tarifas existente y los decimales acordados para totales. Diferenciar cero, dato ausente e importe pendiente.

### Selección de periodos económicos (entrega 09)

Reutilizar `StatisticsMonthPicker` para mes/año, con acción explícita de consulta y accesibilidad mediante etiquetas independientes. Conservar fechas completas en Caja y movimientos que dependen del día efectivo. Usar `RecordsTable` con opciones de 10, 20 y 50 filas en cuotas y liquidaciones, manteniendo los filtros y el recuento.

**Listados académicos (12.5).** La barra de `RecordsTable` con filtros usa margen interior de 12 × 16 px, controles alineados y salto de línea en móvil; conserva las variantes de página con cuadrículas o filtros especializados. En selección de una entidad de un conjunto creciente, se reutiliza `RecordsTable` en diálogo con búsqueda, recuento, paginación, acción explícita por fila y retorno de foco. No presentar un subconjunto truncado como si fuera el conjunto completo.
