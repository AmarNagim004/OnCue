using System.Globalization;
using Microsoft.Extensions.Localization;
using OnCue.Core.Calendars;
using OnCue.Core.Time;
using OnCue.UI.Resources;

namespace OnCue.UI.Services;

/// <summary>Display formatting shared by screens (times, rooms, sync status). Culture-aware, localised.</summary>
public static class UiFormat
{
    public static string Time(DateTimeOffset instant, TimeZoneInfo zone) =>
        TimeZoneInfo.ConvertTime(instant, zone).ToString("t", CultureInfo.CurrentCulture);

    public static string TimeRange(CalendarEvent e, TimeZoneInfo zone, IStringLocalizer<Strings> L) =>
        e.IsAllDay ? L["Event_AllDay"] : $"{Time(e.Start, zone)} – {Time(e.End, zone)}";

    public static string Floor(int? floor, IStringLocalizer<Strings> L) =>
        floor is null ? string.Empty : floor == 0 ? L["Room_GroundFloor"] : L["Room_Floor", floor.Value];

    /// <summary>"WD.04.002 · Floor 4 · Wijnhaven 103", "H.1.114 (floor 1) or WD.04.002 (floor 4)", "Online".
    /// Same text as in reminder notifications (one implementation, in Core).</summary>
    public static string Where(LocationInfo location, IStringLocalizer<Strings> L) =>
        OnCue.Core.Reminders.ReminderText.Where(location, ReminderTexts.From(L));

    public static string Countdown(TimeSpan remaining, IStringLocalizer<Strings> L)
    {
        var parts = CountdownParts.From(remaining);
        if (parts.IsPast)
        {
            return L["Duration_Now"];
        }

        var units = new List<string>(2);
        if (parts.Days > 0) units.Add(L["Duration_Days", parts.Days]);
        if (parts.Hours > 0) units.Add(L["Duration_Hours", parts.Hours]);
        if (parts.Minutes > 0) units.Add(L["Duration_Minutes", parts.Minutes]);
        if (parts.Seconds > 0) units.Add(L["Duration_Seconds", parts.Seconds]);
        return string.Join(" ", units);
    }

    public static string Ago(DateTimeOffset? when, DateTimeOffset now, IStringLocalizer<Strings> L)
    {
        if (when is null)
        {
            return L["Sync_Never"];
        }

        var delta = now - when.Value;
        return delta.TotalMinutes switch
        {
            < 1 => L["Ago_JustNow"],
            < 60 => L["Ago_Minutes", (int)delta.TotalMinutes],
            < 60 * 24 => L["Ago_Hours", (int)delta.TotalHours],
            < 60 * 48 => L["Ago_Yesterday"],
            _ => when.Value.ToLocalTime().ToString("d MMM", CultureInfo.CurrentCulture),
        };
    }

    public static string SyncError(SyncError error, IStringLocalizer<Strings> L) => error switch
    {
        Core.Calendars.SyncError.Offline => L["SyncError_Offline"],
        Core.Calendars.SyncError.Timeout => L["SyncError_Timeout"],
        Core.Calendars.SyncError.NotFound => L["SyncError_NotFound"],
        Core.Calendars.SyncError.Unauthorized => L["SyncError_Unauthorized"],
        Core.Calendars.SyncError.TooLarge => L["SyncError_TooLarge"],
        Core.Calendars.SyncError.NotACalendar => L["SyncError_NotACalendar"],
        Core.Calendars.SyncError.ServerError => L["SyncError_ServerError"],
        Core.Calendars.SyncError.Blocked => L["SyncError_Blocked"],
        Core.Calendars.SyncError.MissingSecret => L["SyncError_MissingSecret"],
        _ => L["SyncError_Unknown"],
    };

