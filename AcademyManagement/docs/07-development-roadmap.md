# Roadmap de implementación

Estado actual: fundamentos implementados y probados con PostgreSQL local. La aceptación del entorno Docker sigue abierta. Cada fase requiere aprobación para comenzar; construir funcionalidades verticales completas. No marcar completado sin evidencia de compilación/pruebas. Los elementos transversales (auditoría, aislamiento, seguridad y tests) se incorporan desde la primera operación relevante, aunque se consoliden al final.

## Fase 1 — Fundamentos
- [x] Inicializar Git y solución .NET 10; verificar SDK, Docker y paquetes.
- [x] Crear Domain, Application, Infrastructure, Web y proyectos de tests; referencias correctas, configuración central, nullable y editorconfig.
- [ ] Docker Compose PostgreSQL, configuración mediante secretos, EF Core y migración inicial.
- [x] Identity, login/logout, usuarios, academias, membresías y contexto tenant.
- [x] Policies por permiso/recurso; pruebas de aislamiento y restricciones de escritura.
- [x] Layout MudBlazor, navegación por rol, selector de academia, estados de error.
- [x] README ejecución local y bootstrap seguro de primera academia/propietario.

**Aceptación:** build/test ejecutados; DB levantada y migrada desde cero; usuario autorizado entra, selecciona academia y ve menú correspondiente; usuario ajeno no lee/escribe datos; sin contraseñas en repo. Revisar antes de Fase 2.


**Verificación de Fase 1 (4 de diciembre de 2026).** SDK 10.0.404, ocho proyectos. Restore, build Release (0 advertencias y 0 errores) y ocho pruebas aprobadas en PostgreSQL 16.4 local aislado y Microsoft Edge con Playwright. Las dos migraciones se aplicaron desde cero. Se revisó el SQL de claves y restricciones, y EF confirmó la sincronización de ambos modelos. T33/T34 cubiertos en la configuración y las membresías disponibles en esta fase. El [ADR 010](adr/010-identity-and-tenant-contexts.md) recoge las decisiones aplicadas.

**Pendiente de aceptación.** Docker Desktop informó de Engine 29.10.1 y Compose 5.8.1. La imagen se descargó y Compose creó el volumen y el contenedor. El motor dejó el contenedor en Created y Testcontainers agotó su espera al iniciar Ryuk. La suite pasó después con las mismas pruebas sobre un servidor PostgreSQL local. Falta repetir con el motor de contenedores operativo y comprobar la salud del servicio Compose y la migración en ese volumen.

## Fase 2 — Gestión académica

- [x] Alumnos y tutores. Alta, edición, baja con fecha exclusiva e historial de nivel por curso. Vínculo de tutores compartidos y contactos opcionales de alumno y tutor con autorización de propietario.
- [x] Profesores, tarifa histórica y cuenta opcional. Alta y edición de fichas, estado y cuenta con membresía docente activa. El historial de tarifas mantiene importes y fechas de vigencia.
- [x] Catálogos de niveles, asignaturas, servicios y tarifas. El propietario puede crear entradas, editarlas y cambiar su estado. Las tarifas anteriores y las referencias históricas se conservan. Los cursos académicos se crean desde la ficha del alumno.
- [x] Grupos, aulas, franjas, capacidad y conflictos. El grupo admite varias asignaturas y niveles. Las franjas tienen profesor, aula opcional, capacidad y vigencia. Se comprueba el aforo y se rechazan solapes de profesor o aula cuando comparten al menos una fecha de clase. Los cambios de franja conservan los tramos anteriores.
- [x] Matrículas con horarios fijos y vigencia. Alta, cambio de franjas desde una fecha efectiva, cierre y anulación antes de empezar. La validación transaccional comprueba vigencia, duplicados, solapes y plazas durante todo el periodo. El cierre libera plazas desde la fecha efectiva y conserva el historial.
- [x] Calendario semanal de cierres y excepciones. Vista de horarios y plazas matriculadas por fecha, con filtros por grupo, profesor, aula y alumno. Alta y anulación auditada de festivos, vacaciones y cierres con motivo.

