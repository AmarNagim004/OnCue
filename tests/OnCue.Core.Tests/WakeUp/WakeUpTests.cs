using Microsoft.Extensions.Time.Testing;
using OnCue.Core.Abstractions;
using OnCue.Core.Alarms;
using OnCue.Core.Calendars;
using OnCue.Core.Calendars.Sync;
using OnCue.Core.Reminders;
using OnCue.Core.Storage;
using OnCue.Core.Tests.Reminders;
using OnCue.Core.WakeUp;
using static OnCue.Core.Tests.Fixtures;

namespace OnCue.Core.Tests.WakeUp;

internal static class W
{
    public static readonly Guid RuleId = Guid.Parse("22222222-2222-2222-2222-222222222222");

    /// <summary>Every day, 60 min before, 3 alarms 5 min apart, mission on the last one, no earliest-time guard.</summary>
    public static WakeUpRule Rule() => new()
    {
        Id = RuleId,
        Days = [.. Enum.GetValues<DayOfWeek>()],
        LeadMinutes = 60,
        AlarmCount = 3,
        GapMinutes = 5,
        Mission = new MissionSettings { Kind = MissionKind.Math, Count = 3 },
    };

    public static WakeUpSettings Settings(params WakeUpRule[] rules) => new() { Rules = rules.Length == 0 ? [Rule()] : rules, EarliestTime = null };

    public static WakeUpCandidate C(CalendarEvent e, bool excluded = false, bool hr = false, int? lead = null, LocationInfo? location = null) =>
        new(e, location ?? e.Location, excluded, hr, lead);

    public static IReadOnlyList<WakeUpDayPlan> Plan(DateTimeOffset now, WakeUpSettings settings, params WakeUpCandidate[] candidates) =>
        WakeUpPlanner.Plan(candidates, settings, now, Amsterdam);

    public static WakeUpDayPlan Day(IReadOnlyList<WakeUpDayPlan> plans, int y, int m, int d) => plans.Single(p => p.Day == new DateOnly(y, m, d));

    public static IReadOnlyList<string> Local(IEnumerable<DateTimeOffset> times) =>
        times.Select(t => TimeZoneInfo.ConvertTime(t, Amsterdam).ToString("HH:mm")).ToList();

    public static LocationInfo Online => LocationInfo.Online;
}

public class WakeUpPlannerTests
{
    // Tue 1 Dec 2026, 20:00: "tomorrow" is Wed 2 Dec.
    private static readonly DateTimeOffset Now = Ams(2026, 12, 1, 20);

    [Fact]
    public void An_events_own_lead_time_wins_over_the_rule_and_the_online_time()
    {
        var rule = W.Rule() with { OnlineLeadMinutes = 20 };
        var plans = W.Plan(Now, W.Settings(rule), W.C(R.Timed("first", Ams(2026, 12, 2, 9)), lead: 90, location: W.Online));

        var wed = W.Day(plans, 2026, 12, 2);
        Assert.Equal(["07:30", "07:35", "07:40"], W.Local(wed.Times));
        Assert.Equal(90, wed.LeadMinutes);
        Assert.True(wed.LeadIsOwn);
        Assert.True(wed.Online);
    }

    [Fact]
    public void An_online_first_event_uses_the_rules_online_time()
    {
        var rule = W.Rule() with { OnlineLeadMinutes = 20 };
        var plans = W.Plan(Now, W.Settings(rule), W.C(R.Timed("first", Ams(2026, 12, 2, 9)), location: W.Online));

        var wed = W.Day(plans, 2026, 12, 2);
        Assert.Equal(["08:40", "08:45", "08:50"], W.Local(wed.Times));
        Assert.Equal(20, wed.LeadMinutes);
        Assert.False(wed.LeadIsOwn);
    }

    [Fact]
    public void An_own_lead_time_is_clamped_and_the_earliest_time_still_applies()
    {
        var settings = W.Settings() with { EarliestTime = new TimeOnly(6, 0) };
        var plans = W.Plan(Now, settings, W.C(R.Timed("first", Ams(2026, 12, 2, 7)), lead: 10_000));

        var wed = W.Day(plans, 2026, 12, 2);
        Assert.Equal(WakeUpRule.MaxLeadMinutes, wed.LeadMinutes);
        Assert.Equal(["06:00", "06:05", "06:10"], W.Local(wed.Times));
        Assert.True(wed.ShiftedByEarliest);
    }

    [Fact]
    public void A_later_range_can_be_planned_for_the_calendar_marks()
    {
        var plans = WakeUpPlanner.Plan([W.C(R.Timed("later", Ams(2026, 12, 21, 9)))], W.Settings(), Now, Amsterdam,
            new DateOnly(2026, 12, 21), new DateOnly(2026, 12, 27));

        Assert.Equal(new DateOnly(2026, 12, 21), plans.Min(p => p.Day));
        Assert.Equal(new DateOnly(2026, 12, 27), plans.Max(p => p.Day));
        Assert.Equal("later", W.Day(plans, 2026, 12, 21).Anchor!.Key);
    }

