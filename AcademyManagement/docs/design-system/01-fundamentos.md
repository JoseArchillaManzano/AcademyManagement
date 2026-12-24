# Fundamentos visuales

## Fuentes de los estilos

| Tipo | Fuente actual | Aplicación propuesta |
|---|---|---|
| Paleta, tipografía base y radio del control | [AcademyTheme.cs](../../src/Academy.Web/Components/Layout/AcademyTheme.cs) | Leer la paleta mediante variables de MudBlazor. Mantener el tema como fuente de los colores base. |
| Composición del shell y estilos base | [app.css](../../src/Academy.Web/wwwroot/app.css) | Centralizar aquí las variables de espaciado, tamaño y bordes reutilizadas por varios componentes. |
| Patrones existentes | [views.css](../../src/Academy.Web/wwwroot/views.css) | Mover el estilo de un componente a su CSS aislado cuando se adopte. Reducir las reglas globales sobre listas, formularios y regiones de estado por incrementos. |
| Estilos específicos | CSS aislado de páginas y componentes | Reservar para composición local, calendarios y ajustes responsive que dependen del contenido. |

Las medidas siguientes documentan la base actual y fijan las prioridades para centralizarla. Incorporar variables al código al adoptar el primer consumidor. Los cambios de tema se comprueban con su alcance real antes de extenderlos.

## Paleta

| Función | Valor | Uso |
|---|---|---|
| Primario | `#245cb6` | Acción principal, enlace y navegación activa |
| Fondo y superficie | `#f4f6fa` y `#ffffff` | Fondo de la aplicación y superficies de lectura |
| Texto principal y secundario | `#17243a` y `#607087` | Contenido, fechas y ayuda |
| Líneas y borde de campos | `#e1e7ef` y `#cdd7e3` | Separadores y contorno de controles |
| Navegación | `#152741` propietario, `#18354a` profesor, `#e3eaf5` texto | Menú por rol |
| Éxito | `#18764f` | Acción completada y estados como Activo o Pagado |
| Advertencia | `#8d580c` | Pendiente o requiere revisión |
| Error | `#a12b37` | Operación rechazada, conflicto o estado Anulado |
| Foco | `#78a7ff` | Base visual existente. Verificar contraste del indicador en cada superficie. |

Las series de gráficos y los bloques por profesor pueden usar colores adicionales. La leyenda y el nombre identifican el dato por sí mismos. Comprobar texto, bordes y foco en el fondo real.

## Tipografía y medidas

| Elemento | Convención propuesta |
|---|---|
| Tipografía | `system-ui`, `Segoe UI`, `sans-serif`. Cuerpo de 14 px con interlínea 1,5. |
| Jerarquía | Título de página de 28 px, 24 px en móvil. Sección de 18 px y subsección de 16 px. Ayuda y estados de 12–13 px. |
| Espaciado | Escala de 4, 8, 12, 16, 20, 24 y 28 px. Usar pasos pequeños dentro de un control y 16–28 px entre secciones. |
| Bordes | Línea de 1 px, radios de 7 px para controles y 12 px para paneles. Indicadores de estado con forma de píldora y texto en una línea. |
| Botones y campos | Unificar la altura habitual en torno a 40–44 px. La variante compacta se reserva para filas densas con área de interacción suficiente. Véanse los objetivos táctiles del [documento de accesibilidad](05-responsive-y-accesibilidad.md). |
| Iconos | Usar los iconos Material que expone MudBlazor. Mantener nombre accesible en botones de solo icono y ocultar los iconos decorativos al lector de pantalla. |

## Estados semánticos

| Estado de ejemplo | Tratamiento |
|---|---|
| Activo | Éxito suave y etiqueta «Activo» o «Activa». |
| Inactivo, histórico | Neutro. Mostrar la etiqueta y permitir la consulta cuando corresponda. |
| Pendiente, vencido, en revisión | Advertencia para seguimiento. Usar la variante de error para vencimiento o bloqueo cuando el flujo ya distinga esa severidad. |
| Aprobado, pagado | Variante de éxito y el texto exacto del estado. Son hitos distintos. |
| Anulado | Variante de error suave y texto «Anulado». Mantener visible su referencia o historial según el módulo. |
| Éxito, advertencia y error de una operación | Aplicar el tratamiento de [mensajes y confirmaciones](04-interaccion.md). |

Cada pantalla conserva los estados y transiciones del dominio. Compartir la representación visual y dejar la traducción del estado en el contexto que conoce su significado.

## Jerarquía de acciones

- Principal: azul relleno (`primary-action` o MudButton Primary Filled); una por contexto de decisión, no una por página entera si hay regiones autónomas.
- Secundaria: superficie blanca y borde neutro para consultar, editar, programar o refrescar. Varias secundarias juntas son válidas si tienen prioridad equivalente.
- Riesgo: rojo de contorno (`danger-action`) para anular, revertir, finalizar o reabrir un cierre; rojo relleno (`danger-confirm`) para la confirmación explícita de la acción de riesgo. No cambiar permisos ni reglas por el color.
- Baja prioridad: texto neutro (`quiet-action`) para cancelar formularios o cerrar diálogos, no para anular registros.
- Usar las variables de tema, conservar foco visible, texto inequívoco y estado deshabilitado. Los botones de acción principal y cancelación van juntos en `form-actions`, fuera de la rejilla de campos. En pantallas estrechas pueden ocupar varias líneas.
- Adoptar por módulo; no recolorear masivamente pantallas validadas ni aplicar reglas globales a todos los botones existentes.
