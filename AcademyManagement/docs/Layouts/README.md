# Prototipos HTML de Academia

Abrir `index.html` directamente en un navegador; no se necesita servidor, npm ni conexión. Todos los datos son ficticios. El CSS y JavaScript son compartidos. Las páginas son referencias visuales y no una aplicación funcional. Los botones de navegación, búsqueda de tablas, diálogo de pago/reserva y selección de asistencia ilustran interacciones; filtros, guardado, cálculos, permisos, pestañas complejas y calendarios dinámicos deben implementarse en Blazor. No usar credenciales reales.

## Instrucciones para Codex
- Leer `AGENTS.md`, `docs/06-ui-design.md`, requisitos, reglas, permisos y ADR del repositorio. Estos prototipos complementan la documentación; no sustituyen reglas de negocio. Si hay discrepancia, prevalecen las reglas de negocio y los ADR aprobados.
- Crear un MainLayout con MudLayout, MudAppBar, MudDrawer y MudNavMenu; layout de profesor separado o variante por rol. MudTheme centralizado (paleta abajo), navegación responsive, sin copiar el HTML de cada página como aplicación final.
- Mapear cards a MudPaper/MudCard, grids a MudGrid/MudItem, métricas a componentes reutilizables, tablas a MudTable/MudDataGrid con paginación y filtros, formularios a MudForm y controles tipados, diálogos a MudDialog, estados a MudChip con texto, avisos a MudAlert y feedback a Snackbar. Para calendario evaluar componente compatible y su licencia; puede implementarse con CSS grid.
- Mantener la navegación por rol y comprobar todos los permisos en servidor, incluida academia activa y propiedad del recurso. El selector de rol en prototipos es solo para revisión, nunca un mecanismo de autorización.
- No usar importes, nombres, fechas ni contadores de ejemplo como datos reales. Cargar desde casos de uso. No añadir reglas a partir de acciones simuladas. El prototipo no hace cálculos ni reserva plazas realmente.
- Añadir estados de carga, vacío, error/reintento, validación, reconexión de Blazor, cambios sin guardar, confirmaciones, prevención de doble envío y feedback solo tras éxito servidor. Mantener foco y teclado, labels y texto para estados, contraste y targets táctiles. Probar a 390, 768 y 1440 px. No bloquear zoom.
- Los ejemplos de detalle representan una ficha concreta; en producción rutas con parámetros y permisos de recurso. Las rutas definitivas se encuentran en `docs/06-ui-design.md`.

## Tokens visuales
| Token | Valor |
|---|---|
| Primario | #245cb6 |
| Sidebar | #152741 |
| Fondo | #f4f6fa |
| Superficie | #ffffff |
| Texto | #17243a |
| Secundario | #607087 |
| Borde | #e1e7ef |
| Éxito | #18764f |
| Advertencia | #8d580c |
| Error | #a12b37 |
| Radio | 7 px controles, 12 px tarjetas |
| Espaciado | 4/8/12/16/20/24/28 px |
| Tipografía | system-ui, Segoe UI; 14 px base, 28 px título |

## Componentes comunes sugeridos
PageHeader, PeriodSelector, MetricCard, StatusChip, SearchToolbar, ResponsiveDataTable, EmptyState, ErrorState, SessionCard, AttendanceRow, RecoverySlot, ChargeSummary y PaymentDialog. Usar iconos Material en la implementación, no los símbolos de los ejemplos HTML. En móvil: drawer compacto, navegación inferior de profesor, formularios de una columna, tablas con scroll o tarjetas; preservar todas las acciones esenciales.

## Criterios de aceptación visual
- Navegación clara y consistente, rol docente sin acceso a cobros de alumnos ni a salarios ajenos.
- Dashboard distingue previsto, devengado, aplicado y caja. Cobros muestra el saldo y permite cobrarlo por completo; el detalle conserva las líneas originales.
- La vista anual distingue futuro, sin cuota, pagado y pendiente. Un saldo tras un ajuste puede coexistir con un cobro anterior.
- Matrícula muestra franjas fijas, capacidad y resumen real del servidor; recuperación no duplica cobro y verifica plazas.
- Asistencia empieza sin registrar, no como ausente. Liquidaciones no dependen de presencia de alumnos.
- La estética es una propuesta inicial, no diseño aprobado pixel-perfect. No se han definido marca, logotipo ni tipografía comercial.

## Alta de profesores (revisión 1.1)
- `teachers.html`: acción primaria «Nuevo profesor»; las fichas existentes se abren desde el listado.
- `teacher-form.html`: formulario vacío, datos de contacto, estado, tarifa inicial y vigencia, cuenta opcional. En Blazor usar una ruta de alta independiente (p. ej. `/teachers/new`) y un caso de uso de creación; validar datos y permiso de propietario en servidor, crear profesor y tarifa en una transacción. No asignar grupos automáticamente.
- `teacher-detail.html`: edición de un profesor existente; mantener historial de tarifas. La invitación es una propuesta de interfaz, no un requisito de envío automático: se puede gestionar la cuenta posteriormente. El formulario HTML solo simula validación y no persiste datos.