    [Fact]
    public void First_event_gets_a_series_before_it()
    {
        var plans = W.Plan(Now, W.Settings(),
            W.C(R.Timed("late", Ams(2026, 12, 2, 13))),
            W.C(R.Timed("first", Ams(2026, 12, 2, 9))));

        var wed = W.Day(plans, 2026, 12, 2);
        Assert.Equal("first", wed.Anchor!.Key);
        Assert.Equal(["08:00", "08:05", "08:10"], W.Local(wed.Times));
        Assert.Equal(WakeUpGap.None, wed.Gap);
        Assert.Equal(WakeUpGap.NoEvents, W.Day(plans, 2026, 12, 3).Gap);
    }

    [Fact]
    public void Covers_today_and_the_next_seven_days_on_the_rule_days()
    {
        var weekdays = W.Rule() with { Days = [.. AlarmSchedule.Weekdays] };
        var plans = W.Plan(Now, W.Settings(weekdays));
        Assert.Equal(new DateOnly(2026, 12, 1), plans.Min(p => p.Day));
        Assert.Equal(new DateOnly(2026, 12, 8), plans.Max(p => p.Day));
        Assert.DoesNotContain(plans, p => p.Day.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday);
    }

    [Fact]
    public void Ignores_all_day_cancelled_excluded_placeholder_and_keyword_events()
    {
        var settings = W.Settings() with { IgnoreKeywords = ["Reservering", "  "] };
        var plans = W.Plan(Now, settings,
            W.C(R.AllDay("allday", new DateOnly(2026, 12, 2))),
            W.C(R.Timed("cancelled", Ams(2026, 12, 2, 8), status: EventStatus.Cancelled)),
            W.C(R.Timed("excluded", Ams(2026, 12, 2, 8, 15)), excluded: true),
            W.C(R.Timed("nvt-hr", Ams(2026, 12, 2, 8, 30)), hr: true),
            W.C(R.Timed("nvt-text", Ams(2026, 12, 2, 8, 40), location: LocationInfo.FromText("n.v.t."))),
            W.C(R.Timed("keyword", Ams(2026, 12, 2, 8, 45), title: "Résérvering lokaal")),
            W.C(R.Timed("real", Ams(2026, 12, 2, 10))));

        Assert.Equal("real", W.Day(plans, 2026, 12, 2).Anchor!.Key);
    }

    [Fact]
    public void Events_without_location_count_outside_hr_calendars()
    {
        var plans = W.Plan(Now, W.Settings(), W.C(R.Timed("dentist", Ams(2026, 12, 2, 9))));
        Assert.Equal("dentist", W.Day(plans, 2026, 12, 2).Anchor!.Key);
    }

    [Fact]
    public void Only_chosen_calendars_count()
    {
        var other = Guid.NewGuid();
        var rule = W.Rule() with { CalendarIds = [other] };
        var plans = W.Plan(Now, W.Settings(rule),
            W.C(R.Timed("hr", Ams(2026, 12, 2, 9))),
            W.C(R.Timed("mine", Ams(2026, 12, 2, 11)) with { SourceId = other }));
        Assert.Equal("mine", W.Day(plans, 2026, 12, 2).Anchor!.Key);
    }

    [Fact]
    public void Online_events_can_have_their_own_lead_time()
    {
        var rule = W.Rule() with { OnlineLeadMinutes = 20, AlarmCount = 2 };
        var plans = W.Plan(Now, W.Settings(rule), W.C(R.Timed("online", Ams(2026, 12, 2, 9), location: W.Online)));
        var wed = W.Day(plans, 2026, 12, 2);
        Assert.True(wed.Online);
        Assert.Equal(["08:40", "08:45"], W.Local(wed.Times));
    }

    [Fact]
    public void Earliest_time_moves_the_series_later_and_drops_alarms_after_the_start()
    {
        var settings = W.Settings() with { EarliestTime = new TimeOnly(5, 30) };
        var plans = W.Plan(Now, settings,
            W.C(R.Timed("early", Ams(2026, 12, 2, 6))),
            W.C(R.Timed("veryearly", Ams(2026, 12, 3, 5, 40))),
            W.C(R.Timed("beforelimit", Ams(2026, 12, 4, 5))));

        var wed = W.Day(plans, 2026, 12, 2);
        Assert.True(wed.ShiftedByEarliest);
        Assert.Equal(["05:30", "05:35", "05:40"], W.Local(wed.Times));

        Assert.Equal(["05:30", "05:35"], W.Local(W.Day(plans, 2026, 12, 3).Times)); // 05:40 is the start itself

        var fri = W.Day(plans, 2026, 12, 4);
        Assert.Equal(WakeUpGap.TooEarly, fri.Gap);
        Assert.Empty(fri.Times);
    }

    [Fact]
    public void Skip_day_and_vacation_turn_days_off()
    {
        var settings = W.Settings() with
        {
            SkipDates = [new DateOnly(2026, 12, 2)],
            Vacation = true,
            VacationUntil = new DateOnly(2026, 12, 5),
        };
        var events = Enumerable.Range(2, 5).Select(d => W.C(R.Timed($"d{d}", Ams(2026, 12, d, 9)))).ToArray();
        var plans = W.Plan(Now, settings, events);

        Assert.Equal(WakeUpGap.Vacation, W.Day(plans, 2026, 12, 2).Gap); // vacation wins over the skip
        Assert.Equal(WakeUpGap.Vacation, W.Day(plans, 2026, 12, 5).Gap);
        Assert.Equal(WakeUpGap.None, W.Day(plans, 2026, 12, 6).Gap);

        var skipOnly = W.Plan(Now, settings with { Vacation = false }, events);
        Assert.Equal(WakeUpGap.Skipped, W.Day(skipOnly, 2026, 12, 2).Gap);
        Assert.Equal(WakeUpGap.None, W.Day(skipOnly, 2026, 12, 3).Gap);
    }

