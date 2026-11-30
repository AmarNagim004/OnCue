using System.Globalization;
using System.Text;

namespace OnCue.Core.Calendars.Manual;

public enum RepeatFrequency
{
    None,
    Daily,
    Weekly,
    Monthly,
}

public enum RepeatEnd
{
    Never,
    OnDate,
    AfterCount,
}

/// <summary>How a manual event repeats. Maps 1:1 to an iCalendar RRULE.</summary>
public sealed record RepeatRule
{
    public static RepeatRule None { get; } = new();

    public RepeatFrequency Frequency { get; init; }

    /// <summary>Every N days / weeks / months.</summary>
    public int Interval { get; init; } = 1;

    /// <summary>Weekly only: which weekdays (empty = the start date's weekday).</summary>
    public IReadOnlyList<DayOfWeek> Days { get; init; } = [];

    public RepeatEnd End { get; init; }

    /// <summary>Last date (inclusive, local) when <see cref="End"/> is OnDate.</summary>
    public DateOnly? Until { get; init; }

    /// <summary>Number of occurrences when <see cref="End"/> is AfterCount.</summary>
    public int? Count { get; init; }

    public bool Repeats => Frequency != RepeatFrequency.None;

    /// <summary>RRULE value (without "RRULE:"), or null when the event doesn't repeat.</summary>
    public string? ToRRule()
    {
        if (!Repeats)
        {
            return null;
        }

        var rule = new StringBuilder("FREQ=").Append(Frequency.ToString().ToUpperInvariant());
        if (Interval > 1)
        {
            rule.Append(";INTERVAL=").Append(Interval.ToString(CultureInfo.InvariantCulture));
        }

        if (Frequency == RepeatFrequency.Weekly && Days.Count > 0)
        {
            rule.Append(";BYDAY=").Append(string.Join(',', Days.Distinct().Order().Select(DayCode)));
        }

        switch (End)
        {
            case RepeatEnd.OnDate when Until is { } until:
                // Inclusive end of the local day, as a floating date-time (interpreted in the event's zone).
                rule.Append(";UNTIL=").Append(until.ToString("yyyyMMdd", CultureInfo.InvariantCulture)).Append("T235959");
                break;
            case RepeatEnd.AfterCount when Count is > 0:
                rule.Append(";COUNT=").Append(Count.Value.ToString(CultureInfo.InvariantCulture));
                break;
        }

        return rule.ToString();
    }

    private static string DayCode(DayOfWeek day) => day switch
    {
        DayOfWeek.Monday => "MO",
        DayOfWeek.Tuesday => "TU",
        DayOfWeek.Wednesday => "WE",
        DayOfWeek.Thursday => "TH",
        DayOfWeek.Friday => "FR",
        DayOfWeek.Saturday => "SA",
        _ => "SU",
    };
}

/// <summary>
/// An event the user created in OnCue. Stored as a definition; its occurrences are generated through the
/// same iCalendar pipeline as imported feeds, so overlays (notes) behave identically and export is free.
/// Times are wall-clock times in <see cref="TimeZoneId"/>, so a weekly 09:00 stays 09:00 across DST.
/// </summary>
public sealed record ManualEvent
{
    public required Guid Id { get; init; }

    public required string Title { get; init; }

    public bool IsAllDay { get; init; }

    /// <summary>Local start (wall clock in <see cref="TimeZoneId"/>). For all-day events only the date counts.</summary>
    public required DateTime LocalStart { get; init; }

    /// <summary>Local end. For all-day events: the last day (inclusive) at midnight.</summary>
    public required DateTime LocalEnd { get; init; }

    /// <summary>IANA time zone id.</summary>
    public required string TimeZoneId { get; init; }

    /// <summary>Room code, e.g. "H.3.312". Floor is taken from <see cref="Floor"/> or parsed from an HR-style code.</summary>
    public string? Room { get; init; }

    public int? Floor { get; init; }

    /// <summary>Free-text place or address.</summary>
    public string? Place { get; init; }

    public string? Color { get; init; }

    public RepeatRule Repeat { get; init; } = RepeatRule.None;

    /// <summary>Minutes before start. Empty = no reminders; null = calendar default.</summary>
    public IReadOnlyList<int>? ReminderOffsets { get; init; }

    /// <summary>Occurrences the user deleted from a repeating series (local dates).</summary>
    public IReadOnlyList<DateOnly> SkippedDates { get; init; } = [];

    public DateTimeOffset CreatedAt { get; init; }

    public DateTimeOffset UpdatedAt { get; init; }

    /// <summary>IANA id for the given zone (Windows ids converted), as stored in <see cref="TimeZoneId"/>.</summary>
    public static string LocalZoneId(TimeZoneInfo zone) => ManualEventIcs.IanaZone(zone.Id);
}
