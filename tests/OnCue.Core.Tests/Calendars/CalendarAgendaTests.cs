using OnCue.Core.Calendars;
using static OnCue.Core.Tests.Fixtures;

namespace OnCue.Core.Tests.Calendars;

public class CalendarAgendaTests
{
    private static readonly Guid Source = Guid.NewGuid();

    private static CalendarEvent Timed(string title, DateTimeOffset start, DateTimeOffset end) => new()
    {
        SourceId = Source,
        Key = title + start.ToString("O"),
        SeriesKey = title,
        Title = title,
        Start = start,
        End = end,
    };

    private static CalendarEvent AllDay(string title, DateOnly first, DateOnly endExclusive) => new()
    {
        SourceId = Source,
        Key = title,
        SeriesKey = title,
        Title = title,
        IsAllDay = true,
        StartDate = first,
        EndDate = endExclusive,
        Start = new DateTimeOffset(first.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero),
        End = new DateTimeOffset(endExclusive.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero),
    };

    // Thursday 3 December 2026; weeks start on Monday.
    private static readonly DateOnly Today = new(2026, 12, 3);

    [Fact]
    public void Days_with_events_show_them_and_free_days_fold_into_one_line()
    {
        var events = new[]
        {
            Timed("Late", Ams(2026, 12, 3, 14), Ams(2026, 12, 3, 15)),
            Timed("Early", Ams(2026, 12, 3, 9), Ams(2026, 12, 3, 10)),
            Timed("Saturday", Ams(2026, 12, 5, 10), Ams(2026, 12, 5, 11)),
        };

        var entries = CalendarAgenda.Build(events, Today, 4, Today, Amsterdam, DayOfWeek.Monday);

        Assert.Collection(entries,
            e => Assert.Equal(new AgendaMonth(2026, 12), e),
            e => Assert.Equal(new AgendaWeek(new DateOnly(2026, 11, 30), new DateOnly(2026, 12, 6), 49), e),
            e =>
            {
                var day = Assert.IsType<AgendaDay>(e);
                Assert.Equal(Today, day.Date);
                Assert.Equal(["Early", "Late"], day.Timed.Select(t => t.Title));
            },
            e => Assert.Equal(new AgendaFree(new DateOnly(2026, 12, 4), new DateOnly(2026, 12, 4)), e),
            e => Assert.Equal(new DateOnly(2026, 12, 5), Assert.IsType<AgendaDay>(e).Date),
            e => Assert.Equal(new AgendaFree(new DateOnly(2026, 12, 6), new DateOnly(2026, 12, 6)), e));
    }

    [Fact]
    public void Today_always_shows_even_when_free()
    {
        var entries = CalendarAgenda.Build([], Today, 1, Today, Amsterdam, DayOfWeek.Monday);

        Assert.True(Assert.IsType<AgendaDay>(entries[^1]).IsEmpty);
    }

    [Fact]
    public void A_free_stretch_stops_at_a_new_week_and_a_new_month_and_a_free_week_folds_into_its_header()
    {
        // Friday 25 December 2026 to Tuesday 5 January 2027, nothing planned.
        var from = new DateOnly(2026, 12, 25);
        var entries = CalendarAgenda.Build([], from, 12, Today, Amsterdam, DayOfWeek.Monday);

        Assert.Equal(
        [
            new AgendaMonth(2026, 12),
            new AgendaWeek(new DateOnly(2026, 12, 21), new DateOnly(2026, 12, 27), 52, Free: true),
            new AgendaWeek(new DateOnly(2026, 12, 28), new DateOnly(2027, 1, 3), 53),
            new AgendaFree(new DateOnly(2026, 12, 28), new DateOnly(2026, 12, 31)),
            new AgendaMonth(2027, 1),
            new AgendaFree(new DateOnly(2027, 1, 1), new DateOnly(2027, 1, 3)),
            new AgendaWeek(new DateOnly(2027, 1, 4), new DateOnly(2027, 1, 10), 1, Free: true),
        ], entries);
    }

    [Fact]
    public void An_event_over_several_days_shows_on_each_and_all_day_events_come_first()
    {
        var events = new[]
        {
            Timed("Night shift", Ams(2026, 12, 3, 22), Ams(2026, 12, 4, 6)),
            AllDay("Holiday", new DateOnly(2026, 12, 4), new DateOnly(2026, 12, 5)),
        };

        var days = CalendarAgenda.Build(events, Today, 2, Today, Amsterdam, DayOfWeek.Monday).OfType<AgendaDay>().ToList();

        Assert.Equal(2, days.Count);
        Assert.Equal(["Night shift"], days[0].Timed.Select(e => e.Title));
        Assert.Equal(["Holiday"], days[1].AllDay.Select(e => e.Title));
        Assert.Equal(["Night shift"], days[1].Timed.Select(e => e.Title));
    }

    [Fact]
    public void Week_numbers_follow_the_weeks_thursday_for_sunday_weeks_too()
    {
        Assert.Equal(new DateOnly(2026, 11, 29), CalendarAgenda.WeekStart(Today, DayOfWeek.Sunday));
        Assert.Equal(49, CalendarAgenda.WeekNumber(new DateOnly(2026, 11, 29), DayOfWeek.Sunday));
        Assert.Equal(53, CalendarAgenda.WeekNumber(new DateOnly(2026, 12, 28), DayOfWeek.Monday));
    }

    [Fact]
    public void The_now_marker_goes_before_the_first_event_still_to_come()
    {
        var timed = new[]
        {
            Timed("Done", Ams(2026, 12, 3, 8), Ams(2026, 12, 3, 9)),
            Timed("Running", Ams(2026, 12, 3, 9), Ams(2026, 12, 3, 11)),
            Timed("Later", Ams(2026, 12, 3, 13), Ams(2026, 12, 3, 14)),
        };

        Assert.Equal(2, CalendarAgenda.NowIndex(timed, Ams(2026, 12, 3, 10)));
        Assert.Equal(0, CalendarAgenda.NowIndex(timed, Ams(2026, 12, 3, 7)));
        Assert.Equal(3, CalendarAgenda.NowIndex(timed, Ams(2026, 12, 3, 15)));
    }
}
