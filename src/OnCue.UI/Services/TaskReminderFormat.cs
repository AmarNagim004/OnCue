using System.Globalization;
using Microsoft.Extensions.Localization;
using OnCue.Core.Planner;
using OnCue.UI.Resources;

namespace OnCue.UI.Services;

/// <summary>The repeats offered by name; everything else is <see cref="Custom"/>.</summary>
public enum RepeatPreset
{
    Never,
    Hourly,
    Daily,
    Weekdays,
    Weekends,
    Weekly,
    Biweekly,
    Monthly,
    Quarterly,
    HalfYearly,
    Yearly,
    Custom,
}

/// <summary>Task reminders in words ("Tomorrow, 09:00", "1 h before", "Every 2 weeks · Mon, Fri") and the named repeats.</summary>
public static class TaskReminderFormat
{
    private static readonly DayOfWeek[] Weekdays = [DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday];
    private static readonly DayOfWeek[] Weekend = [DayOfWeek.Saturday, DayOfWeek.Sunday];

    /// <summary>"Tomorrow, 09:00", or just the day without a time.</summary>
    public static string When(DateOnly date, TimeOnly? time, DateOnly today, IStringLocalizer<Strings> L) =>
        time is { } t ? L["TaskRem_DayTime", PlanFormat.Due(date, today, L), t.ToString("t", CultureInfo.CurrentCulture)] : PlanFormat.Due(date, today, L);

    /// <summary>For a task's row: the time, with the day only when that isn't the task's own.</summary>
    public static string Tag(TaskReminder r, DateOnly? taskDate, DateOnly today, IStringLocalizer<Strings> L) =>
        r.Date != taskDate ? When(r.Date, r.Time, today, L) : r.Time?.ToString("t", CultureInfo.CurrentCulture) ?? string.Empty;

    /// <summary>"1 h before", "2 weeks before".</summary>
    public static string Early(int amount, ReminderUnit unit, IStringLocalizer<Strings> L) => L["Reminder_Before", (amount, unit) switch
    {
        (_, ReminderUnit.Minutes) => L["Duration_Minutes", amount].Value,
        (_, ReminderUnit.Hours) => L["Duration_Hours", amount].Value,
        (1, ReminderUnit.Days) => L["TaskRem_OneDay"].Value,
        (1, ReminderUnit.Weeks) => L["TaskRem_OneWeek"].Value,
        (1, ReminderUnit.Months) => L["TaskRem_OneMonth"].Value,
        _ => $"{amount} {UnitName(unit, L)}",
    }];

    public static string UnitName(ReminderUnit unit, IStringLocalizer<Strings> L) => unit switch
    {
        ReminderUnit.Minutes => L["TaskRem_Minutes"],
        ReminderUnit.Hours => L["TaskRem_Hours"],
        ReminderUnit.Days => L["Editor_Days"],
        ReminderUnit.Weeks => L["Editor_Weeks"],
        _ => L["Editor_Months"],
    };

    /// <summary>"hours" … "years": what "every N" counts.</summary>
    public static string UnitName(ReminderFrequency frequency, IStringLocalizer<Strings> L) => frequency switch
    {
        ReminderFrequency.Hourly => L["TaskRem_Hours"],
        ReminderFrequency.Weekly => L["Editor_Weeks"],
        ReminderFrequency.Monthly => L["Editor_Months"],
        ReminderFrequency.Yearly => L["TaskRem_Years"],
        _ => L["Editor_Days"],
    };

    public static string PresetName(RepeatPreset preset, IStringLocalizer<Strings> L) => preset switch
    {
        RepeatPreset.Never => L["Repeat_None"],
        RepeatPreset.Daily => L["Repeat_Daily"],
        RepeatPreset.Weekdays => L["Alarm_Weekdays"],
        RepeatPreset.Weekends => L["Alarm_Weekend"],
        RepeatPreset.Weekly => L["Repeat_Weekly"],
        RepeatPreset.Custom => L["Repeat_Custom"],
        _ => L[$"TaskRem_{preset}"],
    };

    public static string FrequencyName(ReminderFrequency frequency, IStringLocalizer<Strings> L) => PresetName(frequency switch
    {
        ReminderFrequency.Hourly => RepeatPreset.Hourly,
        ReminderFrequency.Weekly => RepeatPreset.Weekly,
        ReminderFrequency.Monthly => RepeatPreset.Monthly,
        ReminderFrequency.Yearly => RepeatPreset.Yearly,
        _ => RepeatPreset.Daily,
    }, L);

    public static string OrdinalName(int ordinal, IStringLocalizer<Strings> L) => L[ordinal < 0 ? "TaskRem_Last" : $"TaskRem_Nth{ordinal}"];

    public static string OrdinalDayName(OrdinalDay day, IStringLocalizer<Strings> L) => day switch
    {
        OrdinalDay.Day => L["TaskRem_DayOfMonth"],
        OrdinalDay.Weekday => L["TaskRem_Weekday"],
        OrdinalDay.WeekendDay => L["TaskRem_WeekendDay"],
        _ => CultureInfo.CurrentCulture.DateTimeFormat.GetDayName((DayOfWeek)((day - OrdinalDay.Monday + 1) % 7)),
    };

