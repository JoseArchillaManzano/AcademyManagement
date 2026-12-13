# ADR 016 · Cancelación puntual de una clase

El propietario puede cancelar una clase programada que todavía no haya comenzado, desde su detalle en Agenda. La revisión previa muestra el efecto sobre alumnos, recuperaciones y remuneración. El servidor comprueba de nuevo los bloqueos y el impacto al guardar. Repetir una cancelación conserva el primer motivo, autor e instante.

La transacción conserva la sesión y el horario semanal. Actualiza la facturabilidad, la auditoría, los borradores existentes de los alumnos y el profesor afectados y los derechos de recuperación. Devuelve a disponible los derechos reservados para esa clase e invalida los avisos anticipados originados en ella y sus reservas futuras. Una recuperación ya iniciada, consumida o pendiente de revisión exige resolver el histórico antes de cancelar. Las clases canceladas se mantienen al regenerar la Agenda.

Se reutilizan el bloqueo del periodo, el cálculo de borradores y las decisiones de remuneración. Una cuota emitida con una línea de la clase bloquea el guardado, igual que una liquidación aprobada o un periodo cerrado. Los ajustes manuales actuales no identifican una sesión, por lo que un ajuste aislado no desbloquea la operación. Quedan aplazados los ajustes vinculados a una sesión, la cancelación con cargo y recuperación compensatoria y un flujo específico de corrección de clases ya iniciadas.
