# Despliegue y operación

## Desarrollo local
El [README](../README.md) contiene las instrucciones de la Fase 1 para .NET 10, PostgreSQL, configuración local mediante secretos, migraciones, bootstrap y ejecución de pruebas. El proyecto Compose de desarrollo publica PostgreSQL únicamente en el bucle local, puerto 5433.

## Producción
Alojamiento no decidido. VPS europeo recomendado para acceso remoto y futuras academias, o mini-PC Linux local si se prefiere acceso LAN y tolerancia a caída de Internet. Misma aplicación Docker Compose; acceso remoto local mediante VPN si necesario, no abrir PostgreSQL a Internet. Un VPS de 2 vCPU/4 GB RAM y 10–20 EUR/mes como estimación de piloto no verificada; dimensionar con carga real. Proveedores a comparar al decidir, no contratar automáticamente.

```mermaid
flowchart LR
  Clients[PC / móvil / tableta] -->|HTTPS| Caddy
  Caddy --> Web[ASP.NET Core + Blazor + Hangfire]
  Web --> DB[(PostgreSQL privado)]
  DB --> Backup[Proceso de copia]
  Backup --> External[Almacenamiento externo cifrado]
```

Contenedores web, postgres, proxy Caddy y proceso de backup; redes privadas, volúmenes persistentes de DB y claves ASP.NET Data Protection (persistir y proteger); certificados HTTPS, proxy con WebSocket y forwarded headers de confianza. Firewall con solo puertos necesarios, SSH restringido, usuarios sin root donde sea viable, credenciales distintas por entorno. DB no publicada en producción; rol runtime de mínimos privilegios separado del de migración. Health checks, límites de recursos, rotación logs y actualizaciones de seguridad. Autenticación individual, MFA propietario, cookies seguras y protección CSRF según flujo. Hangfire dashboard restringido. No cachear páginas autenticadas en PWA.

## Migraciones y releases
Construir imagen reproducible, versionar migraciones, revisar SQL y copia previa, aplicar migración autorizada, desplegar y verificar salud/flujo crítico. Plan rollback de app y compatibilidad DB; no revertir esquema destructivamente sin plan de datos. Separar desarrollo, pruebas y producción. GitLab CI o GitHub Actions según repositorio, sin credenciales en Git. No usar datos de menores en entornos de prueba sin proceso adecuado.

La aplicación web requiere el runtime ASP.NET Core 10.0.16 o posterior dentro de .NET 10. Comprueba el runtime instalado en Windows y el de la imagen de producción. La verificación de una versión incluye la auditoría de paquetes directos y transitivos de la solución. Véanse [CVE-2026-136581](https://github.com/advisories/GHSA-47j5-f64q-w7xc), [CVE-2026-133289](https://github.com/advisories/GHSA-fq9x-gv3c-8fxr) y [CVE-2026-136568](https://github.com/advisories/GHSA-rqwp-67g9-2w53).

## Automatización de Agenda con Hangfire

La instalación local en Windows y el futuro Compose de producción deben registrar la configuración y pasar esta comprobación de aceptación.

1. Aplica las migraciones, da de alta la academia y confirma su GUID y la cuenta activa con rol Propietario que ejecutará las tareas. Configura la conexión PostgreSQL con el mecanismo protegido del entorno.
2. Configura `SessionAutomation__Enabled=true`, `SessionAutomation__Academies__0__AcademyId` y `SessionAutomation__Academies__0__OwnerEmail`. Comprueba que cada academia use un índice distinto. Configura `SessionAutomation__Academies__0__DraftDay` entre 1 y 28 si procede y `SessionAutomation__Academies__0__ExpensesEnabled=true` si la academia utiliza gastos recurrentes. En desarrollo pueden usarse las claves equivalentes con dos puntos mediante [User Secrets](../README.md#programación-diaria-de-sesiones).
3. Proporciona la misma configuración a las réplicas que compartan la base. El primer arranque y las actualizaciones de Hangfire deben poder preparar su esquema `hangfire`. Verifica esos permisos con el rol de instalación previsto y limita los del rol habitual a las operaciones necesarias después de preparar el esquema. La aceptación con el rol de mínimos privilegios forma parte del piloto con Compose.
4. Reinicia la aplicación y comprueba la ejecución de mantenimiento y la reconciliación periódica por academia. En una instalación de aceptación, genera un cambio sintético de horario o matrícula y verifica que Agenda muestra el periodo pendiente y que Hangfire lo procesa. Repite con un reinicio entre el registro y la ejecución. Comprueba los borradores y gastos si están habilitados, y revisa errores, tareas pendientes y antigüedad de los puntos de avance.
5. Tras restaurar PostgreSQL, conserva el esquema de Hangfire y la cola de Agenda. Para periodos anteriores al primer arranque y periodos reabiertos, el propietario debe revisar el histórico, generar las sesiones y revisar por separado las obligaciones económicas pendientes. Comprueba ambos pasos en la aceptación del piloto.

## Backups y recuperación
Copia diaria consistente de PostgreSQL, cifrada y enviada fuera del servidor; incluir archivos/adjuntos si existen, configuración necesaria y claves protegidas por separado. Probar restauración en entorno aislado y verificar saldos, sesiones y permisos. Objetivos propuestos RPO 24 h y RTO 4 h, no garantizados hasta prueba; valorar PITR o copias más frecuentes para reducir riesgo de pérdida de pagos. Retención y frecuencia de restauraciones a acordar. Monitorizar éxito/fallo y espacio; documentar responsable y procedimiento de incidentes. Un volumen Docker no es un backup.

## Privacidad y piloto
Revisar RGPD/LOPDGDD, minimización de datos, información a familias, base jurídica, conservación, derechos, encargados y contratos de alojamiento; no asumir que estar en UE basta. Revisar licencias NuGet antes de comercialización. Preparar importación con datos mínimos, validar filas, deduplicar con revisión humana y conciliar saldos iniciales con cuadernos; no inventar histórico. Formación y aceptación de propietario/profesores. Antes de incorporar clientes externos, revisar seguridad multi-tenant y RLS, incidentes, soporte y obligaciones comerciales/fiscales. Este documento no es asesoramiento legal ni verificación de proveedor.
