using OnCue.Core.Time;

namespace OnCue.Core.Tests.Time;

public class CalendarViewTests
{
    [Theory]
    [InlineData(CalendarView.Day, 1, "2026-12-04")]
    [InlineData(CalendarView.Day, -1, "2026-12-02")]
    [InlineData(CalendarView.Week, 1, "2026-12-10")]
    [InlineData(CalendarView.Week, -2, "2026-11-19")]
    [InlineData(CalendarView.Month, 1, "2027-01-03")]
    [InlineData(CalendarView.Year, -1, "2025-12-03")]
    [InlineData(CalendarView.Timeline, 1, "2026-12-10")]
    public void Shift_moves_by_the_views_period(CalendarView view, int delta, string expected)
    {
        Assert.Equal(DateOnly.Parse(expected), CalendarViews.Shift(view, new DateOnly(2026, 12, 3), delta));
    }

    [Fact]
    public void Shift_by_a_month_clamps_to_the_last_day()
    {
        Assert.Equal(new DateOnly(2027, 2, 28), CalendarViews.Shift(CalendarView.Month, new DateOnly(2027, 1, 31), 1));
        Assert.Equal(new DateOnly(2027, 2, 28), CalendarViews.Shift(CalendarView.Year, new DateOnly(2028, 2, 29), -1));
    }

    [Theory]
    [InlineData("day", CalendarView.Day)]
    [InlineData("Week", CalendarView.Week)]
    [InlineData("MONTH", CalendarView.Month)]
    [InlineData("year", CalendarView.Year)]
    [InlineData("timeline", CalendarView.Timeline)]
    public void Parse_reads_the_stored_name(string value, CalendarView expected)
    {
        Assert.Equal(expected, CalendarViews.Parse(value));
        Assert.Equal(expected, CalendarViews.Parse(CalendarViews.Key(expected)));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("agenda")]
    [InlineData("2")]
    [InlineData("9")]
    public void Parse_ignores_anything_else(string? value) => Assert.Null(CalendarViews.Parse(value));

    [Fact]
    public void Default_is_the_week_on_a_computer_and_the_day_on_a_phone()
    {
        Assert.Equal(CalendarView.Week, CalendarViews.Default(wide: true));
        Assert.Equal(CalendarView.Day, CalendarViews.Default(wide: false));
    }

    [Fact]
    public void Shortcut_keys_pick_a_view()
    {
        Assert.Equal(CalendarView.Day, CalendarViews.FromShortcut("d"));
        Assert.Equal(CalendarView.Week, CalendarViews.FromShortcut("w"));
        Assert.Equal(CalendarView.Month, CalendarViews.FromShortcut("m"));
        Assert.Equal(CalendarView.Year, CalendarViews.FromShortcut("y"));
        Assert.Equal(CalendarView.Timeline, CalendarViews.FromShortcut("l"));
        Assert.Null(CalendarViews.FromShortcut("t"));
    }
}
