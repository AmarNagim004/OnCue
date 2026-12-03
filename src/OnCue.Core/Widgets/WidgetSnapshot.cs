namespace OnCue.Core.Widgets;

/// <summary>The home-screen widgets (M25). A flag set: which ones to reload after a change.</summary>
[Flags]
public enum WidgetKinds
{
    None = 0,
    UpNext = 1,
    Alarm = 2,
    Tasks = 4,
    All = UpNext | Alarm | Tasks,
}

public enum WidgetState
{
    Ready,

    /// <summary>No calendars yet: Up next says "Add a calendar".</summary>
    NoCalendars,

    /// <summary>The stores weren't loaded (never written like this by the app; the widgets' own default).</summary>
    Loading,
}

/// <summary>
/// Everything the widgets show, worked out in advance by the app (DECISIONS §33): an iOS widget is a separate Swift
/// process that can't run .NET, and an Android widget can't afford Ical.Net in a broadcast receiver. Both render this
/// small JSON document (<c>widgets.json</c>). Instants are Unix seconds, so Swift decodes them without date formats.
/// It holds titles, rooms and task titles only: never subscription URLs, tokens, notes or descriptions.
/// </summary>
public sealed record WidgetSnapshot
{
    public const int CurrentVersion = 1;

    public int Version { get; init; } = CurrentVersion;

    /// <summary>When the app wrote it (Unix seconds). After 24 h the widgets say "Open OnCue to update".</summary>
    public long WrittenAt { get; init; }

    /// <summary>OnCue's language (the in-app choice, not only the device's), e.g. "nl-NL".</summary>
    public string Culture { get; init; } = "en-US";

    /// <summary>IANA or Windows id of the zone the times were worked out in.</summary>
    public string TimeZone { get; init; } = "UTC";

    public bool Clock24h { get; init; } = true;

    public WidgetState State { get; init; } = WidgetState.Loading;

    public WidgetStrings Texts { get; init; } = new();

    /// <summary>Today, tomorrow and the day after: date, label and where each starts and ends.</summary>
    public IReadOnlyList<WidgetDay> Days { get; init; } = [];

    /// <summary>Events that haven't ended yet in the next 48 h, by start (at most 40).</summary>
    public IReadOnlyList<WidgetEvent> Events { get; init; } = [];

    /// <summary>The next rings (at most 5), soonest first.</summary>
    public IReadOnlyList<WidgetRing> Alarms { get; init; } = [];

    /// <summary>Wake-up days switched off before the next ring ("Tuesday skipped").</summary>
    public IReadOnlyList<WidgetSkip> Skipped { get; init; } = [];

    public WidgetTasks Tasks { get; init; } = new();

    /// <summary>The moments when what's shown changes (event starts and ends, midnight, rings): Unix seconds, at most 30.</summary>
    public IReadOnlyList<long> Boundaries { get; init; } = [];
}

public sealed record WidgetDay(string Date, string Label, long Start, long End);

/// <param name="Id">The event id (calendar id and UID): <c>oncue://open/event/{id}</c>, URL-encoded.</param>
/// <param name="Day">Its local start date (yyyy-MM-dd).</param>
/// <param name="Color">The event colour key (<c>EventColors</c>).</param>
/// <param name="Time">"09:00–10:30", or "All day".</param>
/// <param name="StartTime">"09:00" (empty for all-day events).</param>
/// <param name="EndTime">"10:30" (empty for all-day events).</param>
/// <param name="Where">"WD.04.002 · Floor 4", "Online": the text reminders use. Empty without a place.</param>
/// <param name="Alarm">A wake-up alarm wakes you for it.</param>
public sealed record WidgetEvent(string Id, string Title, long Start, long End, bool AllDay, string Day, string Color,
    string Time, string StartTime, string EndTime, string Where, bool Online, bool Alarm);

