using System.Text;
using Ical.Net;
using Ical.Net.DataTypes;
using Ical.Net.Evaluation;
using OnCue.Core.Calendars.Parsing;
using IcalEvent = Ical.Net.CalendarComponents.CalendarEvent;

namespace OnCue.Core.Calendars.Import;

/// <summary>
/// RFC 5545 import on top of Ical.Net. Lenient by design: a broken event is skipped and reported as a
/// warning; it never fails the whole import. Handles VTIMEZONE/TZID and DST, RRULE/EXDATE/RECURRENCE-ID,
/// folded lines, escaped commas, STATUS:CANCELLED and all-day events (including TZID + VALUE=DATE).
/// </summary>
public static class IcsImporter
{
    public static ImportResult Import(string text, ImportOptions options)
    {
        ArgumentNullException.ThrowIfNull(text);
        var normalized = Normalize(text);
        if (!normalized.Contains("BEGIN:VCALENDAR", StringComparison.OrdinalIgnoreCase))
        {
            throw new CalendarFormatException("Not an iCalendar file.");
        }

        var warnings = new List<ImportWarning>();
        var calendars = LoadLeniently(normalized, warnings);

        var events = new List<CalendarEvent>();
        string? calendarName = null;
        foreach (var calendar in calendars)
        {
            calendarName ??= ReadCalendarName(calendar);
            events.AddRange(Expand(calendar, options, warnings));
        }

        return new ImportResult
        {
            Events = DeduplicateKeys(events),
            Warnings = warnings,
            CalendarName = calendarName,
        };
    }

    /// <summary>BOM, line endings and known producer quirks.</summary>
    internal static string Normalize(string text)
    {
        var s = text.TrimStart('﻿');
        // Unify line endings; Ical.Net unfolds CRLF and LF continuation lines alike.
        s = s.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Replace("\n", "\r\n", StringComparison.Ordinal);
        return s;
    }

    private static List<Calendar> LoadLeniently(string text, List<ImportWarning> warnings)
    {
        try
        {
            var loaded = Calendar.Load(text);
            if (loaded is not null)
            {
                return [loaded];
            }
        }
        catch (Exception)
        {
            // Fall through to per-event parsing.
        }

        // Structural problem somewhere: parse each UID group (a series and its RECURRENCE-ID overrides
        // must stay together) on its own, with the file's VTIMEZONEs.
        var (header, timeZones, eventBlocks) = SplitBlocks(text);
        var result = new List<Calendar>();
        foreach (var group in eventBlocks.GroupBy(b => ExtractUid(b) ?? Guid.NewGuid().ToString()))
        {
            var blocks = group.ToList();
            if (TryLoadMini(header, timeZones, blocks) is { } calendar)
            {
                result.Add(calendar);
                continue;
            }

            // One block in the group is the culprit: try each on its own.
            foreach (var block in blocks)
            {
                if (TryLoadMini(header, timeZones, [block]) is { } single)
                {
                    result.Add(single);
                }
                else
                {
                    warnings.Add(new ImportWarning("Unparseable event", EventKeys.Hash(ExtractUid(block))));
                }
            }
        }

        if (result.Count == 0 && eventBlocks.Count > 0)
        {
            throw new CalendarFormatException("No event in this file could be read.");
        }

        return result;
    }