    [Fact]
    public void Ninety_minute_lead_over_the_dst_weekend_keeps_local_times()
    {
        // Clocks go back on Sun 25 Oct 2026 at 03:00. A Monday 09:00 class: alarms at 07:30 local, both weeks.
        var rule = W.Rule() with { LeadMinutes = 90, AlarmCount = 1 };
        var now = Ams(2026, 10, 19, 1);
        var plans = W.Plan(now, W.Settings(rule),
            W.C(R.Timed("before", Ams(2026, 10, 19, 9))),
            W.C(R.Timed("after", Ams(2026, 10, 26, 9))));
        Assert.Equal(["07:30"], W.Local(W.Day(plans, 2026, 10, 19).Times));
        Assert.Equal(["07:30"], W.Local(W.Day(plans, 2026, 10, 26).Times));
    }

    [Fact]
    public void Slot_ids_are_stable_and_distinct()
    {
        var day = new DateOnly(2026, 12, 2);
        Assert.Equal(WakeUpPlanner.SlotId(W.RuleId, day, 0), WakeUpPlanner.SlotId(W.RuleId, day, 0));
        var ids = Enumerable.Range(0, 10).SelectMany(i => new[] { WakeUpPlanner.SlotId(W.RuleId, day, i), WakeUpPlanner.SlotId(W.RuleId, day.AddDays(1), i) });
        Assert.Equal(20, ids.Distinct().Count());
    }
}

public class WakeUpReconcileTests
{
    private static readonly DateTimeOffset Now = Ams(2026, 12, 1, 20);

    private static WakeUpChanges Reconcile(IReadOnlyList<WakeUpDayPlan> plans, IReadOnlyCollection<Alarm> existing, DateTimeOffset? now = null,
        AlarmRuntime? runtime = null, bool notify = false) =>
        WakeUpPlanner.Reconcile(plans, existing, runtime ?? new AlarmRuntime(), now ?? Now, Amsterdam, notify);

    /// <summary>Applies changes like AlarmService would.</summary>
    private static List<Alarm> Apply(IReadOnlyCollection<Alarm> existing, WakeUpChanges changes)
    {
        var map = existing.ToDictionary(a => a.Id);
        foreach (var id in changes.Deletes) map.Remove(id);
        foreach (var a in changes.Upserts) map[a.Id] = a;
        return map.Values.OrderBy(a => a.Date).ThenBy(a => a.Time).ToList();
    }

    private static IReadOnlyList<WakeUpDayPlan> Wednesday(int hour, int minute = 0, string key = "first", string title = "Web App. Development") =>
        W.Plan(Now, W.Settings(), W.C(R.Timed(key, Ams(2026, 12, 2, hour, minute), title: title)));

    [Fact]
    public void Creates_dated_one_off_alarms_with_the_mission_on_the_last()
    {
        var alarms = Apply([], Reconcile(Wednesday(9), []));

        Assert.Equal(3, alarms.Count);
        Assert.All(alarms, a => Assert.Equal(new DateOnly(2026, 12, 2), a.Date));
        Assert.Equal([new TimeOnly(8, 0), new TimeOnly(8, 5), new TimeOnly(8, 10)], alarms.Select(a => a.Time));
        Assert.Equal([MissionKind.None, MissionKind.None, MissionKind.Math], alarms.Select(a => a.Mission.Kind));
        Assert.All(alarms, a => Assert.False(a.Repeats));
        Assert.True(alarms[2].WakeUp!.IsLast);
        Assert.Equal(Ams(2026, 12, 2, 8), AlarmSchedule.NextRing(alarms[0], Now, Amsterdam));
    }

    [Fact]
    public void Regenerating_is_idempotent()
    {
        var plans = Wednesday(9);
        var first = Apply([], Reconcile(plans, []));
        var again = Reconcile(plans, first, Now + TimeSpan.FromMinutes(30));
        Assert.True(again.IsEmpty);
    }

    [Fact]
    public void Moved_first_event_moves_the_same_alarms_and_tells_the_user()
    {
        var alarms = Apply([], Reconcile(Wednesday(9), []));
        var ids = alarms.Select(a => a.Id).ToList();

        var changes = Reconcile(Wednesday(11, title: "Software construction"), alarms, notify: true);
        var moved = Apply(alarms, changes);

        Assert.Equal(ids, moved.Select(a => a.Id)); // updated in place, never duplicated
        Assert.Equal([new TimeOnly(10, 0), new TimeOnly(10, 5), new TimeOnly(10, 10)], moved.Select(a => a.Time));
        var notice = Assert.Single(changes.Notices);
        Assert.False(notice.IsToday);
        Assert.Equal(Ams(2026, 12, 2, 11), notice.NewStart);
        Assert.Equal("Software construction", notice.EventTitle);
        Assert.Equal(["10:00", "10:05", "10:10"], W.Local(notice.AlarmTimes));
    }

