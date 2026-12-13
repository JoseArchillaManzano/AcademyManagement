using System.Globalization;
using Academy.Infrastructure.Persistence;

namespace Academy.Web.Components.Layout;

public sealed record SchedulePlacement(ScheduleRow Row, int Lane, int LaneCount);
public sealed record ScheduleColumn(string Label, DayOfWeek Day, IReadOnlyList<ScheduleRow> Rows,
    Guid? TeacherId = null, Guid? RoomId = null, bool UseRoom = false);
public sealed record ScheduleOpening(ScheduleColumn Column, TimeOnly Start);

public static class SchedulePlannerLayout
{
    private static readonly CultureInfo Spanish = CultureInfo.GetCultureInfo("es-ES");
    public static IReadOnlyList<DayOfWeek> Weekdays { get; } =
        [DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday,
            DayOfWeek.Saturday, DayOfWeek.Sunday];

    public static string DayName(DayOfWeek day) =>
        Spanish.TextInfo.ToTitleCase(Spanish.DateTimeFormat.GetDayName(day));

    public static bool IsEffective(ScheduleRow row, DateOnly date) =>
        row.From <= date && (!row.To.HasValue || date < row.To.Value);

    public static IReadOnlyList<SchedulePlacement> Arrange(IEnumerable<ScheduleRow> slots)
    {
        var ordered = slots.OrderBy(s => s.Start).ThenBy(s => s.End).ThenBy(s => s.Id).ToArray();
        var result = new List<SchedulePlacement>(ordered.Length);
        var laneEnds = new List<TimeOnly>();
        for (var first = 0; first < ordered.Length;)
        {
            laneEnds.Clear();
            var end = ordered[first].End;
            var index = first;
            do
            {
                var slot = ordered[index];
                var lane = laneEnds.FindIndex(t => t <= slot.Start);
                if (lane < 0)
                {
                    lane = laneEnds.Count;
                    laneEnds.Add(slot.End);
                }
                else
                    laneEnds[lane] = slot.End;

                result.Add(new(slot, lane, 0));
                if (slot.End > end) end = slot.End;
                index++;
            }
            while (index < ordered.Length && ordered[index].Start < end);

            for (; first < index; first++)
                result[first] = result[first] with { LaneCount = laneEnds.Count };
        }
        return result;
    }
}
