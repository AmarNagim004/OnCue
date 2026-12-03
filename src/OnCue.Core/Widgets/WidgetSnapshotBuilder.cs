using System.Globalization;
using OnCue.Core.Alarms;
using OnCue.Core.Calendars;
using OnCue.Core.Planner;
using OnCue.Core.Reminders;
using OnCue.Core.Time;

namespace OnCue.Core.Widgets;

/// <summary>An event as the widgets get it: with its place (overrides applied), colour and whether it's worth showing.</summary>
/// <param name="Placeholder">An HR reservation without a room ("n.v.t."): left out, as on Today.</param>
/// <param name="AlarmMark">A wake-up alarm wakes you for it.</param>
public sealed record WidgetEventInput(CalendarEvent Event, LocationInfo Location, string Color, bool Placeholder = false, bool AlarmMark = false);

/// <param name="Series">The later rings of the same wake-up morning.</param>
public sealed record WidgetRingInput(Alarm Alarm, DateTimeOffset At, string Title, IReadOnlyList<DateTimeOffset> Series);

public sealed record WidgetTaskInput(PlanTask Task, string? Color);

/// <summary>What the snapshot is built from: the same data Today uses, gathered by <see cref="WidgetService"/>.</summary>
public sealed record WidgetInputs
{
    public required DateTimeOffset Now { get; init; }
    public required TimeZoneInfo Zone { get; init; }
    public CultureInfo Culture { get; init; } = CultureInfo.InvariantCulture;
    public WidgetStrings Texts { get; init; } = new();

    /// <summary>For the place text ("WD.04.002 · Floor 4"): the reminders' strings.</summary>
    public ReminderStrings Where { get; init; } = ReminderStrings.English;

    public bool Loaded { get; init; } = true;
    public bool HasCalendars { get; init; } = true;

    /// <summary>Visible events (hidden ones already left out) from today's start to 48 h ahead.</summary>
    public IReadOnlyList<WidgetEventInput> Events { get; init; } = [];

    public IReadOnlyList<WidgetRingInput> Rings { get; init; } = [];
    public IReadOnlyList<DateOnly> SkipDates { get; init; } = [];
    public IReadOnlyList<WidgetTaskInput> Today { get; init; } = [];
    public IReadOnlyList<WidgetTaskInput> Anytime { get; init; } = [];
}

/// <summary>Builds the widget snapshot. Pure: the same inputs give the same snapshot (tests, and "unchanged" checks).</summary>
public static class WidgetSnapshotBuilder
{
    public const int MaxEvents = 40;
    public const int MaxAlarms = 5;
    public const int MaxTodayTasks = 12;
    public const int MaxAnytimeTasks = 6;
    public const int MaxBoundaries = 30;
    public static readonly TimeSpan Ahead = TimeSpan.FromHours(48);

    public static WidgetSnapshot Build(WidgetInputs input)
    {
        var zone = input.Zone;
        var now = input.Now;
        var culture = input.Culture;
        var t = input.Texts;
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime);
        var until = now + Ahead;
        var timePattern = culture.Equals(CultureInfo.InvariantCulture) ? "HH:mm" : culture.DateTimeFormat.ShortTimePattern;
        string Time(DateTimeOffset at) => TimeZoneInfo.ConvertTime(at, zone).ToString(timePattern, culture);
        string Day(DateOnly d) => DayLabel.AlarmDay(d, today, t.Today, t.Tomorrow, culture);

        var days = Enumerable.Range(0, 3).Select(i =>
        {
            var d = today.AddDays(i);
            return new WidgetDay(Iso(d), Day(d), Unix(CalendarDay(d, zone)), Unix(CalendarDay(d.AddDays(1), zone)));
        }).ToList();

