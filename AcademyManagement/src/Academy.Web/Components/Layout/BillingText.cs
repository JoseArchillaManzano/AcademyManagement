using System.Globalization;

namespace Academy.Web.Components.Layout;

public static class BillingText
{
    private static readonly CultureInfo Spanish = CultureInfo.GetCultureInfo("es-ES");

    public static string Money(decimal amount) => amount.ToString("N2", Spanish);
    public static string Date(DateOnly date) => date.ToString("dd/MM/yyyy", Spanish);
}
