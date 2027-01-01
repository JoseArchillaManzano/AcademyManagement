# Entrega 12.8 — Usuarios y acceso docente

Base exacta: AcademyManagement-Source(20270101-165548).zip. Impacto C (autorización, autenticación, escritura entre contextos y revocación). No hay migraciones nuevas. No modifica la economía ni la agenda.

## Validación manual

1. Entrar con el correo y contraseña de un propietario existente, con MFA si está configurado. No debe cambiar su flujo. Abrir la ficha de un profesor con un correo de prueba pendiente o activo. Cuenta de acceso se muestra separada de Datos personales. Pulsar Retirar acceso, cancelar y comprobar que sigue vinculado. Confirmar una retirada: debe mostrar Sin acceso, sin cambiar nombre, estado de ficha, correo de contacto, teléfono, grupos, tarifa ni pagos.
2. En la misma ficha, Dar acceso y escribir un identificador sin correo, p. ej. `profesor.prueba`. Probar primero un nombre con espacios, uno duplicado (incluidas mayúsculas) y un usuario retirado: deben rechazarse sin perder la ficha ni generar otra membresía. Usar una cuenta nueva; estado Pendiente de activación, nombre visible en Usuarios. Crear otro profesor con alias distinto y sin correo: ambos deben coexistir.
3. Como operador local, emitir el código de activación usando el nombre de usuario (terminal privada y entorno de demostración):

   ```powershell
   dotnet run -c Release --no-build --project src/Academy.Web -- issue-token profesor.prueba
   ```

   El profesor abre Activar o recuperar mi cuenta, escribe el usuario y código, establece su contraseña y entra con el mismo alias. Probar también el alias con mayúsculas y acceso con un correo anterior. Verificar que la recuperación de contraseña mantiene los controles de código, caducidad e invalidación de sesiones existentes. No compartir códigos ni contraseñas en registros.
4. Mantener una pestaña abierta como profesor. Retirar su acceso desde otra sesión de propietario. Comprobar que la siguiente acción no permite acceder ni escribir datos de la academia; si no tiene otra membresía activa debe volver al login e impedirse un nuevo acceso y una activación. La identidad global sigue registrada. Si tiene acceso legítimo a otra academia o rol Owner, comprobar que solo pierde la membresía Teacher de la academia afectada.
5. En Usuarios, asignar una cuenta docente sin ficha y retirarla; comprobar que aparece en el historial plegable de cuentas desactivadas. Para una cuenta activa sin ficha, vincularla desde la ficha con el mismo alias. Si otra pestaña la vincula antes de confirmar la retirada de cuenta sin ficha, la confirmación obsoleta no debe desvincularla.
6. Simular dos pestañas del propietario sobre la misma ficha: retirar en la primera, asignar otro usuario, intentar confirmar la retirada antigua en la segunda. La versión desactualizada debe impedir la retirada de la nueva cuenta. Un profesor no puede acceder a la gestión de usuarios ni realizar la operación.
7. Probar diálogos, búsqueda, filtro, paginación, cancelar y confirmar con teclado y en 390/768/1440 px. No usar datos de alumnos ni profesores reales.

## Pruebas y estado

```powershell
dotnet build AcademyManagement.sln -c Release
dotnet test tests/Academy.IntegrationTests -c Release --no-build --filter "FullyQualifiedName~TeacherAccountTests|FullyQualifiedName~TenantTests|FullyQualifiedName~TeacherActivityTests|FullyQualifiedName~TeacherSettlementTests"
dotnet test tests/Academy.EndToEndTests -c Release --no-build --filter FullyQualifiedName~OwnerChangesAcademyAndRevocationIsEnforcedInOpenPage
dotnet test AcademyManagement.sln -c Release --no-build
```

Se añade una prueba específica de PostgreSQL para alias sin correo, normalización, colisión, activación, revocación de cuenta vinculada y sin ficha, pertenencia y permiso, concurrencia, histórico y conservación de ficha/otras membresías. El recorrido de navegador usa alias mediante emisión y recuperación de código, verifica el login por alias, la retirada, la no reasignación y la siguiente sesión. Los accesos previos del propietario con correo y MFA permanecen en la regresión. Integración verificada con la solución completa en Release (0 errores y 0 advertencias) y 11 pruebas específicas superadas en PostgreSQL 16 aislado. Se conservaron los datos de demostración. El recorrido de navegador y la regresión completa quedan para la validación conjunta.
