using System.Globalization;
using OnCue.Core.Calendars;
using OnCue.Core.Planner;

namespace OnCue.Core.Reminders;

/// <summary>An event that may get reminders, with its effective offsets and location (overlay applied).</summary>
public sealed record ReminderCandidate(CalendarEvent Event, LocationInfo Location, IReadOnlyList<int> Offsets);

/// <summary>An open task with a reminder, and its project's name for the notification's second line.</summary>
public sealed record TaskReminderCandidate(PlanTask Task, string? Project);

/// <summary>
/// How many notifications may be pending. iOS allows 64 per app in total; alarms (milestone 5) are
/// <see cref="Reserved"/> first and reminders share the rest.
/// </summary>
public sealed record ReminderBudget(int Capacity, int Reserved = 0)
{
    public int Available => Math.Max(0, Capacity - Reserved);
}

/// <summary>
/// Turns events + offsets, and tasks with a reminder, into the exact set of local notifications to keep pending: a rolling window in time
/// order, cut where the budget runs out. Pure and deterministic; re-run after every sync, edit, app open,
/// settings change and background refresh (see <see cref="ReminderService"/>).
/// </summary>
public static class ReminderPlanner
{
    /// <summary>All-day events are reminded relative to 09:00 on their first day ("1 day before" = 09:00 the day before).</summary>
    public static readonly TimeOnly AllDayAnchor = new(9, 0);

    /// <summary>How far ahead to schedule. Further reminders are planned on a later reschedule.</summary>
    public static readonly TimeSpan Horizon = TimeSpan.FromDays(14);

    /// <summary>Upcoming notifications planned per task, so an hourly one doesn't take every slot (iOS has 64).</summary>
    public const int MaxPerTask = 24;

    /// <summary>Reminder notification ids live at and above this value; alarms (M5) use the range below it.</summary>
    public const int IdBase = 0x1000_0000;

    /// <summary>Fixed id of the "open OnCue to keep reminders coming" notification.</summary>
    public const int NudgeId = IdBase - 1;

    public static ReminderPlan Plan(
        IEnumerable<ReminderCandidate> candidates,
        ReminderState state,
        ReminderPreferences prefs,
        ReminderBudget budget,
        DateTimeOffset now,
        TimeZoneInfo zone,
        ReminderStrings strings,
        IEnumerable<TaskReminderCandidate>? tasks = null)
    {
        if (!prefs.Enabled || budget.Available <= 0)
        {
            return ReminderPlan.Empty;
        }

        var horizonEnd = now + Horizon;
        var drafts = new List<Draft>();
        foreach (var c in candidates)
        {
            if (c.Event.Status == EventStatus.Cancelled || c.Offsets.Count == 0)
            {
                continue;
            }

            AddDrafts(c, state, prefs, now, horizonEnd, zone, strings, drafts);
        }

        foreach (var t in tasks ?? [])
        {
            AddDrafts(t, state, prefs, now, horizonEnd, zone, strings, drafts);
        }

        drafts.Sort(static (a, b) =>
        {
            var byTime = a.FireAt.CompareTo(b.FireAt);
            if (byTime != 0) return byTime;
            var byKind = Rank(a.Kind).CompareTo(Rank(b.Kind));
            return byKind != 0 ? byKind : string.CompareOrdinal(a.Seed, b.Seed);
        });

        var available = budget.Available;
        var truncated = drafts.Count > available;
        // When the window is cut short, the last slot goes to a quiet nudge to open the app (if there is room for one).
        var take = truncated && available >= 2 ? available - 1 : Math.Min(available, drafts.Count);

        var used = new HashSet<int>();
        var items = new List<PlannedNotification>(take + 1);
        foreach (var d in drafts.Take(take))
        {
            var fireLocal = TimeZoneInfo.ConvertTime(d.FireAt, zone);
            items.Add(new PlannedNotification
            {
                Id = AllocateId(d.Seed, used),
                Kind = d.Kind,
                Key = d.Key,
                EventId = d.Target,
                FireAt = d.FireAt,
                Title = d.Title(d.FireAt),
                Body = d.Body(),
                Silent = prefs.IsQuiet(TimeOnly.FromDateTime(fireLocal.DateTime)),
            });
        }

        if (truncated && available >= 2 && items.Count > 0)
        {
            items.Add(new PlannedNotification
            {
                Id = NudgeId,
                Kind = ReminderKind.Nudge,
                Key = string.Empty,
                FireAt = items[^1].FireAt + TimeSpan.FromMinutes(1),
                Title = strings.NudgeTitle,
                Body = strings.NudgeBody,
                Silent = true,
            });
        }

        return new ReminderPlan(items, truncated, drafts.Count);
    }

