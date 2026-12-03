using System.Globalization;
using OnCue.Core.Storage;

namespace OnCue.Core.Calendars;

/// <summary>One row of the Calendar's Timeline view (see <see cref="CalendarAgenda.Build"/>).</summary>
public abstract record AgendaEntry;

/// <summary>A month starts here.</summary>
public sealed record AgendaMonth(int Year, int Month) : AgendaEntry;

/// <summary>A week starts here: its first day, its last day and its week number. <see cref="Free"/>: nothing planned in
/// the part of it that's shown, so no free line follows (the header says it).</summary>
public sealed record AgendaWeek(DateOnly Start, DateOnly End, int Number, bool Free = false) : AgendaEntry;

/// <summary>A day with events (or today, which always shows): all-day events first, then by start time.</summary>
public sealed record AgendaDay(DateOnly Date, IReadOnlyList<CalendarEvent> AllDay, IReadOnlyList<CalendarEvent> Timed) : AgendaEntry
{
    public bool IsEmpty => AllDay.Count == 0 && Timed.Count == 0;
}

/// <summary>Days in a row without events, from <see cref="From"/> up to and including <see cref="To"/>.</summary>
public sealed record AgendaFree(DateOnly From, DateOnly To) : AgendaEntry;

/// <summary>
/// The Timeline view: a scrolling list of days. Days with events show their events; free days in a row fold into one
/// line; months and weeks get a header. A free stretch never crosses a week or month header, so each header sits right.
/// </summary>
public static class CalendarAgenda
{
    /// <summary>
    /// <paramref name="days"/> days from <paramref name="from"/>. <paramref name="events"/> are the visible events in
    /// that range (an event over several days shows on each). Weeks start on <paramref name="firstDay"/>; their number
    /// is the ISO week of the week's Thursday.
    /// </summary>
    public static IReadOnlyList<AgendaEntry> Build(
        IEnumerable<CalendarEvent> events, DateOnly from, int days, DateOnly today, TimeZoneInfo zone, DayOfWeek firstDay)
    {
        var list = events.ToList();
        var entries = new List<AgendaEntry>();
        DateOnly? freeFrom = null;
        DateOnly freeTo = default;

        void FlushFree()
        {
            if (freeFrom is { } start)
            {
                entries.Add(new AgendaFree(start, freeTo));
                freeFrom = null;
            }
        }

        for (var i = 0; i < days; i++)
        {
            var date = from.AddDays(i);
            if (i == 0 || date.Day == 1)
            {
                FlushFree();
                entries.Add(new AgendaMonth(date.Year, date.Month));
            }

            if (i == 0 || date.DayOfWeek == firstDay)
            {
                FlushFree();
                var start = WeekStart(date, firstDay);
                entries.Add(new AgendaWeek(start, start.AddDays(6), WeekNumber(start, firstDay)));
            }

            var dayStart = CalendarStore.ToInstant(date, zone);
            var dayEnd = CalendarStore.ToInstant(date.AddDays(1), zone);
            var onDay = list.Where(e => e.Overlaps(dayStart, dayEnd, zone)).ToList();
            if (onDay.Count == 0 && date != today)
            {
                freeFrom ??= date;
                freeTo = date;
                continue;
            }

            FlushFree();
            entries.Add(new AgendaDay(
                date,
                onDay.Where(e => e.IsAllDay).OrderBy(e => e.Title, StringComparer.CurrentCultureIgnoreCase).ToList(),
                onDay.Where(e => !e.IsAllDay).OrderBy(e => e.Start).ThenBy(e => e.End).ToList()));
        }

        FlushFree();
        return FoldFreeWeeks(entries);
    }

    /// <summary>A week header with only a free line after it (up to the next week or the end) says "free" itself.</summary>
    private static List<AgendaEntry> FoldFreeWeeks(List<AgendaEntry> entries)
    {
        var folded = new List<AgendaEntry>(entries.Count);
        for (var i = 0; i < entries.Count; i++)
        {
            if (entries[i] is AgendaWeek week && i + 1 < entries.Count && entries[i + 1] is AgendaFree
                && (i + 2 == entries.Count || entries[i + 2] is AgendaWeek))
            {
                folded.Add(week with { Free = true });
                i++;
                continue;
            }

            folded.Add(entries[i]);
        }

        return folded;
    }

    public static DateOnly WeekStart(DateOnly date, DayOfWeek firstDay) =>
        date.AddDays(-(((int)date.DayOfWeek - (int)firstDay + 7) % 7));

    /// <summary>The ISO week number of the week that starts on <paramref name="weekStart"/> (taken from its Thursday).</summary>
    public static int WeekNumber(DateOnly weekStart, DayOfWeek firstDay)
    {
        var thursday = weekStart.AddDays(((int)DayOfWeek.Thursday - (int)firstDay + 7) % 7);
        return ISOWeek.GetWeekOfYear(thursday.ToDateTime(TimeOnly.MinValue));
    }

    /// <summary>
    /// Where the now marker goes in today's timed events: before the first event that hasn't started yet (events
    /// running now come before it), or <c>Count</c> when everything has started.
    /// </summary>
    public static int NowIndex(IReadOnlyList<CalendarEvent> timed, DateTimeOffset now)
    {
        for (var i = 0; i < timed.Count; i++)
        {
            if (timed[i].Start > now)
            {
                return i;
            }
        }

        return timed.Count;
    }
}