    private static Calendar? TryLoadMini(string header, string timeZones, IEnumerable<string> blocks)
    {
        var mini = new StringBuilder().Append("BEGIN:VCALENDAR\r\n").Append(header).Append(timeZones);
        foreach (var block in blocks)
        {
            mini.Append(block);
        }

        mini.Append("END:VCALENDAR\r\n");
        try
        {
            return Calendar.Load(mini.ToString());
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static (string Header, string TimeZones, List<string> Events) SplitBlocks(string text)
    {
        var header = new StringBuilder();
        var timeZones = new StringBuilder();
        var events = new List<string>();
        StringBuilder? current = null;
        var depth = 0;
        var inTimeZone = false;

        foreach (var line in text.Split("\r\n"))
        {
            if (line.StartsWith("BEGIN:VEVENT", StringComparison.OrdinalIgnoreCase))
            {
                // A new VEVENT always starts a new block: an unterminated sub-component in the previous
                // event must not swallow the events that follow it.
                if (current is not null)
                {
                    events.Add(current.ToString());
                }

                current = new StringBuilder();
                depth = 1;
                current.Append(line).Append("\r\n");
                continue;
            }

            if (current is not null)
            {
                current.Append(line).Append("\r\n");
                if (line.StartsWith("BEGIN:", StringComparison.OrdinalIgnoreCase))
                {
                    depth++;
                }
                else if (line.StartsWith("END:", StringComparison.OrdinalIgnoreCase) && --depth == 0)
                {
                    events.Add(current.ToString());
                    current = null;
                }

                continue;
            }

            if (line.StartsWith("BEGIN:VTIMEZONE", StringComparison.OrdinalIgnoreCase))
            {
                inTimeZone = true;
            }

            if (inTimeZone)
            {
                timeZones.Append(line).Append("\r\n");
                if (line.StartsWith("END:VTIMEZONE", StringComparison.OrdinalIgnoreCase))
                {
                    inTimeZone = false;
                }
            }
            else if (line.StartsWith("VERSION:", StringComparison.OrdinalIgnoreCase) ||
                     line.StartsWith("PRODID:", StringComparison.OrdinalIgnoreCase) ||
                     line.StartsWith("X-WR-", StringComparison.OrdinalIgnoreCase))
            {
                header.Append(line).Append("\r\n");
            }
        }

        if (header.Length == 0)
        {
            header.Append("VERSION:2.0\r\n");
        }

        return (header.ToString(), timeZones.ToString(), events);
    }

    private static string? ExtractUid(string block)
    {
        foreach (var line in block.Split("\r\n"))
        {
            if (line.StartsWith("UID", StringComparison.OrdinalIgnoreCase))
            {
                var i = line.IndexOf(':');
                return i >= 0 ? line[(i + 1)..] : null;
            }
        }

        return null;
    }

    private static string? ReadCalendarName(Calendar calendar)
    {
        var value = calendar.Properties.FirstOrDefault(p => string.Equals(p.Name, "X-WR-CALNAME", StringComparison.OrdinalIgnoreCase))?.Value?.ToString();
        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }

    private static IEnumerable<CalendarEvent> Expand(Calendar calendar, ImportOptions options, List<ImportWarning> warnings)
    {
        var locationParser = LocationParsers.For(options.Preset);
        var windowStart = new CalDateTime(options.WindowStart.UtcDateTime, "UTC", true);
        var windowEnd = new CalDateTime(options.WindowEnd.UtcDateTime, "UTC", true);

        // Validate each event up front so one bad event can't break the occurrence enumeration.
        foreach (var evt in calendar.Events.ToList())
        {
            if (evt.DtStart is null)
            {
                warnings.Add(new ImportWarning("Missing or invalid start", EventKeys.Hash(evt.Uid)));
                calendar.Events.Remove(evt);
            }
        }

        List<Occurrence> occurrences;
        try
        {
            occurrences = calendar.GetOccurrences<IcalEvent>(windowStart, new EvaluationOptions()).TakeWhileBefore(windowEnd).ToList();
        }
        catch (Exception)
        {
            occurrences = ExpandPerEvent(calendar, windowStart, windowEnd, warnings);
        }

        foreach (var occurrence in occurrences)
        {
            if (occurrence.Source is not IcalEvent evt)
            {
                continue;
            }

            CalendarEvent? mapped = null;
            try
            {
                mapped = Map(evt, occurrence, options, locationParser);
            }
            catch (Exception)
            {
                warnings.Add(new ImportWarning("Unreadable event data", EventKeys.Hash(evt.Uid)));
            }

            if (mapped is not null)
            {
                yield return mapped;
            }
        }
    }

    private static List<Occurrence> ExpandPerEvent(Calendar calendar, CalDateTime windowStart, CalDateTime windowEnd, List<ImportWarning> warnings)
    {
        var result = new List<Occurrence>();
        foreach (var evt in calendar.Events.ToList())
        {
            var single = new Calendar();
            foreach (var tz in calendar.TimeZones)
            {
                single.TimeZones.Add(tz);
            }

            single.Events.Add(evt);
            try
            {
                result.AddRange(single.GetOccurrences<IcalEvent>(windowStart, new EvaluationOptions()).TakeWhileBefore(windowEnd));
            }
            catch (Exception)
            {
                warnings.Add(new ImportWarning("Invalid recurrence", EventKeys.Hash(evt.Uid)));
            }
        }

        return result;
    }

    private static CalendarEvent Map(IcalEvent evt, Occurrence occurrence, ImportOptions options, ILocationParser locationParser)
    {
        var start = occurrence.Period.StartTime;
        var end = start.Add(occurrence.Period.EffectiveDuration ?? evt.EffectiveDuration);
        var isAllDay = !start.HasTime;

        var title = (evt.Summary ?? string.Empty).Trim();
        var description = DescriptionParser.Parse(evt.Description, options.Preset);
        var location = locationParser.Parse(evt.Location);
        var recurrenceId = evt.RecurrenceIdentifier?.StartTime;
        var isRecurring = evt.RecurrenceRule is not null || evt.RecurrenceDates.GetAllPeriods().Any() || recurrenceId is not null;

        DateTimeOffset startInstant;
        DateTimeOffset endInstant;
        DateOnly? startDate = null;
        DateOnly? endDate = null;
        if (isAllDay)
        {
            startDate = start.Date;
            endDate = end.Date > start.Date ? end.Date : start.Date.AddDays(1);
            startInstant = new DateTimeOffset(startDate.Value.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
            endInstant = new DateTimeOffset(endDate.Value.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
        }
        else
        {
            startInstant = ToInstant(start, options.FloatingZone);
            endInstant = ToInstant(end, options.FloatingZone);
            if (endInstant < startInstant)
            {
                endInstant = startInstant;
            }
        }

        var uid = string.IsNullOrWhiteSpace(evt.Uid) ? null : evt.Uid.Trim();
        var useComposite = options.Identity == IdentityStrategy.Composite || uid is null;
        string key;
        string seriesKey;
        if (useComposite)
        {
            key = isAllDay
                ? EventKeys.Composite(title, startDate!.Value, description.CourseCode)
                : EventKeys.Composite(title, startInstant, description.CourseCode);
            seriesKey = EventKeys.SeriesFromTitle(title, description.CourseCode);
        }
        else if (!isRecurring)
        {
            key = EventKeys.Uid(uid!);
            seriesKey = EventKeys.SeriesFromUid(uid!);
        }
        else
        {
            // Overrides carry their RECURRENCE-ID; regular instances are identified by their own start.
            var original = recurrenceId ?? start;
            key = isAllDay || !original.HasTime
                ? EventKeys.UidOccurrence(uid!, original.Date)
                : EventKeys.UidOccurrence(uid!, ToInstant(original, options.FloatingZone));
            seriesKey = EventKeys.SeriesFromUid(uid!);
        }

        return new CalendarEvent
        {
            SourceId = options.SourceId,
            Key = key,
            SeriesKey = seriesKey,
            Title = title,
            IsAllDay = isAllDay,
            Start = startInstant,
            End = endInstant,
            StartDate = startDate,
            EndDate = endDate,
            TimeZoneId = start.TzId,
            Status = ParseStatus(evt.Status),
            Location = location,
            CourseCode = description.CourseCode,
            CourseName = description.CourseName,
            Teachers = description.Teachers,
            Description = string.IsNullOrWhiteSpace(evt.Description) ? null : evt.Description.Trim(),
            IsRecurring = isRecurring,
        };
    }

    private static DateTimeOffset ToInstant(CalDateTime value, TimeZoneInfo floatingZone)
    {
        if (value.IsFloating)
        {
            var local = DateTime.SpecifyKind(value.Value, DateTimeKind.Unspecified);
            return new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(local, floatingZone), TimeSpan.Zero);
        }

        return new DateTimeOffset(DateTime.SpecifyKind(value.AsUtc, DateTimeKind.Utc));
    }

    private static EventStatus ParseStatus(string? status) => status?.ToUpperInvariant() switch
    {
        "CANCELLED" => EventStatus.Cancelled,
        "TENTATIVE" => EventStatus.Tentative,
        _ => EventStatus.Confirmed,
    };

    /// <summary>Feeds sometimes repeat a UID for unrelated events; keep both by suffixing the later key.</summary>
    private static List<CalendarEvent> DeduplicateKeys(List<CalendarEvent> events)
    {
        var seen = new Dictionary<string, int>(StringComparer.Ordinal);
        var result = new List<CalendarEvent>(events.Count);
        foreach (var e in events.OrderBy(e => e.Start).ThenBy(e => e.Title, StringComparer.Ordinal))
        {
            if (seen.TryGetValue(e.Key, out var count))
            {
                seen[e.Key] = count + 1;
                result.Add(e with { Key = $"{e.Key}#{count + 1}" });
            }
            else
            {
                seen[e.Key] = 1;
                result.Add(e);
            }
        }

        return result;
    }
}
