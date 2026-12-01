using Microsoft.Extensions.Time.Testing;
using OnCue.Core.Abstractions;
using OnCue.Core.Calendars;
using OnCue.Core.Calendars.Import;
using OnCue.Core.Calendars.Sync;
using OnCue.Core.Reminders;
using OnCue.Core.Storage;
using static OnCue.Core.Tests.Fixtures;

namespace OnCue.Core.Tests.Reminders;

internal static class R
{
    public static readonly Guid Source = Guid.Parse("11111111-1111-1111-1111-111111111111");

    public static CalendarEvent Timed(string key, DateTimeOffset start, int minutes = 90, string title = "Web App. Development",
        LocationInfo? location = null, EventStatus status = EventStatus.Confirmed, IReadOnlyList<int>? reminders = null) => new()
    {
        SourceId = Source,
        Key = key,
        SeriesKey = key,
        Title = title,
        Start = start,
        End = start + TimeSpan.FromMinutes(minutes),
        Status = status,
        Location = location ?? LocationInfo.None,
        ReminderOffsets = reminders,
    };

    public static CalendarEvent AllDay(string key, DateOnly date, string title = "Open day") => new()
    {
        SourceId = Source,
        Key = key,
        SeriesKey = key,
        Title = title,
        IsAllDay = true,
        StartDate = date,
        EndDate = date.AddDays(1),
        Start = new DateTimeOffset(date.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero),
        End = new DateTimeOffset(date.AddDays(1).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero),
    };

    public static LocationInfo Rooms(params Room[] rooms) => new() { Kind = LocationKind.Rooms, Rooms = rooms };

    public static ReminderCandidate C(CalendarEvent e, params int[] offsets) => new(e, e.Location, offsets);

    public static ReminderPlan Plan(IEnumerable<ReminderCandidate> c, DateTimeOffset now, ReminderPreferences? prefs = null,
        ReminderState? state = null, int capacity = 64, int reserved = 0) =>
        ReminderPlanner.Plan(c, state ?? new ReminderState(), prefs ?? new ReminderPreferences(), new ReminderBudget(capacity, reserved),
            now, Amsterdam, ReminderStrings.English);
}

public class ReminderTextTests
{
    private static readonly ReminderStrings S = ReminderStrings.English;

    [Fact]
    public void Title_counts_down_then_names_the_time()
    {
        var e = R.Timed("a", Ams(2026, 12, 2, 9));
        Assert.Equal("Web App. Development in 15 min", ReminderText.Title(e, Ams(2026, 12, 2, 8, 45), Amsterdam, S));
        Assert.Equal("Web App. Development in 1 h", ReminderText.Title(e, Ams(2026, 12, 2, 8), Amsterdam, S));
        Assert.Equal("Web App. Development in 1 h 30 min", ReminderText.Title(e, Ams(2026, 12, 2, 7, 30), Amsterdam, S));
        Assert.Equal("Web App. Development at 09:00", ReminderText.Title(e, Ams(2026, 12, 2, 6), Amsterdam, S));
        Assert.Equal("Web App. Development tomorrow at 09:00", ReminderText.Title(e, Ams(2026, 12, 1, 9), Amsterdam, S));
        Assert.Equal("Web App. Development now", ReminderText.Title(e, Ams(2026, 12, 2, 9), Amsterdam, S));
        Assert.Equal("Web App. Development started 5 min ago", ReminderText.Title(e, Ams(2026, 12, 2, 9, 5), Amsterdam, S));
    }

    [Fact]
    public void All_day_titles_name_the_day()
    {
        var e = R.AllDay("d", new DateOnly(2026, 12, 4));
        Assert.Equal("Open day today", ReminderText.Title(e, Ams(2026, 12, 4, 9), Amsterdam, S));
        Assert.Equal("Open day tomorrow", ReminderText.Title(e, Ams(2026, 12, 3, 9), Amsterdam, S));
        Assert.Equal("Open day on Friday", ReminderText.Title(e, Ams(2026, 12, 2, 9), Amsterdam, S));
        Assert.Equal("All day", ReminderText.Body(e, e.Location, Amsterdam, S));
    }