**Alcance de la Fase 2.** El calendario proyecta las franjas vigentes y sus matrículas. Los cierres se muestran en la semana correspondiente y la remuneración de una excepción queda pendiente de decisión. La generación de sesiones y participantes, su reconciliación y el motor de cobros corresponden a la Fase 3. Los cambios de una sesión concreta dependen de que esas sesiones estén materializadas. Las tarifas personalizadas por matrícula y la vista previa del primer cargo forman parte del trabajo económico. Para conservar las vigencias se bloquea un cambio de franja o una baja de alumno si dejaría matrículas fuera de vigencia. El propietario puede cambiar o cerrar esas matrículas antes de aplicar el cambio. La compatibilidad educativa de cada academia sigue siendo una decisión pendiente. Los niveles se conservan como configuración y catálogo.

**Aceptación:** configurar servicios reales, crear un grupo mixto y alumno en dos grupos con días fijos, impedir solapes y exceso de plazas, y preservar el historial. La verificación usa únicamente datos sintéticos.

**Verificación (5 de diciembre de 2026).** Compilación Release con cero errores y avisos. Nueve pruebas aprobadas con PostgreSQL 16 y Playwright en Edge. Se volvió a ejecutar la prueba de integración, incluidos el alta simultánea en la última plaza, un alumno en dos grupos, el cambio y el cierre de matrículas, la conservación de los contactos de tutores compartidos y el calendario con festivos.


## Fase 3 — Motor económico
- [x] Generación de sesiones y participantes y reconciliación futura. El calendario permite ejecutar un mes manualmente. Hangfire prepara el horizonte de 60 días por academia, completando el último mes afectado. Se conservan las sesiones iniciadas y la historia de participantes; los cierres mantienen pendiente la decisión sobre remuneración.
- [x] Resolver tarifa vigente, duración y festivos; cálculo unitario puro. La vista previa ya calcula por participante y sesión facturable, en minutos y con la tarifa vigente en la fecha local. Una tarifa personalizada de matrícula tiene prioridad. Si falta una tarifa o hay solapes, el total del alumno queda pendiente. Se aplica el redondeo aprobado a dos decimales por línea antes de sumar.
- [x] Borradores, revisión, emisión mensual, prorrateo de altas y ajustes manuales. La generación manual asegura las sesiones del mes y guarda un borrador por alumno con las líneas y tarifas aplicadas. Los casos con tarifas pendientes quedan en revisión y las ejecuciones repetidas conservan un solo borrador por alumno y mes. El propietario puede emitir el lote manualmente con vencimiento común. Los borradores que cambiaron desde la revisión vuelven a revisión. Las cuotas emitidas conservan sus líneas y fechas. Las cuotas emitidas admiten ajustes manuales positivos y negativos con motivo y auditoría. El importe emitido se conserva y el total ajustado se calcula por separado. Las matrículas registradas después de emitir permiten revisar y confirmar cargos por las sesiones restantes sin cambiar la emisión original ni el vencimiento. El tratamiento del saldo acreedor sigue pendiente.
- [x] Cobro completo de una cuota emitida, aplicado a su saldo pendiente. Incluye efectivo, transferencia y Bizum, historial y estado de saldo.
- [x] Anulación auditada de cobros registrados incorrectamente. Se conserva el pago original y su aplicación, se recalcula el saldo, se corrige Caja en el día original y se marca el justificante como anulado.
- [ ] **Cobros parciales aplazados por el propietario.** Retomar los pagos de importe inferior al saldo y el reparto de un pago entre varias cuotas. Los anticipos y saldos acreedores siguen pendientes de decisión.
- [x] Vista mensual de cuotas, control anual y caja por método. El control anual permite elegir el mes inicial y consultar doce meses. La caja separa los cobros recibidos por fecha y método.
- [x] Justificante interno de cobro imprimible desde el historial de la cuota y Caja.
- [x] Comando de recuperación de sesiones por academia. Completa meses desde un inicio explícito y prepara el horizonte futuro. Verificado con repetición y aislamiento en PostgreSQL.
- [x] Programación de sesiones con Hangfire. Habilitación por academia, registro persistente del último mes confirmado y recuperación al arrancar.
- [x] Automatización opcional de borradores según el día local configurado por academia. Recuperación desde el primer mes pendiente y emisión manual.