    [Fact]
    public void Cancelled_first_event_removes_the_alarms_and_tells_the_user()
    {
        var alarms = Apply([], Reconcile(Wednesday(9), []));
        var cancelled = W.Plan(Now, W.Settings(), W.C(R.Timed("first", Ams(2026, 12, 2, 9), status: EventStatus.Cancelled)));

        var changes = Reconcile(cancelled, alarms, notify: true);

        Assert.Equal(3, changes.Deletes.Count);
        var notice = Assert.Single(changes.Notices);
        Assert.Null(notice.NewStart);
        Assert.Equal("Web App. Development", notice.OldTitle);
    }

    [Fact]
    public void No_notice_without_a_sync_or_when_nothing_moved()
    {
        var alarms = Apply([], Reconcile(Wednesday(9), []));
        Assert.Empty(Reconcile(Wednesday(11), alarms, notify: false).Notices);
        Assert.Empty(Reconcile(Wednesday(9, key: "other"), alarms, notify: true).Notices); // another event, same start
    }

    [Fact]
    public void No_notice_when_the_user_skipped_the_day()
    {
        var alarms = Apply([], Reconcile(Wednesday(9), []));
        var skipped = W.Plan(Now, W.Settings() with { SkipDates = [new DateOnly(2026, 12, 2)] }, W.C(R.Timed("first", Ams(2026, 12, 2, 9))));
        var changes = Reconcile(skipped, alarms, notify: true);
        Assert.Equal(3, changes.Deletes.Count);
        Assert.Empty(changes.Notices);
    }

    [Fact]
    public void User_edits_survive_regeneration_and_a_moved_event()
    {
        var alarms = Apply([], Reconcile(Wednesday(9), []));

        // The user turns the first one off, moves the second 10 minutes earlier and picks another sound for the last.
        alarms[0] = WakeUpPlanner.RecordEdits(alarms[0], alarms[0] with { Enabled = false }, Amsterdam);
        alarms[1] = WakeUpPlanner.RecordEdits(alarms[1], alarms[1] with { Time = new TimeOnly(7, 55) }, Amsterdam);
        alarms[2] = WakeUpPlanner.RecordEdits(alarms[2], alarms[2] with { Sound = "pulse" }, Amsterdam);
        Assert.Equal(-10, alarms[1].WakeUp!.ShiftMinutes);

        Assert.True(Reconcile(Wednesday(9), alarms).IsEmpty);

        var moved = Apply(alarms, Reconcile(Wednesday(11), alarms)).ToDictionary(a => a.WakeUp!.Index);
        Assert.False(moved[0].Enabled);
        Assert.Equal(new TimeOnly(10, 0), moved[0].Time);
        Assert.Equal(new TimeOnly(9, 55), moved[1].Time); // still 10 minutes before its slot
        Assert.Equal("pulse", moved[2].Sound);
        Assert.Equal(new TimeOnly(10, 10), moved[2].Time);
    }

    [Fact]
    public void A_morning_that_started_is_left_alone()
    {
        var alarms = Apply([], Reconcile(Wednesday(9), []));
        var at = Ams(2026, 12, 2, 8, 2); // the first alarm rang

        var changes = Reconcile(Wednesday(11), alarms, at, notify: true);

        Assert.True(changes.IsEmpty);
        Assert.Empty(changes.Notices);
    }

    [Fact]
    public void Only_future_slots_are_made_today()
    {
        var now = Ams(2026, 12, 2, 8, 3);
        var plans = W.Plan(now, W.Settings(), W.C(R.Timed("first", Ams(2026, 12, 2, 9))));
        var alarms = Apply([], Reconcile(plans, [], now));
        Assert.Equal([new TimeOnly(8, 5), new TimeOnly(8, 10)], alarms.Select(a => a.Time));
    }

    [Fact]
    public void Past_days_and_removed_rules_are_cleaned_up()
    {
        var alarms = Apply([], Reconcile(Wednesday(9), []));

        var nextDay = Ams(2026, 12, 3, 7);
        var purged = Reconcile(W.Plan(nextDay, W.Settings()), alarms, nextDay);
        Assert.Equal(3, purged.Deletes.Count);

        var noRules = Reconcile(W.Plan(Now, W.Settings() with { Rules = [] }), alarms);
        Assert.Equal(3, noRules.Deletes.Count);
    }

    [Fact]
    public void Ringing_and_snoozed_alarms_are_never_deleted()
    {
        var alarms = Apply([], Reconcile(Wednesday(9), []));
        var runtime = new AlarmRuntime { Ringing = alarms[0].Id, SnoozedUntil = new Dictionary<Guid, DateTimeOffset> { [alarms[1].Id] = Now } };
        var changes = Reconcile(W.Plan(Now, W.Settings() with { Rules = [] }), alarms, runtime: runtime);
        Assert.DoesNotContain(alarms[0].Id, changes.Deletes);
        Assert.DoesNotContain(alarms[1].Id, changes.Deletes);
    }

    [Fact]
    public void Two_rules_never_ring_at_the_same_minute()
    {
        var other = W.Rule() with { Id = Guid.NewGuid(), AlarmCount = 4 };
        var plans = W.Plan(Now, W.Settings(W.Rule(), other), W.C(R.Timed("first", Ams(2026, 12, 2, 9))));
        var alarms = Apply([], Reconcile(plans, []));
        Assert.Equal(["08:00", "08:05", "08:10", "08:15"], alarms.Select(a => a.Time.ToString("HH:mm")));
        Assert.Equal(other.Id, alarms[3].WakeUp!.RuleId);
    }

