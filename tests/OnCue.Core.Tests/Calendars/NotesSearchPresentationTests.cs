using OnCue.Core.Calendars;
using OnCue.Core.Calendars.Import;
using OnCue.Core.Notes;
using static OnCue.Core.Tests.Fixtures;

namespace OnCue.Core.Tests.Calendars;

public class NoteDocumentTests
{
    private const string Note = "Bring **laptop** and charger\n- slides\n- [ ] print handout\n- [x] read chapter 3\n\n";

    [Fact]
    public void Parses_paragraphs_bullets_checks_and_bold()
    {
        var blocks = NoteDocument.Parse(Note);
        Assert.Equal([NoteBlockKind.Paragraph, NoteBlockKind.Bullet, NoteBlockKind.Check, NoteBlockKind.Check], blocks.Select(b => b.Kind));
        Assert.Equal([("Bring ", false), ("laptop", true), (" and charger", false)], blocks[0].Spans.Select(s => (s.Text, s.Bold)));
        Assert.False(blocks[2].Checked);
        Assert.True(blocks[3].Checked);
        Assert.Equal(3, blocks[3].Line);
    }

    [Fact]
    public void Toggling_a_check_only_changes_that_line()
    {
        var toggled = NoteDocument.ToggleCheck(Note, 2);
        Assert.Contains("- [x] print handout", toggled, StringComparison.Ordinal);
        Assert.Contains("- [x] read chapter 3", toggled, StringComparison.Ordinal);
        Assert.Equal(Note, NoteDocument.ToggleCheck(toggled, 2));
        Assert.Equal(Note, NoteDocument.ToggleCheck(Note, 0)); // not a checkbox
        Assert.Equal(Note, NoteDocument.ToggleCheck(Note, 99));
    }

    [Fact]
    public void Plain_text_and_progress()
    {
        Assert.Equal("Bring laptop and charger\nslides\nprint handout\nread chapter 3", NoteDocument.PlainText(Note));
        Assert.Equal((1, 2), NoteDocument.CheckProgress(Note));
        Assert.False(NoteDocument.HasContent("   \n- [ ] "));
    }

    [Theory]
    [InlineData("a ** b", new[] { "a ** b" })]
    [InlineData("**open", new[] { "**open" })]
    [InlineData("<script>alert(1)</script>", new[] { "<script>alert(1)</script>" })]
    public void Odd_markers_and_markup_stay_literal_text(string input, string[] expected)
    {
        var spans = NoteDocument.ParseInline(input);
        Assert.Equal(expected, spans.Select(s => s.Text));
        Assert.All(spans, s => Assert.False(s.Bold));
    }
}

public class EventSearchTests
{
    private static readonly IReadOnlyList<CalendarEvent> Events = IcsImporter.Import(Read("hr-sample.ics"), new ImportOptions
    {
        SourceId = Guid.NewGuid(),
        Preset = SourcePreset.HogeschoolRotterdam,
        Identity = IdentityStrategy.Composite,
        WindowStart = Ams(2026, 10, 1),
        WindowEnd = Ams(2027, 3, 1),
    }).Events;

    private static IReadOnlyList<SearchHit> Find(string query, EventOverlay? overlayForFirst = null) =>
        EventSearch.Find(Events.Select((e, i) => (e, i == 0 ? overlayForFirst : null)), query, Ams(2026, 11, 4, 12));

    [Fact]
    public void By_title_case_insensitive() => Assert.Equal(4, Find("web app").Count);

    [Fact]
    public void By_room_code_and_course_code()
    {
        Assert.Equal(4, Find("WD.04.002").Count);
        Assert.Equal(4, Find("infwad02").Count);
    }

    [Fact]
    public void By_teacher_with_accents_ignored() => Assert.Equal(5, Find("de vríes").Count); // 4 lectures + the excursion

    [Fact]
    public void All_words_must_match()
    {
        Assert.Equal(2, Find("web lz.04").Count + Find("web H.0.110").Count);
        Assert.Empty(Find("web nonexistent"));
    }

    [Fact]
    public void By_note_with_snippet()
    {
        var first = Events[0];
        var hits = Find("charger", new EventOverlay { Id = first.Id, SourceId = first.SourceId, Note = "Remember the **charger** for the laptop" });
        var hit = Assert.Single(hits, h => h.Field == SearchField.Notes);
        Assert.Contains("charger", hit.NoteSnippet, StringComparison.Ordinal);
    }

    [Fact]
    public void Upcoming_first_then_most_recent_past()
    {
        var hits = Find("web app");
        var now = Ams(2026, 11, 4, 12);
        var upcoming = hits.TakeWhile(h => h.Event.End >= now).ToList();
        Assert.Equal(upcoming.OrderBy(h => h.Event.Start), upcoming);
        Assert.True(upcoming.Count < hits.Count);
        Assert.True(hits[upcoming.Count].Event.Start > hits[^1].Event.Start);
    }

    [Fact]
    public void Empty_query_returns_nothing() => Assert.Empty(Find("   "));
}

