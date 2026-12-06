using Academy.Domain.Academic;

namespace Academy.Web.Components.Layout;

internal static class AttendanceText
{
    internal static string Label(AttendanceStatus status) => status switch
    {
        AttendanceStatus.Present => "Presente",
        AttendanceStatus.Absent => "Ausente",
        AttendanceStatus.Excused => "Ausencia justificada",
        _ => "Sin registrar"
    };
}
