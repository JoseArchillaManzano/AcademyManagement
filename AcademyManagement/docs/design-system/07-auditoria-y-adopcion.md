# Auditoría y adopción

## Alcance

Revisión de código del 13 de diciembre de 2026. Cubre 43 declaraciones de ruta en 42 componentes Razor de página. Incluye la interfaz de cuenta y errores, los componentes del layout, el tema, las hojas globales y los estilos aislados. La clasificación indica qué patrones se observan en código. Las comprobaciones previas en navegador son las registradas en la [estrategia de pruebas](../08-testing-strategy.md). Quedan por medir en cada incremento el contraste, el lector de pantalla y el recorrido completo en los tamaños objetivo.

**Referencia** identifica un patrón ya probado. **Parcial** indica una pantalla que ya comparte parte del patrón. **Pendiente** indica una brecha principal en el recorrido. La complejidad estima el cambio de interfaz y de consulta. El riesgo estima la posibilidad de afectar una operación o su contexto. Un riesgo alto exige regresión del flujo y de su autorización.

## Inventario

| Pantalla y componente | Estado y evidencia | Cambio propuesto | Complejidad / riesgo |
|---|---|---|---|
| Grupos y aulas (`Groups.razor`) | Referencia. Pestañas, filtros, orden, 10/20/50, diálogo `GroupClassroomDialog` y descarte. | Adoptar notificación temporal común y verificar foco, zoom y estados en el checklist. | Baja / baja |
| Horario semanal (`Schedules.razor`) | Referencia. Cuadrícula, filtros, agenda diaria y diálogo nativo. Listado con paginación fija y mensaje de estado persistente. | Mantener cuadrícula y flujos. Alinear el listado, los avisos y el descarte cuando se revise el planificador. | Media / media |
| Alumnos (`Students.razor`) | Parcial tras la ficha. Directorio paginado, alta en diálogo y ficha en ruta propia con retorno contextual. | Incorporar las conexiones de Matrículas, cuotas, horarios y recuperaciones durante las siguientes entregas aprobadas. | Media / media |
| Contactos e historial académico (`StudentContacts.razor`, `AcademicHistory.razor`) | Parcial. Cabecera y validaciones. Formularios y listados en la misma vista con tratamiento desigual de errores por campo. | Aplicar el patrón de ficha. Acciones explícitas y paginación si crece el histórico. | Media / media |
| Historial de asistencia del alumno (`StudentAttendance.razor`) | Adoptado en Asistencia. Filtro por mes, paginación y retorno contextual desde la sesión. | Revisar el uso real de los filtros en el piloto. | Baja / media |
| Matrículas y tarifas de matrícula (`Enrollments.razor`, `EnrollmentRates.razor`) | Parcial tras la adopción. Directorio paginado, alta contextual, revisión y cambio o cierre en rutas propias. El historial de tarifas mantiene su presentación. | Horario semanal ya abre el formulario con franja, grupo y fecha preseleccionados. Revisar el historial de tarifas si crece. | Alta / alta |
| Vista previa, borradores y cuotas emitidas (`BillingPreview.razor`) | Adoptado en Cobros. Cálculo y generación separados de la revisión de emisión. Borradores y cuotas emitidas paginados. Búsqueda por alumno y líneas expandibles. | Revisar el volumen del detalle de cálculo en el piloto. | Alta / alta |
| Cobros, ajustes y cargos (`ChargePayments.razor`, `ChargeAdjustments.razor`, `SupplementalCharges.razor`) | Adoptado en los cobros, anulaciones y ajustes. Formularios ocasionales en diálogo e historiales paginados. | Los cargos por altas posteriores conservan la revisión en página con todas sus líneas. | Alta / alta |
| Control anual y Caja (`AnnualBilling.razor`, `CashReceipts.razor`) | Parcial. Caja permite buscar por alumno y paginar sus movimientos. Control anual y Caja conservan el periodo al volver de una cuota o justificante. | Revisar los controles de periodo durante las pruebas de usuario. | Media / alta |
| Justificante (`PaymentReceipt.razor`) | Vista propia con estilo de impresión, estado de anulación y formato económico compartido. | Probar impresión física en el piloto. | Baja / media |
| Sesiones y pasar lista (`Sessions.razor`, `SessionAttendance.razor`) | Parcial. Sesiones paginadas a diez. Pasar lista con controles de estado, cambios y revisiones en la misma vista. | Mejorar el acceso diario, jerarquía, foco y guardado. Mantener la lista completa de la sesión para la acción masiva y el contexto de recuperación. | Media / alta |
| Calendario de academia (`Calendar.razor`) | Adoptado en Agenda de clases. Día, Semana, Mes y Listado consultan sesiones guardadas. Festivos y cierres tiene listado y diálogos. | Agenda muestra los meses pendientes y las incidencias de automatización con acceso al flujo de resolución. | Alta / alta |
| Mi jornada y Mi horario (`TeacherDay.razor`, `TeacherWeek.razor`) | Comparten `TeacherAgenda` y `TeacherSessionCard`. La ida y vuelta desde la asistencia conserva el día o la semana. | Revisar agenda con días densos durante las pruebas de usuario. | Media / media |
| Alumnos asignados (`TeacherStudents.razor`) | Parcial. Tabla paginada y estados de carga y error. | Alinear barra de búsqueda, vacío y responsive con las listas académicas. Mantener el ámbito del profesor. | Baja / media |
| Profesores y ficha/alta (`Teachers.razor`, `TeacherProfile.razor`) | Adoptado. Listado con búsqueda tolerante a tildes, filtro por estado, ordenación y paginación. Alta y ficha con cabecera compartida, edición bajo demanda y tarifa en diálogo. | Mantener el retorno contextual y revisar la aceptación en el piloto. | Media / media |
| Catálogos (`Catalog.razor`, `CatalogEntry.razor`, `ServiceRates.razor`) | Adaptado para validación. Pestañas, diálogos, búsqueda, filtros y paginación. Servicios muestra la tarifa vigente y enlaza al historial. | Revisar en el piloto el orden de niveles y la necesidad de contar grupos asociados. | Media / media |
| Recuperaciones y política (`Recoveries.razor`, `RecoverySettings.razor`) | Parcial. Tarjetas, avisos y edición de política dedicada. Derechos y reservas sin paginación de resultados. | Introducir filtros y paginación de derechos y conservar la reserva seleccionada. Reutilizar confirmaciones y vistas vacías. | Media / alta |
| Liquidaciones (`TeacherSettlements.razor`, `TeacherSettlementDetailPage.razor`) | Parcial. Tablas paginadas, desglose y permiso de lectura docente. Pagos e historial de aprobación se despliegan en línea. | Reutilizar confirmación y formato económico, revisar acciones y paginar historiales con crecimiento. | Media / alta |
| Gastos y reglas recurrentes (`Expenses.razor`, `RecurringExpenses.razor`) | Parcial. Movimientos paginados. Alta puntual y categorías siempre disponibles en la vista. Reglas y versiones sin paginación. | Separar altas y mantenimiento, paginar reglas y preservar versiones, motivo, estado y distinción entre gasto y pago. | Media / alta |
| Estadísticas (`Statistics.razor`) | Parcial. Selector, gráficos y tablas compartidas. Etiquetas de importes y filtros locales. | Alinear periodo, formato, etiquetas y equivalentes textuales. Revisar la lectura de las matrices en móvil. | Media / media |
| Cierre mensual (`FinancialClosing.razor`) | Parcial. Separa bloqueos, avisos, saldos e historial. Selección de periodo y confirmaciones propias. | Homogeneizar la revisión y el foco. Paginar versiones si crecen. Mantener acceso a las incidencias y fotografías. | Media / alta |
| Inicio de academia, configuración y usuarios (`Workspace.razor`, `OwnerDashboard`) | Parcial. Tarjetas compartidas y enlaces con periodo. Configuración y alta de usuario comparten espacio con el resumen. | Separar entrada a tareas diarias de ajustes ocasionales y preservar los enlaces actuales. | Media / media |
| Acceso y selección de academia (`Home.razor`, `Login.razor`, `Recover.razor`, `LoginMfa.razor`, `OwnerMfaSetup.razor`) | Parcial. Identidad común en las pantallas de cuenta. Mensajes y estados de recuperación propios. | Unificar la experiencia de ayuda, los errores y el foco. Conservar MFA, seguridad y privacidad del flujo. | Media / alta |
| Errores, página no encontrada y reconexión (`Error.razor`, `NotFound.razor`, `ReconnectModal`, `MainLayout`) | Parcial. Existe diálogo de reconexión y aviso global de circuito. | Revisar enlaces de recuperación, anuncios, foco, pérdida de red y reanudación. Validar permisos de nuevo si corresponde al flujo. | Media / media |

