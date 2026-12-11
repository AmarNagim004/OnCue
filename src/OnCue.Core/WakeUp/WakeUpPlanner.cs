using System.Text.Json;
using OnCue.Core.Alarms;
using OnCue.Core.Calendars;
using OnCue.Core.Calendars.Parsing;
using OnCue.Core.Storage;

namespace OnCue.Core.WakeUp;

/// <summary>
/// Turns wake-up rules and the calendar into alarms. Pure: the same rules, events and stored alarms always give
/// the same result, so regenerating after every sync, edit or rule change never duplicates anything.
/// <list type="number">
///   <item><see cref="Plan"/>: per rule and day (today + <see cref="DaysAhead"/>), the first counted event and the alarm times.</item>
///   <item><see cref="Reconcile"/>: the alarms to add, update and delete, keeping the user's edits, plus notices
///   when the first event of today or tomorrow moved or disappeared.</item>
/// </list>
/// </summary>
public static class WakeUpPlanner
{
    /// <summary>Days after today that get alarms (so a week ahead is always covered).</summary>
    public const int DaysAhead = 7;

    // ---------------------------------------------------------------- Planning

    /// <param name="from">First day to plan; default today.</param>
    /// <param name="to">Last day to plan; default today + <see cref="DaysAhead"/>. A later range only previews (marks on the calendar).</param>
    public static IReadOnlyList<WakeUpDayPlan> Plan(IReadOnlyList<WakeUpCandidate> candidates, WakeUpSettings settings,
        DateTimeOffset now, TimeZoneInfo zone, DateOnly? from = null, DateOnly? to = null)
    {
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime);
        var firstDay = from ?? today;
        var lastDay = to ?? today.AddDays(DaysAhead);
        var keywords = Keywords(settings);
        var byDay = candidates
            .Where(c => !c.Event.IsAllDay)
            .GroupBy(c => c.Event.LocalStartDate(zone))
            .ToDictionary(g => g.Key, g => g.OrderBy(c => c.Event.Start).ToList());

        var plans = new List<WakeUpDayPlan>();
        foreach (var rule in settings.Rules.Where(r => r.Enabled))
        {
            for (var day = firstDay; day <= lastDay; day = day.AddDays(1))
            {
                if (rule.Days.Contains(day.DayOfWeek))
                {
                    plans.Add(PlanDay(rule, day, byDay.GetValueOrDefault(day) ?? [], settings, keywords, zone));
                }
            }
        }