        var events = input.Events
            .Where(x => x.Event.Status != EventStatus.Cancelled && !x.Placeholder && x.Event.End > now && x.Event.Start < until)
            .OrderBy(x => x.Event.IsAllDay ? CalendarDay(x.Event.LocalStartDate(zone), zone) : x.Event.Start)
            .ThenByDescending(x => x.Event.IsAllDay)
            .ThenBy(x => x.Event.Title, StringComparer.Ordinal)
            .Take(MaxEvents)
            .Select(x =>
            {
                var e = x.Event;
                var where = ReminderText.Where(x.Location, input.Where with { Culture = culture });
                return new WidgetEvent(e.Id, e.Title.Trim(), Unix(e.Start), Unix(e.End), e.IsAllDay, Iso(e.LocalStartDate(zone)), x.Color,
                    e.IsAllDay ? t.AllDay : $"{Time(e.Start)}–{Time(e.End)}",
                    e.IsAllDay ? "" : Time(e.Start), e.IsAllDay ? "" : Time(e.End),
                    where, x.Location.Kind == LocationKind.Online, x.AlarmMark);
            })
            .ToList();

        var rings = input.Rings
            .Where(r => r.At > now)
            .OrderBy(r => r.At)
            .Take(MaxAlarms)
            .Select(r =>
            {
                var date = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(r.At, zone).DateTime);
                var link = r.Alarm.WakeUp;
                var title = link is not null && string.IsNullOrWhiteSpace(r.Alarm.Label)
                    ? string.Format(culture, t.DayStartsWith, link.EventTitle, Time(link.EventStart))
                    : r.Title;
                return new WidgetRing(r.Alarm.Id.ToString("N"), Unix(r.At), Time(r.At), Day(date), Iso(date), title, link is not null,
                    r.Series.Where(s => s > r.At).Order().Select(Time).ToList(),
                    link is not null ? AppLink.AutomaticAlarms : AppLink.Alarms);
            })
            .ToList();

        // A skipped wake-up day before the next ring (or within the wake-up week when nothing rings).
        var lastSkip = rings.Count > 0
            ? DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.FromUnixTimeSeconds(rings[0].At), zone).DateTime)
            : today.AddDays(WakeUp.WakeUpPlanner.DaysAhead);
        var skipped = input.SkipDates.Where(d => d >= today && d <= lastSkip).Distinct().Order()
            .Select(d => new WidgetSkip(Iso(d), Day(d)))
            .ToList();

        WidgetTask Task(WidgetTaskInput x)
        {
            var reminder = x.Task.Reminder;
            var time = reminder is { Time: { } at } && reminder.Date == today ? at.ToString(timePattern, culture) : null;
            return new WidgetTask(x.Task.Id.ToString("N"), x.Task.Title.Trim(), x.Color, time, x.Task.IsDone);
        }

        var tasks = new WidgetTasks
        {
            Today = input.Today.Take(MaxTodayTasks).Select(Task).ToList(),
            Anytime = input.Anytime.Take(MaxAnytimeTasks).Select(Task).ToList(),
            TodayTotal = input.Today.Count,
            AnytimeTotal = input.Anytime.Count,
        };

        var boundaries = events.SelectMany(e => new[] { e.Start, e.End })
            .Concat(days.Skip(1).Select(d => d.Start))
            .Concat(rings.Select(r => r.At))
            .Where(b => b > Unix(now))
            .Distinct()
            .Order()
            .Take(MaxBoundaries)
            .ToList();

        return new WidgetSnapshot
        {
            WrittenAt = Unix(now),
            Culture = culture.Equals(CultureInfo.InvariantCulture) ? "en-US" : culture.Name,
            TimeZone = zone.Id,
            Clock24h = !timePattern.Contains('t') && !timePattern.Contains('h'),
            State = !input.Loaded ? WidgetState.Loading : input.HasCalendars ? WidgetState.Ready : WidgetState.NoCalendars,
            Texts = t,
            Days = days,
            Events = events,
            Alarms = rings,
            Skipped = skipped,
            Tasks = tasks,
            Boundaries = boundaries,
        };
    }

    /// <summary>The snapshot's parts that each widget draws, so only the widgets whose part changed are reloaded.</summary>
    public static WidgetKinds Changed(WidgetSnapshot? before, WidgetSnapshot after)
    {
        if (before is null || before.Version != after.Version || before.Culture != after.Culture || before.TimeZone != after.TimeZone
            || before.Clock24h != after.Clock24h || before.Texts != after.Texts || before.State != after.State
            || !before.Days.SequenceEqual(after.Days))
        {
            return WidgetKinds.All;
        }

        var kinds = WidgetKinds.None;
        if (!before.Events.SequenceEqual(after.Events))
        {
            kinds |= WidgetKinds.UpNext;
        }

        if (!before.Alarms.Select(Key).SequenceEqual(after.Alarms.Select(Key)) || !before.Skipped.SequenceEqual(after.Skipped))
        {
            kinds |= WidgetKinds.Alarm;
        }

        if (!TasksEqual(before.Tasks, after.Tasks))
        {
            kinds |= WidgetKinds.Tasks | WidgetKinds.UpNext; // the large Up next shows "3 tasks today"
        }

        return kinds;

        static string Key(WidgetRing r) => $"{r.AlarmId}|{r.At}|{r.Time}|{r.Day}|{r.Title}|{r.Link}|{string.Join(",", r.Series)}";
    }

    private static bool TasksEqual(WidgetTasks a, WidgetTasks b) =>
        a.TodayTotal == b.TodayTotal && a.AnytimeTotal == b.AnytimeTotal && a.Today.SequenceEqual(b.Today) && a.Anytime.SequenceEqual(b.Anytime);

    /// <summary>Midnight starting <paramref name="day"/> (resolves DST gaps like the calendar does).</summary>
    private static DateTimeOffset CalendarDay(DateOnly day, TimeZoneInfo zone) => AlarmSchedule.At(day, TimeOnly.MinValue, zone);

    private static long Unix(DateTimeOffset at) => at.ToUnixTimeSeconds();

    private static string Iso(DateOnly d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}

