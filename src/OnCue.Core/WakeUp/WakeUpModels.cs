using OnCue.Core.Alarms;
using OnCue.Core.Calendars;

namespace OnCue.Core.WakeUp;

/// <summary>
/// "Wake me before my first event": on the rule's days, the first counted event of the day gets a series of
/// alarms (e.g. 60 min before, 3 alarms, 5 min apart → 08:00, 08:05, 08:10 for a 09:00 class).
/// </summary>
public sealed record WakeUpRule
{
    public const int MaxAlarms = 10;
    public const int MaxGapMinutes = 30;
    public const int MinLeadMinutes = 5;
    public const int MaxLeadMinutes = 240;

    public required Guid Id { get; init; }

    public bool Enabled { get; init; } = true;

    /// <summary>Optional name ("School days"); the UI describes the rule when it has none.</summary>
    public string? Name { get; init; }

    /// <summary>Days of the first event (not of the alarm: a 00:30 event wakes you the evening before).</summary>
    public IReadOnlyList<DayOfWeek> Days { get; init; } = [.. AlarmSchedule.Weekdays];

    /// <summary>Calendars whose events count. Null = every calendar (also ones added later).</summary>
    public IReadOnlyList<Guid>? CalendarIds { get; init; }

    /// <summary>First alarm this long before the first event.</summary>
    public int LeadMinutes { get; init; } = 60;

    /// <summary>Different lead time when the first event is online (you don't have to travel). Null = same.</summary>
    public int? OnlineLeadMinutes { get; init; }

    public int AlarmCount { get; init; } = 3;

    public int GapMinutes { get; init; } = 5;

    public string Sound { get; init; } = AlarmSounds.Default;

    public bool GradualVolume { get; init; } = true;

    public bool Vibrate { get; init; } = true;

    /// <summary>Vibration pattern while <see cref="Vibrate"/> is on (<see cref="VibrationPatterns"/>). Null = Basic (M27).</summary>
    public string? Vibration { get; init; }

    /// <summary>
    /// Wake-up check minutes (M28), null = off. Only the series' last alarm gets it, and alarms with a mission (a
    /// mission done ends the series), so a check never collides with the series' later alarms.
    /// </summary>
    public int? WakeCheckMinutes { get; init; }

    public MissionSettings Mission { get; init; } = new();

    /// <summary>Earlier alarms of the series stop with one tap; only the last one needs the mission.</summary>
    public bool MissionOnLastOnly { get; init; } = true;

    /// <summary>Off by default: the series itself is the snooze.</summary>
    public SnoozeSettings Snooze { get; init; } = new() { Enabled = false };

    public DateTimeOffset CreatedAt { get; init; }

    public DateTimeOffset UpdatedAt { get; init; }

    public int LeadFor(bool online) => online && OnlineLeadMinutes is { } o ? o : LeadMinutes;

    public WakeUpRule Normalized() => this with
    {
        Name = string.IsNullOrWhiteSpace(Name) ? null : Name.Trim(),
        Days = Days.Distinct().OrderBy(d => ((int)d + 6) % 7).ToList(),
        CalendarIds = CalendarIds?.Distinct().ToList(),
        LeadMinutes = Math.Clamp(LeadMinutes, MinLeadMinutes, MaxLeadMinutes),
        OnlineLeadMinutes = OnlineLeadMinutes is { } o ? Math.Clamp(o, MinLeadMinutes, MaxLeadMinutes) : null,
        AlarmCount = Math.Clamp(AlarmCount, 1, MaxAlarms),
        GapMinutes = Math.Clamp(GapMinutes, 1, MaxGapMinutes),
        Mission = Mission.Normalized(),
    };
}

/// <summary>Wake-up rules and the guard rails that apply to all of them. One document.</summary>
public sealed record WakeUpSettings
{
    public const string DocumentId = "settings";

    public IReadOnlyList<WakeUpRule> Rules { get; init; } = [];

