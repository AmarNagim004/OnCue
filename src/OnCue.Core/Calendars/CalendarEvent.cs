namespace OnCue.Core.Calendars;

public enum EventStatus
{
    Confirmed,
    Tentative,
    Cancelled,
}

/// <summary>
/// One occurrence of an event, as stored locally. Recurring events are expanded into occurrences
/// within the sync window, so everything downstream (Today, timeline, reminders, wake-up rules) works on
/// plain occurrences.
/// </summary>
public sealed record CalendarEvent
{
    /// <summary>Storage id: <c>{SourceId:N}:{Key}</c>. Also the overlay id.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string Id => MakeId(SourceId, Key);

    public required Guid SourceId { get; init; }

    /// <summary>Identity within the source (see <see cref="IdentityStrategy"/>). Stable across syncs.</summary>
    public required string Key { get; init; }

    /// <summary>Groups occurrences of one series (UID, or title + course code). Used for "don't wake me for this series".</summary>
    public required string SeriesKey { get; init; }

    public required string Title { get; init; }

    public bool IsAllDay { get; init; }

    /// <summary>Start instant (timed events). For all-day events: midnight UTC of <see cref="StartDate"/>; use the dates instead.</summary>
    public required DateTimeOffset Start { get; init; }

    public required DateTimeOffset End { get; init; }

    /// <summary>All-day events: first day (inclusive).</summary>
    public DateOnly? StartDate { get; init; }

    /// <summary>All-day events: day after the last day (exclusive), as in iCalendar.</summary>
    public DateOnly? EndDate { get; init; }

    /// <summary>The source's time zone id (IANA), when known.</summary>
    public string? TimeZoneId { get; init; }

    public EventStatus Status { get; init; }

    public LocationInfo Location { get; init; } = LocationInfo.None;

    /// <summary>Course code extracted from the description (HR: "Course name (CODE)").</summary>
    public string? CourseCode { get; init; }

    public string? CourseName { get; init; }

    public IReadOnlyList<string> Teachers { get; init; } = [];

    /// <summary>Full description as sent by the feed (shown as-is, minus the parts we structured).</summary>
    public string? Description { get; init; }

    public bool IsRecurring { get; init; }

    /// <summary>Event-level colour key (manual events). Overlay colour wins, then this, then the calendar colour.</summary>
    public string? Color { get; init; }

    /// <summary>For manual events: the definition this occurrence was generated from.</summary>
    public Guid? ManualId { get; init; }

    /// <summary>Reminder offsets (minutes before start) defined on the event itself (manual events). Null = calendar default.</summary>
    public IReadOnlyList<int>? ReminderOffsets { get; init; }

    public static string MakeId(Guid sourceId, string key) => $"{sourceId:N}:{key}";

    /// <summary>Local calendar date this event starts on, in the given zone.</summary>
    public DateOnly LocalStartDate(TimeZoneInfo zone) =>
        IsAllDay && StartDate is { } d ? d : DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(Start, zone).DateTime);

    /// <summary>True when the event covers any part of [from, to).</summary>
    public bool Overlaps(DateTimeOffset from, DateTimeOffset to, TimeZoneInfo zone)
    {
        if (IsAllDay && StartDate is { } s && EndDate is { } e)
        {
            var startLocal = new DateTimeOffset(s.ToDateTime(TimeOnly.MinValue), zone.GetUtcOffset(s.ToDateTime(TimeOnly.MinValue)));
            var endLocal = new DateTimeOffset(e.ToDateTime(TimeOnly.MinValue), zone.GetUtcOffset(e.ToDateTime(TimeOnly.MinValue)));
            return startLocal < to && endLocal > from;
        }

        return Start < to && End > from;
    }
}
