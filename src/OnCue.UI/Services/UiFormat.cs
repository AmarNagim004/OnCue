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

    /// <summary>"WD.04.002 · Floor 4 · Wijnhaven 103", "H.1.114 (floor 1) or WD.04.002 (floor 4)", "Online".</summary>
    public static string Where(LocationInfo location, IStringLocalizer<Strings> L)
    {
        switch (location.Kind)
        {
            case LocationKind.Online:
                return L["Room_Online"];
            case LocationKind.Text:
                return location.Raw ?? string.Empty;
            case LocationKind.Rooms when location.Rooms.Count == 1:
                var r = location.Rooms[0];
                return string.Join(" · ", new[] { r.Code, Floor(r.Floor, L), r.Address ?? "" }.Where(s => s.Length > 0));
            case LocationKind.Rooms:
                return string.Join($" {L["Room_Or"]} ", location.Rooms.Select(room =>
                    room.Floor is null ? room.Code : $"{room.Code} ({Floor(room.Floor, L).ToLower(CultureInfo.CurrentCulture)})"));
            default:
                return string.Empty;
        }
    }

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
    public static string SourceStatus(CalendarSource s, bool syncing, DateTimeOffset now, IStringLocalizer<Strings> L)
    {
        if (syncing)
        {
            return L["Sync_InProgress"];
        }

        if (s.Kind == SourceKind.File)
        {
            return L["Source_FileStatus", s.EventCount, s.FileName ?? ""];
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

    /// <summary>"At start", "10 min before", "1 h before", "1 day before".</summary>
    public static string ReminderLabel(int minutes, IStringLocalizer<Strings> L) => minutes switch
    {
        0 => L["Reminder_AtStart"],
        < 60 => L["Reminder_Before", L["Duration_Minutes", minutes]],
        _ when minutes % 1440 == 0 => L["Reminder_Before", L["Duration_Days", minutes / 1440]],
        _ when minutes % 60 == 0 => L["Reminder_Before", L["Duration_Hours", minutes / 60]],
        _ => L["Reminder_Before", $"{L["Duration_Hours", minutes / 60]} {L["Duration_Minutes", minutes % 60]}"],
    };

    public static string Capitalize(string s) =>
        s.Length == 0 ? s : char.ToUpper(s[0], CultureInfo.CurrentCulture) + s[1..];
}
