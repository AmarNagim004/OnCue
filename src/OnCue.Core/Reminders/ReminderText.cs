using System.Globalization;
using OnCue.Core.Calendars;

namespace OnCue.Core.Reminders;

/// <summary>
/// Localisable templates for notification text. Core holds the logic (so it is tested once); the UI fills
/// these from its resources. <see cref="English"/> is the fallback and what the tests use.
/// </summary>
public sealed record ReminderStrings
{
    public static ReminderStrings English { get; } = new();

    public string TitleNow { get; init; } = "{0} now";
    public string TitleIn { get; init; } = "{0} in {1}";
    public string TitleStarted { get; init; } = "{0} started {1} ago";
    public string TitleAt { get; init; } = "{0} at {1}";
    public string TitleTomorrowAt { get; init; } = "{0} tomorrow at {1}";
    public string TitleDayAt { get; init; } = "{0} {1} at {2}";
    public string TitleToday { get; init; } = "{0} today";
    public string TitleTomorrow { get; init; } = "{0} tomorrow";
    public string TitleOnDay { get; init; } = "{0} on {1}";
    public string Minutes { get; init; } = "{0} min";
    public string Hours { get; init; } = "{0} h";
    public string Floor { get; init; } = "Floor {0}";
    public string GroundFloor { get; init; } = "Ground floor";
    public string Or { get; init; } = "or";
    public string Online { get; init; } = "Online";
    public string AllDay { get; init; } = "All day";
    public string NudgeTitle { get; init; } = "Keep your reminders coming";
    public string NudgeBody { get; init; } = "Open OnCue so it can schedule your next reminders.";
    public string TestTitle { get; init; } = "Web App. Development in 15 min";
    public string TestBody { get; init; } = "WD.04.002 · Floor 4 · Wijnhaven 103";

    /// <summary>Culture for times, weekday names and lower-casing.</summary>
    public CultureInfo Culture { get; init; } = CultureInfo.InvariantCulture;
}

/// <summary>Builds notification titles and bodies, e.g. "Web App. Development in 15 min" / "WD.04.002 · Floor 4 · Wijnhaven 103".</summary>
public static class ReminderText
{
    /// <summary>Up to this lead time the title counts down ("in 1 h 30 min"); beyond it, it names the time.</summary>
    private static readonly TimeSpan CountdownLimit = TimeSpan.FromHours(2);

    public static string Title(CalendarEvent e, DateTimeOffset fireAt, TimeZoneInfo zone, ReminderStrings s)
    {
        var title = e.Title.Trim();
        var fireLocal = TimeZoneInfo.ConvertTime(fireAt, zone);
        var fireDate = DateOnly.FromDateTime(fireLocal.DateTime);
        var startDate = e.LocalStartDate(zone);

        if (e.IsAllDay)
        {
            var days = startDate.DayNumber - fireDate.DayNumber;
            return days switch
            {
                <= 0 => Format(s, s.TitleToday, title),
                1 => Format(s, s.TitleTomorrow, title),
                _ => Format(s, s.TitleOnDay, title, startDate.ToString("dddd", s.Culture)),
            };
        }

        var lead = e.Start - fireAt;
        if (Math.Abs(lead.TotalSeconds) < 60)
        {
            return Format(s, s.TitleNow, title);
        }

        if (lead < TimeSpan.Zero)
        {
            return Format(s, s.TitleStarted, title, Duration(-lead, s));
        }

        if (lead <= CountdownLimit)
        {
            return Format(s, s.TitleIn, title, Duration(lead, s));
        }

        var time = Time(e.Start, zone, s);
        var dayDiff = startDate.DayNumber - fireDate.DayNumber;
        return dayDiff switch
        {
            0 => Format(s, s.TitleAt, title, time),
            1 => Format(s, s.TitleTomorrowAt, title, time),
            _ => Format(s, s.TitleDayAt, title, startDate.ToString("ddd", s.Culture), time),
        };
    }

    /// <summary>Where to go; falls back to the time when the event has no location.</summary>
    public static string Body(CalendarEvent e, LocationInfo location, TimeZoneInfo zone, ReminderStrings s)
    {
        var where = Where(location, s);
        if (where.Length > 0)
        {
            return where;
        }

        return e.IsAllDay ? s.AllDay : $"{Time(e.Start, zone, s)} – {Time(e.End, zone, s)}";
    }

    /// <summary>"WD.04.002 · Floor 4 · Wijnhaven 103", "H.1.114 (floor 1) or WD.04.002 (floor 4)", "Online", or the raw text.</summary>
    public static string Where(LocationInfo location, ReminderStrings s)
    {
        switch (location.Kind)
        {
            case LocationKind.Online:
                return s.Online;
            case LocationKind.Text:
                return location.Raw?.Trim() ?? string.Empty;
            case LocationKind.Rooms when location.Rooms.Count == 1:
                var r = location.Rooms[0];
                return string.Join(" · ", new[] { r.Code, Floor(r.Floor, s), r.Address ?? string.Empty }.Where(p => p.Length > 0));
            case LocationKind.Rooms:
                return string.Join($" {s.Or} ", location.Rooms.Select(room =>
                    room.Floor is null ? room.Code : $"{room.Code} ({Floor(room.Floor, s).ToLower(s.Culture)})"));
            default:
                return string.Empty;
        }
    }

    public static string Floor(int? floor, ReminderStrings s) =>
        floor is null ? string.Empty : floor == 0 ? s.GroundFloor : Format(s, s.Floor, floor.Value);

    /// <summary>"15 min", "1 h", "1 h 30 min" (rounded to whole minutes).</summary>
    public static string Duration(TimeSpan span, ReminderStrings s)
    {
        var minutes = (int)Math.Round(span.TotalMinutes);
        var h = minutes / 60;
        var m = minutes % 60;
        if (h == 0)
        {
            return Format(s, s.Minutes, m);
        }

        return m == 0 ? Format(s, s.Hours, h) : $"{Format(s, s.Hours, h)} {Format(s, s.Minutes, m)}";
    }

    private static string Time(DateTimeOffset instant, TimeZoneInfo zone, ReminderStrings s) =>
        TimeZoneInfo.ConvertTime(instant, zone).ToString(
            s.Culture.Equals(CultureInfo.InvariantCulture) ? "HH:mm" : s.Culture.DateTimeFormat.ShortTimePattern, s.Culture);

    private static string Format(ReminderStrings s, string template, params object[] args) =>
        string.Format(s.Culture, template, args);
}