    [Fact]
    public void Body_has_room_floor_and_address()
    {
        var single = R.Rooms(new Room { Code = "WD.04.002", Building = "WD", Floor = 4, Number = "002", Address = "Wijnhaven 103" });
        Assert.Equal("WD.04.002 · Floor 4 · Wijnhaven 103", ReminderText.Where(single, S));

        var multi = R.Rooms(new Room { Code = "H.1.114", Floor = 1 }, new Room { Code = "WD.04.002", Floor = 4, Address = "Wijnhaven 103" });
        Assert.Equal("H.1.114 (floor 1) or WD.04.002 (floor 4)", ReminderText.Where(multi, S));

        Assert.Equal("H.0.020 · Ground floor", ReminderText.Where(R.Rooms(new Room { Code = "H.0.020", Floor = 0 }), S));
        Assert.Equal("Online", ReminderText.Where(LocationInfo.Online, S));
        Assert.Equal("Café de Unie", ReminderText.Where(LocationInfo.FromText(" Café de Unie "), S));
    }

    [Fact]
    public void Body_falls_back_to_the_time_without_a_location()
    {
        var e = R.Timed("a", Ams(2026, 12, 2, 9), 90);
        Assert.Equal("09:00 – 10:30", ReminderText.Body(e, LocationInfo.None, Amsterdam, S));
    }

    [Fact]
    public void Real_hr_events_get_room_and_floor_in_the_body()
    {
        var events = IcsImporter.Import(Read("hr-sample.ics"), new ImportOptions
        {
            SourceId = R.Source,
            Preset = SourcePreset.HogeschoolRotterdam,
            Identity = IdentityStrategy.Composite,
            WindowStart = Ams(2026, 1, 1),
            WindowEnd = Ams(2028, 1, 1),
        }).Events;
        var bodies = events.Select(e => ReminderText.Body(e, e.Location, Amsterdam, S)).ToList();
        Assert.Contains("WD.04.002 · Floor 4 · Wijnhaven 103", bodies);
        Assert.Contains(bodies, b => b.Contains(" or ", StringComparison.Ordinal) && b.Contains("(floor", StringComparison.Ordinal));
        Assert.Contains("Online", bodies);
    }
}

public class ReminderPlannerTests
{
    private static readonly DateTimeOffset Now = Ams(2026, 12, 1, 8);

    [Fact]
    public void Schedules_each_offset_before_the_start_and_skips_past_ones()
    {
        var e = R.Timed("a", Ams(2026, 12, 1, 9));
        var plan = R.Plan([R.C(e, 15, 30, 60, 120)], Now);

        // 120 min before (07:00) has passed, and 60 min before is exactly now (not "after now").
        Assert.Equal([Ams(2026, 12, 1, 8, 30), Ams(2026, 12, 1, 8, 45)], plan.Items.Select(i => i.FireAt).Order());
    }

    [Fact]
    public void Exactly_now_is_not_scheduled_but_a_minute_later_is()
    {
        var e = R.Timed("a", Ams(2026, 12, 1, 8, 16));
        var plan = R.Plan([R.C(e, 15, 16)], Now);
        Assert.Single(plan.Items);
        Assert.Equal(Ams(2026, 12, 1, 8, 1), plan.Items[0].FireAt);
    }

    [Fact]
    public void Cancelled_events_and_empty_offsets_get_nothing()
    {
        var cancelled = R.Timed("c", Ams(2026, 12, 1, 10), status: EventStatus.Cancelled);
        var none = R.Timed("n", Ams(2026, 12, 1, 11));
        Assert.Empty(R.Plan([R.C(cancelled, 15), R.C(none)], Now).Items);
    }

    [Fact]
    public void Disabled_reminders_plan_nothing()
    {
        var e = R.Timed("a", Ams(2026, 12, 1, 10));
        Assert.Empty(R.Plan([R.C(e, 15)], Now, new ReminderPreferences { Enabled = false }).Items);
    }

    [Fact]
    public void Content_uses_the_title_and_location()
    {
        var e = R.Timed("a", Ams(2026, 12, 1, 9), location: R.Rooms(new Room { Code = "WD.04.002", Floor = 4, Address = "Wijnhaven 103" }));
        var item = Assert.Single(R.Plan([R.C(e, 15)], Now).Items);
        Assert.Equal("Web App. Development in 15 min", item.Title);
        Assert.Equal("WD.04.002 · Floor 4 · Wijnhaven 103", item.Body);
        Assert.Equal(PlannedNotification.MakeKey(e.Id, 15), item.Key);
        Assert.Equal(e.Id, item.EventId);
    }

