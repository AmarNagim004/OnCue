namespace OnCue.Core.Planner;

/// <summary>
/// A task. It lives in a project or, without one, in "Anytime" (the inbox). It can be planned for a day and
/// linked to one calendar event (e.g. a shift); its notes use the same markup as event notes, so "- [ ] " lines
/// are its steps.
/// </summary>
public sealed record PlanTask
{
    public Guid Id { get; init; } = Guid.NewGuid();

    public string Title { get; init; } = "";

    /// <summary>Notes in the <see cref="Notes.NoteDocument"/> markup (checkbox lines are the task's steps).</summary>
    public string? Notes { get; init; }

    /// <summary>Null: Anytime (no project).</summary>
    public Guid? ProjectId { get; init; }

    /// <summary>The day it's planned for. Overdue when it's open after that day.</summary>
    public DateOnly? Date { get; init; }

    /// <summary>A calendar event (occurrence id) this task belongs to; <see cref="Date"/> is that event's day.</summary>
    public string? EventId { get; init; }

    public bool Starred { get; init; }

    public DateTimeOffset? CompletedAt { get; init; }

    /// <summary>
    /// Set when the task wasn't finished on its day and went back to its project (<see cref="PlanRollover"/>): the
    /// day it was planned for. Cleared when it gets a day again.
    /// </summary>
    public DateOnly? CarriedOverFrom { get; init; }

    /// <summary>
    /// Notes of the task's project linked to it (many-to-many: a note can belong to several tasks). Read them through
    /// <see cref="PlannerStore.LinkedNotes"/>, which drops notes that were deleted or moved to another project.
    /// </summary>
    /// <remarks>Never null (tasks from before links have none).</remarks>
    public IReadOnlyList<Guid> NoteIds
    {
        get => _noteIds ?? [];
        init => _noteIds = value;
    }

    private readonly IReadOnlyList<Guid>? _noteIds;

    public DateTimeOffset CreatedAt { get; init; }

    public DateTimeOffset UpdatedAt { get; init; }

    public bool IsDone => CompletedAt is not null;
}

/// <summary>
/// A project (a course, a work stream): a coloured group of tasks and notes with its progress. Linked to a
/// calendar, optionally narrowed to events matching <see cref="Match"/> (a course code), it shows on Today on the
/// days with such events and knows its next one ("Next class").
/// </summary>
public sealed record PlanProject
{
    public Guid Id { get; init; } = Guid.NewGuid();

    public string Name { get; init; } = "";

    /// <summary>One emoji shown as the project's icon; null shows the first letter.</summary>
    public string? Emoji { get; init; }

    /// <summary>An <see cref="Calendars.EventColors"/> key.</summary>
    public string Color { get; init; } = Calendars.EventColors.Default;

    /// <summary>A calendar (source id) whose events belong to this project. Null with a <see cref="Match"/>: any calendar.</summary>
    public Guid? CalendarId { get; init; }

    /// <summary>Only events whose title or course contains this text (case-insensitive), e.g. "INFDEV01".</summary>
    public string? Match { get; init; }

    /// <summary>The project's deadline (hand-in, launch).</summary>
    public DateOnly? Deadline { get; init; }

    /// <summary>Finished: kept, but out of the way (under "Finished projects").</summary>
    public bool Archived { get; init; }

    /// <summary>Free labels to group and filter projects by ("School", "Work"); see <see cref="PlanTags"/>.</summary>
    /// <remarks>Never null: source-generated JSON sets a missing init property to null (projects from before tags).</remarks>
    public IReadOnlyList<string> Tags
    {
        get => _tags ?? [];
        init => _tags = value;
    }

    private readonly IReadOnlyList<string>? _tags;

    /// <summary>
    /// Off (the default): tasks of this project planned for a day that aren't done when that (work/school) day is
    /// over lose their day and go back to the project's list (<see cref="PlanRollover"/>). On: they stay on Today as
    /// overdue, as before. A "keep" switch rather than a "carry over" one, because a missing property reads as false.
    /// </summary>
    public bool StayOverdue { get; init; }

    [System.Text.Json.Serialization.JsonIgnore]
    public bool CarriesOver => !StayOverdue;

    public DateTimeOffset CreatedAt { get; init; }

    public DateTimeOffset UpdatedAt { get; init; }
}

/// <summary>A free-standing note (general, or in a project). Same markup as event notes.</summary>
public sealed record PlanNote
{
    public Guid Id { get; init; } = Guid.NewGuid();

    public string Title { get; init; } = "";

    public string? Body { get; init; }

    public Guid? ProjectId { get; init; }

    public bool Pinned { get; init; }

    /// <summary>An <see cref="Calendars.EventColors"/> key for the card; null is a plain card.</summary>
    public string? Color { get; init; }

    public DateTimeOffset CreatedAt { get; init; }

    public DateTimeOffset UpdatedAt { get; init; }
}

/// <summary>
/// A checklist that comes back on certain days with fresh checkboxes: every day, on chosen weekdays, or on the
/// days a calendar has events ("Before work" on every workday of the work schedule).
/// </summary>
public sealed record Routine
{
    public Guid Id { get; init; } = Guid.NewGuid();

    public string Name { get; init; } = "";

    public string? Emoji { get; init; }

    public string Color { get; init; } = Calendars.EventColors.Default;

    /// <summary>Set: the routine is on for the days this calendar has events (and <see cref="Days"/> is ignored).</summary>
    public Guid? CalendarId { get; init; }

    /// <summary>Without a calendar: the weekdays it's on. Empty: every day.</summary>
    public IReadOnlyList<DayOfWeek> Days { get; init; } = [];

    public IReadOnlyList<RoutineItem> Items { get; init; } = [];

    public DateTimeOffset CreatedAt { get; init; }

    public DateTimeOffset UpdatedAt { get; init; }
}

public sealed record RoutineItem
{
    public Guid Id { get; init; } = Guid.NewGuid();

    public string Text { get; init; } = "";
}

/// <summary>What was ticked off in a routine on one day. Its own document, so ticking on the phone and editing the
/// list on the web never overwrite each other.</summary>
public sealed record RoutineDay
{
    public string Id { get; init; } = "";

    public Guid RoutineId { get; init; }

    public DateOnly Date { get; init; }

    public IReadOnlyList<Guid> Checked { get; init; } = [];

    public DateTimeOffset UpdatedAt { get; init; }

    public static string IdFor(Guid routine, DateOnly date) =>
        $"{routine:N}:{date.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)}";
}
