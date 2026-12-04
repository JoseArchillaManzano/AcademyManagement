# Despliegue y operación

## Desarrollo local
Windows/Visual Studio y .NET 10 SDK, Docker con PostgreSQL. Código ejecutable desde IDE; base de datos en contenedor con volumen. Codex debe verificar `dotnet --info`, `docker version`, `docker compose version`, y crear instrucciones exactas tras generar solución. Comandos orientativos: `docker compose up -d postgres`, `dotnet restore`, `dotnet build`, `dotnet test`, `dotnet run --project src/Academy.Web`. Nombres y parámetros se validarán en Fase 1; todavía no existen servicios ni proyectos ejecutables. Usar user-secrets/env para credenciales; archivo .env.example sin secretos.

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

## Backups y recuperación
Copia diaria consistente de PostgreSQL, cifrada y enviada fuera del servidor; incluir archivos/adjuntos si existen, configuración necesaria y claves protegidas por separado. Probar restauración en entorno aislado y verificar saldos, sesiones y permisos. Objetivos propuestos RPO 24 h y RTO 4 h, no garantizados hasta prueba; valorar PITR o copias más frecuentes para reducir riesgo de pérdida de pagos. Retención y frecuencia de restauraciones a acordar. Monitorizar éxito/fallo y espacio; documentar responsable y procedimiento de incidentes. Un volumen Docker no es un backup.

## Privacidad y piloto
Revisar RGPD/LOPDGDD, minimización de datos, información a familias, base jurídica, conservación, derechos, encargados y contratos de alojamiento; no asumir que estar en UE basta. Revisar licencias NuGet antes de comercialización. Preparar importación con datos mínimos, validar filas, deduplicar con revisión humana y conciliar saldos iniciales con cuadernos; no inventar histórico. Formación y aceptación de propietario/profesores. Antes de incorporar clientes externos, revisar seguridad multi-tenant y RLS, incidentes, soporte y obligaciones comerciales/fiscales. Este documento no es asesoramiento legal ni verificación de proveedor.
