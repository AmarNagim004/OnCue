namespace OnCue.Core.Calendars.Import;

public sealed record ImportOptions
{
    public required Guid SourceId { get; init; }

    public SourcePreset Preset { get; init; }

    public IdentityStrategy Identity { get; init; } = IdentityStrategy.Uid;

    /// <summary>Recurring events are expanded within [WindowStart, WindowEnd).</summary>
    public required DateTimeOffset WindowStart { get; init; }

    public required DateTimeOffset WindowEnd { get; init; }

    /// <summary>Zone for "floating" times (no TZID, no Z). Defaults to UTC for deterministic tests.</summary>
    public TimeZoneInfo FloatingZone { get; init; } = TimeZoneInfo.Utc;

    /// <summary>The standard window: 30 days back, ~13 months ahead.</summary>
    public static (DateTimeOffset Start, DateTimeOffset End) DefaultWindow(DateTimeOffset now) =>
        (now.AddDays(-30), now.AddDays(400));
}

/// <summary>Something we skipped. Never contains event content or URLs; only a short UID hash and a reason.</summary>
public sealed record ImportWarning(string Reason, string? UidHash);

public sealed record ImportResult
{
    public required IReadOnlyList<CalendarEvent> Events { get; init; }

    public IReadOnlyList<ImportWarning> Warnings { get; init; } = [];

    /// <summary>X-WR-CALNAME (or a file name), to suggest a calendar name.</summary>
    public string? CalendarName { get; init; }

    public static ImportResult Empty { get; } = new() { Events = [] };
}

public sealed class CalendarFormatException(string message) : Exception(message);