    /// <summary>Never ring before this time on the day of the first event (the series moves later instead). Null = off.</summary>
    public TimeOnly? EarliestTime { get; init; } = new(5, 30);

    /// <summary>Events whose title contains one of these (case and accents ignored) never count, e.g. placeholder blocks.</summary>
    public IReadOnlyList<string> IgnoreKeywords { get; init; } = [];

    /// <summary>Days without wake-up alarms ("Skip tomorrow"). Past dates are dropped on save.</summary>
    public IReadOnlyList<DateOnly> SkipDates { get; init; } = [];

    /// <summary>Vacation mode: no wake-up alarms until it is turned off, or through <see cref="VacationUntil"/>.</summary>
    public bool Vacation { get; init; }

    /// <summary>Last day of the vacation (inclusive). Null = until turned off.</summary>
    public DateOnly? VacationUntil { get; init; }

    public DateTimeOffset UpdatedAt { get; init; }

    public bool IsOnVacation(DateOnly day) => Vacation && (VacationUntil is null || day <= VacationUntil);

    public WakeUpSettings Pruned(DateOnly today) => this with
    {
        SkipDates = SkipDates.Where(d => d >= today).Distinct().Order().ToList(),
        Vacation = Vacation && (VacationUntil is null || VacationUntil >= today),
        VacationUntil = Vacation && VacationUntil >= today ? VacationUntil : null,
        IgnoreKeywords = IgnoreKeywords.Select(k => k.Trim()).Where(k => k.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
    };
}

/// <summary>What the user changed on a generated alarm. Kept when the alarm is regenerated.</summary>
[Flags]
public enum WakeUpEdits
{
    None = 0,
    Enabled = 1,
    Time = 2,
    Label = 4,
    Sound = 8,
    /// <summary>Vibration on/off or its pattern.</summary>
    Vibrate = 16,
    GradualVolume = 32,
    Snooze = 64,
    Mission = 128,
    /// <summary>The wake-up check (M28).</summary>
    WakeCheck = 256,
}

/// <summary>Marks an <see cref="Alarm"/> as made by a wake-up rule, and links it to its slot and event.</summary>
public sealed record WakeUpLink
{
    public required Guid RuleId { get; init; }

    /// <summary>The day of the first event (the alarm itself may ring the evening before).</summary>
    public required DateOnly Day { get; init; }

    /// <summary>Position in the series (0 = first alarm).</summary>
    public required int Index { get; init; }

    /// <summary>Alarms in the series.</summary>
    public required int Count { get; init; }

    public required string EventId { get; init; }

    public required string EventTitle { get; init; }

    public required DateTimeOffset EventStart { get; init; }

    public WakeUpEdits Edits { get; init; }

    /// <summary>With <see cref="WakeUpEdits.Time"/>: minutes the user moved this alarm (kept relative when the event moves).</summary>
    public int ShiftMinutes { get; init; }

    public bool IsLast => Index == Count - 1;
}

/// <summary>An event that might be the first of a day, with what the user said about it.</summary>
/// <param name="Location">The location as shown (room/floor overrides applied).</param>
/// <param name="Excluded">"Don't wake me for this" on the event or its series.</param>
/// <param name="IgnoreEmptyLocation">The calendar marks placeholders with "n.v.t." (no location): HR timetables.</param>
/// <param name="LeadMinutes">The user's own lead time for this event or its series; null = the rule's (M24).</param>
public sealed record WakeUpCandidate(CalendarEvent Event, LocationInfo Location, bool Excluded, bool IgnoreEmptyLocation = false, int? LeadMinutes = null);

/// <summary>Why a day has no wake-up alarms.</summary>
public enum WakeUpGap
{
    None,
    NoEvents,
    Skipped,
    Vacation,
    /// <summary>The first event starts before the earliest allowed alarm time.</summary>
    TooEarly,
}

/// <summary>One rule's plan for one day: the first counted event and the alarm times.</summary>
public sealed record WakeUpDayPlan
{
    public required WakeUpRule Rule { get; init; }

