using OnCue.Core.Calendars;
using OnCue.Core.Calendars.Sync;
using OnCue.Core.Storage;
using static OnCue.Core.Tests.Fixtures;

namespace OnCue.Core.Tests.Calendars;

/// <summary>Range queries go through a start-sorted index; they must return exactly what a full scan would.</summary>
public class EventQueryTests
{
    private static readonly Guid SourceId = Guid.Parse("bbbbbbbb-0000-0000-0000-000000000001");

    private static async Task<(CalendarStore Store, List<CalendarEvent> All)> SeedAsync(int seed)
    {
        var store = new CalendarStore(new InMemoryKeyValueStore(), new InMemorySecureStore());
        await store.EnsureLoadedAsync();
        await store.SaveSourceAsync(new CalendarSource { Id = SourceId, Name = "Test", Kind = SourceKind.File });

        var random = new Random(seed);
        var origin = Ams(2027, 3, 1, 0);
        var all = new List<CalendarEvent>();
        for (var i = 0; i < 400; i++)
        {
            var start = origin.AddMinutes(random.Next(0, 60 * 24 * 60));
            if (i % 10 == 0)
            {
                // All-day, one to three days, floating dates.
                var date = DateOnly.FromDateTime(start.DateTime);
                var days = random.Next(1, 4);
                all.Add(Event(i, start, start.AddDays(days)) with { IsAllDay = true, StartDate = date, EndDate = date.AddDays(days) });
            }
            else
            {
                var minutes = i % 37 == 0 ? 60 * 24 * 21 : random.Next(15, 240); // a few three-week events
                all.Add(Event(i, start, start.AddMinutes(minutes)));
            }
        }

        await store.ApplySyncAsync(new SyncPlan
        {
            UpsertEvents = all,
            DeleteEventIds = [],
            UpsertOverlays = [],
            DeleteOverlayIds = [],
            Changes = new SyncChanges(all.Count, 0, 0, 0),
        });
        return (store, all);
    }

    private static CalendarEvent Event(int i, DateTimeOffset start, DateTimeOffset end) => new()
    {
        SourceId = SourceId,
        Key = $"k{i}",
        SeriesKey = $"s{i}",
        Title = $"Event {i:000}",
        Start = start,
        End = end,
    };

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task Range_queries_match_a_full_scan(int seed)
    {
        var (store, all) = await SeedAsync(seed);
        var day = new DateOnly(2027, 2, 25);
        for (var d = 0; d < 75; d++, day = day.AddDays(1))
        {
            foreach (var length in new[] { 1, 7 })
            {
                var from = CalendarStore.ToInstant(day, Amsterdam);
                var to = CalendarStore.ToInstant(day.AddDays(length), Amsterdam);
                var expected = all.Where(e => e.Overlaps(from, to, Amsterdam)).Select(e => e.Id).Order().ToList();
                var actual = store.EventsBetween(from, to, Amsterdam).Select(e => e.Id).Order().ToList();
                Assert.Equal(expected, actual);
            }
        }
    }

    [Fact]
    public async Task Index_follows_deletions_and_new_events()
    {
        var (store, all) = await SeedAsync(4);
        var removed = all[5];
        var added = Event(999, Ams(2027, 3, 10, 9), Ams(2027, 3, 10, 10));
        await store.ApplySyncAsync(new SyncPlan
        {
            UpsertEvents = [added],
            DeleteEventIds = [removed.Id],
            UpsertOverlays = [],
            DeleteOverlayIds = [],
            Changes = new SyncChanges(1, 1, 0, 0),
        });

        var everything = store.EventsBetween(Ams(2027, 1, 1, 0), Ams(2027, 6, 1, 0), Amsterdam).Select(e => e.Id).ToHashSet();
        Assert.DoesNotContain(removed.Id, everything);
        Assert.Contains(added.Id, everything);
    }
}
