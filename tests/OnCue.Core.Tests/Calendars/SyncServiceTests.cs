using Microsoft.Extensions.Time.Testing;
using OnCue.Core.Calendars;
using OnCue.Core.Calendars.Import;
using OnCue.Core.Calendars.Sync;
using OnCue.Core.Storage;
using static OnCue.Core.Tests.Fixtures;

namespace OnCue.Core.Tests.Calendars;

public class SyncServiceTests
{
    private const string HrUrl = "https://mobile-web.hr.nl/icalendar/calendar.ics?token=FAKE-TEST-TOKEN";

    private sealed class FakeFetcher : ICalendarFetcher
    {
        public string Body { get; set; } = Read("hr-sample.ics");
        public FetchResult? Next { get; set; }
        public List<FetchRequest> Requests { get; } = [];

        public Task<FetchResult> FetchAsync(FetchRequest request, CancellationToken cancellationToken = default)
        {
            Requests.Add(request);
            return Task.FromResult(Next ?? new FetchResult(FetchStatus.Ok, Body));
        }
    }

    private sealed class Harness
    {
        public FakeTimeProvider Clock { get; } = new(Ams(2026, 11, 1, 8));
        public InMemoryKeyValueStore Storage { get; } = new();
        public InMemorySecureStore Secrets { get; } = new();
        public FakeFetcher Fetcher { get; } = new();
        public CalendarStore Store { get; }
        public CalendarSyncService Sync { get; }
        public CalendarImportService Import { get; }

        public Harness()
        {
            Clock.SetLocalTimeZone(Amsterdam);
            Store = new CalendarStore(Storage, Secrets);
            Sync = new CalendarSyncService(Store, Fetcher, Secrets, Clock);
            Import = new CalendarImportService(Store, Sync, Secrets, Clock);
        }
    }

    [Fact]
    public async Task Hr_subscription_imports_and_keeps_the_token_out_of_the_source()
    {
        var h = new Harness();
        var (source, report) = await h.Import.AddSubscriptionAsync("HR", new Uri(HrUrl), SourcePreset.HogeschoolRotterdam);

        Assert.Equal(SyncOutcome.Success, report.Outcome);
        Assert.Equal(14, h.Store.EventsForSource(source.Id).Count);
        Assert.Equal(IdentityStrategy.Composite, source.Identity);
        Assert.Equal("mobile-web.hr.nl ••••", source.MaskedUrl);

        // The token is only in the secure store, never in persisted documents.
        var persisted = string.Join("\n", await h.Storage.GetAllAsync(CalendarStore.SourcesCollection));
        Assert.DoesNotContain("FAKE-TEST-TOKEN", persisted, StringComparison.Ordinal);
        Assert.Equal(HrUrl, await h.Secrets.GetAsync(source.SecretRef!));
    }

    [Fact]
    public async Task Unchanged_feed_with_new_dtstamp_and_uids_is_not_reimported()
    {
        var h = new Harness();
        var (source, _) = await h.Import.AddSubscriptionAsync("HR", new Uri(HrUrl), SourcePreset.HogeschoolRotterdam);
        h.Fetcher.Body = h.Fetcher.Body
            .Replace("20261130T202104Z", "20261201T101010Z", StringComparison.Ordinal)
            .Replace("8000-0000000000", "8000-aaaaaaaaaa", StringComparison.Ordinal);
        h.Clock.Advance(TimeSpan.FromHours(7));

        var report = await h.Sync.SyncAsync(source.Id);
        Assert.Equal(SyncOutcome.NotModified, report.Outcome);
    }

