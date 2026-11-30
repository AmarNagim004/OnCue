using OnCue.Core.Calendars;
using OnCue.Core.Calendars.Import;
using OnCue.Core.Calendars.Sync;
using static OnCue.Core.Tests.Fixtures;

namespace OnCue.Core.Tests.Calendars;

public class SyncDiffTests
{
    private static readonly Guid Source = Guid.Parse("33333333-3333-3333-3333-333333333333");
    private static readonly DateTimeOffset Now = Ams(2026, 11, 1, 12);

    private static CalendarEvent Evt(string title, DateTimeOffset start, string? code = "INFWAD02", string? key = null) => new()
    {
        SourceId = Source,
        Key = key ?? EventKeys.Composite(title, start, code),
        SeriesKey = EventKeys.SeriesFromTitle(title, code),
        Title = title,
        Start = start,
        End = start.AddMinutes(100),
        CourseCode = code,
    };

    private static EventOverlay NoteOn(CalendarEvent e, string note = "Bring charger", DateTimeOffset? orphanedAt = null) => new()
    {
        Id = e.Id,
        SourceId = Source,
        Note = note,
        Title = e.Title,
        CourseCode = e.CourseCode,
        LocalDate = e.LocalStartDate(Amsterdam),
        OrphanedAt = orphanedAt,
    };

    private static SyncPlan Diff(IEnumerable<CalendarEvent> existing, IEnumerable<CalendarEvent> incoming, IEnumerable<EventOverlay> overlays, DateTimeOffset? now = null) =>
        SyncDiff.Compute(existing.ToList(), incoming.ToList(), overlays.ToList(), now ?? Now, Amsterdam);

    [Fact]
    public void Unchanged_feed_keeps_overlays_untouched()
    {
        var a = Evt("Web App. Development", Ams(2026, 11, 2, 9));
        var plan = Diff([a], [a], [NoteOn(a)]);
        Assert.Empty(plan.UpsertOverlays);
        Assert.Empty(plan.DeleteOverlayIds);
        Assert.Empty(plan.DeleteEventIds);
        Assert.Equal(new SyncChanges(0, 0, 0, 1), plan.Changes);
    }

    [Fact]
    public void Changed_event_keeps_its_overlay()
    {
        var a = Evt("Web App. Development", Ams(2026, 11, 2, 9));
        var changed = a with { Location = LocationInfo.FromText("Other room") };
        var plan = Diff([a], [changed], [NoteOn(a)]);
        Assert.Equal(1, plan.Changes.Changed);
        Assert.Empty(plan.DeleteOverlayIds);
    }

    [Fact]
    public void Removed_event_orphans_its_overlay_instead_of_deleting_it()
    {
        var a = Evt("Web App. Development", Ams(2026, 11, 2, 9));
        var plan = Diff([a], [], [NoteOn(a)]);
        Assert.Equal([a.Id], plan.DeleteEventIds);
        var orphan = Assert.Single(plan.UpsertOverlays);
        Assert.Equal(Now, orphan.OrphanedAt);
        Assert.Equal("Bring charger", orphan.Note);
        Assert.Empty(plan.DeleteOverlayIds);
    }

    [Fact]
    public void Orphan_is_restored_when_the_event_comes_back()
    {
        var a = Evt("Web App. Development", Ams(2026, 11, 2, 9));
        var plan = Diff([], [a], [NoteOn(a, orphanedAt: Now.AddDays(-10))]);
        var restored = Assert.Single(plan.UpsertOverlays);
        Assert.Null(restored.OrphanedAt);
        Assert.Equal(a.Id, restored.Id);
    }

    [Fact]
    public void Orphan_survives_29_days_and_is_purged_after_30()
    {
        var a = Evt("Web App. Development", Ams(2026, 11, 2, 9));
        var overlay = NoteOn(a, orphanedAt: Now);

        var day29 = Diff([], [], [overlay], Now.AddDays(29));
        Assert.Empty(day29.DeleteOverlayIds);

        var day30 = Diff([], [], [overlay], Now.AddDays(30));
        Assert.Equal([overlay.Id], day30.DeleteOverlayIds);
    }

    [Fact]
    public void Overlay_follows_an_event_that_moved_within_the_same_day()
    {
        var before = Evt("Web App. Development", Ams(2026, 11, 2, 9));
        var after = Evt("Web App. Development", Ams(2026, 11, 2, 11));   // new key (start changed)
        var plan = Diff([before], [after], [NoteOn(before)]);

        Assert.Contains(before.Id, plan.DeleteOverlayIds);
        var moved = Assert.Single(plan.UpsertOverlays);
        Assert.Equal(after.Id, moved.Id);
        Assert.Equal("Bring charger", moved.Note);
        Assert.Null(moved.OrphanedAt);
    }

