# ADR 014 — Validación de sesiones HTTP y de Blazor

Estado: aplicado a la gestión de sesiones del bloque 6.1.

## Decisión

La cookie de aplicación dura ocho horas desde el inicio de sesión y no se renueva por actividad. PostgreSQL conserva el identificador aleatorio, el usuario y el vencimiento de cada inicio de sesión. La cookie protegida lleva una referencia a ese identificador. Es HttpOnly y SameSite=Lax. Fuera de Development se exige HTTPS en la cookie.

Las solicitudes HTTP y las actividades entrantes de Blazor comprueban en una sola consulta que la sesión siga vigente, pertenezca a la cuenta y coincida con el sello de ASP.NET Core Identity. Cada circuito queda ligado a su sesión inicial. Una sesión ausente, caducada, de otra identidad o con sello invalidado requiere volver al acceso antes de ejecutar la acción. Los casos de uso mantienen las comprobaciones por academia y recurso.

«Salir» valida el token antifalsificación y elimina en PostgreSQL la sesión de la cookie antes de retirarla del navegador. Las pestañas que comparten ese inicio de sesión pasan al acceso en su siguiente petición o acción. Los inicios de sesión separados conservan su propio identificador y siguen vigentes. Una recuperación de contraseña cambia el sello y revoca todas las sesiones anteriores de la cuenta. Las solicitudes sin un token antifalsificación válido reciben HTTP 400.

Al iniciar sesión se eliminan los registros vencidos de la misma cuenta. No se guardan IP, dispositivo ni la cookie en la tabla. Los trabajos de Hangfire y los comandos de mantenimiento mantienen sus comprobaciones explícitas de academia y actor.

## Límites operativos

Aplicar la migración `AccountSignIns` antes de actualizar la aplicación. La primera sesión tras la actualización requiere volver a identificarse, ya que las cookies anteriores carecen del identificador persistido. La prueba de carga del piloto debe medir el coste de la consulta. Antes de reabrir el acceso tras restaurar una copia, el procedimiento del bloque 6.5 debe invalidar las sesiones recuperadas.

Fuera de Development, la aplicación exige MFA a las cuentas con una membresía activa de propietario. En Development el acceso por defecto usa contraseña, incluso para cuentas que ya configuraron el autenticador. La opción `Authentication:RequireMfaInDevelopment` activa el flujo de MFA para las pruebas de desarrollo y no puede deshabilitarlo en otros entornos. Si falta el autenticador, la contraseña abre únicamente el flujo de alta y salida. Las solicitudes protegidas y los circuitos exigen una sesión autenticada con el segundo factor. La cookie temporal de verificación queda ligada al sello de seguridad para invalidarla también al recuperar la cuenta. El restablecimiento administrativo local rota el autenticador, vacía los códigos, revoca las sesiones y guarda una auditoría en la misma transacción. [Procedimiento operativo](../13-owner-mfa-recovery.md)
