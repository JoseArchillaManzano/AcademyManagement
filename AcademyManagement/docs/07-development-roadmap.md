# Roadmap de implementación

Estado inicial: ninguna fase implementada. Cada fase requiere aprobación para comenzar; construir funcionalidades verticales completas. No marcar completado sin evidencia de compilación/pruebas. Los elementos transversales (auditoría, aislamiento, seguridad y tests) se incorporan desde la primera operación relevante, aunque se consoliden al final.

## Fase 1 — Fundamentos
- [ ] Inicializar Git y solución .NET 10; verificar SDK, Docker y paquetes.
- [ ] Crear Domain, Application, Infrastructure, Web y proyectos de tests; referencias correctas, configuración central, nullable y editorconfig.
- [ ] Docker Compose PostgreSQL, configuración mediante secretos, EF Core y migración inicial.
- [ ] Identity, login/logout, usuarios, academias, membresías y contexto tenant.
- [ ] Policies por permiso/recurso; pruebas de aislamiento y restricciones de escritura.
- [ ] Layout MudBlazor, navegación por rol, selector de academia, estados de error.
- [ ] README ejecución local y bootstrap seguro de primera academia/propietario.

**Aceptación:** build/test ejecutados; DB levantada y migrada desde cero; usuario autorizado entra, selecciona academia y ve menú correspondiente; usuario ajeno no lee/escribe datos; sin contraseñas en repo. Revisar antes de Fase 2.

## Fase 2 — Gestión académica
- [ ] Alumnos y tutores (primera vertical completa tras fundamentos), historial de nivel, baja.
- [ ] Profesores, tarifa histórica y cuenta opcional.
- [ ] Catálogos niveles/asignaturas/servicios y tarifas.
- [ ] Grupos, aulas, franjas, capacidad y conflictos.
- [ ] Matrículas con horarios fijos y vigencia; validación transaccional.
- [ ] Calendario de cierres, excepciones y vista semanal.

**Aceptación:** configurar servicios reales, crear un grupo mixto y alumno en dos grupos con días fijos; impedir solapes y exceso de plazas, preservar historial. Sin lógica de cobro ficticia mientras no exista Fase 3.

## Fase 3 — Motor económico
- [ ] Generación de sesiones/participantes idempotente y reconciliación futura.
- [ ] Resolver tarifa vigente, duración y festivos; cálculo unitario puro.
- [ ] Borradores, revisión/emisión mensual, prorrateo de altas y ajustes manuales.
- [ ] Registro de pagos parciales, aplicaciones, saldo e historial; reversión segura.
- [ ] Vista mensual y anual, caja por método y justificantes según licencia.
- [ ] Hangfire, catch-up y pruebas de repetición/concurrencia.

**Aceptación:** ejemplos COB/TAR pasan, tarifa ausente impide emitir, doble ejecución no duplica, pago parcial y completo correcto, baja no devuelve automáticamente, prueba simultánea de cobros. Resolver flujo de devoluciones/créditos antes de habilitar casos reales que lo requieran.

## Fase 4 — Actividad diaria
- [ ] Mi jornada y calendario móvil, historial alumnos propios.
- [ ] Asistencia con acción masiva y excepciones.
- [ ] Créditos y reservas de recuperación, búsqueda de disponibilidad, cancelación/reprogramación.
- [ ] Concurrencia de plazas y de consumo del crédito; traslado previo.

**Aceptación:** profesor pasa lista propia y reserva hueco, no accede a sesión ajena, una recuperación no cambia cuota ni ausencia original, solo una reserva consigue última plaza.

## Fase 5 — Finanzas
- [ ] Liquidaciones por horas programadas, tarifas vigentes, decisiones de cancelación.
- [ ] Ajustes y registro de pagos docentes.
- [ ] Gastos recurrentes y puntuales, devengo y caja.
- [ ] Dashboard económico, margen directo por grupo y estadísticas académicas.
- [ ] Cierre mensual y correcciones auditadas.

**Aceptación:** profesor cobra aunque no asista nadie; cancelación sin decisión bloquea aprobación; recuperación no duplica coste; totales conciliables, separación devengo/caja y gastos docentes no duplicados.

## Fase 6 — Preparación y despliegue piloto
- [ ] Revisión de seguridad multi-tenant, concurrencia y permisos; MFA propietario.
- [ ] Importación/exportación con vista previa y validación; plan de migración desde cuadernos.
- [ ] PWA, accesibilidad y pruebas móvil/escritorio; reconexión.
- [ ] Backups externos cifrados, restauración probada y monitorización.
- [ ] Revisión privacidad de menores, licencias y alojamiento.
- [ ] Despliegue autorizado, pruebas de aceptación y formación de usuarios.

**Aceptación:** restauración comprobada, pruebas de uso real aprobadas por propietario y profesores, datos iniciales conciliados, sin acceso cruzado. No introducir datos reales hasta cumplir seguridad y privacidad.

## Posterior al piloto
Portal familias, avisos WhatsApp/email, pagos online/banca, bonos, descuentos complejos, apps nativas, offline, contratación SaaS y multisede según demanda. Antes de vender: revisar aislamiento reforzado (RLS), soporte auditado, licencias, contratos y operación. No incluir automáticamente en MVP.