    [Fact]
    public void Repeats_follow_until_the_next_reminder_takes_over()
    {
        var e = R.Timed("a", Ams(2026, 12, 1, 10));
        var prefs = new ReminderPreferences { RepeatEveryMinutes = 5, RepeatCount = 5 };
        var plan = R.Plan([R.C(e, 30, 10)], Now, prefs);

        var times = plan.Items.Select(i => TimeOnly.FromDateTime(TimeZoneInfo.ConvertTime(i.FireAt, Amsterdam).DateTime)).ToList();
        // 09:30 + repeats 09:35, 09:40, 09:45 (09:50 is the 10-min reminder), then 09:50 + 5 repeats up to 10:15.
        Assert.Equal(
            ["09:30", "09:35", "09:40", "09:45", "09:50", "09:55", "10:00", "10:05", "10:10", "10:15"],
            times.Select(t => t.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture)));
        Assert.Equal(2, plan.Items.Count(i => i.Kind == ReminderKind.Reminder));
        Assert.Contains(plan.Items, i => i.Title == "Web App. Development now");
        Assert.Contains(plan.Items, i => i.Title == "Web App. Development started 15 min ago");
    }

    [Fact]
    public void Repeats_never_run_past_the_end_of_the_event()
    {
        var e = R.Timed("a", Ams(2026, 12, 1, 9), minutes: 10);
        var plan = R.Plan([R.C(e, 0)], Now, new ReminderPreferences { RepeatEveryMinutes = 5, RepeatCount = 10 });
        Assert.Equal(2, plan.Items.Count); // 09:00 and 09:05; 09:10 is the end
    }

    [Fact]
    public void Got_it_stops_the_reminder_and_its_repeats()
    {
        var e = R.Timed("a", Ams(2026, 12, 1, 10));
        var key = PlannedNotification.MakeKey(e.Id, 30);
        var state = new ReminderState { Acknowledged = new Dictionary<string, DateTimeOffset> { [key] = e.End } };
        var plan = R.Plan([R.C(e, 30, 10)], Now, new ReminderPreferences { RepeatEveryMinutes = 5 }, state);
        Assert.DoesNotContain(plan.Items, i => i.Key == key);
        Assert.Contains(plan.Items, i => i.Key == PlannedNotification.MakeKey(e.Id, 10));
    }

    [Fact]
    public void Snooze_replaces_the_chain_with_one_notification()
    {
        var e = R.Timed("a", Ams(2026, 12, 1, 8, 20));
        var key = PlannedNotification.MakeKey(e.Id, 15);
        var state = new ReminderState
        {
            Acknowledged = new Dictionary<string, DateTimeOffset> { [key] = e.End },
            Snoozed = new Dictionary<string, DateTimeOffset> { [key] = Now + TimeSpan.FromMinutes(5) },
        };
        var plan = R.Plan([R.C(e, 15)], Now, new ReminderPreferences { RepeatEveryMinutes = 2 }, state);
        var item = Assert.Single(plan.Items);
        Assert.Equal(ReminderKind.Snooze, item.Kind);
        Assert.Equal(Now + TimeSpan.FromMinutes(5), item.FireAt);
        Assert.Equal("Web App. Development in 15 min", item.Title);
    }

    [Fact]
    public void Snoozes_for_events_that_are_gone_are_dropped()
    {
        var state = new ReminderState { Snoozed = new Dictionary<string, DateTimeOffset> { ["gone|15"] = Now + TimeSpan.FromMinutes(5) } };
        Assert.Empty(R.Plan([], Now, state: state).Items);
    }

    [Fact]
    public void The_64_limit_keeps_the_soonest_and_reserves_a_nudge()
    {
        // 100 events, one per hour, two reminders each = 200 candidates.
        var events = Enumerable.Range(1, 100).Select(i => R.C(R.Timed($"e{i}", Now + TimeSpan.FromHours(i)), 10, 30)).ToList();
        var plan = R.Plan(events, Now, capacity: 64);

        Assert.True(plan.Truncated);
        Assert.Equal(200, plan.Candidates);
        Assert.Equal(64, plan.Items.Count);
        var nudge = Assert.Single(plan.Items, i => i.Kind == ReminderKind.Nudge);
        Assert.True(nudge.Silent);
        var reminders = plan.Items.Where(i => i.Kind != ReminderKind.Nudge).ToList();
        Assert.Equal(63, reminders.Count);
        Assert.True(reminders.Max(i => i.FireAt) < nudge.FireAt);
        // Rolling window: everything before the cut is scheduled, nothing after it.
        var cut = reminders.Max(i => i.FireAt);
        Assert.Equal(reminders.Count, events.SelectMany(c => c.Offsets.Select(o => c.Event.Start - TimeSpan.FromMinutes(o))).Count(t => t > Now && t <= cut));
    }

    [Fact]
    public void Alarms_are_reserved_before_reminders()
    {
        var events = Enumerable.Range(1, 100).Select(i => R.C(R.Timed($"e{i}", Now + TimeSpan.FromHours(i)), 10)).ToList();
        var plan = R.Plan(events, Now, capacity: 64, reserved: 20);
        Assert.Equal(44, plan.Items.Count);
        Assert.Empty(R.Plan(events, Now, capacity: 64, reserved: 64).Items);
    }

    [Fact]
    public void Snoozes_win_ties_when_the_budget_is_tight()
    {
        var a = R.Timed("a", Ams(2026, 12, 1, 8, 20));
        var b = R.Timed("b", Ams(2026, 12, 1, 8, 15));
        var key = PlannedNotification.MakeKey(a.Id, 15);
        var state = new ReminderState
        {
            Acknowledged = new Dictionary<string, DateTimeOffset> { [key] = a.End },
            Snoozed = new Dictionary<string, DateTimeOffset> { [key] = Ams(2026, 12, 1, 8, 10) },
        };
        // b's 5-min reminder is also at 08:10; with one slot the snooze wins.
        var plan = R.Plan([R.C(a, 15), R.C(b, 5)], Now, state: state, capacity: 1);
        Assert.Equal(ReminderKind.Snooze, Assert.Single(plan.Items).Kind);
    }

    [Fact]
    public void Nothing_beyond_the_horizon()
    {
        var far = R.Timed("far", Now + ReminderPlanner.Horizon + TimeSpan.FromHours(2));
        Assert.Empty(R.Plan([R.C(far, 10)], Now).Items);
    }

    [Fact]
    public void Quiet_hours_silence_reminders_across_midnight()
    {
        var prefs = new ReminderPreferences { QuietHoursEnabled = true, QuietStart = new(22, 0), QuietEnd = new(7, 0) };
        var late = R.Timed("late", Ams(2026, 12, 1, 23));
        var early = R.Timed("early", Ams(2026, 12, 2, 7, 10));
        var day = R.Timed("day", Ams(2026, 12, 2, 12));
        var plan = R.Plan([R.C(late, 15), R.C(early, 15), R.C(day, 15)], Now, prefs);

        Assert.True(plan.Items.Single(i => i.EventId == late.Id).Silent);   // 22:45
        Assert.True(plan.Items.Single(i => i.EventId == early.Id).Silent);  // 06:55
        Assert.False(plan.Items.Single(i => i.EventId == day.Id).Silent);   // 11:45
    }

    [Theory]
    [InlineData(22, 0, 7, 0, 23, 30, true)]
    [InlineData(22, 0, 7, 0, 7, 0, false)]
    [InlineData(22, 0, 7, 0, 21, 59, false)]
    [InlineData(13, 0, 14, 0, 13, 30, true)]
    [InlineData(13, 0, 14, 0, 14, 30, false)]
    public void Quiet_window(int sh, int sm, int eh, int em, int h, int m, bool quiet)
    {
        var prefs = new ReminderPreferences { QuietHoursEnabled = true, QuietStart = new(sh, sm), QuietEnd = new(eh, em) };
        Assert.Equal(quiet, prefs.IsQuiet(new TimeOnly(h, m)));
        Assert.False((prefs with { QuietHoursEnabled = false }).IsQuiet(new TimeOnly(h, m)));
    }

    [Fact]
    public void All_day_reminders_count_back_from_9_am()
    {
        var e = R.AllDay("d", new DateOnly(2026, 12, 3));
        var plan = R.Plan([R.C(e, 0, 1440)], Now);
        Assert.Equal([Ams(2026, 12, 2, 9), Ams(2026, 12, 3, 9)], plan.Items.Select(i => i.FireAt));
        Assert.Equal(["Open day tomorrow", "Open day today"], plan.Items.Select(i => i.Title));
    }

    [Fact]
    public void Reminders_keep_local_time_across_the_dst_change()
    {
        // Clocks go back on 25 Oct 2026 in Amsterdam. A 09:00 Monday class is reminded at 08:45 local both weeks.
        var now = Ams(2026, 10, 20, 12);
        var before = R.Timed("w1", Ams(2026, 10, 21, 9));
        var after = R.Timed("w2", Ams(2026, 10, 28, 9));
        var plan = R.Plan([R.C(before, 15), R.C(after, 15)], now);
        Assert.All(plan.Items, i => Assert.Equal(new TimeOnly(8, 45), TimeOnly.FromDateTime(TimeZoneInfo.ConvertTime(i.FireAt, Amsterdam).DateTime)));
    }

    [Fact]
    public void Ids_are_stable_and_in_the_reminder_range()
    {
        var events = Enumerable.Range(1, 30).Select(i => R.C(R.Timed($"e{i}", Now + TimeSpan.FromHours(i)), 10, 30)).ToList();
        var a = R.Plan(events, Now);
        var b = R.Plan(events.AsEnumerable().Reverse(), Now);
        Assert.Equal(a.Items.Select(i => (i.Key, i.Id)).Order(), b.Items.Select(i => (i.Key, i.Id)).Order());
        Assert.Equal(a.Items.Count, a.Items.Select(i => i.Id).Distinct().Count());
        Assert.All(a.Items, i => Assert.True(i.Id >= ReminderPlanner.IdBase));
    }

    [Fact]
    public void Effective_offsets_overlay_then_event_then_calendar()
    {
        var source = new CalendarSource { Id = R.Source, Name = "HR", Kind = SourceKind.Subscription, DefaultReminders = [15] };
        var e = R.Timed("a", Now);
        var overlay = new EventOverlay { Id = e.Id, SourceId = R.Source };

        Assert.Equal([15], ReminderService.EffectiveOffsets(e, null, source));
        Assert.Equal([5], ReminderService.EffectiveOffsets(e with { ReminderOffsets = [5] }, overlay, source));
        Assert.Equal([30], ReminderService.EffectiveOffsets(e with { ReminderOffsets = [5] }, overlay with { ReminderOffsets = [30] }, source));
        Assert.Empty(ReminderService.EffectiveOffsets(e, overlay with { ReminderOffsets = [] }, source)); // explicitly none
        Assert.Empty(ReminderService.EffectiveOffsets(R.AllDay("d", new DateOnly(2026, 12, 3)), null, source)); // no defaults on all-day
        Assert.Empty(ReminderService.EffectiveOffsets(e, null, source with { DefaultReminders = null }));
    }
}

