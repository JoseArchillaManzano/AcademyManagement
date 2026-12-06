using Academy.Domain.Billing;
using Xunit;

namespace Academy.Domain.Tests;

public sealed class ChargePreviewTests
{
    [Theory]
    [InlineData(90, 6, 9)]
    [InlineData(15, 7, 1.75)]
    public void ChargesByActualMinutes(int minutes, decimal rate, decimal expected) =>
        Assert.Equal(expected, ChargePreview.Calculate(minutes, rate));

    [Fact]
    public void RoundsMidpointsPerLineBeforeSumming()
    {
        Assert.Equal(10.01m, ChargePreview.Calculate(60, 10.005m));
        Assert.Equal(0.00m, ChargePreview.Calculate(1, 0.24m));
        Assert.Equal(0.02m, ChargePreview.Calculate(1, 0.30m) + ChargePreview.Calculate(1, 0.30m));
    }
}
