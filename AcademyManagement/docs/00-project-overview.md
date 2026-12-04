# Visión y alcance

Sustituir los cuadernos de alumnos y cobros por una aplicación de gestión integral. Academia piloto de 50–100 alumnos; profesores y propietario como usuarios iniciales. Grupos de refuerzo general hasta 2º ESO, ciencias 3º–4º ESO, inglés y español de cualquier edad; dentro de un grupo pueden coexistir cursos y asignaturas. Horarios fijos por alumno; puede asistir a varios grupos.

## Confirmado
Cuotas por horas programadas facturables del calendario real, sin festivos/vacaciones; altas a mitad de mes por sesiones restantes; bajas con ajuste manual; pago a principio de mes en efectivo, transferencia o Bizum. Profesor remunerado por horas programadas aunque no asista ningún alumno. Recuperaciones flexibles, preferentemente justificadas, por plazas libres; profesor puede reservar. Blazor + MudBlazor. Posibilidad de vender a otras academias.

## Diseño adoptado como base
Web responsive instalable PWA (sin offline inicial), monolito modular multi-tenant, PostgreSQL, historial económico, roles por academia. Español y EUR inicialmente; zona horaria configurable (Europe/Madrid para piloto). Acceso local o remoto mediante mismo despliegue. VPS europeo recomendado pero no contratado ni decidido.

## MVP
Identidad/tenancy, alumnos/tutores, profesores, servicios, tarifas, grupos, horarios, matrículas, calendario, sesiones, cuotas, pagos, asistencia, recuperaciones, liquidaciones, gastos, estadísticas, auditoría, copias, importación/exportación básica y despliegue piloto. Recepción prevista aunque no se use inicialmente; administración de plataforma mínima.

## Fuera del MVP
Portal familias, WhatsApp y email automáticos, pagos online/banca/domiciliación, bonos, descuentos automáticos complejos, apps nativas, sincronización offline, autoservicio SaaS, suscripciones comerciales y múltiples sedes. No es un software de nómina ni contabilidad fiscal certificada. Justificantes internos de pago no equivalen automáticamente a facturas fiscales.

## Éxito
El propietario puede registrar matrícula, cobrar y consultar deudas sin papel; profesor pasa lista y reserva recuperación desde móvil; cuotas y costes reproducibles y auditables; separación demostrable entre academias; restauración probada antes de uso real.
