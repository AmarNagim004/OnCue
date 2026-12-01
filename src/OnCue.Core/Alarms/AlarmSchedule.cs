namespace OnCue.Core.Alarms;

/// <summary>When an alarm rings next. Pure and time-zone aware (DST gaps and overlaps).</summary>
public static class AlarmSchedule
{
    /// <summary>
    /// The next ring strictly after <paramref name="now"/>, or null when the alarm is off. A wall-clock time that
    /// doesn't exist (spring-forward gap) rings at the first valid minute after it; an ambiguous one (fall back)
    /// rings at its first occurrence.
    /// </summary>
    public static DateTimeOffset? NextRing(Alarm alarm, DateTimeOffset now, TimeZoneInfo zone)
    {
        if (!alarm.Enabled)
        {
            return null;
        }

        if (alarm.Date is { } date)
        {
            var once = At(date, alarm.Time, zone);
            return once > now && alarm.SkipDate != date ? once : null;
        }

        var from = alarm.NotBefore is { } nb && nb > now ? nb : now;
        var localFrom = TimeZoneInfo.ConvertTime(from, zone);
        var day = DateOnly.FromDateTime(localFrom.DateTime);

        // A week plus a day covers every repeat pattern and a skipped date.
        for (var i = 0; i <= 8; i++, day = day.AddDays(1))
        {
            if (alarm.Repeats && !alarm.RepeatDays.Contains(day.DayOfWeek))
            {
                continue;
            }

            if (alarm.SkipDate == day)
            {
                continue;
            }

            var ring = At(day, alarm.Time, zone);
            if (ring > now && ring >= from)
            {
                return ring;
            }
        }

        return null;
    }

    /// <summary>The instant of a wall-clock time on a date, resolving DST gaps forward and overlaps to the earlier instant.</summary>
    public static DateTimeOffset At(DateOnly date, TimeOnly time, TimeZoneInfo zone)
    {
        var local = date.ToDateTime(time, DateTimeKind.Unspecified);
        while (zone.IsInvalidTime(local))
        {
            local = local.AddMinutes(1);
        }

        if (zone.IsAmbiguousTime(local))
        {
            // Two offsets: the larger one is the earlier instant (summer time, before the clocks go back).
            var offset = zone.GetAmbiguousTimeOffsets(local).Max();
            return new DateTimeOffset(local, offset);
        }

        return new DateTimeOffset(local, zone.GetUtcOffset(local));
    }

    /// <summary>"Weekdays", "Every day", "Mon, Wed" or null for a one-off (localised by the UI from the parts).</summary>
    public static RepeatPattern Pattern(Alarm alarm)
    {
        var days = alarm.RepeatDays.ToHashSet();
        if (days.Count == 0) return RepeatPattern.Once;
        if (days.Count == 7) return RepeatPattern.EveryDay;
        if (days.SetEquals(Weekdays)) return RepeatPattern.Weekdays;
        if (days.SetEquals(Weekend)) return RepeatPattern.Weekend;
        return RepeatPattern.Custom;
    }

    public static readonly IReadOnlyList<DayOfWeek> Weekdays =
        [DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday];

    public static readonly IReadOnlyList<DayOfWeek> Weekend = [DayOfWeek.Saturday, DayOfWeek.Sunday];
}

public enum RepeatPattern
{
    Once,
    EveryDay,
    Weekdays,
    Weekend,
    Custom,
}
