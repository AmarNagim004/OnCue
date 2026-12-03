namespace OnCue.Core.Calendars;

/// <summary>
/// User preferences for a whole series (all occurrences sharing <see cref="CalendarEvent.SeriesKey"/>):
/// "don't wake me for this course", "hide this series", "this course is online", "wake me earlier for this course". Never touched by sync.
/// </summary>
public sealed record SeriesOverlay
{
    public required string Id { get; init; }

    public required Guid SourceId { get; init; }

    public required string SeriesKey { get; init; }

    public bool ExcludeFromWakeUp { get; init; }

    public bool Hidden { get; init; }

    /// <summary>Every event of the series is online (an event's own <see cref="EventOverlay.Online"/> wins).</summary>
    public bool Online { get; init; }

    /// <summary>Wake-up lead time for the whole series (an event's own <see cref="EventOverlay.WakeLeadMinutes"/> wins).</summary>
    public int? WakeLeadMinutes { get; init; }

    public DateTimeOffset UpdatedAt { get; init; }

    public static string MakeId(Guid sourceId, string seriesKey) => $"{sourceId:N}:{seriesKey}";

    public bool IsEmpty => !ExcludeFromWakeUp && !Hidden && !Online && WakeLeadMinutes is null;
}