    [Fact]
    public void Saving_a_generated_alarm_keeps_it_dated()
    {
        var alarm = Apply([], Reconcile(Wednesday(9), []))[0];
        var edited = WakeUpPlanner.RecordEdits(alarm, alarm with { RepeatDays = [DayOfWeek.Monday], Label = "Up!" }, Amsterdam);
        Assert.Empty(edited.RepeatDays);
        Assert.Equal(alarm.Date, edited.Date);
        Assert.Equal(WakeUpEdits.Label, edited.WakeUp!.Edits);
    }
}

public class WakeUpAlarmPlannerTests
{
    [Fact]
    public void Ios_chains_stop_where_the_next_ring_starts_and_fit_the_budget()
    {
        var now = Ams(2026, 12, 1, 20);
        var alarms = Enumerable.Range(0, 7).SelectMany(d => Enumerable.Range(0, 3).Select(i => new Alarm
        {
            Id = Guid.NewGuid(),
            Date = new DateOnly(2026, 12, 2).AddDays(d),
            Time = new TimeOnly(8, i * 5),
        })).ToList();

        var rings = AlarmPlanner.Plan(alarms, new AlarmRuntime(), now, Amsterdam, _ => "Alarm", RingStyle.NotificationChain);

        Assert.True(AlarmPlanner.Slots(rings) <= AlarmPlanner.MaxChainSlots);
        Assert.Equal(Ams(2026, 12, 2, 8), rings[0].At); // the nearest rings are the ones armed
        Assert.True(rings.Count is > 3 and < 21);
        Assert.All(rings, r => Assert.InRange(r.ChainLength, 1, AlarmPlanner.MaxChainLength));
    }

    [Fact]
    public void Dated_alarm_rings_only_on_its_date()
    {
        var alarm = new Alarm { Id = Guid.NewGuid(), Time = new TimeOnly(8, 0), Date = new DateOnly(2026, 12, 2) };
        Assert.Equal(Ams(2026, 12, 2, 8), AlarmSchedule.NextRing(alarm, Ams(2026, 12, 1, 20), Amsterdam));
        Assert.Null(AlarmSchedule.NextRing(alarm, Ams(2026, 12, 2, 8, 1), Amsterdam));
    }
}

public class WakeUpServiceTests
{
    private sealed class Notifications : INotificationScheduler
    {
        public List<PlannedNotification> Shown { get; } = [];
        public int Capacity => 64;
        public Task<NotificationAccess> GetAccessAsync() => Task.FromResult(NotificationAccess.Granted);
        public Task<NotificationAccess> RequestAccessAsync() => GetAccessAsync();
        public Task<bool> OpenSettingsAsync() => Task.FromResult(false);
        public Task<IReadOnlyCollection<int>> GetPendingIdsAsync() => Task.FromResult<IReadOnlyCollection<int>>([]);
        public Task ScheduleAsync(IReadOnlyList<PlannedNotification> items) => Task.CompletedTask;
        public Task CancelAsync(IReadOnlyCollection<int> ids) => Task.CompletedTask;
        public Task ClearDeliveredAsync(IReadOnlyCollection<int> ids) => Task.CompletedTask;

        public Task ShowNowAsync(PlannedNotification item)
        {
            Shown.Add(item);
            return Task.CompletedTask;
        }
    }

    private sealed class Scheduler(bool chains) : IAlarmScheduler
    {
        public IReadOnlyList<ScheduledRing> Armed { get; private set; } = [];
        public bool CanRing => true;
        public RingStyle Style { get; set; } = chains ? RingStyle.NotificationChain : RingStyle.Single;

        public Task ArmAsync(IReadOnlyList<ScheduledRing> rings)
        {
            Armed = rings;
            return Task.CompletedTask;
        }

        public Task<AlarmPermissions> GetPermissionsAsync() => Task.FromResult(new AlarmPermissions());
        public Task<bool> FixAsync(AlarmPermission permission) => Task.FromResult(false);
        public Task StartRingingAsync(RingingSound sound) => Task.CompletedTask;
        public Task StopRingingAsync() => Task.CompletedTask;
        public void Duck(TimeSpan duration) { }
        public Task PreviewAsync(string? soundKey) => Task.CompletedTask;
    }

    private sealed class Harness
    {
        public FakeTimeProvider Clock { get; } = new(Ams(2026, 12, 1, 20));
        public InMemoryKeyValueStore Storage { get; } = new();
        public Notifications Notices { get; } = new();
        public Scheduler Rings { get; }
        public CalendarStore Store { get; }
        public AlarmService Alarms { get; }
        public WakeUpService Service { get; }

        public Harness(bool chains = false)
        {
            Clock.SetLocalTimeZone(Amsterdam);
            Store = new CalendarStore(Storage, new InMemorySecureStore());
            Rings = new Scheduler(chains);
            var reminders = new ReminderService(Store, Notices, Storage, Clock);
            Alarms = new AlarmService(Storage, Rings, reminders, Clock);
            Service = new WakeUpService(Store, Alarms, Notices, Storage, Clock);
        }