## Hallazgos comunes

- **Componentes duplicados.** Variantes de botones HTML, `MudButton` y clases propias para acciones equivalentes. Búsquedas, selectores de fechas, formato de importes, chips y avisos se definen en varias páginas. `ViewHeading`, `FieldError`, `RecordsTable`, `MetricCard` y las tarjetas de agenda ya proporcionan puntos de reutilización.
- **Estilos compartidos.** Las reglas globales de `app.css` y `views.css` afectan a elementos estructurales y regiones de estado. Grupos y aulas y Horario semanal añaden estilos aislados para su ancho, foco y lectura. Conviene trasladar solo los estilos que se reutilicen en la siguiente pantalla.
- **Paginación.** Las tablas de alumnos, matrículas, sesiones y varios listados económicos ya tienen paginación fija. Las brechas principales están en Recuperaciones, reglas recurrentes y cuotas de la vista previa. Los historiales de cobros, ajustes, tarifas de matrícula y cierres se revisan según su volumen.
- **Navegación y responsive.** Varias operaciones se abren debajo del listado y obligan a desplazar la página o reconstruir el contexto al volver. Calendarios y matrices anchas necesitan su propia región. La navegación por rol y la reconexión ya tienen componentes que se pueden conservar.
- **Mensajes.** Hay éxitos como texto persistente, errores de campo y alertas MudBlazor. Alinear cada mecanismo con el tipo de información y comprobar el anuncio una sola vez.