public class ReminderServiceTests
{
    private sealed class FakeScheduler : INotificationScheduler
    {
        public Dictionary<int, PlannedNotification> Pending { get; } = [];
        public List<int> Cleared { get; } = [];
        public List<PlannedNotification> Shown { get; } = [];
        public int ScheduleCalls { get; private set; }
        public NotificationAccess Access { get; set; } = NotificationAccess.Granted;
        public int Capacity { get; set; } = 64;

        public Task<NotificationAccess> GetAccessAsync() => Task.FromResult(Access);
        public Task<NotificationAccess> RequestAccessAsync() => Task.FromResult(Access = NotificationAccess.Granted);
        public Task<bool> OpenSettingsAsync() => Task.FromResult(false);
        public Task<IReadOnlyCollection<int>> GetPendingIdsAsync() => Task.FromResult<IReadOnlyCollection<int>>(Pending.Keys.ToList());

        public Task ScheduleAsync(IReadOnlyList<PlannedNotification> items)
        {
            ScheduleCalls += items.Count;
            foreach (var i in items) Pending[i.Id] = i;
            return Task.CompletedTask;
        }

        public Task CancelAsync(IReadOnlyCollection<int> ids)
        {
            foreach (var id in ids) Pending.Remove(id);
            return Task.CompletedTask;
        }