    [Fact]
    public void Ambiguous_move_orphans_instead_of_guessing()
    {
        var before = Evt("Web App. Development", Ams(2026, 11, 2, 9));
        var plan = Diff([before],
            [Evt("Web App. Development", Ams(2026, 11, 2, 11)), Evt("Web App. Development", Ams(2026, 11, 2, 14))],
            [NoteOn(before)]);
        var orphan = Assert.Single(plan.UpsertOverlays);
        Assert.Equal(before.Id, orphan.Id);
        Assert.NotNull(orphan.OrphanedAt);
    }

    [Fact]
    public void Move_to_another_day_is_not_rematched()
    {
        var before = Evt("Web App. Development", Ams(2026, 11, 2, 9));
        var plan = Diff([before], [Evt("Web App. Development", Ams(2026, 11, 3, 9))], [NoteOn(before)]);
        Assert.NotNull(Assert.Single(plan.UpsertOverlays).OrphanedAt);
    }

    [Fact]
    public void Two_overlays_never_claim_the_same_event()
    {
        var a = Evt("Web App. Development", Ams(2026, 11, 2, 9));
        var b = Evt("Web App. Development", Ams(2026, 11, 2, 10));
        var moved = Evt("Web App. Development", Ams(2026, 11, 2, 13));
        var plan = Diff([a, b], [moved], [NoteOn(a, "A"), NoteOn(b, "B")]);
        Assert.Single(plan.UpsertOverlays, o => o.Id == moved.Id);
        Assert.Single(plan.UpsertOverlays, o => o.OrphanedAt is not null);
    }

    [Fact]
    public void Empty_overlays_are_cleaned_up()
    {
        var a = Evt("Web App. Development", Ams(2026, 11, 2, 9));
        var empty = new EventOverlay { Id = a.Id, SourceId = Source };
        Assert.Equal([a.Id], Diff([a], [a], [empty]).DeleteOverlayIds);
    }

    [Fact]
    public void Counts_added_removed_changed()
    {
        var keep = Evt("A", Ams(2026, 11, 2, 9));
        var change = Evt("B", Ams(2026, 11, 2, 11));
        var remove = Evt("C", Ams(2026, 11, 2, 13));
        var add = Evt("D", Ams(2026, 11, 3, 9));
        var plan = Diff([keep, change, remove], [keep, change with { Status = EventStatus.Cancelled }, add], []);
        Assert.Equal(new SyncChanges(Added: 1, Removed: 1, Changed: 1, Unchanged: 1), plan.Changes);
    }

    [Fact]
    public void Full_hr_resync_with_regenerated_uids_keeps_every_note()
    {
        var window = new ImportOptions
        {
            SourceId = Source,
            Preset = SourcePreset.HogeschoolRotterdam,
            Identity = IdentityStrategy.Composite,
            WindowStart = Ams(2026, 10, 1),
            WindowEnd = Ams(2027, 3, 1),
        };
        var first = IcsImporter.Import(Read("hr-sample.ics"), window).Events;
        var overlays = first.Select(e => NoteOn(e, $"note for {e.Title}")).ToList();

        var refetched = Read("hr-sample.ics").Replace("8000-0000000000", "8000-ffffffffff", StringComparison.Ordinal);
        var second = IcsImporter.Import(refetched, window).Events;

        var plan = Diff(first, second, overlays);
        Assert.Empty(plan.DeleteEventIds);
        Assert.Empty(plan.DeleteOverlayIds);
        Assert.Empty(plan.UpsertOverlays);
    }

    [Fact]
    public void Detects_feeds_that_regenerate_uids()
    {
        var uidOptions = new ImportOptions
        {
            SourceId = Source,
            Preset = SourcePreset.HogeschoolRotterdam,
            Identity = IdentityStrategy.Uid,
            WindowStart = Ams(2026, 10, 1),
            WindowEnd = Ams(2027, 3, 1),
        };
        var first = IcsImporter.Import(Read("hr-sample.ics"), uidOptions).Events;
        var regenerated = IcsImporter.Import(Read("hr-sample.ics").Replace("8000-0000000000", "8000-abcdefabcd", StringComparison.Ordinal), uidOptions).Events;
        var same = IcsImporter.Import(Read("hr-sample.ics"), uidOptions).Events;

        Assert.True(SyncDiff.ShouldSwitchToComposite(first, regenerated));
        Assert.False(SyncDiff.ShouldSwitchToComposite(first, same));
    }
}