    /// <summary>Status line for a calendar row: "Synced 5 min ago · 60 events" or the error.</summary>
    public static string SourceStatus(CalendarSource s, bool syncing, DateTimeOffset now, IStringLocalizer<Strings> L,
        OnCue.Core.Calendars.Manual.WorkSchedule? schedule = null)
    {
        if (syncing)
        {
            return L["Sync_InProgress"];
        }

        if (s.Kind == SourceKind.File)
        {
            return L["Source_FileStatus", s.EventCount, s.FileName ?? ""];
        }

        if (s.Kind == SourceKind.WorkSchedule)
        {
            return schedule is null ? L["Add_ScheduleTitle"] : $"{L["Add_ScheduleTitle"]} · {ScheduleSummary(schedule, L)}";
        }

        return s.LastOutcome == SyncOutcome.Failed
            ? $"{SyncError(s.LastError, L)} · {L["Sync_LastOk", Ago(s.LastSuccessAt, now, L)]}"
            : $"{L["Sync_Synced", Ago(s.LastSuccessAt, now, L)]} · {L["Source_Events", s.EventCount]}";
    }

    public static string DayTitle(DateOnly date, DateOnly today, IStringLocalizer<Strings> L)
    {
        if (date == today) return L["Day_Today"];
        if (date == today.AddDays(1)) return L["Day_Tomorrow"];
        if (date == today.AddDays(-1)) return L["Day_Yesterday"];
        return Capitalize(date.ToString("dddd d MMMM", CultureInfo.CurrentCulture));
    }

    /// <summary>When an alarm rings, short: "Today", "Tomorrow", the weekday within six days ("Tuesday"), else "Tue 15 Dec".</summary>
    public static string AlarmDay(DateOnly date, DateOnly today, IStringLocalizer<Strings> L) =>
        DayLabel.AlarmDay(date, today, L["Day_Today"], L["Day_Tomorrow"], CultureInfo.CurrentCulture); // shared with the widgets

    /// <summary>A date span for headers: "8–14 March 2027", "29 March – 4 April 2027", "28 Dec 2026 – 3 Jan 2027".</summary>
    public static string DateRange(DateOnly from, DateOnly to)
    {
        var c = CultureInfo.CurrentCulture;
        if (from.Year != to.Year)
        {
            return $"{from.ToString("d MMM yyyy", c)} – {to.ToString("d MMM yyyy", c)}";
        }

        return from.Month == to.Month
            ? $"{from.Day}–{to.ToString("d MMMM yyyy", c)}"
            : $"{from.ToString("d MMMM", c)} – {to.ToString("d MMMM yyyy", c)}";
    }

    /// <summary>"15 min before" or "15 min, 1 h before"; "None" when empty.</summary>
    public static string ReminderSummary(IReadOnlyList<int> offsets, IStringLocalizer<Strings> L) =>
        offsets.Count == 0 ? L["Reminders_None"] : string.Join(", ", offsets.Order().Select(m => ReminderLabel(m, L)));

    /// <summary>"At start", "10 min before", "1 h before", "1 day before".</summary>
    public static string ReminderLabel(int minutes, IStringLocalizer<Strings> L) => minutes switch
    {
        0 => L["Reminder_AtStart"],
        < 60 => L["Reminder_Before", L["Duration_Minutes", minutes]],
        _ when minutes % 1440 == 0 => L["Reminder_Before", L["Duration_Days", minutes / 1440]],
        _ when minutes % 60 == 0 => L["Reminder_Before", L["Duration_Hours", minutes / 60]],
        _ => L["Reminder_Before", $"{L["Duration_Hours", minutes / 60]} {L["Duration_Minutes", minutes % 60]}"],
    };

    /// <summary>"Once", "Every day", "Weekdays", "Weekends" or "Mon, Wed, Fri" (plus "skips Tue 8 Dec" when set); "Quick alarm".</summary>
    public static string Repeat(OnCue.Core.Alarms.Alarm alarm, IStringLocalizer<Strings> L)
    {
        if (alarm.Quick)
        {
            return L["QuickAlarm_Name"];
        }

        var text = OnCue.Core.Alarms.AlarmSchedule.Pattern(alarm) switch
        {
            OnCue.Core.Alarms.RepeatPattern.Once => L["Alarm_Once"].Value,
            OnCue.Core.Alarms.RepeatPattern.EveryDay => L["Alarm_EveryDay"].Value,
            OnCue.Core.Alarms.RepeatPattern.Weekdays => L["Alarm_Weekdays"].Value,
            OnCue.Core.Alarms.RepeatPattern.Weekend => L["Alarm_Weekend"].Value,
            _ => string.Join(", ", WeekOrder.Where(alarm.RepeatDays.Contains).Select(d => ShortDay(d))),
        };
        return alarm.SkipDate is { } skip
            ? $"{text} · {L["Alarm_Skips", skip.ToString("ddd d MMM", CultureInfo.CurrentCulture)]}"
            : text;
    }

