using Academy.Web.Components.Layout;
using Microsoft.AspNetCore.WebUtilities;
using Xunit;

namespace Academy.EndToEndTests;

public class FinanceNavigationTests
{
    [Theory]
    [InlineData("https://example.invalid/academy/a/billing/preview")]
    [InlineData("//example.invalid/academy/a/billing/preview")]
    [InlineData("/academy/b/billing/preview?month=2027-01")]
    [InlineData("/academy/a/billing/preview/../cash")]
    [InlineData("/academy/a/billing/preview?x=1#unexpected")]
    public void ReturnRejectsUnrelatedRoutes(string path) =>
        Assert.Null(FinanceNavigation.LocalReturn(path, "/academy/a/billing/preview"));

    [Fact]
    public void NestedLocalReturnRetainsMonthAndContext()
    {
        const string path = "/academy/a/billing/preview";
        const string origin = "/academy/a/closures?date=2027-01-01&view=week";
        var billing = FinanceNavigation.WithMonth(path, new(2027, 1, 1),
            new Dictionary<string, string?> { ["closure"] = "test", ["closureReturn"] = origin });
        var query = QueryHelpers.ParseQuery(billing[billing.IndexOf('?')..]);
        Assert.Equal("2027-01", query["month"].ToString());
        Assert.Equal(origin, query["closureReturn"].ToString());
        Assert.Equal(billing, FinanceNavigation.LocalReturn(billing, path));
    }
}