        public Task ClearDeliveredAsync(IReadOnlyCollection<int> ids)
        {
            Cleared.AddRange(ids);
            return Task.CompletedTask;
        }

        public Task ShowNowAsync(PlannedNotification item)
        {
            Shown.Add(item);
            return Task.CompletedTask;
        }
    }

    private sealed class Harness
    {
        public FakeTimeProvider Clock { get; } = new(Ams(2026, 12, 1, 8));
        public InMemoryKeyValueStore Storage { get; } = new();
        public FakeScheduler Scheduler { get; } = new();
        public CalendarStore Store { get; }
        public ReminderService Service { get; }

        public Harness()
        {
            Clock.SetLocalTimeZone(Amsterdam);
            Store = new CalendarStore(Storage, new InMemorySecureStore());
            Service = new ReminderService(Store, Scheduler, Storage, Clock);
        }

        public async Task AddAsync(IReadOnlyList<int>? defaults, params CalendarEvent[] events)
        {
            await Store.EnsureLoadedAsync();
            await Store.SaveSourceAsync(new CalendarSource { Id = R.Source, Name = "HR", Kind = SourceKind.Subscription, DefaultReminders = defaults });
            await Store.ApplySyncAsync(new SyncPlan
            {
                UpsertEvents = events,
                DeleteEventIds = [],
                UpsertOverlays = [],
                DeleteOverlayIds = [],
                Changes = new SyncChanges(events.Length, 0, 0, 0),
            });
        }
    }

