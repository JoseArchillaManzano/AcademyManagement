# Responsive y accesibilidad

## Adaptación al contenido

- Mantener el menú lateral tal como funciona en escritorio, el menú compacto a partir del modo móvil y la navegación inferior del profesor. Verificar que la barra o el menú dejan visibles el contenido, los avisos y el foco.
- Comprobar 390, 768, 1024 y 1440 px, texto ampliado y reflujo. El tamaño de ventana por sí solo sirve como punto de partida. Ajustar el contenido cuando un diálogo, la barra lateral o los datos traducidos reduzcan el ancho útil.
- En listados, priorizar nombre, estado y acción. Conservar acceso a las columnas secundarias mediante un detalle, composición compacta o una región etiquetada con desplazamiento horizontal. Mantener las matrices y cuadrículas anchas dentro de su contenedor.
- En formularios móviles, usar una columna cuando falte espacio, etiquetas visibles y acciones alcanzables incluso al abrir el teclado en pantalla. El diálogo admite desplazamiento interno con cabecera y acciones localizables.
- En calendarios, conservar fechas, horas y nombres legibles. Ofrecer vista de día o agenda en pantallas estrechas. Si hay clases simultáneas, mantener el ancho de los bloques y delimitar el desplazamiento al calendario.

## Teclado, foco y lectura

- Mantener un título principal, orden lógico de encabezados, enlaces con destino comprensible y controles nativos o de MudBlazor. Asociar etiquetas a campos, usar cabeceras de tabla y anunciar el orden actual cuando se ordena.
- Permitir llegar a todas las acciones por teclado. En pestañas, comprobar flechas y selección. En diálogos, mover el foco al abrir, mantenerlo dentro y devolverlo al salir. Escape cumple la política de descarte del formulario.
- Mantener visible el indicador de foco y evitar que quede tapado por cabeceras, menús o barras fijas. Probar zoom al 200 % y reflujo a 320 px en los flujos principales. Permitir desplazamiento bidimensional localizado en tablas o calendarios que lo requieren.
- Usar estado, texto y contraste. Para el texto normal apuntar a 4,5:1 y para texto grande e indicadores no textuales relevantes a 3:1. Verificar combinaciones reales, foco y estados de interacción. Dar espacio suficiente entre objetivos y preferir 44 × 44 px en acciones táctiles frecuentes.
- Asociar los errores a los campos, suavizar los anuncios de progreso y anunciar los errores que impiden continuar sin repetir el aviso en varias regiones. Probar al menos un recorrido con lector de pantalla.
- Verificar la reconexión de Blazor y que los estados de carga se anuncian. El usuario debe poder retomar la tarea o entender qué dato debe revisar.