    [Fact]
    public async Task Notes_survive_a_resync_where_an_event_moves_and_one_disappears()
    {
        var h = new Harness();
        var (source, _) = await h.Import.AddSubscriptionAsync("HR", new Uri(HrUrl), SourcePreset.HogeschoolRotterdam);
        var events = h.Store.EventsForSource(source.Id);
        var moving = events.Single(e => e.Start == Ams(2026, 11, 2, 9));
        var removed = events.Single(e => e.Start == Ams(2026, 11, 2, 11));
        await h.Store.SaveOverlayAsync(new EventOverlay { Id = moving.Id, SourceId = source.Id, Note = "Moved note", Title = moving.Title, CourseCode = moving.CourseCode, LocalDate = new DateOnly(2026, 11, 2) });
        await h.Store.SaveOverlayAsync(new EventOverlay { Id = removed.Id, SourceId = source.Id, Note = "Removed note", Title = removed.Title, CourseCode = removed.CourseCode, LocalDate = new DateOnly(2026, 11, 2) });

        // Next fetch: 09:00 lecture moved to 09:30, 11:00 lecture gone, all UIDs regenerated.
        var body = h.Fetcher.Body
            .Replace("DTSTART;TZID=Europe/Amsterdam:20261102T090000", "DTSTART;TZID=Europe/Amsterdam:20261102T093000", StringComparison.Ordinal)
            .Replace("8000-0000000000", "8000-bbbbbbbbbb", StringComparison.Ordinal);
        var start = body.IndexOf("BEGIN:VEVENT\r\nDESCRIPTION:Software construction: process and tools (INFSCP02)\\n\\nA. Bakker\\n\\nH.3.312", StringComparison.Ordinal);
        var end = body.IndexOf("END:VEVENT\r\n", start, StringComparison.Ordinal) + "END:VEVENT\r\n".Length;
        h.Fetcher.Body = body.Remove(start, end - start);
        h.Clock.Advance(TimeSpan.FromHours(7));

        var report = await h.Sync.SyncAsync(source.Id);
        Assert.Equal(SyncOutcome.Success, report.Outcome);

        var moved = h.Store.EventsForSource(source.Id).Single(e => e.Start == Ams(2026, 11, 2, 9, 30));
        Assert.Equal("Moved note", h.Store.GetOverlay(moved.Id)?.Note);
        var orphan = h.Store.GetOverlay(removed.Id);
        Assert.Equal("Removed note", orphan?.Note);
        Assert.NotNull(orphan?.OrphanedAt);

        // Survives a reload from storage too.
        var reloaded = new CalendarStore(h.Storage, h.Secrets);
        await reloaded.EnsureLoadedAsync();
        Assert.Equal("Moved note", reloaded.GetOverlay(moved.Id)?.Note);
    }

    [Fact]
    public async Task Generic_source_switches_to_composite_identity_when_uids_churn()
    {
        var h = new Harness();
        var (source, _) = await h.Import.AddSubscriptionAsync("Feed", new Uri("https://example.test/feed.ics"), SourcePreset.None);
        Assert.Equal(IdentityStrategy.Uid, source.Identity);

        h.Fetcher.Body = h.Fetcher.Body.Replace("8000-0000000000", "8000-cccccccccc", StringComparison.Ordinal).Replace("Somewhere else entirely", "Elsewhere", StringComparison.Ordinal);
        h.Clock.Advance(TimeSpan.FromHours(7));
        await h.Sync.SyncAsync(source.Id);

        Assert.Equal(IdentityStrategy.Composite, h.Store.GetSource(source.Id)!.Identity);
    }

    [Fact]
    public async Task Failures_are_recorded_without_touching_events()
    {
        var h = new Harness();
        var (source, _) = await h.Import.AddSubscriptionAsync("HR", new Uri(HrUrl), SourcePreset.HogeschoolRotterdam);
        h.Fetcher.Next = FetchResult.Fail(SyncError.Unauthorized);
        h.Clock.Advance(TimeSpan.FromHours(7));

        var report = await h.Sync.SyncAsync(source.Id);
        Assert.Equal((SyncOutcome.Failed, SyncError.Unauthorized), (report.Outcome, report.Error));
        Assert.Equal(14, h.Store.EventsForSource(source.Id).Count);
        Assert.Equal(SyncError.Unauthorized, h.Store.GetSource(source.Id)!.LastError);
    }