    /// <summary>The rule behind a named repeat; null for never (and custom, which has its own).</summary>
    public static ReminderRepeat? Rule(RepeatPreset preset) => preset switch
    {
        RepeatPreset.Hourly => new() { Frequency = ReminderFrequency.Hourly, Interval = 1 },
        RepeatPreset.Daily => new() { Frequency = ReminderFrequency.Daily, Interval = 1 },
        RepeatPreset.Weekdays => new() { Frequency = ReminderFrequency.Weekly, Interval = 1, Days = Weekdays },
        RepeatPreset.Weekends => new() { Frequency = ReminderFrequency.Weekly, Interval = 1, Days = Weekend },
        RepeatPreset.Weekly => new() { Frequency = ReminderFrequency.Weekly, Interval = 1 },
        RepeatPreset.Biweekly => new() { Frequency = ReminderFrequency.Weekly, Interval = 2 },
        RepeatPreset.Monthly => new() { Frequency = ReminderFrequency.Monthly, Interval = 1 },
        RepeatPreset.Quarterly => new() { Frequency = ReminderFrequency.Monthly, Interval = 3 },
        RepeatPreset.HalfYearly => new() { Frequency = ReminderFrequency.Monthly, Interval = 6 },
        RepeatPreset.Yearly => new() { Frequency = ReminderFrequency.Yearly, Interval = 1 },
        _ => null,
    };

    /// <summary>The named repeat a rule is, or Custom.</summary>
    public static RepeatPreset PresetOf(ReminderRepeat? r, DateOnly date)
    {
        if (r is null || r.Frequency == ReminderFrequency.Never)
        {
            return RepeatPreset.Never;
        }

        // A repeat that moved on keeps its day of the month ("the 31st" in February): still the plain one.
        var last = DateTime.DaysInMonth(date.Year, date.Month);
        var ownDay = r.Ordinal == 0 && (r.MonthDays.Count == 0 || (r.MonthDays.Count == 1 && Math.Min(r.MonthDays[0], last) == date.Day));
        return (r.Frequency, r.Every) switch
        {
            (ReminderFrequency.Hourly, 1) => RepeatPreset.Hourly,
            (ReminderFrequency.Daily, 1) => RepeatPreset.Daily,
            (ReminderFrequency.Weekly, 1) when r.Days.Count == 0 => RepeatPreset.Weekly,
            (ReminderFrequency.Weekly, 1) when r.Days.ToHashSet().SetEquals(Weekdays) => RepeatPreset.Weekdays,
            (ReminderFrequency.Weekly, 1) when r.Days.ToHashSet().SetEquals(Weekend) => RepeatPreset.Weekends,
            (ReminderFrequency.Weekly, 2) when r.Days.Count == 0 => RepeatPreset.Biweekly,
            (ReminderFrequency.Monthly, 1) when ownDay => RepeatPreset.Monthly,
            (ReminderFrequency.Monthly, 3) when ownDay => RepeatPreset.Quarterly,
            (ReminderFrequency.Monthly, 6) when ownDay => RepeatPreset.HalfYearly,
            (ReminderFrequency.Yearly, 1) when ownDay && r.Months.Count == 0 => RepeatPreset.Yearly,
            _ => RepeatPreset.Custom,
        };
    }

    /// <summary>"Weekdays", "Every 2 weeks · Mon, Fri", "Monthly · on the last weekday · until 3 May 2027".</summary>
    public static string Repeat(ReminderRepeat r, DateOnly date, IStringLocalizer<Strings> L)
    {
        var c = CultureInfo.CurrentCulture;
        var parts = new List<string>();
        var preset = PresetOf(r, date);
        if (preset != RepeatPreset.Custom)
        {
            parts.Add(PresetName(preset, L));
        }
        else
        {
            parts.Add(r.Every == 1 ? FrequencyName(r.Frequency, L) : L["TaskRem_EveryN", r.Every, UnitName(r.Frequency, L)]);
            if (r.Frequency == ReminderFrequency.Weekly && r.Days.Count > 0)
            {
                parts.Add(string.Join(", ", r.Days.Distinct().OrderBy(d => ((int)d + 6) % 7).Select(d => UiFormat.Capitalize(c.DateTimeFormat.GetAbbreviatedDayName(d)))));
            }

            if (r.Frequency == ReminderFrequency.Yearly && r.Months.Count > 0)
            {
                parts.Add(string.Join(", ", r.Months.Order().Select(m => c.DateTimeFormat.GetAbbreviatedMonthName(m))));
            }

            if (r.Frequency is ReminderFrequency.Monthly or ReminderFrequency.Yearly)
            {
                if (r.Ordinal != 0)
                {
                    parts.Add(L["TaskRem_OnTheDay", OrdinalName(r.Ordinal, L), OrdinalDayName(r.OrdinalDay, L)]);
                }
                else if (r.Frequency == ReminderFrequency.Monthly && r.MonthDays.Count > 0)
                {
                    parts.Add(string.Join(", ", r.MonthDays.Order()));
                }
            }
        }

        if (r.Until is { } until)
        {
            parts.Add(L["TaskRem_UntilDate", until.ToString("d MMM yyyy", c)]);
        }

        return string.Join(" · ", parts);
    }

    /// <summary>Everything after the moment itself: "1 h before · Weekly"; null when there's nothing more.</summary>
    public static string? Details(TaskReminder r, IStringLocalizer<Strings> L)
    {
        var parts = new List<string>();
        if (r.EarlyAmount > 0)
        {
            parts.Add(Early(r.EarlyAmount, r.EarlyUnit, L));
        }

        if (r.Repeats)
        {
            parts.Add(Repeat(r.Repeat!, r.Date, L));
        }

        return parts.Count == 0 ? null : string.Join(" · ", parts);
    }
}
