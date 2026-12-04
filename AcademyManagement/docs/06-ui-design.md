# Diseño de interfaz y navegación

Interfaz en español, responsive, MudBlazor, estilo limpio con menú lateral escritorio y menú compacto móvil. Priorizar tareas rápidas, contraste suficiente, texto además de color para estados, teclado y foco en diálogos. Todos los ejemplos son ficticios. No se requieren imágenes externas ni branding definitivo.

## Propietario (escritorio)
```text
┌──────────────────── Academia / organización ───────────── Mes ▾ · Perfil ┐
│ Inicio             │ Alumnos activos | Cuotas mes | Cobrado | Pendiente   │
│ Alumnos            │ Coste docente   | Gastos     | Resultado previsto    │
│ Profesores         │ Gráfico ingresos/gastos por mes                       │
│ Servicios y grupos │ Próximas sesiones y avisos                             │
│ Calendario         │ Impagos · faltas sin registrar · recuperaciones       │
│ Matrículas         │                                                        │
│ Asistencia         │                                                        │
│ Recuperaciones     │                                                        │
│ Cobros             │                                                        │
│ Liquidaciones      │                                                        │
│ Gastos / Estadísticas / Configuración                                       │
└────────────────────────────────────────────────────────────────────────────┘
```

| Ruta propuesta | Vista y acciones |
|---|---|
| /login | Login, recuperación cuenta, MFA donde proceda |
| / | Dashboard, selector periodo, indicadores y acceso a tareas |
| /students | Tabla nombre/curso/grupos/cuota/estado, búsqueda/filtros, alta |
| /students/{id} | Pestañas datos/tutores, matrículas, pagos, asistencia, observaciones; baja sin borrar |
| /teachers | Fichas, horarios, tarifa e historial; cuenta opcional |
| /services | Servicios y tarifa por hora con vigencia; niveles/asignaturas |
| /groups | Tarjetas o tabla, profesor/franjas, ocupación por franja, aula y capacidad |
| /calendar | Semana/día, filtros, colores por servicio, cierres, cancelación/traslado/sustitución |
| /enrollments | Asistente alumno → grupos → días y horas → fecha → resumen importe → confirmar |
| /attendance | Sesiones, filtros, lista esperada y estados; sin registrar visible |
| /recoveries | Créditos pendientes, reservas, completadas, huecos compatibles y botón reservar |
| /billing | Mes/año, total emitido/cobrado/pendiente, filtros todos/pendientes/parciales/pagados/vencidos; vista previa/generar/emitir; detalle por sesión |
| /billing/annual | Matriz alumnos × meses curso, símbolos y texto, click abre deuda/historial |
| /billing/cash | Cobros por fecha y método, totales y correcciones |
| /settlements | Profesor/mes, horas programadas remunerables, cancelaciones pendientes, importe y aprobación/pago |
| /expenses | Categorías, recurrentes y puntuales, fecha de gasto/pago |
| /statistics | Filtros periodo, ingresos previstos/devengados/cobrados, margen directo, caja, ocupación/asistencia, altas/bajas |
| /settings | Academia, usuarios/roles, calendario académico, políticas y cierre |
| /platform | Administración de organizaciones, restringida |

## Cobro rápido
```text
Cobros | Enero 2027 ▾      [Generar borradores] [Emitir]
Emitido 4.000 € | Aplicado 3.000 € | Pendiente 1.000 €
[Buscar alumno] [Todos | Pendientes | Pagados]
Alumno       Cuota    Abonado    Pendiente    Estado     Acción
Lucía G.     98,00    0,00       98,00        Pendiente  [Cobrar]
Pablo M.     48,00    20,00      28,00        Parcial    [Cobrar]
```
Diálogo: alumno, cuotas seleccionadas, importe recibido (predeterminado saldo), fecha, método efectivo/Bizum/transferencia, referencia opcional, confirmar/cancelar. Mostrar resultado solo tras éxito servidor. Justificante PDF opcional, no factura fiscal. Objetivo de uso habitual ~10 s, no SLA probado. Vista anual con estado sin cuota distinto de pendiente; mes futuro distinto de deuda.

## Profesor (móvil)
```text
Mi jornada                 Perfil
Hoy: 3 clases · 3 h
16:00–17:00 Refuerzo ciencias (7 alumnos) ✓
17:00–18:00 Refuerzo ciencias (8 + 1 rec.) [Pasar lista]
18:00–19:00 Refuerzo ciencias (6 alumnos)
Inicio | Horario | Alumnos | Recuperar
```
Menú adicional Mi horas/Mis liquidaciones si habilitado. Pasar lista: título y fecha, contadores, marcar todos presentes, cada fila nombre/nivel/tipo habitual o recuperación, botones Presente/Ausente/Justificada, sin registrar inicial, guardar con feedback. No confundir no registrado con falta. Recuperación: alumno y minutos pendientes → huecos compatibles → confirmar reserva; mostrar si última plaza ya ocupada y refrescar. Profesor no ve cobros ni salarios ajenos.

## Interacciones generales
Confirmación de acciones económicas, aviso de cambios no guardados, errores de validación cercanos a campo, reintento seguro, estado de reconexión Blazor y formularios que no dupliquen operaciones. Tablas paginadas, scroll horizontal o tarjetas en móvil. Calendario muestra solapes y plazas libres. Dashboard distingue ingresos previstos de caja y resultado antes de impuestos. Mockups son guías, no diseños pixel-perfect ni componentes ya implementados.