    /// <summary>The moment offsets count back from: the start, or 09:00 local on an all-day event's first day.</summary>
    public static DateTimeOffset Anchor(CalendarEvent e, TimeZoneInfo zone) =>
        e.IsAllDay && e.StartDate is { } d ? Local(d, AllDayAnchor, zone) : e.Start;

    /// <summary>When the event is over (repeats never run past it).</summary>
    public static DateTimeOffset EndOf(CalendarEvent e, TimeZoneInfo zone) =>
        e.IsAllDay && e.EndDate is { } d ? Local(d, TimeOnly.MinValue, zone) : e.End;

    private static void AddDrafts(ReminderCandidate c, ReminderState state, ReminderPreferences prefs,
        DateTimeOffset now, DateTimeOffset horizonEnd, TimeZoneInfo zone, ReminderStrings strings, List<Draft> drafts)
    {
        var e = c.Event;
        var anchor = Anchor(e, zone);
        var end = EndOf(e, zone);
        if (end <= anchor)
        {
            end = anchor + TimeSpan.FromMinutes(1); // zero-length events still allow an "at start" reminder
        }

        // Earliest reminder first, so each chain of repeats can stop where the next reminder takes over.
        var fires = c.Offsets.Where(o => o >= 0).Distinct().OrderDescending()
            .Select(o => (Key: PlannedNotification.MakeKey(e.Id, o), At: anchor - TimeSpan.FromMinutes(o)))
            .ToList();
        AddChains(fires, end, state, prefs, now, horizonEnd, drafts, (kind, key, seed, at) => new Draft(kind, key, seed, at, e.Id,
            fireAt => ReminderText.Title(e, fireAt, zone, strings), () => ReminderText.Body(e, c.Location, zone, strings)));
    }

    /// <summary>
    /// A task's reminders: each occurrence in the window (and its early heads-up) until it's ticked off. Looks a day
    /// back for running repeats and snoozes.
    /// </summary>
    private static void AddDrafts(TaskReminderCandidate c, ReminderState state, ReminderPreferences prefs,
        DateTimeOffset now, DateTimeOffset horizonEnd, TimeZoneInfo zone, ReminderStrings strings, List<Draft> drafts)
    {
        if (c.Task is not { IsDone: false, Reminder: { } reminder } task)
        {
            return;
        }

        var target = TaskReminder.TargetFor(task.Id);
        var moments = new Dictionary<string, DateTimeOffset>(StringComparer.Ordinal);
        var fires = new List<(string Key, DateTimeOffset At)>();
        var upcoming = 0;
        var from = TimeZoneInfo.ConvertTime(now, zone).DateTime.AddDays(-1);
        var until = TimeZoneInfo.ConvertTime(horizonEnd, zone).DateTime;
        foreach (var occurrence in reminder.Occurrences(from))
        {
            var early = reminder.EarlyFor(occurrence);
            if ((early ?? occurrence) > until || upcoming >= MaxPerTask)
            {
                break;
            }

            var at = Local(occurrence, zone);
            var stamp = occurrence.ToString("yyyyMMddHHmm", CultureInfo.InvariantCulture);
            if (early is { } e)
            {
                Add($"{target}|{stamp}|early", Local(e, zone), at);
            }

            Add($"{target}|{stamp}", at, at);
        }

        fires.Sort(static (a, b) => a.At.CompareTo(b.At));
        AddChains(fires, DateTimeOffset.MaxValue, state, prefs, now, horizonEnd, drafts, (kind, key, seed, at) => new Draft(kind, key, seed, at, target,
            fireAt => ReminderText.TaskTitle(task.Title, moments[key], reminder.Time is not null, fireAt, zone, strings), () => c.Project ?? strings.Task));

        void Add(string key, DateTimeOffset fireAt, DateTimeOffset moment)
        {
            moments[key] = moment;
            fires.Add((key, fireAt));
            upcoming += fireAt > now ? 1 : 0;
        }
    }