/// <summary>
/// What a widget shows at a given moment, from a snapshot that may be hours old (time moves on, the snapshot
/// doesn't). Android draws with this; the Swift extension mirrors it (<c>Snapshot.swift</c>).
/// </summary>
public static class WidgetView
{
    /// <summary>The event going on now, else the next one (timed events; all-day ones only when nothing else is left).</summary>
    public static WidgetEvent? UpNext(WidgetSnapshot s, long now) =>
        s.Events.Where(e => !e.AllDay && e.End > now).OrderBy(e => e.Start).FirstOrDefault();

    /// <summary>Today's timed events after <paramref name="current"/> (the medium and large widgets' list).</summary>
    public static IReadOnlyList<WidgetEvent> LaterToday(WidgetSnapshot s, long now, WidgetEvent? current, int max)
    {
        var today = Today(s, now);
        return s.Events
            .Where(e => !e.AllDay && e.End > now && e != current && today is not null && e.Day == today.Date)
            .OrderBy(e => e.Start)
            .Take(max)
            .ToList();
    }

    /// <summary>The rest of today: timed events that haven't ended, all-day ones first (the large widget's agenda).</summary>
    public static IReadOnlyList<WidgetEvent> Agenda(WidgetSnapshot s, long now, int max)
    {
        var today = Today(s, now);
        return s.Events
            .Where(e => today is not null && e.Day == today.Date && e.End > now)
            .OrderByDescending(e => e.AllDay)
            .ThenBy(e => e.Start)
            .Take(max)
            .ToList();
    }

    /// <summary>The day <paramref name="now"/> falls in, or null when the snapshot doesn't reach that far.</summary>
    public static WidgetDay? Today(WidgetSnapshot s, long now) => s.Days.FirstOrDefault(d => d.Start <= now && now < d.End);

    /// <summary>Nothing more today: the next event is on a later day (or there is none).</summary>
    public static bool NothingMoreToday(WidgetSnapshot s, long now, WidgetEvent? next) =>
        Today(s, now) is not { } today || next is null || next.Day != today.Date;

