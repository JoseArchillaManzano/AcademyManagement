using Academy.Domain.Billing;

namespace Academy.Web.Components.Layout;

internal static class PaymentMethodText
{
    internal static string Label(PaymentMethod method) => method switch
    {
        PaymentMethod.Cash => "Efectivo",
        PaymentMethod.BankTransfer => "Transferencia",
        PaymentMethod.Bizum => "Bizum",
        _ => "Método desconocido"
    };
}