        public async Task SetEventsAsync(params CalendarEvent[] events)
        {
            await Store.EnsureLoadedAsync();
            if (Store.GetSource(R.Source) is null)
            {
                await Store.SaveSourceAsync(new CalendarSource { Id = R.Source, Name = "HR", Kind = SourceKind.Subscription, Preset = SourcePreset.HogeschoolRotterdam });
            }

            var old = Store.EventsForSource(R.Source).Select(e => e.Id).Where(id => events.All(e => e.Id != id)).ToList();
            await Store.ApplySyncAsync(new SyncPlan
            {
                UpsertEvents = events,
                DeleteEventIds = old,
                UpsertOverlays = [],
                DeleteOverlayIds = [],
                Changes = new SyncChanges(events.Length, old.Count, 0, 0),
            });
        }

        public static CalendarEvent Class(string key, DateTimeOffset start, string title = "Web App. Development") =>
            R.Timed(key, start, title: title, location: R.Rooms(new Room { Code = "WD.04.002", Floor = 4 }));
    }

    [Fact]
    public async Task Rules_generate_armed_alarms_and_survive_a_restart()
    {
        var h = new Harness();
        await h.SetEventsAsync(Harness.Class("wed", Ams(2026, 12, 2, 9)), Harness.Class("thu", Ams(2026, 12, 3, 10, 30)));
        await h.Service.SaveRuleAsync(W.Rule());

        Assert.Equal(6, h.Alarms.Alarms.Count(a => a.IsWakeUp));
        Assert.Equal(Ams(2026, 12, 2, 8), h.Rings.Armed[0].At);
        Assert.Equal("Web App. Development at 09:00", h.Rings.Armed[0].Title);
        Assert.Empty(h.Notices.Shown); // the user's own change is not news

        var restarted = new WakeUpService(h.Store, h.Alarms, h.Notices, h.Storage, h.Clock);
        await restarted.RegenerateAsync();
        Assert.Equal(6, h.Alarms.Alarms.Count(a => a.IsWakeUp));
        Assert.Single(restarted.Settings.Rules);
    }

    [Fact]
    public async Task A_sync_that_moves_tomorrows_first_event_sends_a_quiet_notice()
    {
        var h = new Harness();
        await h.SetEventsAsync(Harness.Class("wed", Ams(2026, 12, 2, 9)));
        await h.Service.SaveRuleAsync(W.Rule());

        await h.SetEventsAsync(Harness.Class("wed2", Ams(2026, 12, 2, 11), title: "Software construction"));
        h.Service.OnSynced(new SyncReport(R.Source, SyncOutcome.Success));
        await h.Service.RegenerateAsync();

        var notice = Assert.Single(h.Notices.Shown);
        Assert.Equal(WakeUpService.NoticeTomorrowId, notice.Id);
        Assert.Equal(ReminderKind.Notice, notice.Kind);
        Assert.True(notice.Silent);
        Assert.Equal("Tomorrow now starts at 11:00", notice.Title);
        Assert.Equal("Software construction · alarms moved to 10:00–10:10", notice.Body);
        Assert.Equal(Ams(2026, 12, 2, 10), h.Rings.Armed[0].At);

        // The next regeneration (no sync) says nothing more.
        await h.Service.RegenerateAsync();
        Assert.Single(h.Notices.Shown);
    }

    [Fact]
    public async Task Dont_wake_me_for_this_moves_to_the_next_event()
    {
        var h = new Harness();
        var wed = Harness.Class("wed", Ams(2026, 12, 2, 9));
        await h.SetEventsAsync(wed, Harness.Class("wed-late", Ams(2026, 12, 2, 13)));
        await h.Store.SaveOverlayAsync(new EventOverlay { Id = wed.Id, SourceId = R.Source, ExcludeFromWakeUp = true });
        await h.Service.SaveRuleAsync(W.Rule());
        Assert.Equal(Ams(2026, 12, 2, 12), h.Rings.Armed[0].At);

        await h.Store.SaveOverlayAsync(new EventOverlay { Id = wed.Id, SourceId = R.Source });
        await h.Store.SaveSeriesOverlayAsync(new SeriesOverlay { Id = SeriesOverlay.MakeId(R.Source, "wed"), SourceId = R.Source, SeriesKey = "wed", ExcludeFromWakeUp = true });
        await h.Service.RegenerateAsync();
        Assert.Equal(Ams(2026, 12, 2, 12), h.Rings.Armed[0].At);
    }

    [Fact]
    public async Task Work_schedule_days_wake_you_unless_may_wake_me_is_off()
    {
        var h = new Harness();
        await h.Store.EnsureLoadedAsync();
        var schedules = new OnCue.Core.Calendars.Manual.WorkScheduleService(h.Store, h.Clock);
        var draft = new OnCue.Core.Calendars.Manual.WorkScheduleDraft
        {
            Name = "Albert Heijn",
            Shifts =
            [
                new() { Day = DayOfWeek.Wednesday, Start = new TimeOnly(8, 30), End = new TimeOnly(17, 0) },
                new() { Day = DayOfWeek.Thursday, Start = new TimeOnly(7, 0), End = new TimeOnly(15, 0) },
            ],
            NoWakeDays = [DayOfWeek.Thursday],
        };
        var source = await schedules.SaveAsync(null, draft);
        await h.Service.SaveRuleAsync(W.Rule());

        // Wednesday 2 Dec rings for the shift (no place needed); Thursday is left alone.
        var wake = h.Alarms.Alarms.Where(a => a.IsWakeUp).ToList();
        Assert.Equal(3, wake.Count);
        Assert.All(wake, a => Assert.Equal(new DateOnly(2026, 12, 2), a.WakeUp!.Day));
        Assert.Equal(Ams(2026, 12, 2, 7, 30), h.Rings.Armed[0].At);
        Assert.Equal("Albert Heijn at 08:30", h.Rings.Armed[0].Title);

        await schedules.SaveAsync(source.Id, draft with { NoWakeDays = [] });
        await h.Service.RegenerateAsync();
        Assert.Equal(6, h.Alarms.Alarms.Count(a => a.IsWakeUp));
    }

