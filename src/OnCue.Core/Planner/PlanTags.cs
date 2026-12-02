using OnCue.Core.Calendars;
using OnCue.Core.Storage;

namespace OnCue.Core.Planner;

/// <summary>
/// Project tags ("School", "Work"): free text, compared without case. Stored as typed, trimmed, without a leading
/// '#', at most <see cref="MaxLength"/> characters and <see cref="MaxPerProject"/> per project.
/// </summary>
public static class PlanTags
{
    public const int MaxLength = 24;
    public const int MaxPerProject = 8;

    public static readonly StringComparer Comparer = StringComparer.CurrentCultureIgnoreCase;

    /// <summary>A tag as it's stored, or null when nothing is left of it.</summary>
    public static string? Clean(string? tag)
    {
        var text = string.Join(' ', (tag ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).TrimStart('#').Trim();
        if (text.Length == 0)
        {
            return null;
        }

        return text.Length > MaxLength ? text[..MaxLength].TrimEnd() : text;
    }

    public static IReadOnlyList<string> Normalize(IEnumerable<string>? tags)
    {
        var list = new List<string>();
        foreach (var raw in tags ?? [])
        {
            if (Clean(raw) is { } tag && !list.Contains(tag, Comparer))
            {
                list.Add(tag);
            }
        }

        return list.Take(MaxPerProject).ToList();
    }

    public static bool Has(PlanProject project, string tag) => project.Tags.Contains(tag, Comparer);

    /// <summary>Every tag in use, the most used first (then alphabetical), spelled as the first project has it.</summary>
    public static IReadOnlyList<string> InUse(IEnumerable<PlanProject> projects) =>
        projects.SelectMany(p => p.Tags)
            .GroupBy(t => t, Comparer)
            .OrderByDescending(g => g.Count())
            .ThenBy(g => g.Key, Comparer)
            .Select(g => g.First())
            .ToList();
}

/// <summary>
/// The filter above the project grid: one tag and/or one calendar. A project is "in" a calendar when it's linked to
/// it, or when it's linked by text only and events of that calendar match it.
/// </summary>
public sealed record ProjectFilter(string? Tag = null, Guid? CalendarId = null)
{
    public static readonly ProjectFilter None = new();

    public bool IsEmpty => Tag is null && CalendarId is null;

    public bool Matches(PlanProject project, IReadOnlySet<Guid> calendars) =>
        (Tag is null || PlanTags.Has(project, Tag)) && (CalendarId is not { } id || calendars.Contains(id));

    /// <summary>The calendars each project belongs to (see the type's summary), looked up once for all of them.</summary>
    public static IReadOnlyDictionary<Guid, IReadOnlySet<Guid>> CalendarsOf(
        IEnumerable<PlanProject> projects, CalendarStore calendar, DateTimeOffset now, TimeZoneInfo zone)
    {
        var list = projects.ToList();
        IReadOnlyList<CalendarEvent>? events = null;
        var result = new Dictionary<Guid, IReadOnlySet<Guid>>();
        foreach (var p in list)
        {
            if (p.CalendarId is { } id)
            {
                result[p.Id] = new HashSet<Guid> { id };
            }
            else if (p.Match is not null)
            {
                events ??= calendar.EventsBetween(now.AddDays(-PlanCalendar.LookAheadDays), now.AddDays(PlanCalendar.LookAheadDays), zone);
                result[p.Id] = events.Where(e => PlanCalendar.Matches(p, e)).Select(e => e.SourceId).ToHashSet();
            }
            else
            {
                result[p.Id] = new HashSet<Guid>();
            }
        }

        return result;
    }
}