    [Fact]
    public async Task Only_due_sources_sync()
    {
        var h = new Harness();
        await h.Import.AddSubscriptionAsync("HR", new Uri(HrUrl), SourcePreset.HogeschoolRotterdam);
        h.Fetcher.Requests.Clear();

        h.Clock.Advance(TimeSpan.FromHours(1));
        await h.Sync.SyncDueAsync();
        Assert.Empty(h.Fetcher.Requests);

        h.Clock.Advance(TimeSpan.FromHours(6));
        await h.Sync.SyncDueAsync();
        Assert.Single(h.Fetcher.Requests);
    }

    [Fact]
    public async Task Deleting_a_source_removes_events_overlays_and_secret()
    {
        var h = new Harness();
        var (source, _) = await h.Import.AddSubscriptionAsync("HR", new Uri(HrUrl), SourcePreset.HogeschoolRotterdam);
        var e = h.Store.EventsForSource(source.Id)[0];
        await h.Store.SaveOverlayAsync(new EventOverlay { Id = e.Id, SourceId = source.Id, Note = "x" });

        await h.Store.DeleteSourceAsync(source.Id);
        Assert.Empty(h.Store.EventsForSource(source.Id));
        Assert.Null(h.Store.GetOverlay(e.Id));
        Assert.Null(await h.Secrets.GetAsync(source.SecretRef!));
        Assert.Empty(await h.Storage.GetAllAsync(CalendarStore.EventsCollection));
    }

    [Fact]
    public async Task File_import_detects_format_and_creates_a_file_source()
    {
        var h = new Harness();
        var outcome = await h.Import.ImportFileAsync("timetable.ics", Read("hr-sample.ics"));
        var imported = Assert.IsType<FileImportOutcome.Imported>(outcome);
        Assert.Equal(SourceKind.File, imported.Source.Kind);
        Assert.Equal(14, imported.EventCount);

        var csv = await h.Import.ImportFileAsync("odd.csv", "Wat,Wanneer\nGym,2026-12-02\n");
        Assert.IsType<FileImportOutcome.NeedsMapping>(csv);
    }

    [Fact]
    public async Task Events_between_respects_hidden_and_disabled()
    {
        var h = new Harness();
        var (source, _) = await h.Import.AddSubscriptionAsync("HR", new Uri(HrUrl), SourcePreset.HogeschoolRotterdam);
        var day = h.Store.EventsBetween(Ams(2026, 11, 2), Ams(2026, 11, 3), Amsterdam);
        Assert.Equal(3, day.Count);

        await h.Store.SaveOverlayAsync(new EventOverlay { Id = day[0].Id, SourceId = source.Id, Hidden = true });
        Assert.Equal(2, h.Store.EventsBetween(Ams(2026, 11, 2), Ams(2026, 11, 3), Amsterdam).Count);

        await h.Store.SaveSourceAsync(h.Store.GetSource(source.Id)! with { Enabled = false });
        Assert.Empty(h.Store.EventsBetween(Ams(2026, 11, 2), Ams(2026, 11, 3), Amsterdam));
    }

    [Fact]
    public void Content_hash_ignores_dtstamp_and_uid()
    {
        var a = Read("hr-sample.ics");
        var b = a.Replace("20261130T202104Z", "20270101T000000Z", StringComparison.Ordinal).Replace("8000-0000000000", "8000-dddddddddd", StringComparison.Ordinal);
        var c = a.Replace("H.3.312", "H.3.313", StringComparison.Ordinal);
        Assert.Equal(CalendarSyncService.ContentHash(a), CalendarSyncService.ContentHash(b));
        Assert.NotEqual(CalendarSyncService.ContentHash(a), CalendarSyncService.ContentHash(c));
    }
}
