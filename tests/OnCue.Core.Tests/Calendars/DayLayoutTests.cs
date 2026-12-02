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

    private static Dictionary<string, LayoutSlot<(string Id, DateTimeOffset S, DateTimeOffset E)>> Slots(params (string Id, DateTimeOffset S, DateTimeOffset E)[] items) =>
        DayLayout.Compute(items, i => i.S, i => i.E).ToDictionary(s => s.Item.Id);

    [Fact]
    public void A_short_event_in_a_long_one_lies_on_top_and_keeps_most_of_the_width()
    {
        var l = Slots(E("work", 8, 30, 17, 0), E("meeting", 14, 0, 14, 30));
        Assert.Equal((0.0, 1.0, false), (l["work"].Left, l["work"].Width, l["work"].IsOnTop));
        Assert.Equal((0.25, 0.75, true), (l["meeting"].Left, l["meeting"].Width, l["meeting"].IsOnTop));
    }

    [Fact]
    public void Events_that_start_less_than_an_hour_apart_stay_side_by_side()
    {
        var l = Slots(E("a", 13, 30, 15, 0), E("b", 14, 29, 17, 0));
        Assert.Equal((0.0, 0.5), (l["a"].Left, l["a"].Width));
        Assert.Equal((0.5, 0.5), (l["b"].Left, l["b"].Width));
        Assert.All(l.Values, s => Assert.False(s.Cascaded));

        var hour = Slots(E("a", 13, 30, 15, 0), E("b", 14, 30, 17, 0));
        Assert.True(hour["b"].IsOnTop);
    }

    [Fact]
    public void Events_on_the_same_long_one_share_a_layer_and_nested_ones_go_a_step_further_in()
    {
        var l = Slots(E("work", 8, 0, 18, 0), E("one", 9, 0, 10, 0), E("two", 11, 0, 14, 0), E("inner", 12, 0, 13, 0));
        Assert.Equal([0, 1, 1, 2], new[] { "work", "one", "two", "inner" }.Select(i => l[i].Column));
        Assert.Equal(0.25, l["one"].Left);
        Assert.Equal(0.5, l["inner"].Left);
        Assert.Equal([true, false, true, false], new[] { "work", "one", "two", "inner" }.Select(i => l[i].IsUnder));
    }

    [Fact]
    public void One_pair_that_starts_close_together_puts_its_whole_cluster_side_by_side()
    {
        var l = Slots(E("a", 9, 0, 12, 0), E("b", 9, 30, 11, 0), E("c", 11, 30, 13, 0), E("later", 15, 0, 16, 0));
        Assert.All(l.Values, s => Assert.False(s.Cascaded));
        Assert.Equal(1.0, l["later"].Width);
    }

    [Fact]
    public void Zero_length_events_still_get_a_slot()
    {
        var l = Layout(E("a", 9, 0, 9, 0), E("b", 9, 5, 9, 30));
        Assert.Equal(2, l["b"].Cols);
    }
}
