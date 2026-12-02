using OnCue.Core.Calendars;
using OnCue.Core.Storage;

namespace OnCue.Core.Planner;

/// <summary>Where the Plan tab meets the calendar: which projects and routines belong to a day, and next events.</summary>
public static class PlanCalendar
{
    /// <summary>How far ahead "next class" / "next workday" looks.</summary>
    public const int LookAheadDays = 60;

    public static bool IsLinked(PlanProject project) => project.CalendarId is not null || project.Match is not null;

    /// <summary>Whether an event belongs to the project (its calendar, and its title or course containing the match text).</summary>
    public static bool Matches(PlanProject project, CalendarEvent e)
    {
        if (!IsLinked(project) || e.Status == EventStatus.Cancelled)
        {
            return false;
        }

        if (project.CalendarId is { } calendar && e.SourceId != calendar)
        {
            return false;
        }

        return project.Match is not { } match
            || Contains(e.Title, match) || Contains(e.CourseCode, match) || Contains(e.CourseName, match);
    }

    /// <summary>The project's events on a day.</summary>
    public static IReadOnlyList<CalendarEvent> EventsOn(PlanProject project, DateOnly day, CalendarStore calendar, TimeZoneInfo zone) =>
        !IsLinked(project) ? [] : EventsOn(day, calendar, zone).Where(e => Matches(project, e)).ToList();

    /// <summary>The project's next event that hasn't ended yet.</summary>
    public static CalendarEvent? NextEvent(PlanProject project, CalendarStore calendar, DateTimeOffset now, TimeZoneInfo zone)
    {
        if (!IsLinked(project))
        {
            return null;
        }

        return calendar.EventsBetween(now, now.AddDays(LookAheadDays), zone)
            .Where(e => e.End > now && Matches(project, e))
            .OrderBy(e => e.Start)
            .FirstOrDefault();
    }

    /// <summary>The first event of the project starting after <paramref name="after"/> (for "Due next class").</summary>
    public static CalendarEvent? NextEventStartingAfter(PlanProject project, CalendarStore calendar, DateTimeOffset after, TimeZoneInfo zone) =>
        !IsLinked(project) ? null
        : calendar.EventsBetween(after, after.AddDays(LookAheadDays), zone)
            .Where(e => e.Start > after && Matches(project, e))
            .OrderBy(e => e.Start)
            .FirstOrDefault();

    /// <summary>Projects (not finished) with events on <paramref name="day"/>.</summary>
    public static IReadOnlyList<PlanProject> ProjectsOn(DateOnly day, PlannerStore planner, CalendarStore calendar, TimeZoneInfo zone)
    {
        var linked = planner.ActiveProjects.Where(IsLinked).ToList();
        if (linked.Count == 0)
        {
            return [];
        }

        var events = EventsOn(day, calendar, zone);
        return linked.Where(p => events.Any(e => Matches(p, e))).ToList();
    }

    /// <summary>Whether the routine is on for <paramref name="day"/>.</summary>
    public static bool IsOn(Routine routine, DateOnly day, CalendarStore calendar, TimeZoneInfo zone)
    {
        if (routine.Items.Count == 0)
        {
            return false;
        }

        if (routine.CalendarId is { } source)
        {
            return EventsOn(day, calendar, zone).Any(e => e.SourceId == source && e.Status != EventStatus.Cancelled);
        }

        return routine.Days.Count == 0 || routine.Days.Contains(day.DayOfWeek);
    }

    public static IReadOnlyList<Routine> RoutinesOn(DateOnly day, PlannerStore planner, CalendarStore calendar, TimeZoneInfo zone) =>
        planner.Routines.Where(r => IsOn(r, day, calendar, zone)).ToList();

    /// <summary>The first event of a calendar after today (for "Next workday"), with its day.</summary>
    public static CalendarEvent? NextInCalendar(Guid sourceId, CalendarStore calendar, DateOnly today, TimeZoneInfo zone)
    {
        var from = CalendarStore.ToInstant(today.AddDays(1), zone);
        return calendar.EventsBetween(from, from.AddDays(LookAheadDays), zone)
            .Where(e => e.SourceId == sourceId && e.Status != EventStatus.Cancelled && e.Start >= from)
            .OrderBy(e => e.Start)
            .FirstOrDefault();
    }

    /// <summary>All events on a day (local midnight to midnight).</summary>
    public static IReadOnlyList<CalendarEvent> EventsOn(DateOnly day, CalendarStore calendar, TimeZoneInfo zone) =>
        calendar.EventsBetween(CalendarStore.ToInstant(day, zone), CalendarStore.ToInstant(day.AddDays(1), zone), zone);

    private static bool Contains(string? text, string match) =>
        text is not null && text.Contains(match, StringComparison.CurrentCultureIgnoreCase);
}
