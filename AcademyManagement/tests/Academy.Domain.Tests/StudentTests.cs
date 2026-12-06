using Academy.Domain.Students;
using Xunit;

namespace Academy.Domain.Tests;

public class StudentTests
{
    [Fact]
    public void LeavingPreservesTheHistoricalActiveInterval()
    {
        var joined = new DateOnly(2026, 9, 1);
        var left = joined.AddMonths(1);
        var student = new Student(Guid.NewGuid(), "Ana", "Ejemplo", joined);
        student.EndOn(left);
        Assert.False(student.IsActiveOn(joined.AddDays(-1)));
        Assert.True(student.IsActiveOn(joined));
        Assert.True(student.IsActiveOn(left.AddDays(-1)));
        Assert.False(student.IsActiveOn(left));
        Assert.Throws<ArgumentOutOfRangeException>(() => student.EndOn(joined.AddDays(-1)));
        Assert.Equal(left, student.LeftOn);
    }
}