        return plans;
    }

    /// <summary>One rule, one day. <paramref name="candidates"/> are that day's events in start order.</summary>
    public static WakeUpDayPlan PlanDay(WakeUpRule rule, DateOnly day, IEnumerable<WakeUpCandidate> candidates, WakeUpSettings settings,
        IReadOnlyList<string> keywords, TimeZoneInfo zone)
    {
        var plan = new WakeUpDayPlan { Rule = rule, Day = day };
        if (settings.IsOnVacation(day))
        {
            return plan with { Gap = WakeUpGap.Vacation };
        }

        if (settings.SkipDates.Contains(day))
        {
            return plan with { Gap = WakeUpGap.Skipped };
        }

        var first = candidates.FirstOrDefault(c => Counts(c, rule, keywords));
        if (first is null)
        {
            return plan with { Gap = WakeUpGap.NoEvents };
        }

        var online = first.Location.Kind == LocationKind.Online;
        var lead = LeadFor(rule, online, first.LeadMinutes);
        var times = Times(first.Event.Start, rule, online, day, settings.EarliestTime, zone, out var shifted, first.LeadMinutes);
        return plan with
        {
            Anchor = first.Event,
            AnchorLocation = first.Location,
            Online = online,
            LeadMinutes = lead,
            LeadIsOwn = first.LeadMinutes is not null,
            Times = times,
            ShiftedByEarliest = shifted,
            Gap = times.Count == 0 ? WakeUpGap.TooEarly : WakeUpGap.None,
        };
    }

    /// <summary>Whether an event can be the first event of the day for this rule.</summary>
    public static bool Counts(WakeUpCandidate c, WakeUpRule rule, IReadOnlyList<string> keywords)
    {
        var e = c.Event;
        if (e.IsAllDay || e.Status == EventStatus.Cancelled || c.Excluded)
        {
            return false;
        }

        if (rule.CalendarIds is { } calendars && !calendars.Contains(e.SourceId))
        {
            return false;
        }

        if (IsPlaceholder(c))
        {
            return false;
        }

        if (keywords.Count > 0)
        {
            var title = EventSearch.Normalize(e.Title);
            if (keywords.Any(k => title.Contains(k, StringComparison.Ordinal)))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>"n.v.t." (not applicable): HR's placeholder reservations. HR parses it to "no location".</summary>
    public static bool IsPlaceholder(WakeUpCandidate c) =>
        (c.Location.Kind == LocationKind.None && c.IgnoreEmptyLocation) ||
        (c.Location.Kind == LocationKind.Text && HrLocationParser.IsNotApplicable(c.Location.Raw ?? ""));

    public static IReadOnlyList<string> Keywords(WakeUpSettings settings) =>
        settings.IgnoreKeywords.Select(k => EventSearch.Normalize(k).Trim()).Where(k => k.Length > 0).Distinct().ToList();

    /// <summary>The user's own lead time (event, else series) wins over the rule's, online or not; clamped to the rule limits.</summary>
    public static int LeadFor(WakeUpRule rule, bool online, int? own) =>
        own is { } minutes ? Math.Clamp(minutes, WakeUpRule.MinLeadMinutes, WakeUpRule.MaxLeadMinutes) : rule.LeadFor(online);

    /// <summary>
    /// The alarm instants for an event starting at <paramref name="start"/>: lead time before, then every gap.
    /// When the first alarm would be before the earliest allowed time, the whole series moves later (keeping its
    /// spacing). Alarms at or after the start are dropped.
    /// </summary>
    public static IReadOnlyList<DateTimeOffset> Times(DateTimeOffset start, WakeUpRule rule, bool online, DateOnly day,
        TimeOnly? earliest, TimeZoneInfo zone, out bool shifted, int? leadMinutes = null)
    {
        shifted = false;
        var first = start - TimeSpan.FromMinutes(LeadFor(rule, online, leadMinutes));
        if (earliest is { } e)
        {
            var limit = AlarmSchedule.At(day, e, zone);
            if (first < limit)
            {
                first = limit;
                shifted = true;
            }
        }

        var times = new List<DateTimeOffset>(rule.AlarmCount);
        for (var i = 0; i < rule.AlarmCount; i++)
        {
            var t = Minute(first + TimeSpan.FromMinutes(i * rule.GapMinutes));
            if (t >= start)
            {
                break;
            }

            times.Add(t);
        }

        return times;
    }

    // ---------------------------------------------------------------- Alarms

    /// <summary>Stable alarm id of a slot: the same rule, day and position always map to the same alarm.</summary>
    public static Guid SlotId(Guid ruleId, DateOnly day, int index)
    {
        var text = $"wake|{ruleId:N}|{day:yyyy-MM-dd}|{index}";
        ulong a = 14695981039346656037, b = 1099511628211 ^ 0x9E3779B97F4A7C15;
        foreach (var ch in text)
        {
            a = (a ^ ch) * 1099511628211;
            b = (b ^ ch) * 1099511628211 + 0x632BE59BD9B4E019;
        }

        Span<byte> bytes = stackalloc byte[16];
        BitConverter.TryWriteBytes(bytes, a);
        BitConverter.TryWriteBytes(bytes[8..], b);
        bytes[7] = (byte)((bytes[7] & 0x0F) | 0x80); // a "version 8" (custom) GUID
        bytes[8] = (byte)((bytes[8] & 0x3F) | 0x80);
        return new Guid(bytes);
    }

    /// <summary>The alarm a slot gets from its rule, before any edits by the user.</summary>
    public static Alarm Baseline(WakeUpDayPlan plan, int index, DateTimeOffset now, TimeZoneInfo zone)
    {
        var rule = plan.Rule;
        var local = TimeZoneInfo.ConvertTime(plan.Times[index], zone);
        var last = index == plan.Times.Count - 1;
        var mission = rule.MissionOnLastOnly && !last ? new MissionSettings { Kind = MissionKind.None, Count = 0 } : rule.Mission;
        return new Alarm
        {
            Id = SlotId(rule.Id, plan.Day, index),
            Time = new TimeOnly(local.Hour, local.Minute),
            Date = DateOnly.FromDateTime(local.DateTime),
            Enabled = true,
            Sound = rule.Sound,
            GradualVolume = rule.GradualVolume,
            Vibrate = rule.Vibrate,
            Vibration = rule.Vibration,
            Snooze = rule.Snooze,
            Mission = mission,
            // Only where the series ends: its last alarm, or one whose mission ends it (M28).
            WakeCheckMinutes = last || mission.Kind != MissionKind.None ? rule.WakeCheckMinutes : null,
            WakeUp = new WakeUpLink
            {
                RuleId = rule.Id,
                Day = plan.Day,
                Index = index,
                Count = plan.Times.Count,
                EventId = plan.Anchor!.Id,
                EventTitle = plan.Anchor.Title,
                EventStart = plan.Anchor.Start,
            },
            CreatedAt = now,
            UpdatedAt = now,
        };
    }

    /// <summary>The baseline with the user's earlier edits of this slot applied (a moved time stays moved relative to the rule).</summary>
    public static Alarm Merge(Alarm baseline, Alarm? existing, DateTimeOffset now, TimeZoneInfo zone)
    {
        if (existing?.WakeUp is not { } old)
        {
            return baseline;
        }

        var edits = old.Edits;
        var merged = baseline with
        {
            WakeUp = baseline.WakeUp! with { Edits = edits, ShiftMinutes = old.ShiftMinutes },
            CreatedAt = existing.CreatedAt,
            Enabled = edits.HasFlag(WakeUpEdits.Enabled) ? existing.Enabled : baseline.Enabled,
            Label = edits.HasFlag(WakeUpEdits.Label) ? existing.Label : baseline.Label,
            Sound = edits.HasFlag(WakeUpEdits.Sound) ? existing.Sound : baseline.Sound,
            Vibrate = edits.HasFlag(WakeUpEdits.Vibrate) ? existing.Vibrate : baseline.Vibrate,
            Vibration = edits.HasFlag(WakeUpEdits.Vibrate) ? existing.Vibration : baseline.Vibration,
            GradualVolume = edits.HasFlag(WakeUpEdits.GradualVolume) ? existing.GradualVolume : baseline.GradualVolume,
            Snooze = edits.HasFlag(WakeUpEdits.Snooze) ? existing.Snooze : baseline.Snooze,
            Mission = edits.HasFlag(WakeUpEdits.Mission) ? existing.Mission : baseline.Mission,
            WakeCheckMinutes = edits.HasFlag(WakeUpEdits.WakeCheck) ? existing.WakeCheckMinutes : baseline.WakeCheckMinutes,
        };

        if (edits.HasFlag(WakeUpEdits.Time) && old.ShiftMinutes != 0)
        {
            var at = AlarmSchedule.At(baseline.Date!.Value, baseline.Time, zone) + TimeSpan.FromMinutes(old.ShiftMinutes);
            var local = TimeZoneInfo.ConvertTime(at, zone);
            merged = merged with { Date = DateOnly.FromDateTime(local.DateTime), Time = new TimeOnly(local.Hour, local.Minute) };
        }

        return Same(merged, existing) ? existing : merged with { UpdatedAt = now };
    }

    /// <summary>
    /// The user saved a generated alarm: remember which settings they changed (and by how many minutes they moved
    /// it), so the next regeneration keeps them. It stays a dated one-off alarm.
    /// </summary>
    public static Alarm RecordEdits(Alarm previous, Alarm edited, TimeZoneInfo zone)
    {
        if (previous.WakeUp is not { } link || previous.Date is not { } date)
        {
            return edited;
        }

        var edits = link.Edits;
        var shift = link.ShiftMinutes;
        var editedDate = edited.Date ?? date;
        if (edited.Enabled != previous.Enabled) edits |= WakeUpEdits.Enabled;
        if (edited.Label != previous.Label) edits |= WakeUpEdits.Label;
        if (edited.Sound != previous.Sound) edits |= WakeUpEdits.Sound;
        if (edited.Vibrate != previous.Vibrate || edited.Vibration != previous.Vibration) edits |= WakeUpEdits.Vibrate;
        if (edited.GradualVolume != previous.GradualVolume) edits |= WakeUpEdits.GradualVolume;
        if (edited.Snooze != previous.Snooze) edits |= WakeUpEdits.Snooze;
        if (edited.Mission != previous.Mission) edits |= WakeUpEdits.Mission;
        if (edited.WakeCheckMinutes != previous.WakeCheckMinutes) edits |= WakeUpEdits.WakeCheck;
        if (edited.Time != previous.Time || editedDate != date)
        {
            edits |= WakeUpEdits.Time;
            shift += (int)Math.Round((AlarmSchedule.At(editedDate, edited.Time, zone) - AlarmSchedule.At(date, previous.Time, zone)).TotalMinutes);
        }

        return edited with
        {
            Date = editedDate,
            RepeatDays = [],
            SkipDate = null,
            WakeUp = link with { Edits = edits, ShiftMinutes = shift },
        };
    }

    /// <summary>
    /// What to change so the stored generated alarms match the plans.
    /// <list type="bullet">
    ///   <item>Only future slots are made. A rule's day is left alone once one of its alarms has rung (or is ringing or snoozed).</item>
    ///   <item>Two rules never ring at the same minute (the first rule wins).</item>
    ///   <item>Alarms of past days, removed rules and days that no longer qualify are deleted.</item>
    ///   <item>With <paramref name="notify"/>: a notice per day (today, tomorrow) whose first event moved or disappeared.</item>
    /// </list>
    /// </summary>
    public static WakeUpChanges Reconcile(IReadOnlyList<WakeUpDayPlan> plans, IReadOnlyCollection<Alarm> existing, AlarmRuntime runtime,
        DateTimeOffset now, TimeZoneInfo zone, bool notify)
    {
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime);
        var generated = existing.Where(a => a.WakeUp is not null).ToDictionary(a => a.Id);

        bool Busy(Alarm a) => runtime.Ringing == a.Id || runtime.SnoozedUntil.ContainsKey(a.Id);
        var locked = generated.Values
            .Where(a => Busy(a) || (a.Date is { } d && AlarmSchedule.At(d, a.Time, zone) <= now))
            .Select(a => (a.WakeUp!.RuleId, a.WakeUp.Day))
            .ToHashSet();

        var desired = new Dictionary<Guid, Alarm>();
        var taken = new HashSet<DateTimeOffset>();
        foreach (var plan in plans)
        {
            if (plan.Anchor is null || locked.Contains((plan.Rule.Id, plan.Day)))
            {
                continue;
            }

            for (var i = 0; i < plan.Times.Count; i++)
            {
                if (plan.Times[i] > now && taken.Add(plan.Times[i]))
                {
                    var baseline = Baseline(plan, i, now, zone);
                    desired[baseline.Id] = baseline;
                }
            }
        }

        var upserts = new List<Alarm>();
        foreach (var baseline in desired.Values)
        {
            var current = generated.GetValueOrDefault(baseline.Id);
            var merged = Merge(baseline, current, now, zone);
            if (!ReferenceEquals(merged, current))
            {
                upserts.Add(merged);
            }
        }

        var deletes = generated.Values
            .Where(a => !Busy(a))
            .Where(a => a.WakeUp!.Day < today || (!locked.Contains((a.WakeUp.RuleId, a.WakeUp.Day)) && !desired.ContainsKey(a.Id)))
            .Select(a => a.Id)
            .ToList();

        var final = desired.Values.Select(a => upserts.FirstOrDefault(u => u.Id == a.Id) ?? generated.GetValueOrDefault(a.Id) ?? a).ToList();
        var notices = notify ? Notices(plans, generated.Values, final, locked, today, zone) : [];
        return new WakeUpChanges(upserts.OrderBy(a => a.Date).ThenBy(a => a.Time).ToList(), deletes, notices);
    }

    private static List<WakeUpNotice> Notices(IReadOnlyList<WakeUpDayPlan> plans, IEnumerable<Alarm> before, IEnumerable<Alarm> after,
        HashSet<(Guid, DateOnly)> locked, DateOnly today, TimeZoneInfo zone)
    {
        var notices = new List<WakeUpNotice>();
        foreach (var day in new[] { today, today.AddDays(1) })
        {
            if (locked.Any(l => l.Item2 == day))
            {
                continue; // the morning has started: too late to move anything
            }

            var old = before.Where(a => a.WakeUp!.Day == day).MinBy(a => a.WakeUp!.EventStart)?.WakeUp;
            if (old is null)
            {
                continue; // there were no alarms: nothing moved
            }

            var dayPlans = plans.Where(p => p.Day == day).ToList();
            if (dayPlans.Count == 0 || dayPlans.Any(p => p.Gap is WakeUpGap.Skipped or WakeUpGap.Vacation))
            {
                continue; // the user turned the day off; that's not news
            }

            var first = dayPlans.Where(p => p.Anchor is not null).MinBy(p => p.Anchor!.Start);
            if (first?.Anchor?.Start == old.EventStart)
            {
                continue;
            }

            var times = after
                .Where(a => a.WakeUp!.Day == day && a.Enabled && a.Date is not null)
                .Select(a => AlarmSchedule.At(a.Date!.Value, a.Time, zone))
                .Distinct()
                .Order()
                .ToList();
            notices.Add(new WakeUpNotice(day, day == today, first?.Anchor?.Start, first?.Anchor?.Id, first?.Anchor?.Title, old.EventTitle, times));
        }

        return notices;
    }

    private static DateTimeOffset Minute(DateTimeOffset t) => new(t.Ticks - t.Ticks % TimeSpan.TicksPerMinute, t.Offset);

    private static bool Same(Alarm a, Alarm b) =>
        JsonSerializer.Serialize(a with { UpdatedAt = default }, CoreJson.Default.Alarm) ==
        JsonSerializer.Serialize(b with { UpdatedAt = default }, CoreJson.Default.Alarm);
}
