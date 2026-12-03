namespace OnCue.Core.Time;

/// <summary>What the Calendar tab shows: a scrolling list of days, one day, one week, one month or a whole year.</summary>
public enum CalendarView
{
    Day,
    Week,
    Month,
    Year,

    /// <summary>A scrolling list of the coming days with their events (free days fold into one line).</summary>
    Timeline,
}

public static class CalendarViews
{
    /// <summary>All views, in the order of the switcher.</summary>
    public static IReadOnlyList<CalendarView> All { get; } = [CalendarView.Timeline, CalendarView.Day, CalendarView.Week, CalendarView.Month, CalendarView.Year];

    /// <summary>The view before anything was picked on this device: the week on a computer, the day on a phone.</summary>
    public static CalendarView Default(bool wide) => wide ? CalendarView.Week : CalendarView.Day;

    /// <summary>Previous/next for the arrows: a day, a week (also the timeline), a month or a year (the day of the month is kept where it exists).</summary>
    public static DateOnly Shift(CalendarView view, DateOnly date, int delta) => view switch
    {
        CalendarView.Week or CalendarView.Timeline => date.AddDays(7 * delta),
        CalendarView.Month => date.AddMonths(delta),
        CalendarView.Year => date.AddYears(delta),
        _ => date.AddDays(delta),
    };

    /// <summary>The stored or linked name ("timeline", "day", "week", "month", "year"), or null for anything else.</summary>
    public static CalendarView? Parse(string? value) =>
        value is { Length: > 0 } && !char.IsDigit(value[0]) && Enum.TryParse<CalendarView>(value, ignoreCase: true, out var view)
            && Enum.IsDefined(view)
            ? view
            : null;

    public static string Key(CalendarView view) => view.ToString().ToLowerInvariant();

    /// <summary>The shortcut key that switches to a view (l, d, w, m, y), or null.</summary>
    public static CalendarView? FromShortcut(string key) => key switch
    {
        "d" => CalendarView.Day,
        "w" => CalendarView.Week,
        "m" => CalendarView.Month,
        "y" => CalendarView.Year,
        "l" => CalendarView.Timeline,
        _ => null,
    };
}
