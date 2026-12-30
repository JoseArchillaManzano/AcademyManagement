using Academy.Domain;
using Xunit;

namespace Academy.Domain.Tests;

public sealed class ContactPhoneTests
{
    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("600 123 456")]
    [InlineData("+34 600-123-456")]
    [InlineData("+44 (20) 7946 0958")]
    [InlineData("000000000")]
    public void AcceptsOptionalAndPlausiblyFormattedNumbers(string value) => Assert.True(ContactPhone.IsValid(value));

    [Theory]
    [InlineData("gfgfd")]
    [InlineData("123abc456")]
    [InlineData("123")]
    [InlineData("1234567890123456")]
    [InlineData("+34 +600123456")]
    [InlineData("+34 (600123456")]
    [InlineData("------")]
    public void RejectsInvalidSyntax(string value) => Assert.False(ContactPhone.IsValid(value));
}