    /// <summary>The notifications for reminders in time order: each one, its repeats until the next takes over, and its snooze.</summary>
    private static void AddChains(IReadOnlyList<(string Key, DateTimeOffset At)> fires, DateTimeOffset end, ReminderState state,
        ReminderPreferences prefs, DateTimeOffset now, DateTimeOffset horizonEnd, List<Draft> drafts,
        Func<ReminderKind, string, string, DateTimeOffset, Draft> draft)
    {
        for (var i = 0; i < fires.Count; i++)
        {
            var (key, at) = fires[i];

            if (state.Snoozed.TryGetValue(key, out var until) && until > now)
            {
                drafts.Add(draft(ReminderKind.Snooze, key, $"s|{key}", until));
            }

            if (state.Acknowledged.ContainsKey(key))
            {
                continue; // Got it (or snoozed): the chain is done
            }

            if (at > now && at <= horizonEnd)
            {
                drafts.Add(draft(ReminderKind.Reminder, key, $"r|{key}", at));
            }

            if (prefs.RepeatEveryMinutes <= 0)
            {
                continue;
            }

            var limit = i + 1 < fires.Count ? fires[i + 1].At : end;
            for (var k = 1; k <= prefs.RepeatCount; k++)
            {
                var repeatAt = at + TimeSpan.FromMinutes(prefs.RepeatEveryMinutes * k);
                if (repeatAt >= limit || repeatAt > horizonEnd)
                {
                    break;
                }

                if (repeatAt > now)
                {
                    drafts.Add(draft(ReminderKind.Repeat, key, $"r|{key}|{k}", repeatAt));
                }
            }
        }
    }

    private static DateTimeOffset Local(DateOnly date, TimeOnly time, TimeZoneInfo zone) => Local(date.ToDateTime(time), zone);

    private static DateTimeOffset Local(DateTime wallClock, TimeZoneInfo zone)
    {
        var local = DateTime.SpecifyKind(wallClock, DateTimeKind.Unspecified);
        if (zone.IsInvalidTime(local))
        {
            local = local.AddHours(1); // skipped by a DST jump
        }

        return new DateTimeOffset(local, zone.GetUtcOffset(local));
    }

    private static int Rank(ReminderKind kind) => kind switch
    {
        ReminderKind.Snooze => 0,
        ReminderKind.Reminder => 1,
        _ => 2,
    };

    /// <summary>Stable id from the reminder's identity, so unchanged reminders keep their id between reschedules.</summary>
    internal static int AllocateId(string seed, HashSet<int> used)
    {
        const int range = int.MaxValue - IdBase;
        var hash = 2166136261u; // FNV-1a
        foreach (var ch in seed)
        {
            hash = (hash ^ ch) * 16777619u;
        }

        var id = IdBase + (int)(hash % range);
        while (!used.Add(id))
        {
            id = id == int.MaxValue - 1 ? IdBase : id + 1; // rare collision: probe forward
        }

        return id;
    }

    private sealed record Draft(ReminderKind Kind, string Key, string Seed, DateTimeOffset FireAt, string Target, Func<DateTimeOffset, string> Title, Func<string> Body);
}
