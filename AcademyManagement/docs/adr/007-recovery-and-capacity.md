# ADR 007 — Recuperaciones y capacidad

Fecha de decisión: 2026-12-06

Estado: aprobado para el MVP.

## Decisión

El derecho pertenece al participante habitual de la sesión de origen. Se conserva un único derecho por origen, con la primera revisión que lo originó cuando procede de una ausencia. Los avisos previos pueden crear el derecho sin revisión de asistencia. La política de concesión se guarda por academia. En la configuración inicial, la falta justificada concede el derecho automáticamente y la no justificada permite concederlo manualmente al propietario o al profesor responsable.

La reserva vincula el derecho con un participante distinto en la sesión de destino. El destino debe ser futuro, del mismo servicio, de la misma duración entera en minutos, de nivel compatible y con plazas disponibles. Puede impartirlo otro profesor. Los grupos sin niveles asociados admiten cualquier nivel compatible con el servicio. Se comprueba el solapamiento con el horario vigente y con otras recuperaciones. Se aplazan las recuperaciones parciales y el derecho carece de caducidad automática.

Un aviso anterior al inicio marca la plaza original como liberada y conserva la participación habitual para facturación. La matrícula, la franja recurrente y la asistencia quedan intactas. El aviso permite reservar antes de que ocurra la clase original. Pasar lista después usa el derecho existente. Revertir el aviso por la vía ordinaria exige que el origen siga siendo futuro, que tenga plaza libre y que el alumno no tenga otro compromiso. Una vez iniciada la sesión, el propietario confirma la incidencia desde la lista y el sistema conserva el aviso en el historial.

## Estados y correcciones

Reservar ocupa la plaza y bloquea el derecho. Asistir consume el derecho. Cancelar antes del inicio libera ambos y deja la reserva en el historial. Una falta a la recuperación deja el derecho pendiente de revisión. El docente responsable del origen o el propietario pueden rehabilitarlo o denegarlo definitivamente. La denegación requiere motivo, conserva la asistencia registrada y se distingue del consumo. La resolución se audita con autor y fecha. La sesión de destino usa el historial ordinario de asistencia. Solo el propietario puede confirmar la corrección que afecte a una recuperación ya asistida. Si un cierre, un cambio incompatible del origen futuro o la retirada de su matrícula invalida un aviso previo, se revoca el derecho y se cancela la reserva futura en la misma transacción. Si el destino ya se realizó, el propietario confirma la incidencia y el historial de destino permanece. La reconciliación vuelve a comprobar la validez del origen. Si la recuperación ya comenzó y sigue reservada, el propietario debe revisar también esa incidencia. Después de rehabilitar un derecho, se admite corregir la justificación de la falta. Un cambio que volvería a bloquear o consumir el mismo derecho se detiene para proteger las reservas posteriores.

## Integridad e impacto

Las operaciones usan transacciones serializables de PostgreSQL, reintentos ante conflictos e índices únicos por derecho activo y por identificador de operación. La comprobación de aforo cuenta matrículas vigentes y reservas activas y descuenta los avisos previos de esa sesión concreta. Si la sesión a retirar o cambiar es el destino de otras recuperaciones, la reconciliación exige reprogramar o cancelar esas reservas. Para detectar solapamientos, se utiliza la ocurrencia materializada cuando existe y se excluyen las canceladas o retiradas. Si falta materializar una ocurrencia, se usa la franja vigente. Al buscar plazas, el profesor solo recibe datos agregados del destino. Los cambios se auditan con usuario, fecha, acción y entidad.

La cuota sigue contando la participación habitual programada. Las recuperaciones no generan cobros, ajustes ni remuneración adicional para una sesión existente.


## Ampliación aprobada — retirada manual (12.7, 01/01/2027)

El propietario puede retirar una recuperación no consumida y disponible, o una recuperación con reserva futura, con motivo de 1–500 caracteres. Se exige el identificador de la reserva que se revisó (o ausencia de reserva); un cambio concurrente no se confirma silenciosamente. Si existe reserva futura, la transacción serializable cancela la reserva y desactiva su participación, registra la anulación del derecho y audita ambas acciones. Los avisos previos cuyo origen aún no empezó se revisan con el flujo de aviso previo; las recuperaciones iniciadas, realizadas o pendientes de revisión siguen el flujo de asistencia/revisión. No hay caducidad automática.

Se conserva el único derecho por origen: `WithdrawnAt` y `WithdrawalReason` son opcionales para registros históricos y obligatorios juntos para una retirada, junto con `IsRevoked`. El autor y fecha se registran en la auditoría. La anulación no se restablece al corregir la asistencia ni al intentar conceder de nuevo el derecho. El estado actual y el historial de estadísticas reconocen los eventos de retirada y cancelación de reserva asociada desde su fecha efectiva. No se modifica la falta, las plazas históricas de origen ni la economía. La migración aditiva `RecoveryWithdrawal` conserva derechos anteriores; la validación técnica se realiza antes del despliegue.