    /// <summary>Days of the week starting at the culture's first day (Monday in NL).</summary>
    public static IReadOnlyList<DayOfWeek> WeekOrder
    {
        get
        {
            var first = (int)CultureInfo.CurrentCulture.DateTimeFormat.FirstDayOfWeek;
            return Enumerable.Range(0, 7).Select(i => (DayOfWeek)((first + i) % 7)).ToList();
        }
    }

    /// <summary>"09:00–17:00", or "22:00–06:00 (next day)" for a night shift.</summary>
    public static string ShiftTimes(OnCue.Core.Calendars.Manual.WorkShift shift, IStringLocalizer<Strings> L)
    {
        var text = $"{shift.Start.ToString("t", CultureInfo.CurrentCulture)}–{shift.End.ToString("t", CultureInfo.CurrentCulture)}";
        return shift.EndsNextDay ? $"{text} {L["Editor_NextDay"]}" : text;
    }

    /// <summary>"Mon, Tue, Fri · 09:00–17:00" (the hours only when every day has the same ones).</summary>
    public static string ScheduleSummary(OnCue.Core.Calendars.Manual.WorkSchedule schedule, IStringLocalizer<Strings> L)
    {
        var shifts = WeekOrder.Select(schedule.ShiftOn).OfType<OnCue.Core.Calendars.Manual.WorkShift>().ToList();
        if (shifts.Count == 0)
        {
            return L["Schedule_NoShifts"];
        }

        var days = string.Join(", ", shifts.Select(s => ShortDay(s.Day)));
        return shifts.Select(s => (s.Start, s.End)).Distinct().Count() == 1 ? $"{days} · {ShiftTimes(shifts[0], L)}" : days;
    }

    public static string ShortDay(DayOfWeek day) =>
        Capitalize(CultureInfo.CurrentCulture.DateTimeFormat.GetAbbreviatedDayName(day));

    public static string MissionName(OnCue.Core.Alarms.MissionKind kind, IStringLocalizer<Strings> L) => L[$"Mission_{kind}"];

    public static string MissionIcon(OnCue.Core.Alarms.MissionKind kind) => kind switch
    {
        OnCue.Core.Alarms.MissionKind.Math => "mission-math",
        OnCue.Core.Alarms.MissionKind.Shake => "mission-shake",
        OnCue.Core.Alarms.MissionKind.Steps => "mission-steps",
        _ => "alarm-check",
    };

    public static string Capitalize(string s) =>
        s.Length == 0 ? s : char.ToUpper(s[0], CultureInfo.CurrentCulture) + s[1..];

    /// <summary>"3:07" (or "1:02:03"): how long a sound plays.</summary>
    public static string SoundLength(double seconds)
    {
        var length = TimeSpan.FromSeconds(Math.Max(0, Math.Round(seconds)));
        return length.TotalHours >= 1 ? length.ToString(@"h\:mm\:ss", CultureInfo.InvariantCulture) : length.ToString(@"m\:ss", CultureInfo.InvariantCulture);
    }

    /// <summary>An imported sound's length and where it came from: "3:07 · youtube.com", "0:42 · from a video".</summary>
    public static string SoundDetails(OnCue.Core.Alarms.CustomSound sound, IStringLocalizer<Strings> L)
    {
        var origin = sound.Origin switch
        {
            OnCue.Core.Alarms.SoundOrigin.Link => sound.Source,
            OnCue.Core.Alarms.SoundOrigin.Video => L["Sound_OriginVideo"].Value,
            _ => null,
        };
        var length = sound.DurationSeconds > 0 ? SoundLength(sound.DurationSeconds) : null;
        return string.Join(" · ", new[] { length, origin }.Where(p => !string.IsNullOrEmpty(p)));
    }
}
