# MFA del propietario y recuperación operativa

## Alta y uso habitual

Fuera de Development, una cuenta con una membresía activa de propietario en una academia activa necesita MFA para entrar en la aplicación. Para ensayar este flujo en Development, configura `Authentication__RequireMfaInDevelopment=true` antes de arrancar. Tras validar su contraseña, la página de configuración permite introducir la clave manualmente en una aplicación autenticadora y confirmar un código de seis cifras. La pantalla siguiente muestra diez códigos de recuperación una sola vez. Hay que guardarlos en un lugar privado separado del autenticador. Al terminar el alta, el propietario inicia sesión de nuevo con contraseña y autenticador o con un código de recuperación de un solo uso.

La cuenta de acceso es global. Si una persona es propietaria de una academia y profesora de otra con la misma cuenta, debe completar la verificación en dos pasos antes de acceder con esa cuenta. Las membresías y los permisos de las academias siguen independientes.

## Identidad y autorización del operador

Antes de usar el procedimiento en una academia, acordar con el propietario quién es el operador autorizado y registrar por un canal privado un medio de verificación independiente del correo de inicio de sesión. El operador debe responder por el canal previamente registrado, comprobar la identidad de la persona afectada y anotar una referencia del incidente en el registro privado de operación. Un correo entrante o un número de teléfono facilitado durante el incidente no son por sí solos una verificación. Si no puede completar la comprobación acordada, no ejecutar el comando. Si también se perdió la contraseña, tramitar su recuperación por el flujo de cuenta existente.

El responsable del despliegue concede acceso al comando a operadores autorizados en el entorno de ejecución. En Windows, utilizar una sesión de mantenimiento nominativa. En Docker, ejecutar el comando desde el host por el administrador autorizado o mediante una tarea operativa de argumentos limitados. El procedimiento administrativo no concede una cuenta ni una membresía en la aplicación y no consulta ni exporta información académica o económica. La administración del host, Docker y PostgreSQL se controla por separado. Dar acceso general al grupo de Docker o a un shell del contenedor permite realizar otras operaciones y requiere permisos de infraestructura propios.

## Ejecución en Windows

Con la base de desarrollo o de la instalación local correcta configurada y migrada, ejecutar desde la carpeta que contiene la solución:

```powershell
dotnet run -c Release --project src/Academy.Web -- reset-owner-mfa academia propietario@example.invalid
```

## Ejecución en Docker

Desde el host y con el servicio y la ruta del binario correspondientes al despliegue:

```sh
docker compose exec web dotnet Academy.Web.dll reset-owner-mfa academia propietario@example.invalid
```

La imagen y el Compose de producción se definirán en el bloque 6.4. El comando requiere entrada interactiva en ambos entornos. Introducir la referencia privada de la verificación, un motivo sin credenciales y la confirmación literal que muestra el comando. Comprobar el resultado y anotar el cierre del incidente en el canal privado de operación. Usar cuentas y academia sintéticas en los ensayos.

## Resultado y comprobación

El comando exige una membresía de propietario activa en la academia indicada. Guarda en una sola transacción el operador del entorno, la academia, el usuario, el instante, la referencia y el motivo. Revoca el autenticador, los códigos de recuperación y todas las sesiones de la cuenta. Las credenciales y los códigos quedan fuera de la salida y del registro de auditoría. El comando no genera una sesión ni devuelve la clave nueva.

El propietario vuelve a introducir su contraseña, configura un autenticador nuevo y completa la verificación en el siguiente inicio de sesión. Hasta entonces solo puede completar el flujo de alta. Los intentos desde pestañas anteriores vuelven al acceso. No compartir la clave TOTP, la contraseña ni los códigos con el operador.
