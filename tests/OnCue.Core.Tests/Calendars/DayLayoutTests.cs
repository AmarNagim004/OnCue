using OnCue.Core.Calendars;

namespace OnCue.Core.Tests.Calendars;

public class DayLayoutTests
{
    private static readonly DateTimeOffset Day = new(2026, 11, 2, 0, 0, 0, TimeSpan.Zero);

    private static (string Id, DateTimeOffset S, DateTimeOffset E) E(string id, int startHour, int startMin, int endHour, int endMin) =>
        (id, Day.AddHours(startHour).AddMinutes(startMin), Day.AddHours(endHour).AddMinutes(endMin));

    private static Dictionary<string, (int Col, int Cols)> Layout(params (string Id, DateTimeOffset S, DateTimeOffset E)[] items) =>
        DayLayout.Compute(items, i => i.S, i => i.E).ToDictionary(s => s.Item.Id, s => (s.Column, s.Columns));

    [Fact]
    public void Non_overlapping_events_take_the_full_width()
    {
        var l = Layout(E("a", 9, 0, 10, 0), E("b", 10, 0, 11, 0));
        Assert.Equal((0, 1), l["a"]);
        Assert.Equal((0, 1), l["b"]);
    }

    [Fact]
    public void Two_overlapping_events_sit_side_by_side()
    {
        var l = Layout(E("a", 9, 0, 10, 40), E("b", 9, 30, 11, 0));
        Assert.Equal((0, 2), l["a"]);
        Assert.Equal((1, 2), l["b"]);
    }

    [Fact]
    public void Columns_are_reused_within_a_cluster()
    {
        // a overlaps b and c; b and c don't overlap each other → 2 columns, c reuses b's column.
        var l = Layout(E("a", 9, 0, 12, 0), E("b", 9, 0, 10, 0), E("c", 10, 0, 11, 0));
        Assert.Equal(2, l["a"].Cols);
        Assert.Equal(l["b"].Col, l["c"].Col);
        Assert.NotEqual(l["a"].Col, l["b"].Col);
    }

    [Fact]
    public void Three_way_overlap()
    {
        var l = Layout(E("a", 9, 0, 10, 0), E("b", 9, 15, 10, 0), E("c", 9, 30, 10, 0));
        Assert.All(l.Values, v => Assert.Equal(3, v.Cols));
        Assert.Equal(3, l.Values.Select(v => v.Col).Distinct().Count());
    }

    [Fact]
    public void Separate_clusters_have_independent_column_counts()
    {
        var l = Layout(E("a", 9, 0, 10, 0), E("b", 9, 30, 10, 30), E("c", 13, 0, 14, 0));
        Assert.Equal(2, l["a"].Cols);
        Assert.Equal(1, l["c"].Cols);
    }

    [Fact]
    public void Zero_length_events_still_get_a_slot()
    {
        var l = Layout(E("a", 9, 0, 9, 0), E("b", 9, 5, 9, 30));
        Assert.Equal(2, l["b"].Cols);
    }
}
