namespace OnCue.Core.Calendars;

/// <summary>
/// Colour keys users can pick for calendars and events. Values live in brand.css as <c>--event-{key}</c>,
/// so Core only knows the names.
/// </summary>
public static class EventColors
{
    public const string Default = "iris";

    public static readonly IReadOnlyList<string> All = ["iris", "sky", "teal", "green", "amber", "coral", "rose", "violet"];

    public static string Normalize(string? key) => key is not null && All.Contains(key) ? key : Default;

    /// <summary>Picks the first colour not used yet, so new calendars get distinct colours.</summary>
    public static string NextUnused(IEnumerable<string> used)
    {
        var taken = used.ToHashSet();
        return All.FirstOrDefault(c => !taken.Contains(c)) ?? All[taken.Count % All.Count];
    }
}
