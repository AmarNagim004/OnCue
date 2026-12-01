using System.Globalization;
using Microsoft.Extensions.Localization;
using OnCue.Core.Alarms;
using OnCue.Core.WakeUp;
using OnCue.UI.Resources;

namespace OnCue.UI.Services;

/// <summary>Display text for wake-up rules and plans.</summary>
public static class WakeUpFormat
{
    /// <summary>"Weekdays", "Every day", "Weekends" or "Mon, Wed, Fri"; "No days" when empty.</summary>
    public static string Days(IReadOnlyList<DayOfWeek> days, IStringLocalizer<Strings> L)
    {
        var set = days.ToHashSet();
        if (set.Count == 0) return L["WakeUp_NoDays"];
        if (set.Count == 7) return L["Alarm_EveryDay"];
        if (set.SetEquals(AlarmSchedule.Weekdays)) return L["Alarm_Weekdays"];
        if (set.SetEquals(AlarmSchedule.Weekend)) return L["Alarm_Weekend"];
        return string.Join(", ", UiFormat.WeekOrder.Where(set.Contains).Select(UiFormat.ShortDay));
    }

    public static string Name(WakeUpRule rule, IStringLocalizer<Strings> L) => rule.Name ?? Days(rule.Days, L);

    /// <summary>"60 min before · 3 alarms, 5 min apart".</summary>
    public static string Summary(WakeUpRule rule, IStringLocalizer<Strings> L)
    {
        var lead = L["WakeUp_LeadBefore", Duration(rule.LeadMinutes, L)];
        var series = rule.AlarmCount == 1 ? L["WakeUp_OneAlarm"].Value : L["WakeUp_Series", rule.AlarmCount, rule.GapMinutes].Value;
        return rule.Name is null ? $"{lead} · {series}" : $"{Days(rule.Days, L)} · {lead} · {series}";
    }

    /// <summary>"45 min", "1 h", "1 h 30 min".</summary>
    public static string Duration(int minutes, IStringLocalizer<Strings> L) => minutes switch
    {
        < 60 => L["Duration_Minutes", minutes],
        _ when minutes % 60 == 0 => L["Duration_Hours", minutes / 60],
        _ => $"{L["Duration_Hours", minutes / 60]} {L["Duration_Minutes", minutes % 60]}",
    };

    /// <summary>"08:00 – 08:10" for a series, "08:00" for one.</summary>
    public static string Range(IReadOnlyList<DateTimeOffset> times, TimeZoneInfo zone) => times.Count switch
    {
        0 => "",
        1 => UiFormat.Time(times[0], zone),
        _ => $"{UiFormat.Time(times[0], zone)} – {UiFormat.Time(times[^1], zone)}",
    };

    /// <summary>Why a day has no alarms.</summary>
    public static string Gap(WakeUpGap gap, IStringLocalizer<Strings> L) => gap switch
    {
        WakeUpGap.NoEvents => L["WakeUp_GapNoEvents"],
        WakeUpGap.Skipped => L["WakeUp_GapSkipped"],
        WakeUpGap.Vacation => L["WakeUp_GapVacation"],
        WakeUpGap.TooEarly => L["WakeUp_GapTooEarly"],
        _ => "",
    };

    public static string Date(DateOnly date) => UiFormat.Capitalize(date.ToString("ddd d MMM", CultureInfo.CurrentCulture));
}
