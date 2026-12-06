using Academy.Domain.Academic;
using Xunit;

namespace Academy.Domain.Tests;

public sealed class RecoveryBookingRulesTests
{
    [Theory]
    [InlineData(RecoveryGrantPolicy.Manual, false, false)]
    [InlineData(RecoveryGrantPolicy.AutomaticForExcused, false, true)]
    [InlineData(RecoveryGrantPolicy.AutomaticForAllAbsences, true, true)]
    public void GrantPolicyOnlyAppliesToRecordedAbsences(RecoveryGrantPolicy policy, bool absent, bool excused)
    {
        Assert.Equal(absent, RecoveryCredit.GrantsAutomatically(policy, AttendanceStatus.Absent));
        Assert.Equal(excused, RecoveryCredit.GrantsAutomatically(policy, AttendanceStatus.Excused));
        Assert.False(RecoveryCredit.GrantsAutomatically(policy, AttendanceStatus.Unrecorded));
        Assert.False(RecoveryCredit.GrantsAutomatically(policy, AttendanceStatus.Present));
    }

    [Theory]
    [InlineData(3600, 60)]
    [InlineData(3599, 0)]
    [InlineData(0, 0)]
    [InlineData(-60, 0)]
    public void RecoveryDurationUsesPositiveWholeMinutes(int seconds, int minutes)
    {
        var start = new DateTime(2026, 12, 6, 8, 0, 0, DateTimeKind.Utc);
        Assert.Equal(minutes, RecoveryBookingRules.Minutes(start, start.AddSeconds(seconds)));
    }
}
