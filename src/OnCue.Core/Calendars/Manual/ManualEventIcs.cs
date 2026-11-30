using Ical.Net;
using Ical.Net.DataTypes;
using Ical.Net.Serialization;
using IcalEvent = Ical.Net.CalendarComponents.CalendarEvent;

namespace OnCue.Core.Calendars.Manual;

/// <summary>Turns manual event definitions into RFC 5545 text (used both for export and to generate occurrences).</summary>
public static class ManualEventIcs
{
    public static string Serialize(IEnumerable<ManualEvent> events, string calendarName)
    {
        var calendar = new Calendar { ProductId = "-//OnCue//OnCue//EN" };
        calendar.AddProperty("X-WR-CALNAME", calendarName);

        foreach (var zone in events.Select(e => IanaZone(e.TimeZoneId)).Distinct(StringComparer.Ordinal))
        {
            try
            {
                calendar.AddTimeZone(zone);
            }
            catch (Exception)
            {
                // Unknown zone: the TZID still resolves in most readers; Ical.Net falls back to the system database.
            }
        }

        foreach (var e in events)
        {
            calendar.Events.Add(ToIcal(e));
        }

        return new CalendarSerializer().SerializeToString(calendar) ?? string.Empty;
    }

    private static IcalEvent ToIcal(ManualEvent e)
    {
        var zone = IanaZone(e.TimeZoneId);
        var evt = new IcalEvent
        {
            Uid = e.Id.ToString("N"),
            Summary = e.Title,
            Location = LocationText(e),
            DtStamp = new CalDateTime(e.UpdatedAt.UtcDateTime, "UTC", true),
        };

        if (e.IsAllDay)
        {
            var startDate = DateOnly.FromDateTime(e.LocalStart);
            var lastDate = DateOnly.FromDateTime(e.LocalEnd);
            evt.DtStart = new CalDateTime(startDate);
            evt.DtEnd = new CalDateTime((lastDate < startDate ? startDate : lastDate).AddDays(1));
        }
        else
        {
            evt.DtStart = new CalDateTime(e.LocalStart, zone, true);
            evt.DtEnd = new CalDateTime(e.LocalEnd < e.LocalStart ? e.LocalStart : e.LocalEnd, zone, true);
        }

        if (e.Repeat.ToRRule() is { } rrule)
        {
            evt.RecurrenceRule = new RecurrenceRule(rrule);
            foreach (var skipped in e.SkippedDates)
            {
                evt.ExceptionDates.Add(e.IsAllDay
                    ? new CalDateTime(skipped)
                    : new CalDateTime(skipped.ToDateTime(TimeOnly.FromDateTime(e.LocalStart)), zone, true));
            }
        }

        // Reminders travel as display alarms, so other calendar apps keep them.
        foreach (var minutes in (e.ReminderOffsets ?? []).Where(m => m >= 0).Distinct().Order())
        {
            evt.Alarms.Add(new Ical.Net.CalendarComponents.Alarm
            {
                Action = AlarmAction.Display,
                Description = e.Title,
                Trigger = new Trigger(Duration.FromMinutes(-minutes)),
            });
        }

        return evt;
    }

    /// <summary>"H.3.312 · Wijnhaven 103" — what other calendar apps see in LOCATION.</summary>
    public static string? LocationText(ManualEvent e)
    {
        var parts = new[] { e.Room, e.Place }.Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => p!.Trim()).ToList();
        return parts.Count == 0 ? null : string.Join(", ", parts);
    }

    /// <summary>NodaTime (inside Ical.Net) needs IANA ids; Windows hosts report Windows ids.</summary>
    public static string IanaZone(string id) =>
        TimeZoneInfo.TryConvertWindowsIdToIanaId(id, out var iana) ? iana : id;
}
