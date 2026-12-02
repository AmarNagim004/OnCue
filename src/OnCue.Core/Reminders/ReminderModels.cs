namespace OnCue.Core.Reminders;

/// <summary>App-wide reminder preferences (part of <see cref="Storage.AppSettings"/>).</summary>
public sealed record ReminderPreferences
{
    /// <summary>Master switch. Off = nothing is scheduled (the offsets on events are kept).</summary>
    public bool Enabled { get; init; } = true;

    /// <summary>"Repeat every X min, N times, until I tap Got it". 0 = don't repeat.</summary>
    public int RepeatEveryMinutes { get; init; }

    public int RepeatCount { get; init; } = 3;

    /// <summary>During quiet hours reminders still arrive, but without sound or vibration. Never affects alarms.</summary>
    public bool QuietHoursEnabled { get; init; }

    public TimeOnly QuietStart { get; init; } = new(22, 0);

    public TimeOnly QuietEnd { get; init; } = new(7, 0);

    /// <summary>Offsets given to calendars added from now on (the onboarding step sets this).</summary>
    public IReadOnlyList<int> NewCalendarDefaults { get; init; } = [15];

    public bool IsQuiet(TimeOnly local)
    {
        if (!QuietHoursEnabled || QuietStart == QuietEnd)
        {
            return false;
        }

        // A window like 22:00–07:00 wraps past midnight.
        return QuietStart < QuietEnd
            ? local >= QuietStart && local < QuietEnd
            : local >= QuietStart || local < QuietEnd;
    }
}

public enum ReminderKind
{
    /// <summary>The reminder itself ("in 15 min").</summary>
    Reminder,
    /// <summary>A follow-up of a repeating reminder, until "Got it".</summary>
    Repeat,
    /// <summary>"Snooze 5 min" was tapped.</summary>
    Snooze,
    /// <summary>The rolling window was full: a quiet "open OnCue to keep reminders coming".</summary>
    Nudge,
    /// <summary>A quiet heads-up shown once (e.g. "Tomorrow now starts at 11:00"). No actions.</summary>
    Notice,
}

/// <summary>One local notification the platform should have pending.</summary>
public sealed record PlannedNotification
{
    public required int Id { get; init; }

    public required ReminderKind Kind { get; init; }

    /// <summary>Reminder identity (<c>{eventId}|{offset}</c>, for a task <c>{target}|{moment}</c>): what Snooze and Got it act on. Empty for the nudge.</summary>
    public required string Key { get; init; }

    /// <summary>What it opens: an event, or a task (<see cref="Planner.TaskReminder.TargetFor"/>).</summary>
    public string? EventId { get; init; }

    public required DateTimeOffset FireAt { get; init; }

    public required string Title { get; init; }

    public required string Body { get; init; }

    /// <summary>Quiet hours: deliver without sound or vibration.</summary>
    public bool Silent { get; init; }

    /// <summary>Changes whenever the platform must re-post the notification.</summary>
    public string Fingerprint => $"{FireAt.ToUnixTimeSeconds()}|{Silent}|{Kind}|{Title}|{Body}";

    public static string MakeKey(string eventId, int offset) => $"{eventId}|{offset}";
}

/// <summary>What a user did with a reminder notification.</summary>
public enum ReminderAction
{
    /// <summary>Tapped the notification or "Open".</summary>
    Open,
    Snooze,
    GotIt,
    /// <summary>Swiped away. Repeats continue (only Got it stops them).</summary>
    Dismissed,
}

public sealed record ReminderResponse(ReminderAction Action, string Key, string? EventId);

/// <summary>Result of planning: what to schedule and how far the window reaches.</summary>
public sealed record ReminderPlan(IReadOnlyList<PlannedNotification> Items, bool Truncated, int Candidates)
{
    public static ReminderPlan Empty { get; } = new([], false, 0);

    public PlannedNotification? Next => Items.Where(i => i.Kind != ReminderKind.Nudge).MinBy(i => i.FireAt);

    /// <summary>The last reminder that fit in the budget (when truncated, later ones wait for the next reschedule).</summary>
    public DateTimeOffset? CoveredUntil => Items.Where(i => i.Kind != ReminderKind.Nudge).Select(i => (DateTimeOffset?)i.FireAt).Max();
}

/// <summary>Snoozes and "Got it"s, persisted so a reschedule (sync, edit, restart) keeps honouring them.</summary>
public sealed record ReminderState
{
    public const string DocumentId = "state";

    /// <summary>Reminder key → when the entry can be forgotten (the event's end).</summary>
    public IReadOnlyDictionary<string, DateTimeOffset> Acknowledged { get; init; } = new Dictionary<string, DateTimeOffset>();

    /// <summary>
    /// Reminder key → when the snoozed reminder fires again. Snoozing also acknowledges the key, so the original
    /// chain stops and only the snoozed notification remains.
    /// </summary>
    public IReadOnlyDictionary<string, DateTimeOffset> Snoozed { get; init; } = new Dictionary<string, DateTimeOffset>();

    /// <summary>Notification id → fingerprint of what was last handed to the platform (to schedule only differences).</summary>
    public IReadOnlyDictionary<int, string> Scheduled { get; init; } = new Dictionary<int, string>();

    /// <summary>Notification id → reminder key, so "Got it" can clear the chain's delivered notifications too.</summary>
    public IReadOnlyDictionary<int, string> ScheduledKeys { get; init; } = new Dictionary<int, string>();

    public DateTimeOffset UpdatedAt { get; init; }

    /// <summary>Drops acknowledgements whose event is over and snoozes that already fired.</summary>
    public ReminderState Pruned(DateTimeOffset now) => this with
    {
        Acknowledged = Acknowledged.Where(a => a.Value > now).ToDictionary(),
        Snoozed = Snoozed.Where(s => s.Value > now).ToDictionary(),
    };
}