**Aceptación:** ejemplos COB/TAR pasan, tarifa ausente impide emitir, doble ejecución no duplica, cobro completo correcto, baja sin devolución automática y prueba simultánea de cobros. El escenario de cobro parcial se mantiene pendiente en el backlog. Resolver flujo de devoluciones/créditos antes de habilitar casos reales que lo requieran.

**Revisión de la fase 3 (6 de diciembre de 2026).** Compilación Release con el SDK 10.0.404, cero avisos y cero errores. Pasaron 14 pruebas con PostgreSQL 16.4 local aislado y Microsoft Edge. La revisión incluyó la actualización de una base con un cobro existente, dos solicitudes simultáneas de anulación, control de permisos y de saldos acreedores, vistas de cobro mensual, control anual y Caja, y justificación anulada. Otra prueba arrancó Hangfire de nuevo con meses pendientes persistidos y comprobó que recuperó una sesión y un borrador sin emitir una cuota. EF confirmó la sincronización entre modelo y migración. La aceptación del flujo Docker continúa abierta. La Fase 4 requiere aprobación.

### Interfaz durante la fase 3

- [x] Tema MudBlazor, pantalla de acceso y navegación responsive por academia y rol.
- [x] Adaptar los directorios académicos, las fichas, las matrículas, el calendario y las sesiones existentes a los prototipos.
- [x] Presentar borradores, cuotas emitidas, ajustes, cargos adicionales y cobros completos con datos del mes y del alumno.
- [x] Actualizar la gestión de profesores según la revisión 1.1 del prototipo. Listado, alta independiente y ficha con historial de tarifas.
- [x] Dar acceso al profesor desde el alta o la edición de su ficha, con estado de activación visible.
- [x] Incorporar control anual y caja con sus respectivos casos de uso. Referencia visual en [Layouts](Layouts/README.md).
- Las decisiones adoptadas durante el desarrollo se registran en [Decisiones y supuestos](10-open-decisions.md#decisiones-adoptadas-durante-la-implementación).

## Fase 4 — Actividad diaria
El propietario aprobó el cierre funcional de la fase 3 y el comienzo de esta fase. Se presenta la verificación de cada bloque antes de pasar al siguiente.

- [x] **4.1 Área del profesor.** Mi jornada, agenda semanal, alumnos asignados y navegación responsive. El servidor comprueba la academia, la membresía docente y la ficha vinculada activa en cada consulta.
- [x] **4.2 Asistencia.** Consulta de listas y registro desde la hora de inicio. Acción masiva de presentes, cuatro estados, historial por alumno y sesión y correcciones por revisión. El propietario gestiona las sesiones de la academia y el profesor las asignadas a su ficha activa.
- [x] **4.3 Recuperaciones.** Consulta de huecos, reservas, cancelación, reprogramación y consumo tras confirmar asistencia. Validación transaccional de plazas y créditos. Duración exacta en minutos, mismo servicio, nivel compatible, disponibilidad y ausencia de solapamientos. Se aplazan las recuperaciones parciales.
  - [x] Concesión de derechos por ausencia con política por academia. Automatización de justificadas y autorización manual de no justificadas con la configuración aprobada.
  - Verificación de concesión. Compilación Release con cero errores y avisos y 15 pruebas aprobadas. Se verificaron la política por academia, las concesiones manuales concurrentes, la autorización, la revocación y restauración del mismo derecho y la regresión del cálculo de cuotas.
  - [x] Aviso antes del inicio, liberación de la plaza de origen, reserva anticipada, reversión sujeta a aforo y revisión auditada de incidencias.
- [x] **4.4 Validación de fase.** Pruebas unitarias, integración PostgreSQL, aislamiento, autorización, concurrencia, idempotencia, regresión económica y comprobación en escritorio y móvil.

**Verificación 4.1.** Compilación Release con cero errores y avisos. Pasaron 15 pruebas con PostgreSQL 16.4 local aislado y Microsoft Edge. El recorrido docente se comprobó a 1440 y 390 px. La prueba de integración verifica sesiones y alumnos asignados a cada profesor en un grupo compartido, cruces de academia y revocación de membresía. Este bloque utiliza el esquema existente.

**Verificación 4.2.** Compilación Release con cero avisos y cero errores. Pasaron 15 pruebas con PostgreSQL 16.4 local aislado y Microsoft Edge. Se comprobó el guardado desde el inicio, el historial de correcciones, el reintento simultáneo, el aislamiento entre profesores y academias y la conservación del cálculo de cuotas. El recorrido en Edge incluye la acción masiva y la corrección a 390 px. La migración SessionAttendance se aplicó en las bases temporales de pruebas.

**Verificación 4.3.** Compilación Release con cero avisos y cero errores. EF Core confirmó que el modelo coincide con la migración `RecoveryBookings`, aplicada en PostgreSQL 16.4 local aislado. Pasaron 19 pruebas sin omisiones. Se comprobaron duración, compatibilidad, solapamientos, última plaza concurrente, reintentos, cancelación, reprogramación, aviso previo, reversión sujeta a aforo, corrección auditada y conservación de cuota y remuneración programada. En Microsoft Edge se probó la reserva y cancelación, con la vista comprobada a 390, 768 y 1440 px. La aceptación con Docker para producción sigue pendiente.

**Verificación 4.4 (6 de diciembre de 2026).** `dotnet build -c Release --no-restore` con SDK 10.0.404 terminó con cero avisos y cero errores. EF Core confirmó que el modelo coincide con la última migración de negocio. `dotnet test -c Release --no-build --no-restore` ejecutó 22 pruebas sin fallos ni omisiones (12 de dominio, 5 de aplicación, 3 de integración y 2 de extremo a extremo), con PostgreSQL 16.4 local aislado y Microsoft Edge. La revisión añadió la actualización de derechos existentes, la reserva simultánea del mismo derecho, el reenvío simultáneo de una operación y la conservación de la reserva vigente al rechazar una reprogramación incompatible. El recorrido con una cuenta de profesor comprobó la corrección por teclado y la reserva en móvil, tableta y escritorio. [Cobertura de aceptación](08-testing-strategy.md#aceptación-de-la-fase-4).

**Revisión final de la Fase 4.** Se reprodujeron seis fallos antes de cambiar la aplicación. La regresión final pasó 31 pruebas sin omisiones, incluidas nueve pruebas independientes sobre avisos, matrícula, horario, revisión y denegación. Release terminó sin avisos ni errores. EF Core confirmó que el modelo coincide con `RecoveryReviewResolution`, aplicada en PostgreSQL 16.4 temporal. Se conserva la protección anterior ante un cambio de franja con matrícula activa. La aceptación con Docker sigue pendiente antes del despliegue en producción. [Casos límite](08-testing-strategy.md#casos-límite-de-recuperación)

**Aceptación:** profesor pasa lista propia y reserva hueco, no accede a sesión ajena, una recuperación no cambia cuota ni ausencia original, solo una reserva consigue última plaza.

## Fase 5 — Finanzas

El propietario autorizó los bloques 5.1 a 5.5 y confirmó sus reglas. [Plan técnico de Finanzas](11-phase-5-finance-plan.md)

- [x] **5.1 Liquidaciones docentes.** Minutos programados y tarifa histórica, decisión motivada de festivos y cancelaciones, borradores con ajustes, aprobaciones y revocaciones auditadas. Pago completo mediante efectivo, transferencia o Bizum, con anulación de errores y consulta docente opcional.
- [x] **5.2 Gastos.** Categorías, gastos puntuales y reglas mensuales versionadas con una ocurrencia por regla y mes. Devengo separado de pagos completos y anulaciones auditadas. Recuperación de ocurrencias pendientes mediante Hangfire.
- [x] **5.3 Dashboard del propietario.** Indicadores mensuales de actividad, asistencia y recuperaciones, con devengo, borradores, saldo de cuotas y caja por separado.
- [x] **5.4 Estadísticas.** Evolución mensual, margen conciliado por grupo y servicio, coste y pagos docentes, ocupación, asistencia, alumnos y recuperaciones.
- [x] **5.5 Cierre mensual.** Revisión de obligaciones pendientes, cierre por el propietario, reapertura motivada, versiones inmutables de devengo, caja y saldos, y protección transaccional de los movimientos.

**Verificación 5.1.** Release con cero errores y avisos. Pasaron 35 pruebas sin omisiones (12 de dominio, 5 de aplicación, 16 de integración y 2 de extremo a extremo). EF Core confirmó la correspondencia del modelo con `TeacherSettlements`, aplicada en PostgreSQL 16.4 temporal. Se verificaron las operaciones concurrentes, la autorización, la tarifa histórica, la revocación y regeneración con histórico, y el recorrido en Edge con pantalla a 390, 768 y 1440 px. La migración no se aplicó a la base de desarrollo del usuario. La aceptación con Docker sigue pendiente antes del despliegue. [Casos de aceptación](08-testing-strategy.md#aceptación-de-liquidaciones-docentes)

**Verificación 5.2.** Compilación Release con cero avisos y errores. Pasaron 39 pruebas sin omisiones (12 de dominio, 5 de aplicación, 20 de integración y 2 de extremo a extremo). EF Core confirmó que el modelo coincide con `Expenses`, aplicada en PostgreSQL 16.4 temporal. Se comprobó el reinicio de Hangfire con ocurrencias pendientes, la conservación de gastos ya generados al cambiar la vigencia, la separación de devengo y pago, la anulación auditada y la interfaz en Edge a 390, 768 y 1440 px. La migración queda por aplicar a la base de desarrollo del usuario. La aceptación con Docker sigue pendiente antes del despliegue. [Casos de aceptación](08-testing-strategy.md#aceptación-de-gastos)

**Verificación 5.3.** Release con cero errores y avisos. Pasaron 42 pruebas sin omisiones (12 de dominio, 5 de aplicación, 23 de integración y 2 de extremo a extremo), en PostgreSQL 16.4 temporal y Edge. Se conciliaron cuotas, saldos y flujos de caja en meses distintos. Se verificaron cambios de matrícula, cierres, asistencia sin registrar, avisos previos, recuperaciones reprogramadas y confirmaciones en meses posteriores, así como el aislamiento. Edge comprobó el selector, el enlace a Caja y la interfaz a 390, 768 y 1440 px. EF Core confirmó que el bloque no requiere nuevas migraciones. [Fórmulas](02-business-rules.md#indicadores-del-resumen-del-propietario) · [Pruebas](08-testing-strategy.md#aceptación-del-dashboard-del-propietario)

**Verificación 5.4.** Release con cero errores y avisos. Pasaron 43 pruebas sin omisiones (12 de dominio, 5 de aplicación, 24 de integración y 2 de extremo a extremo), en PostgreSQL 16.4 temporal y Edge. Se conciliaron resultados del Resumen y Estadísticas, grupos y servicios, ajustes sin atribución y gastos generales. También se verificaron los filtros, el periodo vacío, el cobro de deuda de meses anteriores, la actualización de líneas existentes con la migración `StatisticsServiceAttribution`, la estabilidad ante cambios posteriores de servicio y la interfaz a 390, 768 y 1440 px. La migración queda por aplicar a la base de desarrollo del usuario. [Fórmulas](02-business-rules.md#estadísticas-y-margen-directo) · [Pruebas](08-testing-strategy.md#aceptación-de-estadísticas)

**Verificación 5.5.** Release con cero errores y avisos. Pasaron 47 pruebas sin fallos ni omisiones (12 de dominio, 5 de aplicación, 28 de integración y 2 de extremo a extremo). EF Core confirmó que el modelo coincide con `FinancialPeriodClosing`, aplicada en PostgreSQL 16.4 temporal. Se comprobaron permisos, concurrencia, idempotencia, obligaciones sin borrador, reapertura, inmutabilidad y conciliación entre meses. Hangfire recuperó trabajo pendiente tras el reinicio saltando el mes cerrado. En Edge se verificó la interfaz a 390, 768 y 1440 px. La migración queda por aplicar a la base de desarrollo del usuario. La aceptación con Docker sigue pendiente antes del despliegue. [Casos de aceptación](08-testing-strategy.md#aceptación-del-cierre-económico-mensual) · [ADR 013](adr/013-financial-period-closing.md)

**Revisión final de la Fase 5.** Completada y verificada. Se añadieron la corrección y anulación auditadas del gasto, la protección de sesiones liquidadas, el desglose de horas y la conservación de obligaciones recurrentes vencidas durante una interrupción. Release compiló con cero errores y avisos. Pasaron 58 pruebas sin omisiones (12 de dominio, 5 de aplicación, 39 de integración y 2 de extremo a extremo), en PostgreSQL 16.4 temporal y Edge. EF Core confirmó que el modelo coincide con `ExpenseCorrections`. Se verificó la actualización del esquema con gastos y pagos existentes. La migración queda por aplicar a la base de desarrollo del usuario. La aceptación con Docker queda en el bloque 6.4. [Casos de aceptación](08-testing-strategy.md#revisión-final-de-finanzas)

**Aceptación:** profesor cobra aunque no asista nadie; cancelación sin decisión bloquea aprobación; recuperación no duplica coste; totales conciliables, separación devengo/caja y gastos docentes no duplicados.

**Revisión de Profesores y Catálogos.** El listado separa correo y teléfono. La edición del catálogo y las tarifas usan pantallas propias. Añadir, corregir y retirar tarifas conserva el histórico y protege cuotas emitidas y periodos cerrados. Release compiló con cero errores y avisos y pasaron 58 pruebas en PostgreSQL 16.4 y Edge. La migración `ServiceRateCorrections` se aplicó y verificó en la base local de desarrollo. [Diseño de interfaz](06-ui-design.md#profesores-y-catálogos)

## Fase 6 — Preparación y despliegue piloto

El bloque 6.1 está en curso conforme al [plan técnico de la Fase 6](12-phase-6-pilot-plan.md).

**Primer incremento de 6.1.** Validación del sello de seguridad y de la caducidad tanto en HTTP como en acciones de Blazor. Release compiló con cero errores y avisos y pasaron 58 pruebas con PostgreSQL 16.4 temporal y Edge. La prueba web verifica el bloqueo de la escritura con un sello revocado y el rechazo de un cierre de sesión sin token antifalsificación. No requiere migración. MFA y recuperación operativa siguen pendientes. [ADR 014](adr/014-interactive-session-validation.md)
**Sesiones y MFA en 6.1.** La revocación distingue pestañas de un mismo inicio de sesión de los inicios independientes. El MFA es obligatorio para cuentas de propietario y su restablecimiento local exige verificación previa, academia, cuenta, referencia, motivo y confirmación. Release terminó con cero errores y avisos. Pasaron 58 pruebas en PostgreSQL 16.4 y Edge, con rechazo de academia incorrecta, cancelación, auditoría, revocación y alta obligatoria de otro autenticador. Los dos modelos EF coinciden con sus migraciones. La validación del comando dentro del Compose de producción se integra en 6.4. [Procedimiento operativo](13-owner-mfa-recovery.md)

- [ ] **6.1 Seguridad y autorización.** Sesiones y MFA verificados. Quedan la revisión final de accesos operativos, secretos y protección frente a intentos de autenticación.
- [ ] **6.2 Importación y exportación.** Plantillas Excel, validación, vista previa, exportación y conciliación con cuadernos.
- [ ] **6.3 Usabilidad y PWA.** Horario semanal incluye calendario con solapamientos, vistas diarias por aula y profesor, listado con vigencias y alta atómica de varios días. Grupos y aulas incorpora pestañas, filtros, ordenación, paginación, diálogos y un resumen de horarios y matrículas vigentes. La ficha detallada del grupo queda aplazada. Quedan la revisión general de pantallas, accesibilidad, reconexión e instalación.
- [ ] **6.4 Infraestructura.** Aceptación Docker, despliegue reproducible, proxy HTTPS, secretos y migraciones.
- [ ] **6.5 Copias y monitorización.** Copias externas cifradas, restauración probada, alertas y recuperación.
- [ ] **6.6 Piloto.** Datos sintéticos, aceptación, formación, privacidad de menores, licencias y puesta en producción autorizada.

**Aceptación:** restauración comprobada, pruebas de uso real aprobadas por propietario y profesores, datos iniciales conciliados, sin acceso cruzado. No introducir datos reales hasta cumplir seguridad y privacidad.

### Adopción del Design System

El propietario aprobó el [Design System](design-system/README.md) y el orden de adopción. Alumnos y Matrículas forman un mismo bloque con [entregas independientes](design-system/08-recorrido-alumnos-matriculas.md). El primer incremento de Alumnos incorpora búsqueda conjunta tolerante a tildes, ordenación y paginación, y diálogo de alta con validación y descarte. Release y la regresión con PostgreSQL y Edge están verificadas. El propietario validó ese incremento. El segundo incorpora una ficha propia, enlaces de vuelta desde Contactos, Nivel y Asistencia y recuperación del contexto del directorio. El propietario validó la ficha y autorizó Matrículas. El incremento de Matrículas separa el directorio, el alta y el cambio o cierre. Incluye entrada desde la ficha con alumno preseleccionado. El propietario validó el directorio y los formularios de Matrículas. Horario semanal muestra plazas ocupadas y libres y alumnos por franja a la fecha de referencia. El alta contextual reutiliza el formulario de matrícula y devuelve al mismo detalle tras guardar o cancelar. El propietario validó plazas y alta desde Horario semanal. En Cobros se adoptaron diálogos para emisión, cobro completo, anulación y ajuste, tablas paginadas y búsqueda por alumno en cuotas y Caja. Se conserva el periodo al volver de una cuota o justificante a su módulo de origen. El propietario validó Cobros. Asistencia incorpora recuentos en Pasar lista, búsqueda por alumno, cambios pendientes, historial por mes y retorno contextual a Sesiones, agenda docente e historial. Asistencia queda pendiente de validación del propietario. [Pruebas de Asistencia](08-testing-strategy.md#adopción-de-asistencia) [Pruebas de Cobros](08-testing-strategy.md#adopción-de-cobros) [Pruebas de la ficha](08-testing-strategy.md#ficha-del-alumno) · [Pruebas de Matrículas](08-testing-strategy.md#directorio-y-formularios-de-matrículas)

Catálogos adopta las pestañas de mantenimiento, diálogos de alta y edición y tablas con búsqueda y filtros. Servicios muestra la tarifa vigente única. Niveles incorpora filtro por categoría y orden natural. La gestión de vigencias sigue en Tarifas y la creación conjunta de servicio y tarifa queda para una decisión posterior. [Diseño de interfaz](06-ui-design.md)

Agenda de clases sigue cuatro entregas aprobadas. El propietario validó Día y Listado con acceso a Pasar lista. El propietario validó Semana, Mes y Festivos y cierres. El propietario validó la reconciliación automática y las incidencias de la tercera entrega. La cuarta incorpora el detalle de clase y la cancelación puntual con revisión de consecuencias. Queda para validación del propietario. La generación y reconciliación manual siguen accesibles. Se conserva el horizonte existente de 60 días más el resto de su último mes. La cancelación recalcula borradores afectados, libera recuperaciones reservadas y queda bloqueada si afecta a cuotas emitidas, liquidaciones aprobadas o periodos cerrados. [ADR de cancelación puntual](adr/016-session-cancellation.md) [Diseño de interfaz](06-ui-design.md#agenda-de-clases)

## Posterior al piloto
Portal familias, avisos WhatsApp/email, pagos online/banca, bonos, descuentos complejos, apps nativas, offline, contratación SaaS y multisede según demanda. Antes de vender: revisar aislamiento reforzado (RLS), soporte auditado, licencias, contratos y operación. No incluir automáticamente en MVP.

### Revisión final de Agenda

La revisión de Agenda incorpora el parche de dependencias de ASP.NET Core 10.0.16 y las correcciones de matrículas de última hora y seguimiento histórico. Se incorporan los ajustes vinculados, la aplicación de compensaciones a mensualidades posteriores, la revisión de ajustes anteriores y la restauración auditada. Las compensaciones sin cuota elegible siguen pendientes. Se incorpora el registro auditado en Caja de devoluciones externas íntegras y su anulación administrativa. [ADR 017](adr/017-cancellation-compensations.md)


**Entrega 10.2 — resolución de avisos y asistencia.** Preparada sobre 10.1 (86 pruebas verificadas). Pendiente de compilación, pruebas específicas, regresión y aceptación visual. [Guía de aceptación](21-agenda-resolucion-aceptacion.md).

**Entrega 12 — usabilidad general.** Preparada sobre la base integrada de la entrega 11: recuperaciones, historial de nivel, contactos, configuración y textos de operaciones económicas. Sin migraciones ni cambios en reglas de negocio. Pendiente de verificación técnica y aceptación del propietario (también pendiente la aceptación visual de la 11). [Guía de aceptación](23-usabilidad-aceptacion.md).

**Entrega 12.1 — correcciones de aceptación, bloque 1.** Preparada sobre `AcademyManagement-Source(10).zip`: estabilidad de periodo, selección explícita de remuneración, validación de teléfonos y navegación contextual entre impacto de cierre, cuotas y justificantes. Sin migraciones ni modificación de reglas económicas. Compilación y pruebas pendientes en el equipo de integración; [aceptación](24-correcciones-aceptacion.md). Los rediseños de detalle, configuración y recuperaciones, y cualquier corrección histórica, quedan para los siguientes bloques.

**Entrega 12.2 — rediseño de economía y cierres.** El propietario comunicó «validado» para 12.1 y aportó la base actualizada `AcademyManagement-Source(20261230-175526).zip`. Se prepara el segundo bloque: detalles de cuota sin expansión, revisión vs. emisión, vencimiento sugerido, resumen económico en diálogos, justificante con concepto, cuadrícula de impacto y remuneración junto a la tabla. Cambios de presentación y proyecciones de lectura, sin migraciones ni modificación de reglas económicas. [Aceptación](25-economia-cierres-aceptacion.md). Pendientes: verificación técnica y visual de 12.2, bloque 12.3 académico/administración y acuerdo previo del bloque crítico 12.4 sobre historial económico.
