using System.Globalization;
using System.Text;

namespace OnCue.Core.Calendars.Import;

public enum DateOrder
{
    /// <summary>Detect from the data (a first part above 12 means day-first).</summary>
    Auto,
    MonthFirst,
    DayFirst,
}

/// <summary>Which CSV column holds what (column indexes; -1 = not present).</summary>
public sealed record CsvColumnMapping
{
    public required int Title { get; init; }

    public required int StartDate { get; init; }

    public int StartTime { get; init; } = -1;

    public int EndDate { get; init; } = -1;

    public int EndTime { get; init; } = -1;

    public int AllDay { get; init; } = -1;

    public int Location { get; init; } = -1;

    public int Description { get; init; } = -1;

    public DateOrder DateOrder { get; init; } = DateOrder.Auto;
}

public sealed record CsvTable(IReadOnlyList<string> Headers, IReadOnlyList<IReadOnlyList<string>> Rows);

/// <summary>
/// CSV calendar import (Google Calendar and Outlook exports, English and Dutch headers). Unknown headers are
/// mapped by the user in the UI (see <see cref="CsvColumnMapping"/>). Times are local, read in the given zone.
/// </summary>
public static class CsvImporter
{
    private static readonly string[] TitleNames = ["subject", "title", "summary", "onderwerp", "titel", "event", "name"];
    private static readonly string[] StartDateNames = ["start date", "startdate", "begindatum", "startdatum", "date", "datum", "start"];
    private static readonly string[] StartTimeNames = ["start time", "starttime", "begintijd", "starttijd", "time", "tijd"];
    private static readonly string[] EndDateNames = ["end date", "enddate", "einddatum", "end"];
    private static readonly string[] EndTimeNames = ["end time", "endtime", "eindtijd"];
    private static readonly string[] AllDayNames = ["all day event", "all day", "allday", "gehele dag", "hele dag", "all-day"];
    private static readonly string[] LocationNames = ["location", "locatie", "place", "plaats", "room", "lokaal"];
    private static readonly string[] DescriptionNames = ["description", "beschrijving", "notes", "notities", "omschrijving", "details"];

    /// <summary>Parses RFC 4180 CSV (quotes, escaped quotes, newlines in quotes). Detects , ; and tab delimiters.</summary>
    public static CsvTable ReadTable(string text)
    {
        text = text.TrimStart('﻿');
        var delimiter = DetectDelimiter(text);
        var rows = new List<IReadOnlyList<string>>();
        var row = new List<string>();
        var field = new StringBuilder();
        var inQuotes = false;

        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (inQuotes)
            {
                if (c == '"')
                {
                    if (i + 1 < text.Length && text[i + 1] == '"')
                    {
                        field.Append('"');
                        i++;
                    }
                    else
                    {
                        inQuotes = false;
                    }
                }
                else
                {
                    field.Append(c);
                }
            }
            else if (c == '"' && field.Length == 0)
            {
                inQuotes = true;
            }
            else if (c == delimiter)
            {
                row.Add(field.ToString());
                field.Clear();
            }
            else if (c is '\r' or '\n')
            {
                if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n')
                {
                    i++;
                }

                row.Add(field.ToString());
                field.Clear();
                if (row.Any(f => f.Length > 0))
                {
                    rows.Add(row);
                }

                row = [];
            }
            else
            {
                field.Append(c);
            }
        }

        row.Add(field.ToString());
        if (row.Any(f => f.Length > 0))
        {
            rows.Add(row);
        }

        if (rows.Count == 0)
        {
            return new CsvTable([], []);
        }