/// <param name="Time">"07:00" (the device's clock style).</param>
/// <param name="Day">"Today", "Tomorrow", "Tuesday" when written; draw it with <see cref="WidgetView.DayLabel"/>,
/// which turns it into Today/Tomorrow once the day has come closer.</param>
/// <param name="Date">Its local date (yyyy-MM-dd).</param>
/// <param name="Title">The alarm's label; for a wake-up alarm "Your day starts with Web App at 09:00".</param>
/// <param name="Series">The rest of a wake-up series that morning ("07:10", "07:20").</param>
/// <param name="Link">Where a tap goes: Alarms, or Automatic alarms for a wake-up alarm.</param>
public sealed record WidgetRing(string AlarmId, long At, string Time, string Day, string Date, string Title, bool WakeUp,
    IReadOnlyList<string> Series, string Link);

/// <param name="Day">The day's word when written ("Tuesday"); <see cref="WidgetView.SkipText"/> draws "Tuesday skipped".</param>
public sealed record WidgetSkip(string Date, string Day);

/// <param name="Color">The project's colour key, or null.</param>
/// <param name="Time">The reminder time today ("14:00"), or null.</param>
public sealed record WidgetTask(string Id, string Title, string? Color, string? Time, bool Done);

public sealed record WidgetTasks
{
    /// <summary>Planned for today or overdue (at most 12).</summary>
    public IReadOnlyList<WidgetTask> Today { get; init; } = [];

    /// <summary>Without a day or project (at most 6).</summary>
    public IReadOnlyList<WidgetTask> Anytime { get; init; } = [];

    public int TodayTotal { get; init; }

    public int AnytimeTotal { get; init; }
}

/// <summary>
/// The labels inside the widgets, in OnCue's language. Filled from Strings.resx by the UI (<c>LocalizedTexts</c>),
/// so Core never needs the UI's localizer. English is the fallback the tests use.
/// </summary>
public sealed record WidgetStrings
{
    public string Today { get; init; } = "Today";
    public string Tomorrow { get; init; } = "Tomorrow";
    public string NothingMoreToday { get; init; } = "Nothing more today";
    public string NothingPlanned { get; init; } = "Nothing planned";

    /// <summary>{0} = the end time.</summary>
    public string NowUntil { get; init; } = "Now · until {0}";

    /// <summary>{0} = "25 min", "1 h 30 min".</summary>
    public string InTime { get; init; } = "in {0}";
    public string Minutes { get; init; } = "{0} min";
    public string Hours { get; init; } = "{0} h";
    public string AllDay { get; init; } = "All day";

    /// <summary>{0} = the count.</summary>
    public string TasksToday { get; init; } = "{0} tasks today";
    public string TaskToday { get; init; } = "1 task today";

    /// <summary>{0} = how many more.</summary>
    public string More { get; init; } = "+{0} more";
    public string Anytime { get; init; } = "Anytime";
    public string NoAlarms { get; init; } = "No alarms set";
    public string NoTasks { get; init; } = "No tasks today";
    public string AddCalendar { get; init; } = "Add a calendar";
    public string OpenOnce { get; init; } = "Open OnCue once";
    public string Stale { get; init; } = "Open OnCue to update";

    /// <summary>{0} = "Tuesday".</summary>
    public string Skipped { get; init; } = "{0} skipped";

    /// <summary>{0} = the event, {1} = its start time.</summary>
    public string DayStartsWith { get; init; } = "Your day starts with {0} at {1}";
    public string AddTask { get; init; } = "Add a task";
    public string NextAlarm { get; init; } = "Next alarm";
    public string UpNext { get; init; } = "Up next";
    public string Tasks { get; init; } = "Tasks";
}

/// <summary>A task ticked off in the iOS widget, queued until OnCue opens (<c>actions.json</c> in the App Group).</summary>
/// <param name="At">When it was ticked (Unix seconds).</param>
public sealed record WidgetAction(Guid TaskId, bool Done, long At);
