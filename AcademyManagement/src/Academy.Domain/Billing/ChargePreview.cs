namespace Academy.Domain.Billing;

public static class ChargePreview
{
    public static decimal Calculate(int minutes, decimal hourlyRate)
    {
        if (minutes <= 0) throw new ArgumentOutOfRangeException(nameof(minutes));
        if (hourlyRate < 0) throw new ArgumentOutOfRangeException(nameof(hourlyRate));
        return decimal.Round(hourlyRate * minutes / 60m, 2, MidpointRounding.AwayFromZero);
    }
}