        return new CsvTable(rows[0].Select(h => h.Trim()).ToList(), rows.Skip(1).ToList());
    }

    /// <summary>Maps known headers (Google, Outlook, Dutch Outlook). Null when title or start date can't be found.</summary>
    public static CsvColumnMapping? DetectMapping(IReadOnlyList<string> headers)
    {
        var normalized = headers.Select(h => h.Trim().Trim('"').ToLowerInvariant()).ToList();
        int Find(string[] names) => normalized.FindIndex(h => names.Contains(h));

        var title = Find(TitleNames);
        var startDate = Find(StartDateNames);
        if (title < 0 || startDate < 0)
        {
            return null;
        }

        var dutch = normalized.Any(h => h is "onderwerp" or "begindatum");
        return new CsvColumnMapping
        {
            Title = title,
            StartDate = startDate,
            StartTime = Find(StartTimeNames),
            EndDate = Find(EndDateNames),
            EndTime = Find(EndTimeNames),
            AllDay = Find(AllDayNames),
            Location = Find(LocationNames),
            Description = Find(DescriptionNames),
            DateOrder = dutch ? DateOrder.DayFirst : DateOrder.Auto,
        };
    }

    public static ImportResult Import(CsvTable table, CsvColumnMapping mapping, ImportOptions options)
    {
        var order = mapping.DateOrder == DateOrder.Auto ? DetectOrder(table, mapping) : mapping.DateOrder;
        var parser = Parsing.LocationParsers.For(options.Preset);
        var events = new List<CalendarEvent>();
        var warnings = new List<ImportWarning>();

        for (var r = 0; r < table.Rows.Count; r++)
        {
            var row = table.Rows[r];
            string Cell(int index) => index >= 0 && index < row.Count ? row[index].Trim() : string.Empty;

            var title = Cell(mapping.Title);
            if (!TryParseDate(Cell(mapping.StartDate), order, out var startDate))
            {
                warnings.Add(new ImportWarning($"Row {r + 2}: unreadable start date", null));
                continue;
            }

            var endDate = TryParseDate(Cell(mapping.EndDate), order, out var parsedEnd) ? parsedEnd : startDate;
            var allDayCell = Cell(mapping.AllDay).ToLowerInvariant();
            var hasStartTime = TryParseTime(Cell(mapping.StartTime), out var startTime);
            var allDay = allDayCell is "true" or "yes" or "ja" or "waar" or "1" or "on" || !hasStartTime;

            var description = Cell(mapping.Description);
            var location = Cell(mapping.Location);

            CalendarEvent evt;
            if (allDay)
            {
                var exclusiveEnd = endDate > startDate ? endDate.AddDays(1) : startDate.AddDays(1);
                evt = new CalendarEvent
                {
                    SourceId = options.SourceId,
                    Key = EventKeys.Composite(title, startDate, null),
                    SeriesKey = EventKeys.SeriesFromTitle(title, null),
                    Title = title,
                    IsAllDay = true,
                    StartDate = startDate,
                    EndDate = exclusiveEnd,
                    Start = new DateTimeOffset(startDate.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero),
                    End = new DateTimeOffset(exclusiveEnd.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero),
                    Location = parser.Parse(location),
                    Description = description.Length == 0 ? null : description,
                };
            }
            else
            {
                var start = ToInstant(startDate, startTime, options.FloatingZone);
                var end = TryParseTime(Cell(mapping.EndTime), out var endTime)
                    ? ToInstant(endDate, endTime, options.FloatingZone)
                    : start.AddHours(1);
                if (end < start)
                {
                    end = start;
                }

                evt = new CalendarEvent
                {
                    SourceId = options.SourceId,
                    Key = EventKeys.Composite(title, start, null),
                    SeriesKey = EventKeys.SeriesFromTitle(title, null),
                    Title = title,
                    Start = start,
                    End = end,
                    TimeZoneId = options.FloatingZone.Id,
                    Location = parser.Parse(location),
                    Description = description.Length == 0 ? null : description,
                };
            }

            if (evt.End > options.WindowStart && evt.Start < options.WindowEnd)
            {
                events.Add(evt);
            }
        }

        // Same title + start twice: keep both with distinct keys.
        var deduped = events.GroupBy(e => e.Key)
            .SelectMany(g => g.Select((e, i) => i == 0 ? e : e with { Key = $"{e.Key}#{i + 1}" }))
            .ToList();
        return new ImportResult { Events = deduped, Warnings = warnings };
    }

    private static char DetectDelimiter(string text)
    {
        var firstLine = text.Split('\n', 2)[0];
        var candidates = new[] { ',', ';', '\t' };
        return candidates.OrderByDescending(c => firstLine.Count(ch => ch == c)).First();
    }

    private static DateOrder DetectOrder(CsvTable table, CsvColumnMapping mapping)
    {
        foreach (var row in table.Rows)
        {
            foreach (var index in new[] { mapping.StartDate, mapping.EndDate })
            {
                if (index < 0 || index >= row.Count)
                {
                    continue;
                }

                var parts = row[index].Split('/', '-', '.');
                if (parts.Length == 3 && parts[0].Length <= 2 &&
                    int.TryParse(parts[0], out var first) && int.TryParse(parts[1], out var second))
                {
                    if (first > 12)
                    {
                        return DateOrder.DayFirst;
                    }

                    if (second > 12)
                    {
                        return DateOrder.MonthFirst;
                    }
                }
            }
        }

        return DateOrder.MonthFirst; // Google / Outlook (en-US) default
    }

    internal static bool TryParseDate(string text, DateOrder order, out DateOnly date)
    {
        date = default;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        string[] iso = ["yyyy-MM-dd", "yyyy-M-d", "yyyyMMdd", "yyyy/MM/dd"];
        string[] monthFirst = ["M/d/yyyy", "MM/dd/yyyy", "M/d/yy", "M-d-yyyy", "M.d.yyyy"];
        string[] dayFirst = ["d/M/yyyy", "dd/MM/yyyy", "d-M-yyyy", "dd-MM-yyyy", "d.M.yyyy", "d/M/yy", "d-M-yy"];
        var formats = order == DateOrder.DayFirst ? iso.Concat(dayFirst) : iso.Concat(monthFirst);
        return DateOnly.TryParseExact(text.Trim(), formats.ToArray(), CultureInfo.InvariantCulture, DateTimeStyles.None, out date);
    }

    internal static bool TryParseTime(string text, out TimeOnly time)
    {
        time = default;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        string[] formats = ["H:mm", "HH:mm", "H:mm:ss", "HH:mm:ss", "h:mm tt", "h:mm:ss tt", "hh:mm tt", "h tt", "H.mm", "HHmm"];
        return TimeOnly.TryParseExact(text.Trim().ToUpperInvariant(), formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out time);
    }

    private static DateTimeOffset ToInstant(DateOnly date, TimeOnly time, TimeZoneInfo zone)
    {
        var local = date.ToDateTime(time, DateTimeKind.Unspecified);
        if (zone.IsInvalidTime(local))
        {
            local = local.AddHours(1); // spring-forward gap: move to the first valid time
        }

        return new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(local, zone), TimeSpan.Zero);
    }
}
