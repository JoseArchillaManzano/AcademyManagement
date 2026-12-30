# Entrega 12 — Usabilidad general

## Alcance

Incremento de presentación y navegación sobre la entrega 11 integrada. No introduce nuevas reglas de facturación, asistencia, cancelación, recuperación, calendario, pagos ni autorización. No cambia servicios de persistencia, modelo, migraciones, datos de demostración ni trabajos automáticos.

- **Recuperaciones:** resumen global de los derechos accesibles al usuario, filtro de estado, búsqueda tolerante a tildes por alumno/grupo y 10/20/50 filas. Se priorizan estado y acciones; en móvil la fecha, grupo, reserva e historial se agrupan bajo el alumno. Buscar sesiones, reprogramar, cancelar, revisar historial y resolver una ausencia de recuperación se abren en diálogos. Las acciones conservan la selección de consulta en la misma página. La vuelta desde la sesión original recupera el filtro de estado, pero no la búsqueda libre ni la página (no se introduce estado persistente con nombres de alumnos en la URL).
- **Historial de nivel:** tabla por curso, acceso a corregir un curso existente, selección del nivel ya registrado cuando sigue activo, explicación del alcance de la corrección. Los formularios de alta del catálogo se abren bajo demanda y validan junto al campo. Crear un curso o nivel no asigna automáticamente un registro al alumno: se guarda expresamente.
- **Datos de contacto:** datos del alumno diferenciados de tutores compartidos, tabla de tutores con búsqueda/paginación y diálogos de alta/edición. Se conserva el aviso de que editar un tutor vinculado puede repercutir en otras fichas. El alta sigue creando el vínculo según el flujo existente.
- **Configuración y navegación:** Recuperaciones queda en el bloque académico del propietario y sigue accesible al profesor. Configuración separa los datos de academia, políticas/permisos, mantenimiento y cuentas docentes. Asignar acceso docente no equivale a crear una ficha con tarifas. La política de recuperaciones explica el efecto de la opción elegida y permite descartar la selección.
- **Cuotas y liquidaciones:** aclaración de que preparar/recalcular guarda borradores, emitir crea obligaciones y cobrar registra un movimiento independiente; aprobar liquidación confirma horas remunerables, tarifas y ajustes, no un pago.

## Aceptación manual

Usar la academia sintética persistente `academy_demo`. La entrega 11 tiene su propia guía (22-festivos-impacto-aceptacion.md); comprobarla antes o junto con esta, sin limpiar la base ni resembrar datos reales.

### 1. Recuperaciones (propietario y profesor)

1. Entrar desde el menú académico (o desde los accesos del profesor). Verificar que los indicadores cuentan todos los derechos visibles, no solo el resultado filtrado, y que las etiquetas coinciden con las reservas existentes.
2. Buscar un alumno por su nombre sin tilde, usar el filtro Disponible, Reservada, Pendiente de revisión y Asistida. Verificar vacío, limpieza de búsqueda y cambio 10/20/50; el paginador mantiene el filtro.
3. En un derecho disponible, Buscar sesiones. Comprobar alumno, sesión original, minutos y opciones compatibles. Seleccionar una sesión y volver sin confirmar: no aparece una nueva reserva. Reabrir y confirmar: la acción cambia a reprogramar/cancelar cuando proceda.
4. Si hay una reserva futura, reprogramarla y comprobar que la anterior no se sustituye hasta confirmación. Cancelarla y consultar el historial en el diálogo. Probar también el caso sin sesiones compatibles.
5. Con un derecho de recuperación pendiente de revisión, comprobar que rehabilitar y denegar tienen confirmaciones diferentes; denegar requiere motivo. No cambiar permisos ni reglas en servidor.
6. Ver sesión original y volver a recuperaciones. Se conserva el filtro de estado; las demás rutas de Pasar lista deben seguir devolviendo al origen habitual. Comprobar también acceso docente limitado a su ámbito y rechazo de operaciones no permitidas.

