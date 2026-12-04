# Registro de decisiones pendientes y supuestos

Las decisiones confirmadas están en docs/02. Las siguientes no impiden Fase 1, pero las que afectan a una fase deben resolverse antes de habilitarla en producción. No pedir de nuevo lo ya confirmado.

| Tema | Estado / comportamiento provisional | Resolver antes de |
|---|---|---|
| Precio español | Desconocido; servicio sin tarifa, bloquear emisión | Cobros español |
| Descuentos | Desconocidos; override o ajuste manual, no reglas automáticas | Automatizar descuentos |
| Festivos/cancelaciones docente | Depende del caso; decisión explícita nullable, bloquear aprobación si pendiente | Liquidaciones |
| Baja a mitad de mes | Confirmado manual; definir mecanismo de abono/devolución y saldo acreedor | Cobros reales |
| Cancelación por academia | Festivos/vacaciones no cobrados; otras cancelaciones requieren ajuste/recuperación según caso | Cobros reales |
| Día exacto emisión/vencimiento | Configurable; propuesta día 1 generación borrador, emisión por propietario | Cobros |
| Redondeo | Dos decimales por línea, propuesta midpoint away from zero; validar | Motor económico |
| Pago parcial/anticipado | Diseño base, no práctica confirmada; saldo explícito, no sobreaplicar | Cobros |
| Correcciones y cierre | Ajustes auditados, preservar historia y aceptar cobros posteriores; definir reapertura/reversión y fechas | Cierre/cobros |
| Recuperaciones | Flexible y con hueco confirmado; propuesta sin caducidad/límite, otro profesor compatible permitido; falta a recuperación manual | Recuperaciones |
| Recuperaciones parciales | Minutos en modelo; política de combinación/división de sesiones pendiente | Recuperaciones |
| Compatibilidad educativa | Niveles/subjects configurables; sugerir/validar según academia, excepciones autorizadas; no restringir edad en idiomas | Matrículas |
| Capacidad y aulas | Capacidad por franja/sesión propuesta; aulas opcionales hasta conocer uso | Horarios |
| Remuneración extra/sustitución | Ajustes explícitos; no asumir pago doble ni tarifa real | Liquidaciones |
| Profesores ven su remuneración | Configurable; propuesta deshabilitada hasta autorización | Vista profesor |
| Observaciones/tutores | Datos mínimos y permisos limitados; validar necesidad y retención | Piloto |
| Alojamiento | Local o remoto aún no decidido; VPS europeo recomendado | Despliegue |
| RLS PostgreSQL | Evaluar antes de clientes externos; no confiar solo en EF | Comercialización |
| Licencias/paquetes | Verificar versiones .NET 10 y licencias (QuestPDF, MudBlazor, Hangfire storage, validadores, etc.) | Incorporar dependencia |
| RPO/RTO y retención | 24 h / 4 h objetivos propuestos; retención por acordar | Piloto |
| Facturación fiscal | MVP control interno de cobros, no asumir cumplimiento fiscal; revisar si se requiere emisión fiscal | Uso fiscal/comercial |
| Nombre/logotipo | AcademyManagement nombre técnico provisional | Branding |

## Cambios de diseño respecto a propuestas anteriores
- No cuota fija por cuatro semanas ni por asistencia efectiva; confirmado calendario real.
- No tarifa escalonada/bonos en MVP; precio por hora configurable.
- No fichaje diario de profesor; horas programadas remunerables.
- Profesor por franja y por sesión, no exclusivamente por grupo.
- Recuperación separa derecho de reserva; conserva ausencia original.
- Multi-tenant lógico desde inicio, sin suscripciones comerciales.
- PWA instalable sin offline; Interactive Server como propuesta técnica.

## Decisiones técnicas nuevas de esta documentación
Intervalos semiabiertos, claves de origen, OperationId, estado nullable de remuneración pendiente, tipos numeric, estados de reserva y reglas de bloqueo son concreciones de diseño propuestas para que Codex pueda trabajar. Revisarlas en fase correspondiente y documentar cambios; no representan nuevas políticas de negocio aceptadas. El modelo es lógico, no SQL ni migración probada.