    /// <summary>"Now · until 10:30" or "in 25 min" / "in 1 h 30 min"; "" when it's more than a day away.</summary>
    public static string When(WidgetSnapshot s, WidgetEvent e, long now)
    {
        var t = s.Texts;
        if (e.Start <= now)
        {
            return string.Format(Culture(s), t.NowUntil, e.EndTime);
        }

        var minutes = (int)Math.Ceiling((e.Start - now) / 60.0);
        if (minutes >= 24 * 60)
        {
            return "";
        }

        // Beyond the hour, 5-minute steps: the widgets redraw every 5 minutes there (NextRefresh).
        if (minutes > 60)
        {
            minutes = (minutes + 4) / 5 * 5;
        }

        var h = minutes / 60;
        var m = minutes % 60;
        var c = Culture(s);
        var span = h == 0 ? string.Format(c, t.Minutes, m)
            : m == 0 ? string.Format(c, t.Hours, h)
            : $"{string.Format(c, t.Hours, h)} {string.Format(c, t.Minutes, m)}";
        return string.Format(c, t.InTime, span);
    }

    /// <summary>
    /// When a widget drawn at <paramref name="now"/> next needs redrawing: the next boundary (an event starts or ends,
    /// midnight, a ring), every minute in the hour before the next event ("in 25 min"), every 5 minutes before that
    /// (up to a day ahead, when "in 3 h 15 min" shows). Null when nothing changes any more (the snapshot ran out).
    /// </summary>
    public static long? NextRefresh(WidgetSnapshot s, long now)
    {
        long? next = s.Boundaries.Where(b => b > now).Order().Cast<long?>().FirstOrDefault();
        if (UpNext(s, now) is { } e && e.Start > now && e.Start - now < 24 * 3600)
        {
            var step = e.Start - now <= 3600 ? 60 : 300;
            var tick = (now / step + 1) * step;
            next = next is { } b ? Math.Min(b, tick) : tick;
        }

        return next;
    }

    /// <summary>The next ring that hasn't happened yet.</summary>
    public static WidgetRing? NextAlarm(WidgetSnapshot s, long now) => s.Alarms.FirstOrDefault(a => a.At > now);

    /// <summary>The snapshot is more than a day old: "Open OnCue to update".</summary>
    public static bool IsStale(WidgetSnapshot s, long now) => now - s.WrittenAt > 24 * 3600;

    /// <summary>The label of the day that holds <paramref name="date"/> (the snapshot's own Today/Tomorrow/weekday).</summary>
    public static string DayOf(WidgetSnapshot s, string date) => s.Days.FirstOrDefault(d => d.Date == date)?.Label ?? date;

    /// <summary>
    /// A day's word at draw time: Today or Tomorrow from the day <paramref name="now"/> falls in, else the word
    /// written with the snapshot. That word is a weekday for any date still two or more days ahead (it was written
    /// earlier), so a widget that outlives midnight still says "Today" for the alarm it called "Tomorrow".
    /// </summary>
    public static string DayLabel(WidgetSnapshot s, string date, string written, long now)
    {
        if (Today(s, now) is not { } today || !DateOnly.TryParseExact(today.Date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d))
        {
            return written;
        }

        return date == today.Date ? s.Texts.Today
            : date == d.AddDays(1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ? s.Texts.Tomorrow
            : written;
    }

    /// <summary>"Tuesday skipped" (or "Today skipped").</summary>
    public static string SkipText(WidgetSnapshot s, WidgetSkip skip, long now) =>
        string.Format(Culture(s), s.Texts.Skipped, DayLabel(s, skip.Date, skip.Day, now));

    private static CultureInfo Culture(WidgetSnapshot s)
    {
        try
        {
            return CultureInfo.GetCultureInfo(s.Culture);
        }
        catch (CultureNotFoundException)
        {
            return CultureInfo.InvariantCulture;
        }
    }
}
