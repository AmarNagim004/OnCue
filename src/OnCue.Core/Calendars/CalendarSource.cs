namespace OnCue.Core.Calendars;

public enum SourceKind
{
    /// <summary>A subscription URL (https / webcal) that is refreshed periodically.</summary>
    Subscription,
    /// <summary>A one-off import of an .ics / .vcs / .csv file.</summary>
    File,
    /// <summary>Events created in OnCue ("My events"). Editable; exportable to .ics.</summary>
    Manual,
    /// <summary>A work schedule made in OnCue: the same hours every week, per weekday (<see cref="Manual.WorkSchedule"/>).</summary>
    WorkSchedule,
}

public enum SourcePreset
{
    None,
    /// <summary>Hogeschool Rotterdam timetable (mobile-web.hr.nl). Enables the HR room parser.</summary>
    HogeschoolRotterdam,
}

/// <summary>How events from a source are matched between syncs (see DECISIONS.md §7).</summary>
public enum IdentityStrategy
{
    /// <summary>UID (+ RECURRENCE-ID / original start for recurring events). Standard iCalendar behaviour.</summary>
    Uid,
    /// <summary>Title + start + course code, for feeds that regenerate UIDs on every fetch (the HR feed does).</summary>
    Composite,
}

public enum SyncOutcome
{
    Never,
    Success,
    NotModified,
    Failed,
}

/// <summary>Why the last sync failed, as a stable code (localised in the UI; never contains URLs or tokens).</summary>
public enum SyncError
{
    None,
    Offline,
    Timeout,
    NotFound,
    Unauthorized,
    TooLarge,
    NotACalendar,
    ServerError,
    Blocked,
    MissingSecret,
    Unknown,
}

/// <summary>A calendar the user added. Persisted; the subscription URL itself lives in the secure store.</summary>
public sealed record CalendarSource
{
    public required Guid Id { get; init; }

    public required string Name { get; init; }

    public required SourceKind Kind { get; init; }

    public SourcePreset Preset { get; init; }

    /// <summary>Key from <see cref="EventColors"/>.</summary>
    public string Color { get; init; } = EventColors.Default;

    public bool Enabled { get; init; } = true;

    public IdentityStrategy Identity { get; init; } = IdentityStrategy.Uid;

    /// <summary>Key in the secure store that holds the subscription URL (Subscription sources only).</summary>
    public string? SecretRef { get; init; }

    /// <summary>Masked URL for display ("host ••••"). Never the real URL.</summary>
    public string? MaskedUrl { get; init; }

    /// <summary>Original file name (File sources only).</summary>
    public string? FileName { get; init; }

    public TimeSpan RefreshInterval { get; init; } = TimeSpan.FromHours(6);

    /// <summary>
    /// Reminder offsets (minutes before start) for this calendar's timed events that have no reminders of their own.
    /// Null = none (calendars added before reminders existed).
    /// </summary>
    public IReadOnlyList<int>? DefaultReminders { get; init; }

    // ---- Sync state ----
    public SyncOutcome LastOutcome { get; init; } = SyncOutcome.Never;

    public SyncError LastError { get; init; }

    public DateTimeOffset? LastAttemptAt { get; init; }

    public DateTimeOffset? LastSuccessAt { get; init; }

    public string? ETag { get; init; }

    public string? LastModified { get; init; }

    /// <summary>Hash of the body without volatile lines (DTSTAMP, UID), to skip re-parsing unchanged feeds.</summary>
    public string? ContentHash { get; init; }

    public int EventCount { get; init; }

    public int SkippedCount { get; init; }

    public DateTimeOffset CreatedAt { get; init; }

    public DateTimeOffset UpdatedAt { get; init; }

    public bool IsDueForRefresh(DateTimeOffset now) =>
        Kind == SourceKind.Subscription && Enabled &&
        (LastSuccessAt is null || now - LastSuccessAt.Value >= RefreshInterval);
}
