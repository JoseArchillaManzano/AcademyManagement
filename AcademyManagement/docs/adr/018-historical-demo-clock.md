# ADR 018 · Reloj de la demo histórica

**Estado** — Aprobado.

El histórico se construye en orden cronológico utilizando los casos de uso existentes. Se inyecta `TimeProvider` en la persistencia de las operaciones afectadas. En ejecución web se registra `TimeProvider.System`. El comando `seed-demo historical` sustituye el proveedor durante su propio proceso y termina sin arrancar el host web ni Hangfire. No existe configuración del reloj simulado.

Los instantes se conservan en UTC y las fechas económicas, de vigencia y de asistencia se interpretan con la zona de la academia. Cada avance convierte una hora local mediante `TimeZoneInfo`, que aplica el desplazamiento vigente en esa fecha. Las reglas de validación son las mismas que en una ejecución web.

La generación requiere Development y una base PostgreSQL local vacía llamada `academy_demo_historica`. Conserva un bloqueo exclusivo mientras escribe. Si falla después de crear datos, conserva el estado para diagnóstico y rechaza una segunda ejecución sobre esa base. La demo funcional mantiene su comando y sus fechas reales.