### 2. Ficha del alumno

1. Abrir Historial de nivel. La tabla muestra cursos y niveles; Corregir nivel selecciona los datos existentes. Cambiar curso y verificar que no arrastra el nivel de otro curso.
2. Nuevo curso académico: intentar añadir vacío o con fecha final no posterior a inicio; errores junto a los campos. Cancelar y volver a abrir. Crear un curso de prueba; comprobar que se selecciona pero no se registra nivel automáticamente. Crear un nivel con Nuevo nivel, seleccionar y guardar. Verificar historial, corregir el nivel del mismo curso y comprobar que no se duplica.
3. Abrir Datos de contacto. Diferenciar correo/teléfono del alumno de los tutores. Editar un tutor, probar email incorrecto, cancelar sin guardar y confirmar que no hubo cambio. Guardar un contacto correcto. Crear un tutor sin nombre (error), luego con nombre, y completar su contacto. Confirmar que los tutores compartidos conservan el comportamiento existente.

### 3. Configuración y explicaciones

1. Abrir Configuración y Usuarios desde el menú. Comprobar que se conserva Guardar nombre, enlaces a los permisos/políticas y mantenimiento. No asignar una cuenta real durante la prueba.
2. Abrir Política de recuperaciones; cambiar selección, leer el efecto, descartar. Si se guarda una política de prueba, restaurar la anterior.
3. Consultar Preparar cuotas y una liquidación en borrador: las explicaciones distinguen preparar, emitir, cobrar y aprobar/pagar. No se realizan movimientos por consultar estas vistas.

### 4. Presentación

Comprobar el flujo en escritorio y móvil (390 px), y las anchuras intermedias 768/1024 cuando haya problemas. Verificar que no hay desplazamiento horizontal de página, que las tablas pueden desplazarse dentro de su región y que los diálogos muestran sus botones. Usar teclado y comprobar foco al abrir/cerrar, contraste y lectura de estados; estos puntos quedan pendientes de aceptación visual. Los diálogos bloquean cierre por fondo/Escape y ofrecen Cancelar/Volver; cerrar un editor o selector sin confirmar descarta únicamente lo no guardado.

## Validación técnica

Nivel B (flujo de UI; reglas y servicios sin cambios). Adaptado el recorrido existente de `AccessFlowTests` para comprobar contactos inválidos, cancelación, alta de catálogo, corrección, búsqueda y filtros de recuperaciones, navegación de retorno y confirmación de reservas. Compilar Release, ejecutar el recorrido académico de navegador en Edge y Firefox, y las pruebas específicas de recuperaciones, asistencia y permisos ya existentes. No es necesario repetir toda la regresión únicamente por estilos/textos si la base integrada de la 11 ya pasó las comprobaciones y no se cambian servicios; ampliar si se detecta un fallo transversal o antes de marcar una versión estable. La ejecución de compilación y pruebas está pendiente en Codex (el entorno de preparación no tiene SDK .NET).

### Verificación local de la integración

El parche de la entrega 12 se aplicó sin conflictos sobre la 11. La solución compiló en Release con 0 errores y 0 advertencias. Pasaron 16 pruebas específicas de recuperación, asistencia y permisos en PostgreSQL 16 aislado. El recorrido académico de Edge pasó antes de la regresión.

Se ejecutó una regresión completa porque la verificación económica de la entrega 11 estaba aplazada. Pasaron 90 de 91 pruebas, sin omisiones, incluidas las 69 pruebas de integración. El recorrido de navegador agotó la espera al pulsar «Reabrir periodo» tras cambiar el ancho de la pantalla. Se conservó la comprobación responsive y se activó la acción con teclado. Se amplió también el tramo de Firefox para cubrir Contactos, Historial de nivel y Recuperaciones. La repetición de ese único caso pasó en Edge y en el tramo académico de Firefox.

Las pruebas usaron bases aisladas. Los datos de demostración se conservaron. La aceptación visual manual sigue pendiente.
