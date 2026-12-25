using System.Globalization;
using Academy.Domain.Teachers;
using Academy.Infrastructure.Persistence;

namespace Academy.Web.Components.Layout;

public static class TeacherSettlementText
{
    private static readonly CultureInfo Spanish = CultureInfo.GetCultureInfo("es-ES");

    public static string Unit(string currency) => currency == "EUR" ? "€" : currency;

    public static string Money(decimal? value, string currency) =>
        value is decimal amount ? $"{amount.ToString("N2", Spanish)} {Unit(currency)}" : "Pendiente";

    public static string Duration(int minutes) => minutes < 60 ? $"{minutes} min" :
        minutes % 60 == 0 ? $"{minutes / 60} h" : $"{minutes / 60} h {minutes % 60:00} min";

    public static string Rate(decimal? value, string currency) =>
        value is decimal rate ? $"{rate.ToString("0.00##", Spanish)} {Unit(currency)}/h" : "—";

    public static string Status(TeacherSettlementSummary row)
    {
        if (row.ApprovedAt is null) return row.Total is null or < 0 ? "En revisión" : "Borrador";
        if (row.Paid > 0) return "Pagada";
        return row.Total == 0 ? "Aprobada sin saldo" : "Aprobada pendiente de pago";
    }

    public static string LineStatus(TeacherSettlementLineView line) => line.Issue switch
    {
        TeacherSettlementIssue.PendingDecision => "Remuneración pendiente",
        TeacherSettlementIssue.InvalidDuration => "Duración por revisar",
        TeacherSettlementIssue.MissingRate => "Sin tarifa vigente",
        TeacherSettlementIssue.OverlappingRates => "Tarifas solapadas",
        _ => line.Payable == true ? "Remunerable" : "No remunerable"
    };
}