    public required DateOnly Day { get; init; }

    public CalendarEvent? Anchor { get; init; }

    public LocationInfo? AnchorLocation { get; init; }

    public bool Online { get; init; }

    /// <summary>Minutes from the first alarm to the event, before the earliest-time guard (0 without an anchor).</summary>
    public int LeadMinutes { get; init; }

    /// <summary>The lead time is the user's own for this event or series, not the rule's.</summary>
    public bool LeadIsOwn { get; init; }

    /// <summary>Alarm instants (index = position in the series). Past ones are left out when alarms are made.</summary>
    public IReadOnlyList<DateTimeOffset> Times { get; init; } = [];

    public WakeUpGap Gap { get; init; }

    /// <summary>The series was moved later by the earliest-time guard rail.</summary>
    public bool ShiftedByEarliest { get; init; }
}

/// <summary>An event that wakes you: it's the first of its day for a rule (see <see cref="WakeUpService.MarkFor"/>).</summary>
/// <param name="Plan">The day's plan, for the lead time, the rule and whether it's online.</param>
/// <param name="Alarms">The day's stored alarms for this event (within the week ahead; empty further out).</param>
/// <param name="Times">When they ring: enabled stored alarms (with the user's edits), or the planned times further out.</param>
/// <param name="Off">The day is skipped, on vacation, or every alarm of it is switched off.</param>
/// <param name="Armed">The alarms exist (within the week ahead); otherwise they are only planned.</param>
public sealed record WakeUpMark(WakeUpDayPlan Plan, IReadOnlyList<Alarm> Alarms, IReadOnlyList<DateTimeOffset> Times, bool Off, bool Armed)
{
    public DateTimeOffset? First => Times.Count > 0 ? Times[0] : null;
}

/// <summary>A quiet heads-up that the first event of today or tomorrow moved or disappeared.</summary>
/// <param name="NewStart">Null when there's no first event any more (the alarms are off).</param>
public sealed record WakeUpNotice(DateOnly Day, bool IsToday, DateTimeOffset? NewStart, string? EventId, string? EventTitle,
    string OldTitle, IReadOnlyList<DateTimeOffset> AlarmTimes);

/// <summary>What reconciling generated alarms changes.</summary>
public sealed record WakeUpChanges(IReadOnlyList<Alarm> Upserts, IReadOnlyList<Guid> Deletes, IReadOnlyList<WakeUpNotice> Notices)
{
    public static WakeUpChanges Empty { get; } = new([], [], []);

    public bool IsEmpty => Upserts.Count == 0 && Deletes.Count == 0;
}

/// <summary>Localised text for wake-up notices and alarm titles (filled by the UI).</summary>
public sealed record WakeUpStrings
{
    /// <summary>Culture for times.</summary>
    public System.Globalization.CultureInfo Culture { get; init; } = System.Globalization.CultureInfo.InvariantCulture;

    /// <summary>{0} = new start time.</summary>
    public string MovedTodayTitle { get; init; } = "Today now starts at {0}";

    public string MovedTomorrowTitle { get; init; } = "Tomorrow now starts at {0}";

    /// <summary>{0} = event title, {1} = alarm time(s).</summary>
    public string MovedBody { get; init; } = "{0} · alarms moved to {1}";

    public string MovedBodyOne { get; init; } = "{0} · alarm moved to {1}";

    public string GoneTodayTitle { get; init; } = "No wake-up alarm today";

    public string GoneTomorrowTitle { get; init; } = "No wake-up alarm tomorrow";

    /// <summary>{0} = the event that was first.</summary>
    public string GoneBody { get; init; } = "{0} was cancelled or moved, so its alarms are off.";

    public static WakeUpStrings English { get; } = new();
}
