# Entrega 12.5 — Pulido de gestión académica

Base: AcademyManagement-Source(20270101-125650).zip. Alcance B de interfaz y proyecciones de lectura. Sin migraciones, cambios en validación de matrículas, tarifas, asistencia, permisos, datos demo ni tratamiento económico.

## Aceptación manual en academy_demo

1. **Asistencia.** Abrir ficha de un alumno con sesiones en dos meses. Por defecto todos los meses; seleccionar mes/año y pulsar Consultar mes. El texto y filas corresponden al periodo aplicado. Probar sin coincidencias, cambio diciembre/enero, todos los meses y cambio de año una sola vez. Abrir Ver sesión y Volver al historial: mismo mes. No se modifican marcas.
2. **Tutores.** En ficha con tutores, comprobar margen entre lista y Buscar tutores existentes. Vincular por la vía anterior o cancelar.
3. **Matrícula.** Desde Matrículas o una franja elegir alumno en el diálogo: recorrer hasta una página más allá de los primeros 20, cambiar 10/20/50, buscar sin tildes y por fragmentos, limpiar, probar sin coincidencias y cancelar. Selección por fila, nombre visible y botón Cambiar alumno; cancelar no cambia la selección ni otros campos. Desde ficha del alumno se conserva preselección; desde franja se conservan grupo, fecha y franja. Sin alumno, Revisar muestra error. Revisar una matrícula: datos y vigencia identificados, tabla de franjas, pie separado; volver permite editar sin perder campos. Confirmar sigue validando fechas, capacidad y solapamientos en servidor.
4. **Profesores.** Filtro de estado junto a buscador, margen en ambos lados; cambiar filtro, consultar ficha y volver. Ficha muestra etiquetas y valores diferenciados, estado de acceso y tarifa vigente con moneda. Añadir tarifa con inicio futuro: anterior sigue Vigente, nueva Programada; si se consulta en la fecha de cambio, anterior Finalizada, nueva Vigente. Fin exclusivo: el último día no está incluido. Si no hay tarifa a fecha local, se indica sin inventar una ni reactivar la previa. Comprobar histórico y edición. No cambiar el reloj del equipo.
5. **Catálogos.** En las tres pestañas, márgenes iguales, búsqueda/filtro por estado, categoría en niveles, botón de alta y acciones Editar / Ver tarifas alineadas. Probar retorno e historial de tarifas. Revisar también filtros existentes de Recuperaciones, Grupos/aulas, Usuarios y vistas económicas.
6. **Horario semanal.** Abrir franja con 14 o más alumnos; el diálogo no supera la pantalla, lista desplazable y pie de acciones visible. Comprobar franja vacía, completa y con plazas, editar, cerrar y matricular desde allí. En móvil comprobar que toda la información puede desplazarse y el pie no queda oculto.
7. Probar navegación por teclado (incluido retorno de foco tras selección/cancelación), Edge y Firefox, ancho habitual de escritorio y móvil. No usar datos de alumnos reales.

## Validación técnica

- `dotnet build AcademyManagement.sln -c Release`
- `dotnet test tests/Academy.IntegrationTests -c Release --no-build --filter "FullyQualifiedName~TenantTests|FullyQualifiedName~TeacherActivityTests"`
- `dotnet test tests/Academy.EndToEndTests -c Release --no-build --filter FullyQualifiedName~OwnerChangesAcademyAndRevocationIsEnforcedInOpenPage`
- Regresión completa antes de consolidar versión estable, dada la acumulación de entregas.

Se amplía el recorrido de navegador para consultar meses y regresar, seleccionar alumnos más allá de los primeros 20, buscar sin tildes y comprobar el retorno de foco y la tarifa con moneda. TenantTests cubre límites de vigencia y autorización de la proyección de tarifas.

### Integración de la entrega

- Release de la solución completa con 0 errores y 0 advertencias.
- Las 2 pruebas específicas de integración pasaron con PostgreSQL 16 aislado.
- El recorrido automatizado pasó en Edge. Se mantuvieron sus comprobaciones incorporadas y se omitieron las pasadas visuales adicionales por navegador y tamaño.
- La preparación del recorrido de cancelación elige una fecha libre para evitar colisiones con sesiones ya generadas en la base de pruebas.
- Se conservan los datos de demostración. La regresión completa queda para la consolidación de la versión estable.
