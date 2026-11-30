namespace OnCue.Core.Calendars;

/// <summary>
/// The user's own data on top of an event (imported or manual). Lives apart from the event and is never
/// touched by sync, so notes and overrides survive refreshes. Keyed by <see cref="CalendarEvent.Id"/>.
/// When the event disappears upstream the overlay is kept for 30 days (<see cref="OrphanedAt"/>) in case it returns.
/// </summary>
public sealed record EventOverlay
{
    public required string Id { get; init; }

    public required Guid SourceId { get; init; }

    public string? Note { get; init; }

    public string? Color { get; init; }

    public bool Hidden { get; init; }

    public bool ExcludeFromWakeUp { get; init; }

    /// <summary>Minutes before start; null = use the calendar default.</summary>
    public IReadOnlyList<int>? ReminderOffsets { get; init; }

    public string? RoomOverride { get; init; }

    public int? FloorOverride { get; init; }

    // ---- Re-match hints (so an overlay can follow an event that moved; see SyncDiff) ----
    public string? Title { get; init; }

    public string? CourseCode { get; init; }

    public DateOnly? LocalDate { get; init; }

    public DateTimeOffset? OrphanedAt { get; init; }

    public DateTimeOffset UpdatedAt { get; init; }

    /// <summary>True when the overlay carries nothing worth keeping.</summary>
    public bool IsEmpty =>
        string.IsNullOrWhiteSpace(Note) && Color is null && !Hidden && !ExcludeFromWakeUp &&
        ReminderOffsets is null && RoomOverride is null && FloorOverride is null;
}