## Orden de adopción

| Incremento | Alcance y punto de verificación | Complejidad / riesgo |
|---|---|---|
| 1a. Alumnos y Matrículas · Alumnos | Directorio, búsqueda, alta y consulta existente. La ficha y los accesos contextuales se revisan después de validar el primer incremento. | Media / media |
| 1b. Alumnos y Matrículas · Matrículas | Separar mantenimiento del flujo de alta y cambio. Validar selección de franjas, vigencias, pérdida de contexto y conflictos. | Alta / alta |
| 2. Cobros | Entregado para validación. Vista previa y cuotas paginadas, revisión de emisión, cobro, anulación y ajuste, Caja con búsqueda y retorno contextual. | Alta / alta |
| 3. Asistencia | Entregado para validación. Sesiones e historial paginados, recuento y búsqueda en Pasar lista, cambios pendientes y retorno al periodo de origen. | Media / alta |
| 4. Calendario | Agenda de clases. Día y Listado validados. Semana reutiliza la cuadrícula, Mes resume por fecha y Festivos y cierres utiliza el patrón de listado y diálogos. Día, Listado, Semana, Mes y Festivos están validados. Automatización e incidencias está validada. El detalle reutiliza los diálogos de Agenda y presenta las consecuencias de la cancelación puntual antes de guardar. Queda para validación. | Alta / alta |
| 5. Mantenimiento y operaciones de apoyo | Adoptar paginación en Recuperaciones, Gastos recurrentes y Catálogos. Extender los patrones a Profesores, liquidaciones, gastos, estadísticas y cierre por cambios pequeños. | Media a alta / según operación |
| 6. Configuración, cuenta y pulido transversal | Revisar configuración, acceso, errores y reconexión. Retirar estilos duplicados solo cuando sus consumidores ya usen el patrón. Coordinar con seguridad y PWA. | Media / alta |

Cada incremento comienza con un recorrido concreto y termina con el [checklist](06-checklist.md) y pruebas Release cuando cambie la aplicación. Mantener la ficha detallada del grupo aplazada. Adoptar paginación en servidor cuando la carga del listado lo justifique y validar que el conjunto filtrado coincide con el total.

El [recorrido conjunto de Alumnos y Matrículas](08-recorrido-alumnos-matriculas.md) detalla las entregas. Cada una espera validación del propietario antes de iniciar la siguiente.
