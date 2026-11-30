using Microsoft.Extensions.Time.Testing;
using OnCue.Core.Calendars;
using OnCue.Core.Calendars.Import;
using OnCue.Core.Calendars.Manual;
using OnCue.Core.Storage;
using static OnCue.Core.Tests.Fixtures;

namespace OnCue.Core.Tests.Calendars;

public class ManualEventTests
{
    private sealed class Harness
    {
        public FakeTimeProvider Clock { get; } = new(Ams(2027, 3, 1, 8));
        public InMemoryKeyValueStore Storage { get; } = new();
        public CalendarStore Store { get; }
        public ManualEventService Manual { get; }

        public Harness()
        {
            Clock.SetLocalTimeZone(Amsterdam);
            Store = new CalendarStore(Storage, new InMemorySecureStore());
            Manual = new ManualEventService(Store, Clock);
        }

        public IReadOnlyList<CalendarEvent> Events => Store.EventsForSource(Manual.Source!.Id).OrderBy(e => e.Start).ToList();
    }

    private static ManualEvent Standup(RepeatRule? repeat = null) => new()
    {
        Id = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001"),
        Title = "Study group",
        LocalStart = new DateTime(2027, 3, 22, 9, 0, 0),
        LocalEnd = new DateTime(2027, 3, 22, 10, 30, 0),
        TimeZoneId = "Europe/Amsterdam",
        Room = "WD.04.002",
        Place = "Wijnhaven 103",
        Color = "teal",
        ReminderOffsets = [15],
        Repeat = repeat ?? RepeatRule.None,
    };

    [Fact]
    public async Task Single_event_gets_structured_room_colour_and_reminders()
    {
        var h = new Harness();
        await h.Manual.SaveAsync(Standup(), "My events");

        var e = Assert.Single(h.Events);
        Assert.Equal(Ams(2027, 3, 22, 9), e.Start);
        Assert.Equal(TimeSpan.FromMinutes(90), e.End - e.Start);
        var room = Assert.Single(e.Location.Rooms);
        Assert.Equal(("WD.04.002", 4, "Wijnhaven 103"), (room.Code, room.Floor, room.Address));
        Assert.Equal("teal", e.Color);
        Assert.Equal([15], e.ReminderOffsets);
        Assert.Equal(Standup().Id, e.ManualId);
        Assert.Equal(SourceKind.Manual, h.Manual.Source!.Kind);
    }

    [Fact]
    public async Task Weekly_repeat_keeps_local_time_across_the_dst_change()
    {
        var h = new Harness();
        await h.Manual.SaveAsync(Standup(new RepeatRule { Frequency = RepeatFrequency.Weekly, End = RepeatEnd.AfterCount, Count = 3 }), "My events");

        var events = h.Events;
        Assert.Equal(3, events.Count);
        // 22 Mar (CET), 29 Mar and 5 Apr (CEST): always 09:00 local.
        Assert.All(events, e => Assert.Equal(9, TimeZoneInfo.ConvertTime(e.Start, Amsterdam).Hour));
        Assert.Equal(8, events[0].Start.UtcDateTime.Hour);
        Assert.Equal(7, events[1].Start.UtcDateTime.Hour);
    }

    [Fact]
    public async Task Weekly_on_chosen_days_until_a_date()
    {
        var h = new Harness();
        var rule = new RepeatRule
        {
            Frequency = RepeatFrequency.Weekly,
            Days = [DayOfWeek.Monday, DayOfWeek.Wednesday],
            End = RepeatEnd.OnDate,
            Until = new DateOnly(2027, 3, 31),
        };
        await h.Manual.SaveAsync(Standup(rule), "My events");
        Assert.Equal(
            [new DateOnly(2027, 3, 22), new DateOnly(2027, 3, 24), new DateOnly(2027, 3, 29), new DateOnly(2027, 3, 31)],
            h.Events.Select(e => e.LocalStartDate(Amsterdam)));
    }

    [Fact]
    public async Task Deleting_one_occurrence_keeps_the_rest()
    {
        var h = new Harness();
        await h.Manual.SaveAsync(Standup(new RepeatRule { Frequency = RepeatFrequency.Daily, End = RepeatEnd.AfterCount, Count = 3 }), "My events");
        await h.Manual.SkipOccurrenceAsync(Standup().Id, new DateOnly(2027, 3, 23));
        Assert.Equal([new DateOnly(2027, 3, 22), new DateOnly(2027, 3, 24)], h.Events.Select(e => e.LocalStartDate(Amsterdam)));
    }

    [Fact]
    public async Task Editing_the_title_keeps_notes_on_the_event()
    {
        var h = new Harness();
        await h.Manual.SaveAsync(Standup(), "My events");
        var e = Assert.Single(h.Events);
        await h.Store.SaveOverlayAsync(new EventOverlay { Id = e.Id, SourceId = e.SourceId, Note = "Bring snacks" });

        await h.Manual.SaveAsync(Standup() with { Title = "Study group (moved)", LocalStart = new DateTime(2027, 3, 22, 11, 0, 0), LocalEnd = new DateTime(2027, 3, 22, 12, 0, 0) }, "My events");

        var edited = Assert.Single(h.Events);
        Assert.Equal("Study group (moved)", edited.Title);
        Assert.Equal(e.Id, edited.Id); // identity = definition id for single events
        Assert.Equal("Bring snacks", h.Store.GetOverlay(edited.Id)?.Note);
    }

