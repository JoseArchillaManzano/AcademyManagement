# Fase 6 — Preparación y despliegue piloto

Fase aprobada para comenzar por el bloque 6.1. Cada bloque termina con una revisión del alcance, compilación Release, pruebas de su funcionalidad y registro de las decisiones. La preparación emplea datos sintéticos. El piloto con datos reales requiere aprobación tras la aceptación operativa, de seguridad y de privacidad.

## 6.1 Seguridad y autorización

1. Inventariar rutas, casos de uso, recursos y jobs. Verificar membresía activa, rol y academia del recurso en servidor, incluyendo enlaces directos, exportaciones y cambios de academia con circuito abierto. Añadir una matriz de casos positivos y negativos para propietario, profesor y usuarios sin membresía.
2. Diseñar el alta de MFA del propietario con códigos de recuperación y un procedimiento auditado de recuperación de acceso. Verificar que la protección se exige también tras iniciar sesión, recuperar la cuenta o acceder a una operación sensible.
3. Revisar cookies, caducidad e invalidación de sesiones, bloqueo y limitación de intentos, formularios, antifalsificación, tokens de activación y reconexión de Blazor. Verificar que los registros excluyen secretos y datos innecesarios.
4. Inventariar secretos, rotación y accesos operativos, incluidas migraciones, Hangfire y Data Protection. Validar elevación de privilegios, revocación y separación de credenciales por entorno.

Aceptación mediante pruebas de servidor y navegador, con evidencias de aislamiento, revocación y MFA. Antes del piloto, cada academia debe identificar al operador y el canal de comprobación de identidad conforme al [procedimiento de recuperación de MFA](13-owner-mfa-recovery.md).

## 6.2 Importación y exportación

1. Inventariar columnas y establecer correspondencias desde cuadernos anonimizados o sintéticos. Preparar plantillas Excel versionadas para las entidades aprobadas, distinguir identificadores de origen y referencias ya existentes y documentar campos y formatos.
2. Desarrollar una vista previa que valide tipos, filas, duplicados, relaciones y academia. El propietario revisa errores y cambios previstos antes de confirmar. Probar reintentos, concurrencia y reversibilidad de lotes según la estrategia acordada sin sobrescribir entradas históricas.
3. Exportar información académica y económica según rol, periodo y permisos de recurso. Verificar conciliación con las pantallas, auditoría, minimización de datos y tratamiento de valores interpretables como fórmulas.
4. Definir fecha de corte y conciliar estudiantes, matrículas, tarifas y saldos con el propietario. Conservar evidencia de origen y discrepancias. Acordar el tratamiento de la deuda de apertura y de los movimientos incompletos antes de importar datos económicos. Los registros de origen insuficientes requieren revisión humana.

Aceptación con una plantilla válida, una con errores, una reimportación y un lote reversible o rechazado íntegramente según se acuerde. Comparar totales de prueba con los cuadernos y con Caja, devengo y saldos.

## 6.3 Usabilidad y PWA

1. Inventariar pantallas y compararlas con los prototipos. Priorizar tareas reales de ambos roles, conservar el tema MudBlazor y comprobar navegación, validaciones y estados vacíos, de carga y error.
2. Revisar navegación por teclado, foco en formularios y diálogos, etiquetas de lectores de pantalla, contraste y zoom. Comprobar escritorio, tableta y móvil, incluidos filtros y tablas económicas.
3. Verificar la reconexión del circuito Blazor tras perder red o reiniciar. Mostrar el estado y recuperar el flujo de forma explícita cuando corresponda, con reintentos idempotentes en operaciones sensibles.
4. Incorporar manifiesto y recursos de instalación y comprobar la experiencia PWA en los dispositivos objetivo. Evitar persistir páginas autenticadas y datos privados en caché. Las operaciones requieren conexión.

Aceptación con recorridos de los dos roles, verificación manual de accesibilidad y navegadores objetivo, pérdida de conexión durante una operación y prueba de instalación y actualización.

## 6.4 Infraestructura

1. Completar la prueba Docker pendiente con PostgreSQL, migraciones y Hangfire. Preparar Dockerfile reproducible y Compose de producción, con PostgreSQL en red privada, volúmenes persistentes y runtime con privilegios mínimos.
2. Configurar proxy inverso, HTTPS y WebSockets. Validar encabezados reenviados solo desde proxies de confianza, reinicios, persistencia de claves de autenticación y controles de salud.
3. Entregar un procedimiento de configuración y migraciones con secretos separados, credenciales distintas de runtime y esquema, revisión del SQL, copia previa y comprobación posterior. Probar el despliegue en un entorno aislado y documentar la recuperación ante una actualización fallida.

Aceptación al reconstruir desde versiones fijadas, aplicar una migración sobre una base de prueba y verificar acceso, SignalR, persistencia y trabajos tras reiniciar. Acordar alojamiento, dominio y acceso operativo antes del despliegue.

## 6.5 Copias de seguridad y monitorización

1. Automatizar copias consistentes y cifradas fuera del servidor. Proteger las claves de cifrado y copiar separadamente la configuración y las claves de autenticación necesarias para recuperación. Comprobar integridad, rotación y fallos de subida.
2. Hacer una restauración real en un entorno aislado. Medir pérdida potencial de datos y tiempo de recuperación. Verificar academias, accesos, saldos, cierres y checkpoints de Hangfire con datos sintéticos.
3. Monitorizar disponibilidad, errores, capacidad, copias, jobs fallidos y retrasos de generación. Validar alarmas con fallos simulados y documentar responsables, actualización y recuperación.

Aceptación mediante evidencia de restauración y alertas. Los objetivos propuestos de RPO de 24 horas y RTO de 4 horas deben confirmarse, junto con retención, frecuencia de simulacros y canal de alertas.

## 6.6 Preparación del piloto

1. Preparar academias, usuarios y movimientos exclusivamente sintéticos. Ejecutar una aceptación de extremo a extremo desde alta inicial hasta cierre, corrección, reconexión y restauración.
2. Entregar guías para propietario y profesor, inventario de datos de menores y revisión de minimización, conservación, información a familias y condiciones de proveedores, junto al inventario de licencias. Registrar las decisiones con el responsable correspondiente.
3. Definir ventana de corte, conciliación de saldos, responsables, criterios de puesta en producción, interrupción y recuperación. Hacer una simulación y obtener aprobación expresa para cargar datos reales y desplegar.

Los cobros parciales, devoluciones efectivas, saldos acreedores, portal de familias y funcionalidades comerciales SaaS quedan fuera del piloto.
