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

    /// <summary>When to notify about it (and whether it repeats); null: no reminder.</summary>
    public TaskReminder? Reminder { get; init; }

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

    // ---- Professional projects (a board); kept but ignored while the project is Standard. ----

    /// <summary>
    /// The board column (a <see cref="BoardColumn"/> of the project) the task is in. Null, or a column that no longer
    /// exists: Backlog. Finished is <see cref="CompletedAt"/>, not a column, so ticking it anywhere finishes it and
    /// unticking puts it back in this column.
    /// </summary>
    public Guid? ColumnId { get; init; }

    public TaskPriority Priority { get; init; }

    /// <summary>Story points (1, 2, 3, 5, 8, 13, 21); null is not estimated.</summary>
    public int? Points { get; init; }

    /// <summary>Manual order within its column (lower first); null comes after the ranked ones (see <see cref="ProjectBoard.Order"/>).</summary>
    public double? Rank { get; init; }

    /// <summary>The <see cref="Sprint"/> it's planned into; null is the backlog (not in a sprint).</summary>
    public Guid? SprintId { get; init; }

    public DateTimeOffset CreatedAt { get; init; }

    public DateTimeOffset UpdatedAt { get; init; }

    public bool IsDone => CompletedAt is not null;
}

/// <summary>An event's tasks: how many are done, out of how many.</summary>
public readonly record struct TaskTally(int Done, int Total)
{
    public bool Any => Total > 0;

    public bool AllDone => Total > 0 && Done == Total;
}

public enum TaskPriority
{
    None,
    Low,
    Medium,
    High,
    Urgent,
}

/// <summary>Standard: a simple list (open / done). Professional: a backlog board with columns, priorities, points and sprints.</summary>
public enum ProjectMode
{
    Standard,
    Professional,
}

/// <summary>A column on a professional project's board, between Backlog and Finished ("In progress", "Review").</summary>
public sealed record BoardColumn
{
    /// <summary>The id of the "In progress" column every board starts with.</summary>
    public static readonly Guid InProgress = new("6b0f8a52-1d1e-4c39-9a57-3f2c1e0d4a01");

    public Guid Id { get; init; } = Guid.NewGuid();

    /// <summary>Null: the default name (shown localised, "In progress" for <see cref="InProgress"/>).</summary>
    public string? Name { get; init; }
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

    public ProjectMode Mode { get; init; }

    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsProfessional => Mode == ProjectMode.Professional;

    /// <summary>
    /// The board's columns between Backlog and Finished, in order. Never null: a project that never had them gets
    /// one "In progress" column (<see cref="BoardColumn.InProgress"/>). Kept when switching back to Standard.
    /// </summary>
    public IReadOnlyList<BoardColumn> Columns
    {
        get => _columns ?? DefaultColumns;
        init => _columns = value;
    }

    private readonly IReadOnlyList<BoardColumn>? _columns;

    private static readonly IReadOnlyList<BoardColumn> DefaultColumns = [new BoardColumn { Id = BoardColumn.InProgress }];

    public DateTimeOffset CreatedAt { get; init; }

    public DateTimeOffset UpdatedAt { get; init; }
}

/// <summary>
/// A time box in a professional project: planned (tasks picked, not started), active (started; at most one per
/// project) or closed. Its tasks point to it with <see cref="PlanTask.SprintId"/>; closing it hands the unfinished
/// ones back to the backlog or on to the next sprint, so a closed sprint keeps only what was finished in it, and
/// <see cref="Entries"/> remembers how all of them stood.
/// </summary>
public sealed record Sprint
{
    public Guid Id { get; init; } = Guid.NewGuid();

    public Guid ProjectId { get; init; }

    public string Name { get; init; } = "";

    public string? Goal { get; init; }

    public DateOnly Start { get; init; }

    /// <summary>The last day (inclusive).</summary>
    public DateOnly End { get; init; }

    public DateTimeOffset? StartedAt { get; init; }

    public DateTimeOffset? ClosedAt { get; init; }

    /// <summary>
    /// How the sprint's tasks stood when it was closed: its history, which deleting, renaming or reopening a task
    /// later doesn't change. Empty while it's open, and for sprints closed before this was kept (they show the
    /// finished tasks they still have; see <see cref="PlannerStore.SprintTasks"/>).
    /// </summary>
    /// <remarks>Never null (sprints saved before it have none).</remarks>
    public IReadOnlyList<SprintEntry> Entries
    {
        get => _entries ?? [];
        init => _entries = value;
    }

    private readonly IReadOnlyList<SprintEntry>? _entries;

    public DateTimeOffset CreatedAt { get; init; }

    public DateTimeOffset UpdatedAt { get; init; }

    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsActive => StartedAt is not null && ClosedAt is null;

    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsPlanned => StartedAt is null && ClosedAt is null;

    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsClosed => ClosedAt is not null;
}

/// <summary>A task as it stood when its sprint was closed.</summary>
public sealed record SprintEntry
{
    public Guid TaskId { get; init; }

    public string Title { get; init; } = "";

    public int? Points { get; init; }

    /// <summary>Null: it wasn't finished.</summary>
    public DateTimeOffset? CompletedAt { get; init; }

    /// <summary>Not finished: the sprint it went on to, or null for the backlog.</summary>
    public Guid? MovedTo { get; init; }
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