    [Fact]
    public async Task Schedules_calendar_defaults_and_only_changes_afterwards()
    {
        var h = new Harness();
        await h.AddAsync([15, 60], R.Timed("a", Ams(2026, 12, 1, 10)), R.Timed("b", Ams(2026, 12, 2, 9)));

        await h.Service.RescheduleAsync();
        Assert.Equal(4, h.Scheduler.Pending.Count);
        Assert.Equal(4, h.Scheduler.ScheduleCalls);

        await h.Service.RescheduleAsync();
        Assert.Equal(4, h.Scheduler.ScheduleCalls); // nothing changed, nothing re-sent

        // The user turns one reminder off on event a: only that one goes.
        var a = h.Store.GetEvent(CalendarEvent.MakeId(R.Source, "a"))!;
        await h.Store.SaveOverlayAsync(new EventOverlay { Id = a.Id, SourceId = R.Source, ReminderOffsets = [15] });
        await h.Service.RescheduleAsync();
        Assert.Equal(3, h.Scheduler.Pending.Count);
        Assert.Equal(4, h.Scheduler.ScheduleCalls);
    }

    [Fact]
    public async Task A_lost_pending_list_is_repaired()
    {
        var h = new Harness();
        await h.AddAsync([15], R.Timed("a", Ams(2026, 12, 1, 10)));
        await h.Service.RescheduleAsync();
        h.Scheduler.Pending.Clear(); // e.g. the OS dropped them

        await h.Service.RescheduleAsync();
        Assert.Single(h.Scheduler.Pending);
    }

    [Fact]
    public async Task Time_passing_moves_the_window_and_updates_text()
    {
        var h = new Harness();
        await h.AddAsync([15], R.Timed("a", Ams(2026, 12, 1, 10)), R.Timed("b", Ams(2026, 12, 1, 12)));
        await h.Service.RescheduleAsync();
        h.Clock.SetUtcNow(Ams(2026, 12, 1, 11));
        await h.Service.RescheduleAsync();
        var left = Assert.Single(h.Scheduler.Pending.Values);
        Assert.Equal(Ams(2026, 12, 1, 11, 45), left.FireAt);
    }

    [Fact]
    public async Task Nothing_is_scheduled_without_permission()
    {
        var h = new Harness();
        h.Scheduler.Access = NotificationAccess.NotAsked;
        await h.AddAsync([15], R.Timed("a", Ams(2026, 12, 1, 10)));

        var plan = await h.Service.RescheduleAsync();
        Assert.Single(plan.Items); // still planned, so Settings can show what would come
        Assert.Empty(h.Scheduler.Pending);

        await h.Service.RequestAccessAsync();
        Assert.Single(h.Scheduler.Pending);
    }

    [Fact]
    public async Task Got_it_stops_repeats_and_clears_the_shade()
    {
        var h = new Harness();
        await h.AddAsync([15], R.Timed("a", Ams(2026, 12, 1, 9)));
        await h.Store.SaveSettingsAsync(h.Store.Settings with { Reminders = new ReminderPreferences { RepeatEveryMinutes = 5, RepeatCount = 3 } });
        await h.Service.RescheduleAsync();
        Assert.Equal(4, h.Scheduler.Pending.Count); // 08:45, 08:50, 08:55, 09:00

        h.Clock.SetUtcNow(Ams(2026, 12, 1, 8, 46)); // the first one fired
        var first = h.Scheduler.Pending.Values.MinBy(p => p.FireAt)!;
        await h.Service.HandleAsync(new ReminderResponse(ReminderAction.GotIt, first.Key, first.EventId));

        Assert.Empty(h.Scheduler.Pending);
        Assert.Contains(first.Id, h.Scheduler.Cleared);

        // A later sync doesn't bring the chain back.
        await h.Service.RescheduleAsync();
        Assert.Empty(h.Scheduler.Pending);
    }