    [Fact]
    public async Task Hidden_events_and_hr_placeholders_dont_count()
    {
        var h = new Harness();
        var hidden = Harness.Class("hidden", Ams(2026, 12, 2, 8));
        await h.SetEventsAsync(hidden, R.Timed("nvt", Ams(2026, 12, 2, 8, 30), title: "Keuzevakken"), Harness.Class("real", Ams(2026, 12, 2, 10)));
        await h.Store.SaveOverlayAsync(new EventOverlay { Id = hidden.Id, SourceId = R.Source, Hidden = true });
        await h.Service.SaveRuleAsync(W.Rule());

        Assert.Equal("real", h.Service.DayPlan(new DateOnly(2026, 12, 2))!.Anchor!.Key);
    }

    [Fact]
    public async Task Finishing_the_mission_silences_the_rest_of_the_series()
    {
        var h = new Harness();
        await h.SetEventsAsync(Harness.Class("wed", Ams(2026, 12, 2, 9)));
        await h.Service.SaveRuleAsync(W.Rule() with { MissionOnLastOnly = false });
        var series = h.Service.AlarmsFor(new DateOnly(2026, 12, 2));

        h.Clock.SetUtcNow(Ams(2026, 12, 2, 8));
        await h.Alarms.OnRingAsync(series[0].Id);
        await h.Alarms.CompleteAsync();

        Assert.All(h.Service.AlarmsFor(new DateOnly(2026, 12, 2)), a => Assert.False(a.Enabled));
        await h.Service.RegenerateAsync();
        Assert.All(h.Service.AlarmsFor(new DateOnly(2026, 12, 2)), a => Assert.False(a.Enabled));
        Assert.DoesNotContain(h.Rings.Armed, r => r.At < Ams(2026, 12, 3));
    }

    [Fact]
    public async Task Stopping_an_alarm_without_a_mission_keeps_the_series_going()
    {
        var h = new Harness();
        await h.SetEventsAsync(Harness.Class("wed", Ams(2026, 12, 2, 9)));
        await h.Service.SaveRuleAsync(W.Rule()); // mission only on the last
        var series = h.Service.AlarmsFor(new DateOnly(2026, 12, 2));

        h.Clock.SetUtcNow(Ams(2026, 12, 2, 8));
        await h.Alarms.OnRingAsync(series[0].Id);
        await h.Alarms.CompleteAsync();

        Assert.Equal(Ams(2026, 12, 2, 8, 5), h.Rings.Armed[0].At);
    }

    [Fact]
    public async Task Edits_in_the_editor_are_kept_and_can_be_reset()
    {
        var h = new Harness();
        await h.SetEventsAsync(Harness.Class("wed", Ams(2026, 12, 2, 9)));
        await h.Service.SaveRuleAsync(W.Rule());
        var first = h.Service.AlarmsFor(new DateOnly(2026, 12, 2))[0];

        await h.Alarms.SaveAsync(first with { Time = new TimeOnly(7, 45), Sound = "bright" });
        await h.Service.RegenerateAsync();
        var edited = h.Alarms.Get(first.Id)!;
        Assert.Equal(new TimeOnly(7, 45), edited.Time);
        Assert.Equal("bright", edited.Sound);
        Assert.Equal(WakeUpEdits.Time | WakeUpEdits.Sound, edited.WakeUp!.Edits);

        await h.Service.ResetAlarmAsync(first.Id);
        var reset = h.Alarms.Get(first.Id)!;
        Assert.Equal(new TimeOnly(8, 0), reset.Time);
        Assert.Equal(AlarmSounds.Default, reset.Sound);
    }

    [Fact]
    public async Task Skip_tomorrow_and_deleting_the_rule_remove_alarms()
    {
        var h = new Harness();
        await h.SetEventsAsync(Harness.Class("wed", Ams(2026, 12, 2, 9)), Harness.Class("thu", Ams(2026, 12, 3, 9)));
        await h.Service.SaveRuleAsync(W.Rule());

        await h.Service.SetSkipAsync(new DateOnly(2026, 12, 2), true);
        Assert.Empty(h.Service.AlarmsFor(new DateOnly(2026, 12, 2)));
        Assert.Equal(3, h.Service.AlarmsFor(new DateOnly(2026, 12, 3)).Count);
        Assert.True(h.Service.IsSkipped(new DateOnly(2026, 12, 2)));

        await h.Service.DeleteRuleAsync(W.RuleId);
        Assert.DoesNotContain(h.Alarms.Alarms, a => a.IsWakeUp);
        Assert.Empty(h.Rings.Armed);
    }

