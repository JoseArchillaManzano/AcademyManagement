using Academy.Infrastructure.Persistence;
using Academy.Web.Components.Layout;
using Xunit;

namespace Academy.EndToEndTests;

public sealed class SchedulePlannerLayoutTests
{
    [Fact]
    public void IsolatedAndConsecutiveSlotsUseTheFullWidth()
    {
        var first = Slot(1, 16, 0, 17, 0);
        var second = Slot(2, 17, 0, 18, 30);

        Assert.Equal(new SchedulePlacement(first, 0, 1), Assert.Single(SchedulePlannerLayout.Arrange([first])));
        Assert.Equal(new[] { new SchedulePlacement(first, 0, 1), new SchedulePlacement(second, 0, 1) },
            SchedulePlannerLayout.Arrange([second, first]));
    }

    [Fact]
    public void OverlappingSlotsUseStableLanesAndReuseLanesAtAnExactBoundary()
    {
        var shortSlot = Slot(1, 16, 0, 17, 0);
        var longSlot = Slot(2, 16, 0, 17, 30);
        var partial = Slot(3, 16, 30, 17, 30);
        var followsShort = Slot(4, 17, 0, 17, 15);
        var possibleTie = longSlot with { Id = Id(5) };

        var arranged = SchedulePlannerLayout.Arrange([followsShort, partial, possibleTie, longSlot, shortSlot]);

        Assert.Equal(new[] { 0, 1, 2, 3, 0 }, arranged.Select(slot => slot.Lane));
        Assert.All(arranged, slot => Assert.Equal(4, slot.LaneCount));
        Assert.Equal(arranged.ToArray(),
            SchedulePlannerLayout.Arrange([shortSlot, longSlot, possibleTie, partial, followsShort]).ToArray());
    }

    [Fact]
    public void EffectiveDateIncludesTheStartAndExcludesTheEnd()
    {
        var row = Slot(1, 16, 0, 17, 0) with { To = new DateOnly(2026, 9, 14) };

        Assert.False(SchedulePlannerLayout.IsEffective(row, row.From.AddDays(-1)));
        Assert.True(SchedulePlannerLayout.IsEffective(row, row.From));
        Assert.True(SchedulePlannerLayout.IsEffective(row, row.To!.Value.AddDays(-1)));
        Assert.False(SchedulePlannerLayout.IsEffective(row, row.To.Value));
        Assert.True(SchedulePlannerLayout.IsEffective(row with { To = null }, row.To.Value));
    }

    private static ScheduleRow Slot(int id, int startHour, int startMinute, int endHour, int endMinute) =>
        new(Id(id), "Grupo", "Docente", null, DayOfWeek.Monday, new(startHour, startMinute),
            new(endHour, endMinute), 6, new(2026, 9, 7), null, Id(98), Id(99), null, 0);

    private static Guid Id(int value) => new(value, 0, 0, new byte[8]);
}
