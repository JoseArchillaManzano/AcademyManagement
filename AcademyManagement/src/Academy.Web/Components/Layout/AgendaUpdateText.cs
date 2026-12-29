namespace Academy.Web.Components.Layout;

public static class AgendaUpdateText
{
    public static string Describe(string? issue) => issue switch
    {
        "not-pending" => "El mes ya no tiene una actualización pendiente. Comprueba el estado.",
        "closed" => "Periodo cerrado. Consulta el cierre económico antes de aplicar cambios.",
        "review" => "Periodo histórico o reabierto: revisa las sesiones y obligaciones antes de generar.",
        "historical-finance" => "Sesiones revisadas. Quedan por comprobar las obligaciones económicas.",
        "roster" => "Hay cambios de matrícula que no pudieron aplicarse a las listas. Revisa las clases del periodo.",
        "missing" => "Faltan clases por generar. Revisa la generación del periodo.",
        "recovery" => "Revisa las recuperaciones pendientes o afectadas antes de actualizar las clases.",
        "billing" => "Hay cuotas emitidas afectadas. Revisa el efecto económico antes de actualizar las clases.",
        "settlement" => "Revisa la liquidación aprobada antes de actualizar las clases.",
        "time" => "Revisa las horas de las franjas afectadas por el cambio horario.",
        "capacity" => "Revisa el aforo y las matrículas de las franjas afectadas.",
        "transient" => "La última actualización no pudo completarse. Puedes volver a intentarlo.",
        _ => "Pendiente de actualización."
    };
}