    [Fact]
    public async Task Dismissing_does_not_stop_a_repeating_reminder()
    {
        var h = new Harness();
        await h.AddAsync([15], R.Timed("a", Ams(2026, 12, 1, 9)));
        await h.Store.SaveSettingsAsync(h.Store.Settings with { Reminders = new ReminderPreferences { RepeatEveryMinutes = 5, RepeatCount = 3 } });
        await h.Service.RescheduleAsync();
        var first = h.Scheduler.Pending.Values.MinBy(p => p.FireAt)!;
        await h.Service.HandleAsync(new ReminderResponse(ReminderAction.Dismissed, first.Key, first.EventId));
        Assert.Equal(4, h.Scheduler.Pending.Count);
    }

    [Fact]
    public async Task Snooze_fires_again_in_five_minutes_and_survives_a_restart()
    {
        var h = new Harness();
        await h.AddAsync([15], R.Timed("a", Ams(2026, 12, 1, 9)));
        await h.Store.SaveSettingsAsync(h.Store.Settings with { Reminders = new ReminderPreferences { RepeatEveryMinutes = 5, RepeatCount = 3 } });
        await h.Service.RescheduleAsync();

        h.Clock.SetUtcNow(Ams(2026, 12, 1, 8, 45) + TimeSpan.FromSeconds(30));
        var first = h.Scheduler.Pending.Values.MinBy(p => p.FireAt)!;
        await h.Service.HandleAsync(new ReminderResponse(ReminderAction.Snooze, first.Key, first.EventId));

        var snoozed = Assert.Single(h.Scheduler.Pending.Values);
        Assert.Equal(ReminderKind.Snooze, snoozed.Kind);
        Assert.Equal(h.Clock.GetUtcNow() + ReminderService.SnoozeLength, snoozed.FireAt);

        // A new service instance (app restart) reads the persisted snooze.
        var restarted = new ReminderService(new CalendarStore(h.Storage, new InMemorySecureStore()), h.Scheduler, h.Storage, h.Clock);
        await restarted.RescheduleAsync();
        Assert.Equal(ReminderKind.Snooze, Assert.Single(h.Scheduler.Pending.Values).Kind);
    }

    [Fact]
    public async Task Open_asks_the_ui_to_show_the_event()
    {
        var h = new Harness();
        await h.AddAsync([15], R.Timed("a", Ams(2026, 12, 1, 9)));
        await h.Service.RescheduleAsync();
        string? opened = null;
        h.Service.OpenRequested += id => opened = id;

        var first = h.Scheduler.Pending.Values.Single();
        await h.Service.HandleAsync(new ReminderResponse(ReminderAction.Open, first.Key, first.EventId));
        Assert.Equal(first.EventId, opened);
        Assert.Equal(first.EventId, h.Service.TakePendingOpen());
        Assert.Null(h.Service.TakePendingOpen());
    }

    [Fact]
    public async Task Hidden_events_and_disabled_calendars_get_no_reminders()
    {
        var h = new Harness();
        var a = R.Timed("a", Ams(2026, 12, 1, 10));
        await h.AddAsync([15], a, R.Timed("b", Ams(2026, 12, 1, 11)));
        await h.Store.SaveOverlayAsync(new EventOverlay { Id = a.Id, SourceId = R.Source, Hidden = true });
        await h.Service.RescheduleAsync();
        Assert.Single(h.Scheduler.Pending);

        await h.Store.SaveSourceAsync(h.Store.GetSource(R.Source)! with { Enabled = false });
        await h.Service.RescheduleAsync();
        Assert.Empty(h.Scheduler.Pending);
    }

    [Fact]
    public async Task Test_reminder_uses_the_next_event()
    {
        var h = new Harness();
        await h.AddAsync(null, R.Timed("a", Ams(2026, 12, 1, 10), location: LocationInfo.Online));
        await h.Service.SendTestAsync();
        var shown = Assert.Single(h.Scheduler.Shown);
        Assert.Equal("Web App. Development in 15 min", shown.Title);
        Assert.Equal("Online", shown.Body);
        Assert.Equal(ReminderService.TestId, shown.Id);
    }
}
