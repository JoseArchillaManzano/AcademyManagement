using System.Globalization;
using Academy.Domain.Academic;

namespace Academy.Web.Components.Layout;

internal static class AttendanceText
{
    internal static bool MatchesStudent(string name, string search) =>
        CultureInfo.GetCultureInfo("es-ES").CompareInfo.IndexOf(name, search.Trim(),
            CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0;

    internal static string Label(AttendanceStatus status) => status switch
    {
        AttendanceStatus.Present => "Presente",
        AttendanceStatus.Absent => "Ausente",
        AttendanceStatus.Excused => "Ausencia justificada",
        _ => "Sin registrar"
    };
}
