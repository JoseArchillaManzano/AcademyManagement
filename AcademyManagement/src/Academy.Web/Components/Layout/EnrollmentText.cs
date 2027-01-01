using System.Globalization;
using Academy.Infrastructure.Persistence;

namespace Academy.Web.Components.Layout;

internal static class EnrollmentText
{
    private static readonly CultureInfo Spanish = CultureInfo.GetCultureInfo("es-ES");

    internal static string Dates(DateOnly start, DateOnly? end) =>
        $"{start:dd/MM/yyyy} – {end?.ToString("dd/MM/yyyy") ?? "sin fecha de fin"}";

    internal static string Day(DayOfWeek day) => Spanish.DateTimeFormat.GetDayName(day);

    internal static string Slot(EnrollmentSlot slot) =>
        $"{Day(slot.Day)} {slot.Start:HH:mm}–{slot.End:HH:mm} · {Dates(slot.From, slot.To)}";
}
