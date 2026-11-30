using OnCue.Core.Calendars.Import;

namespace OnCue.Core.Calendars.Sync;

public sealed record SyncChanges(int Added, int Removed, int Changed, int Unchanged)
{
    public bool Any => Added + Removed + Changed > 0;
}

/// <summary>What to write after a sync. Pure data; the repository applies it in one go.</summary>
public sealed record SyncPlan
{
    public required IReadOnlyList<CalendarEvent> UpsertEvents { get; init; }

    public required IReadOnlyList<string> DeleteEventIds { get; init; }

    public required IReadOnlyList<EventOverlay> UpsertOverlays { get; init; }

    public required IReadOnlyList<string> DeleteOverlayIds { get; init; }

    public required SyncChanges Changes { get; init; }
}

/// <summary>
/// Compares the stored events of one source with a fresh import and decides what to write — without ever
/// losing user data:
/// <list type="bullet">
///   <item>Overlays (notes, colours, overrides, wake-up exclusions) are never deleted while their event exists.</item>
///   <item>When an event disappears its overlay is orphaned, kept for <see cref="OrphanRetention"/>, and restored if it comes back.</item>
///   <item>When an event moves within the same day (its key changes), the overlay follows it if exactly one
///         new event has the same title and course code on that day.</item>
///   <item>Orphans older than the retention period, and overlays with nothing in them, are purged.</item>
/// </list>
/// </summary>
public static class SyncDiff
{
    public static readonly TimeSpan OrphanRetention = TimeSpan.FromDays(30);

    public static SyncPlan Compute(
        IReadOnlyCollection<CalendarEvent> existing,
        IReadOnlyCollection<CalendarEvent> incoming,
        IReadOnlyCollection<EventOverlay> overlays,
        DateTimeOffset now,
        TimeZoneInfo zone)
    {
        var existingById = existing.ToDictionary(e => e.Id, StringComparer.Ordinal);
        var incomingById = new Dictionary<string, CalendarEvent>(StringComparer.Ordinal);
        foreach (var e in incoming)
        {
            incomingById[e.Id] = e;
        }

        // ---- Events ----
        int added = 0, changed = 0, unchanged = 0;
        foreach (var e in incomingById.Values)
        {
            if (!existingById.TryGetValue(e.Id, out var old))
            {
                added++;
            }
            else if (Fingerprint(old) != Fingerprint(e))
            {
                changed++;
            }
            else
            {
                unchanged++;
            }
        }

        var deleteEvents = existingById.Keys.Where(id => !incomingById.ContainsKey(id)).ToList();

        // ---- Overlays ----
        var upsertOverlays = new List<EventOverlay>();
        var deleteOverlays = new List<string>();
        var overlayIds = overlays.Select(o => o.Id).ToHashSet(StringComparer.Ordinal);
        var claimed = new HashSet<string>(StringComparer.Ordinal);

        // Pass 1: overlays whose event is still (or again) there.
        var unmatched = new List<EventOverlay>();
        foreach (var overlay in overlays)
        {
            if (overlay.IsEmpty)
            {
                deleteOverlays.Add(overlay.Id);
                continue;
            }

            if (incomingById.TryGetValue(overlay.Id, out var evt))
            {
                claimed.Add(evt.Id);
                var refreshed = WithHints(overlay, evt, zone) with { OrphanedAt = null };
                if (refreshed != overlay)
                {
                    upsertOverlays.Add(refreshed with { UpdatedAt = now });
                }
            }
            else
            {
                unmatched.Add(overlay);
            }
        }

        // Pass 2: follow events that moved (key changed), else orphan / purge.
        var candidatesByHint = incomingById.Values
            .Where(e => !overlayIds.Contains(e.Id))
            .GroupBy(e => HintKey(e.Title, e.CourseCode, e.LocalStartDate(zone)))
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);

        foreach (var overlay in unmatched)
        {
            var target = TryRematch(overlay, candidatesByHint, claimed);
            if (target is not null)
            {
                claimed.Add(target.Id);
                deleteOverlays.Add(overlay.Id);
                upsertOverlays.Add(WithHints(overlay, target, zone) with { Id = target.Id, OrphanedAt = null, UpdatedAt = now });
            }
            else if (overlay.OrphanedAt is null)
            {
                upsertOverlays.Add(overlay with { OrphanedAt = now, UpdatedAt = now });
            }
            else if (now - overlay.OrphanedAt.Value >= OrphanRetention)
            {
                deleteOverlays.Add(overlay.Id);
            }
        }

        return new SyncPlan
        {
            UpsertEvents = incomingById.Values.ToList(),
            DeleteEventIds = deleteEvents,
            UpsertOverlays = upsertOverlays,
            DeleteOverlayIds = deleteOverlays,
            Changes = new SyncChanges(added, deleteEvents.Count, changed, unchanged),
        };
    }

    /// <summary>
    /// Feeds like the HR timetable regenerate every UID on each fetch. If none of the event ids from the
    /// previous sync come back but (almost) all title+start pairs do, the source needs composite identity.
    /// </summary>
    public static bool ShouldSwitchToComposite(IReadOnlyCollection<CalendarEvent> existing, IReadOnlyCollection<CalendarEvent> incoming)
    {
        if (existing.Count < 3 || incoming.Count < 3)
        {
            return false;
        }

        var existingIds = existing.Select(e => e.Id).ToHashSet(StringComparer.Ordinal);
        var idOverlap = incoming.Count(e => existingIds.Contains(e.Id));
        if (idOverlap > 0)
        {
            return false;
        }

        var existingComposite = existing.Select(CompositeOf).ToHashSet(StringComparer.Ordinal);
        var compositeOverlap = incoming.Count(e => existingComposite.Contains(CompositeOf(e)));
        return compositeOverlap >= 0.8 * Math.Min(existing.Count, incoming.Count);
    }

    private static string CompositeOf(CalendarEvent e) =>
        e.IsAllDay && e.StartDate is { } d
            ? EventKeys.Composite(e.Title, d, e.CourseCode)
            : EventKeys.Composite(e.Title, e.Start, e.CourseCode);

    private static CalendarEvent? TryRematch(EventOverlay overlay, Dictionary<string, List<CalendarEvent>> candidates, HashSet<string> claimed)
    {
        if (overlay.Title is null || overlay.LocalDate is null)
        {
            return null;
        }

        if (!candidates.TryGetValue(HintKey(overlay.Title, overlay.CourseCode, overlay.LocalDate.Value), out var list))
        {
            return null;
        }

        var free = list.Where(e => !claimed.Contains(e.Id)).ToList();
        return free.Count == 1 ? free[0] : null;
    }

    private static string HintKey(string title, string? courseCode, DateOnly date) =>
        $"{EventKeys.NormalizeTitle(title)}|{courseCode}|{date:yyyyMMdd}";

    private static EventOverlay WithHints(EventOverlay overlay, CalendarEvent evt, TimeZoneInfo zone) =>
        overlay with { Title = evt.Title, CourseCode = evt.CourseCode, LocalDate = evt.LocalStartDate(zone) };

    private static string Fingerprint(CalendarEvent e) =>
        string.Join('\u001f', e.Title, e.Start.UtcTicks, e.End.UtcTicks, e.IsAllDay, e.Status, e.Location.Raw, e.Location.Kind,
            e.CourseCode, e.Description);
}
