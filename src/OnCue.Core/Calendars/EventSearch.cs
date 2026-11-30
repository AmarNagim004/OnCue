using System.Globalization;
using System.Text;
using OnCue.Core.Notes;

namespace OnCue.Core.Calendars;

public enum SearchField
{
    Title,
    Location,
    Course,
    People,
    Notes,
    Description,
}

public sealed record SearchHit(CalendarEvent Event, SearchField Field, string? NoteSnippet);

/// <summary>
/// Search across titles, rooms and locations, course codes and names, teachers, descriptions and notes.
/// Every word of the query must match somewhere in the event (case- and accent-insensitive).
/// Upcoming events come first (soonest first), then past ones (most recent first).
/// </summary>
public static class EventSearch
{
    public static IReadOnlyList<SearchHit> Find(
        IEnumerable<(CalendarEvent Event, EventOverlay? Overlay)> events,
        string query,
        DateTimeOffset now,
        int limit = 80)
    {
        var terms = Normalize(query).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (terms.Length == 0)
        {
            return [];
        }

        var hits = new List<SearchHit>();
        foreach (var (evt, overlay) in events)
        {
            var location = EventPresentation.Location(evt, overlay);
            var fields = new (SearchField Field, string? Text)[]
            {
                (SearchField.Title, evt.Title),
                (SearchField.Location, string.Join(' ', location.Rooms.Select(r => $"{r.Code} {r.Address}").Append(location.Raw ?? ""))),
                (SearchField.Course, $"{evt.CourseCode} {evt.CourseName}"),
                (SearchField.People, string.Join(' ', evt.Teachers)),
                (SearchField.Notes, NoteDocument.PlainText(overlay?.Note)),
                (SearchField.Description, evt.Description),
            };
            var normalized = fields.Select(f => (f.Field, Text: Normalize(f.Text ?? ""))).ToList();
            var all = string.Join(' ', normalized.Select(f => f.Text));
            if (!terms.All(t => all.Contains(t, StringComparison.Ordinal)))
            {
                continue;
            }

            var best = normalized.First(f => terms.Any(t => f.Text.Contains(t, StringComparison.Ordinal))).Field;
            var snippet = best == SearchField.Notes ? Snippet(NoteDocument.PlainText(overlay?.Note), terms[0]) : null;
            hits.Add(new SearchHit(evt, best, snippet));
        }

        var upcoming = hits.Where(h => h.Event.End >= now).OrderBy(h => h.Event.Start);
        var past = hits.Where(h => h.Event.End < now).OrderByDescending(h => h.Event.Start);
        return upcoming.Concat(past).Take(limit).ToList();
    }

    /// <summary>Lower-case, accents removed, whitespace collapsed.</summary>
    public static string Normalize(string text)
    {
        var decomposed = text.Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder(decomposed.Length);
        foreach (var c in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
            {
                builder.Append(char.IsWhiteSpace(c) ? ' ' : char.ToLowerInvariant(c));
            }
        }

        return builder.ToString().Normalize(NormalizationForm.FormC);
    }

    private static string Snippet(string text, string term)
    {
        var normalized = Normalize(text);
        var index = normalized.IndexOf(term, StringComparison.Ordinal);
        if (index < 0 || text.Length <= 80)
        {
            return text.Length <= 80 ? text : text[..80] + "…";
        }

        var start = Math.Max(0, index - 30);
        var length = Math.Min(80, text.Length - start);
        return (start > 0 ? "…" : "") + text.Substring(start, length) + (start + length < text.Length ? "…" : "");
    }
}