    [Fact]
    public async Task All_day_multi_day_event()
    {
        var h = new Harness();
        await h.Manual.SaveAsync(Standup() with
        {
            IsAllDay = true,
            LocalStart = new DateTime(2027, 4, 1),
            LocalEnd = new DateTime(2027, 4, 3),
        }, "My events");
        var e = Assert.Single(h.Events);
        Assert.True(e.IsAllDay);
        Assert.Equal((new DateOnly(2027, 4, 1), new DateOnly(2027, 4, 4)), (e.StartDate!.Value, e.EndDate!.Value));
    }

    [Fact]
    public async Task Delete_removes_occurrences()
    {
        var h = new Harness();
        await h.Manual.SaveAsync(Standup(), "My events");
        await h.Manual.DeleteAsync(Standup().Id);
        Assert.Empty(h.Events);
    }

    [Fact]
    public async Task Export_round_trips_through_the_importer()
    {
        var h = new Harness();
        await h.Manual.SaveAsync(Standup(new RepeatRule { Frequency = RepeatFrequency.Weekly, End = RepeatEnd.AfterCount, Count = 2 }), "My events");
        var ics = h.Manual.Export("My events");

        Assert.Contains("BEGIN:VTIMEZONE", ics, StringComparison.Ordinal);
        Assert.Contains("RRULE:FREQ=WEEKLY;COUNT=2", ics, StringComparison.Ordinal);
        Assert.Contains("X-WR-CALNAME:My events", ics, StringComparison.Ordinal);
        Assert.Contains("BEGIN:VALARM", ics, StringComparison.Ordinal);
        Assert.Contains("TRIGGER:-PT15M", ics, StringComparison.Ordinal);

        var reimported = IcsImporter.Import(ics, new ImportOptions { SourceId = Guid.NewGuid(), WindowStart = Ams(2027, 1, 1), WindowEnd = Ams(2027, 12, 1) });
        Assert.Equal(2, reimported.Events.Count);
        Assert.All(reimported.Events, e => Assert.Equal("Study group", e.Title));
        Assert.Equal("WD.04.002, Wijnhaven 103", reimported.Events[0].Location.Raw);
    }

    [Theory]
    [InlineData(RepeatFrequency.Daily, 1, null, "FREQ=DAILY")]
    [InlineData(RepeatFrequency.Daily, 2, null, "FREQ=DAILY;INTERVAL=2")]
    [InlineData(RepeatFrequency.Monthly, 1, 5, "FREQ=MONTHLY;COUNT=5")]
    public void Rrule_text(RepeatFrequency frequency, int interval, int? count, string expected)
    {
        var rule = new RepeatRule { Frequency = frequency, Interval = interval, End = count is null ? RepeatEnd.Never : RepeatEnd.AfterCount, Count = count };
        Assert.Equal(expected, rule.ToRRule());
    }

    [Fact]
    public void No_repeat_has_no_rrule() => Assert.Null(RepeatRule.None.ToRRule());
}

public class SeriesOverlayTests
{
    [Fact]
    public async Task Hiding_a_series_hides_every_occurrence_and_survives_regeneration()
    {
        var clock = new FakeTimeProvider(Ams(2027, 3, 1, 8));
        clock.SetLocalTimeZone(Amsterdam);
        var store = new CalendarStore(new InMemoryKeyValueStore(), new InMemorySecureStore());
        var manual = new ManualEventService(store, clock);
        var def = new ManualEvent
        {
            Id = Guid.NewGuid(), Title = "Gym",
            LocalStart = new DateTime(2027, 3, 2, 18, 0, 0), LocalEnd = new DateTime(2027, 3, 2, 19, 0, 0),
            TimeZoneId = "Europe/Amsterdam",
            Repeat = new RepeatRule { Frequency = RepeatFrequency.Daily, End = RepeatEnd.AfterCount, Count = 3 },
        };
        await manual.SaveAsync(def, "My events");
        var first = store.EventsForSource(manual.Source!.Id)[0];
        var window = (Ams(2027, 3, 1), Ams(2027, 3, 10));

        await store.SaveSeriesOverlayAsync(new SeriesOverlay
        {
            Id = SeriesOverlay.MakeId(first.SourceId, first.SeriesKey), SourceId = first.SourceId, SeriesKey = first.SeriesKey,
            Hidden = true, ExcludeFromWakeUp = true,
        });
        await manual.RegenerateAsync();

        Assert.Empty(store.EventsBetween(window.Item1, window.Item2, Amsterdam));
        Assert.Equal(3, store.EventsBetween(window.Item1, window.Item2, Amsterdam, includeHidden: true).Count);
        Assert.True(store.GetSeriesOverlay(first)!.ExcludeFromWakeUp);

        // Clearing both flags removes the record.
        await store.SaveSeriesOverlayAsync(store.GetSeriesOverlay(first)! with { Hidden = false, ExcludeFromWakeUp = false });
        Assert.Null(store.GetSeriesOverlay(first));
        Assert.Equal(3, store.EventsBetween(window.Item1, window.Item2, Amsterdam).Count);
    }
}

public class QuickAddDefaultsTests
{
    [Theory]
    [InlineData(10, 0, 0, 10, 30)]
    [InlineData(10, 29, 0, 10, 30)]
    [InlineData(10, 30, 0, 11, 0)]
    [InlineData(20, 59, 0, 21, 0)]
    [InlineData(21, 0, 1, 9, 0)]
    [InlineData(23, 45, 1, 9, 0)]
    [InlineData(0, 10, 0, 0, 30)]
    public void Next_half_hour_or_tomorrow_morning(int hour, int minute, int dayOffset, int expectedHour, int expectedMinute)
    {
        var (date, start) = QuickAddDefaults.For(new DateTime(2027, 3, 1, hour, minute, 0));
        Assert.Equal(new DateOnly(2027, 3, 1).AddDays(dayOffset), date);
        Assert.Equal(new TimeOnly(expectedHour, expectedMinute), start);
    }
}