public class EventPresentationTests
{
    private static CalendarEvent Evt(LocationInfo location) => new()
    {
        SourceId = Guid.NewGuid(), Key = "k", SeriesKey = "s", Title = "T",
        Start = Ams(2026, 12, 1, 9), End = Ams(2026, 12, 1, 10), Location = location,
    };

    [Fact]
    public void Room_override_parses_hr_codes_for_the_floor()
    {
        var loc = EventPresentation.Location(Evt(LocationInfo.None), new EventOverlay { Id = "k", SourceId = Guid.Empty, RoomOverride = "H.5.314" });
        var room = Assert.Single(loc.Rooms);
        Assert.Equal(("H.5.314", 5), (room.Code, room.Floor!.Value));
    }

    [Fact]
    public void Room_and_floor_override_for_a_free_text_room()
    {
        var loc = EventPresentation.Location(Evt(LocationInfo.FromText("Aula")), new EventOverlay { Id = "k", SourceId = Guid.Empty, RoomOverride = "Aula", FloorOverride = 0 });
        Assert.Equal(("Aula", 0), (loc.Rooms[0].Code, loc.Rooms[0].Floor!.Value));
    }

    [Fact]
    public void Floor_override_alone_corrects_a_single_room()
    {
        var feed = Parsing_HrRoom("H.3.312");
        var loc = EventPresentation.Location(Evt(feed), new EventOverlay { Id = "k", SourceId = Guid.Empty, FloorOverride = 4 });
        Assert.Equal(("H.3.312", 4), (loc.Rooms[0].Code, loc.Rooms[0].Floor!.Value));
    }

    [Fact]
    public void No_overlay_keeps_the_feed_location()
    {
        var feed = Parsing_HrRoom("H.3.312");
        Assert.Same(feed, EventPresentation.Location(Evt(feed), null));
    }

    private static SeriesOverlay Series(bool online) => new() { Id = "s", SourceId = Guid.Empty, SeriesKey = "s", Online = online };

    [Fact]
    public void Online_on_the_series_shows_every_event_online()
    {
        var feed = Parsing_HrRoom("H.3.312");
        var loc = EventPresentation.Location(Evt(feed), null, Series(online: true));
        Assert.Equal(LocationKind.Online, loc.Kind);
        Assert.Empty(loc.Rooms);
    }

    [Fact]
    public void Online_on_the_event_wins_over_the_series_and_keeps_the_room_override_underneath()
    {
        var overlay = new EventOverlay { Id = "k", SourceId = Guid.Empty, RoomOverride = "H.5.314", Online = true };
        Assert.Equal(LocationKind.Online, EventPresentation.Location(Evt(LocationInfo.None), overlay, null).Kind);

        // In person this time, although the series is online: the corrected room is back.
        var inPerson = overlay with { Online = false };
        var loc = EventPresentation.Location(Evt(LocationInfo.None), inPerson, Series(online: true));
        Assert.Equal("H.5.314", Assert.Single(loc.Rooms).Code);
    }

    [Fact]
    public void Nothing_marked_keeps_the_feed_location()
    {
        var feed = Parsing_HrRoom("H.3.312");
        Assert.Same(feed, EventPresentation.Location(Evt(feed), null, Series(online: false)));
        Assert.False(EventPresentation.IsMarkedOnline(null, null));
    }

    [Fact]
    public void Overlays_that_only_say_online_or_a_lead_time_are_kept()
    {
        Assert.False(new EventOverlay { Id = "k", SourceId = Guid.Empty, Online = true }.IsEmpty);
        Assert.False(new EventOverlay { Id = "k", SourceId = Guid.Empty, Online = false }.IsEmpty);
        Assert.False(new EventOverlay { Id = "k", SourceId = Guid.Empty, WakeLeadMinutes = 90 }.IsEmpty);
        Assert.False(Series(online: true).IsEmpty);
        Assert.False((Series(online: false) with { WakeLeadMinutes = 45 }).IsEmpty);
        Assert.True(new EventOverlay { Id = "k", SourceId = Guid.Empty }.IsEmpty);
        Assert.True(Series(online: false).IsEmpty);
    }

    [Fact]
    public void Documents_saved_before_m24_read_without_the_new_fields()
    {
        var overlay = System.Text.Json.JsonSerializer.Deserialize(
            """{"id":"k","sourceId":"00000000-0000-0000-0000-000000000000","note":"x"}""", OnCue.Core.Storage.CoreJson.Default.EventOverlay)!;
        Assert.Null(overlay.Online);
        Assert.Null(overlay.WakeLeadMinutes);

        var series = System.Text.Json.JsonSerializer.Deserialize(
            """{"id":"s","sourceId":"00000000-0000-0000-0000-000000000000","seriesKey":"s","hidden":true}""", OnCue.Core.Storage.CoreJson.Default.SeriesOverlay)!;
        Assert.False(series.Online);
        Assert.Null(series.WakeLeadMinutes);
        Assert.True(series.Hidden);
    }

    private static LocationInfo Parsing_HrRoom(string code) => OnCue.Core.Calendars.Parsing.HrLocationParser.Instance.Parse(code);
}