    [Fact]
    public async Task Ios_app_opened_mid_series_rings_the_latest_alarm()
    {
        var h = new Harness(chains: true);
        await h.SetEventsAsync(Harness.Class("wed", Ams(2026, 12, 2, 9)));
        await h.Service.SaveRuleAsync(W.Rule());
        var series = h.Service.AlarmsFor(new DateOnly(2026, 12, 2));

        // Nobody answered the chains; the app is opened at 08:12.
        h.Clock.SetUtcNow(Ams(2026, 12, 2, 8, 12));
        await h.Alarms.RearmAsync();

        Assert.Equal(series[2].Id, h.Alarms.Current!.Alarm.Id);
        Assert.Equal(MissionKind.Math, h.Alarms.Current.Alarm.Mission.Kind);
    }

    // ---------------------------------------------------------------- M24: online, own lead times, marks, next alarm

    [Fact]
    public async Task Marking_the_first_event_online_moves_its_alarms_to_the_online_time()
    {
        var h = new Harness();
        var wed = Harness.Class("wed", Ams(2026, 12, 2, 9));
        await h.SetEventsAsync(wed);
        await h.Service.SaveRuleAsync(W.Rule() with { OnlineLeadMinutes = 20 });
        Assert.Equal(Ams(2026, 12, 2, 8), h.Rings.Armed[0].At);

        await h.Store.SaveOverlayAsync(new EventOverlay { Id = wed.Id, SourceId = wed.SourceId, Online = true });
        await h.Service.RegenerateAsync();

        Assert.Equal(Ams(2026, 12, 2, 8, 40), h.Rings.Armed[0].At);
        Assert.Equal(LocationKind.Online, h.Store.LocationFor(wed).Kind);
    }

    [Fact]
    public async Task A_series_lead_time_applies_and_an_events_own_one_wins()
    {
        var h = new Harness();
        var wed = Harness.Class("wed", Ams(2026, 12, 2, 9));
        await h.SetEventsAsync(wed);
        await h.Service.SaveRuleAsync(W.Rule());

        await h.Store.SaveSeriesOverlayAsync(new SeriesOverlay
        {
            Id = SeriesOverlay.MakeId(wed.SourceId, wed.SeriesKey), SourceId = wed.SourceId, SeriesKey = wed.SeriesKey, WakeLeadMinutes = 90,
        });
        await h.Service.RegenerateAsync();
        Assert.Equal(Ams(2026, 12, 2, 7, 30), h.Rings.Armed[0].At);

        await h.Store.SaveOverlayAsync(new EventOverlay { Id = wed.Id, SourceId = wed.SourceId, WakeLeadMinutes = 30 });
        await h.Service.RegenerateAsync();
        Assert.Equal(Ams(2026, 12, 2, 8, 30), h.Rings.Armed[0].At);
        Assert.True(h.Service.MarkFor(wed)!.Plan.LeadIsOwn);
    }

    [Fact]
    public async Task Marks_show_which_events_wake_you_also_when_skipped_and_further_out()
    {
        var h = new Harness();
        var wed = Harness.Class("wed", Ams(2026, 12, 2, 9));
        var wedLater = Harness.Class("wed-later", Ams(2026, 12, 2, 13));
        var far = Harness.Class("far", Ams(2026, 12, 21, 10));
        await h.SetEventsAsync(wed, wedLater, far);
        await h.Service.SaveRuleAsync(W.Rule());

        var mark = h.Service.MarkFor(wed)!;
        Assert.True(mark.Armed);
        Assert.False(mark.Off);
        Assert.Equal(3, mark.Alarms.Count);
        Assert.Equal(Ams(2026, 12, 2, 8), mark.First);
        Assert.Null(h.Service.MarkFor(wedLater)); // not the first of its day

        var farMark = h.Service.MarkFor(far)!; // beyond the week ahead: planned, not armed
        Assert.False(farMark.Armed);
        Assert.Equal(Ams(2026, 12, 21, 9), farMark.First);

        await h.Service.SetSkipAsync(new DateOnly(2026, 12, 2), true);
        var skipped = h.Service.MarkFor(wed)!;
        Assert.True(skipped.Off);
        Assert.Equal("wed", skipped.Plan.Anchor!.Key);

        await h.Service.DeleteRuleAsync(W.RuleId);
        Assert.Null(h.Service.MarkFor(wed));
    }

    [Fact]
    public async Task Next_alarm_is_the_earliest_of_your_own_and_the_wake_up_alarms()
    {
        var h = new Harness();
        await h.SetEventsAsync(Harness.Class("wed", Ams(2026, 12, 2, 9)));
        await h.Service.SaveRuleAsync(W.Rule());

        var next = h.Alarms.Next()!;
        Assert.True(next.Alarm.IsWakeUp);
        Assert.Equal(Ams(2026, 12, 2, 8), next.At);

        var tonight = new Alarm { Id = Guid.NewGuid(), Time = new TimeOnly(22, 0), Label = "Tonight" };
        await h.Alarms.SaveAsync(tonight);
        Assert.Equal(tonight.Id, h.Alarms.Next()!.Alarm.Id);
        Assert.Equal(Ams(2026, 12, 2, 8), h.Alarms.Next(a => a.IsWakeUp)!.At);

        await h.Alarms.SetEnabledAsync(tonight.Id, false);
        Assert.True(h.Alarms.Next()!.Alarm.IsWakeUp);

        await h.Service.SetSkipAsync(new DateOnly(2026, 12, 2), true);
        Assert.Null(h.Alarms.Next());
    }
}
