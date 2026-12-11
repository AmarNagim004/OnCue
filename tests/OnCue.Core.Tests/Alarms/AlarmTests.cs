using Microsoft.Extensions.Time.Testing;
using OnCue.Core.Abstractions;
using OnCue.Core.Alarms;
using OnCue.Core.Reminders;
using OnCue.Core.Storage;
using static OnCue.Core.Tests.Fixtures;

namespace OnCue.Core.Tests.Alarms;

public class AlarmScheduleTests
{
    private static Alarm A(int h, int m, params DayOfWeek[] days) => new() { Id = Guid.NewGuid(), Time = new TimeOnly(h, m), RepeatDays = days };

    [Fact]
    public void One_off_rings_today_if_still_ahead_else_tomorrow()
    {
        // Tue 1 Dec 2026, 06:00
        Assert.Equal(Ams(2026, 12, 1, 7), AlarmSchedule.NextRing(A(7, 0), Ams(2026, 12, 1, 6), Amsterdam));
        Assert.Equal(Ams(2026, 12, 2, 7), AlarmSchedule.NextRing(A(7, 0), Ams(2026, 12, 1, 8), Amsterdam));
        Assert.Equal(Ams(2026, 12, 2, 7), AlarmSchedule.NextRing(A(7, 0), Ams(2026, 12, 1, 7), Amsterdam)); // exactly now = next day
    }

    [Fact]
    public void Repeating_picks_the_next_matching_day()
    {
        var weekdays = A(7, 30, [.. AlarmSchedule.Weekdays]);
        // Fri 4 Dec 2026 08:00 → Mon 7 Dec
        Assert.Equal(Ams(2026, 12, 7, 7, 30), AlarmSchedule.NextRing(weekdays, Ams(2026, 12, 4, 8), Amsterdam));
        var sunday = A(10, 0, DayOfWeek.Sunday);
        Assert.Equal(Ams(2026, 12, 6, 10), AlarmSchedule.NextRing(sunday, Ams(2026, 12, 1, 8), Amsterdam));
    }

    [Fact]
    public void Off_alarms_never_ring()
    {
        Assert.Null(AlarmSchedule.NextRing(A(7, 0) with { Enabled = false }, Ams(2026, 12, 1, 6), Amsterdam));
    }

    [Fact]
    public void Skip_date_and_not_before_are_respected()
    {
        var daily = A(7, 0, [.. Enum.GetValues<DayOfWeek>()]) with { SkipDate = new DateOnly(2026, 12, 2) };
        Assert.Equal(Ams(2026, 12, 3, 7), AlarmSchedule.NextRing(daily, Ams(2026, 12, 1, 8), Amsterdam));

        var once = A(7, 0) with { NotBefore = Ams(2026, 12, 1, 7, 30) };
        Assert.Equal(Ams(2026, 12, 2, 7), AlarmSchedule.NextRing(once, Ams(2026, 12, 1, 6), Amsterdam));
    }

    [Fact]
    public void Dst_gap_rings_at_the_first_valid_minute()
    {
        // 29 Mar 2026: 02:00 → 03:00 in Amsterdam. A 02:30 alarm rings at 03:00 (CEST).
        var ring = AlarmSchedule.NextRing(A(2, 30), Ams(2026, 3, 28, 23), Amsterdam)!.Value;
        Assert.Equal(new DateTimeOffset(2026, 3, 29, 3, 0, 0, TimeSpan.FromHours(2)), ring);
    }

    [Fact]
    public void Dst_overlap_rings_once_at_the_first_occurrence()
    {
        // 25 Oct 2026: 03:00 → 02:00. A 02:30 alarm rings at 02:30 CEST (00:30 UTC), not again an hour later.
        var ring = AlarmSchedule.NextRing(A(2, 30), Ams(2026, 10, 24, 23), Amsterdam)!.Value;
        Assert.Equal(new DateTimeOffset(2026, 10, 25, 0, 30, 0, TimeSpan.Zero), ring.ToUniversalTime());
        var after = AlarmSchedule.NextRing(A(2, 30), ring + TimeSpan.FromMinutes(1), Amsterdam)!.Value;
        Assert.Equal(26, TimeZoneInfo.ConvertTime(after, Amsterdam).Day);
    }

    [Fact]
    public void Repeat_patterns()
    {
        Assert.Equal(RepeatPattern.Once, AlarmSchedule.Pattern(A(7, 0)));
        Assert.Equal(RepeatPattern.Weekdays, AlarmSchedule.Pattern(A(7, 0, [.. AlarmSchedule.Weekdays])));
        Assert.Equal(RepeatPattern.Weekend, AlarmSchedule.Pattern(A(7, 0, DayOfWeek.Sunday, DayOfWeek.Saturday)));
        Assert.Equal(RepeatPattern.EveryDay, AlarmSchedule.Pattern(A(7, 0, [.. Enum.GetValues<DayOfWeek>()])));
        Assert.Equal(RepeatPattern.Custom, AlarmSchedule.Pattern(A(7, 0, DayOfWeek.Monday)));
    }
}

public class AlarmPlannerTests
{
    private static readonly DateTimeOffset Now = Ams(2026, 12, 1, 6);

    [Fact]
    public void Plans_next_ring_and_snooze_in_time_order()
    {
        var a = new Alarm { Id = Guid.NewGuid(), Time = new(7, 0) };
        var b = new Alarm { Id = Guid.NewGuid(), Time = new(6, 30) };
        var runtime = new AlarmRuntime { SnoozedUntil = new Dictionary<Guid, DateTimeOffset> { [a.Id] = Now + TimeSpan.FromMinutes(5) } };
        var rings = AlarmPlanner.Plan([a, b], runtime, Now, Amsterdam, x => "Alarm", RingStyle.Single);

        Assert.Equal([Now + TimeSpan.FromMinutes(5), Ams(2026, 12, 1, 6, 30), Ams(2026, 12, 1, 7)], rings.Select(r => r.At));
        Assert.True(rings[0].IsSnooze);
        Assert.Equal(ScheduledRing.MakeKey(a.Id, true), rings[0].Key);
        Assert.All(rings, r => Assert.Equal(1, r.ChainLength));
    }

    [Fact]
    public void Chains_shrink_to_fit_the_ios_budget()
    {
        var alarms = Enumerable.Range(0, 8).Select(i => new Alarm { Id = Guid.NewGuid(), Time = new(6 + i, 0) }).ToList();
        var rings = AlarmPlanner.Plan(alarms, new AlarmRuntime(), Now, Amsterdam, _ => "Alarm", RingStyle.NotificationChain);
        Assert.Equal(5, rings[0].ChainLength); // 40 / 8
        Assert.Equal(40, AlarmPlanner.Slots(rings));

        Assert.Equal(AlarmPlanner.MaxChainLength, AlarmPlanner.ChainLength(1));
        Assert.Equal(AlarmPlanner.MinChainLength, AlarmPlanner.ChainLength(30));
    }

    private static readonly MissionSettings Math3 = new() { Kind = MissionKind.Math, Count = 3 };
    private static readonly MissionSettings NoMission = new() { Kind = MissionKind.None };

    [Fact]
    public void System_alarms_give_only_mission_alarms_follow_ups_until_the_next_ring()
    {
        var first = new Alarm { Id = Guid.NewGuid(), Time = new(7, 0), Mission = Math3 };
        var plain = new Alarm { Id = Guid.NewGuid(), Time = new(7, 5), Mission = NoMission };
        var last = new Alarm { Id = Guid.NewGuid(), Time = new(8, 0), Mission = Math3 };
        var rings = AlarmPlanner.Plan([last, plain, first], new AlarmRuntime(), Now, Amsterdam, _ => "Alarm", RingStyle.SystemAlarms);

        // 07:00 + every 20 s up to 07:04:40, then 07:05 takes over; 08:00 gets what is left of the budget (48 − 3 − 14).
        Assert.Equal([15, 1, 32], rings.Select(r => r.ChainLength));
        var chain = rings[0].ChainTimes().ToList();
        Assert.Equal(Ams(2026, 12, 1, 7), chain[0]);
        Assert.Equal(Ams(2026, 12, 1, 7) + TimeSpan.FromSeconds(20), chain[1]);
        Assert.Equal(Ams(2026, 12, 1, 7, 4) + TimeSpan.FromSeconds(40), chain[^1]);
        Assert.All(chain.Zip(chain.Skip(1)), p => Assert.Equal(TimeSpan.FromSeconds(20), p.Second - p.First));
    }

    [Fact]
    public void Follow_ups_come_every_20_seconds_for_5_minutes_then_every_minute_up_to_30()
    {
        var offsets = AlarmPlanner.FollowUpOffsets;
        Assert.Equal(40, offsets.Count);
        Assert.Equal(TimeSpan.FromSeconds(20), offsets[0]);
        Assert.Equal(TimeSpan.FromSeconds(280), offsets[13]);
        Assert.Equal(TimeSpan.FromMinutes(5), offsets[14]);
        Assert.Equal(TimeSpan.FromMinutes(6), offsets[15]);
        Assert.Equal(TimeSpan.FromMinutes(30), offsets[^1]);

        var alarm = new Alarm { Id = Guid.NewGuid(), Time = new(7, 0), Mission = Math3 };
        Assert.Equal(TimeSpan.FromMinutes(31), AlarmPlanner.RingWindow(alarm, RingStyle.SystemAlarms));
        Assert.Equal(TimeSpan.Zero, AlarmPlanner.RingWindow(alarm with { Mission = NoMission }, RingStyle.SystemAlarms));
        Assert.Equal(TimeSpan.Zero, AlarmPlanner.RingWindow(alarm, RingStyle.Single));
    }

    [Fact]
    public void System_alarms_arm_every_ring_before_any_follow_ups()
    {
        // Ten mission alarms an hour apart: all ten ring (the old planner armed four whole chains and stopped), and
        // the nearest gets the rest of the budget as follow-ups.
        var alarms = Enumerable.Range(0, 10).Select(i => new Alarm { Id = Guid.NewGuid(), Time = new(6 + i, 30), Mission = Math3 }).ToList();
        var rings = AlarmPlanner.Plan(alarms, new AlarmRuntime(), Now, Amsterdam, _ => "Alarm", RingStyle.SystemAlarms);
        Assert.Equal(10, rings.Count);
        Assert.Equal(AlarmPlanner.MaxSystemAlarms, rings.Sum(r => r.ChainLength));
        Assert.Equal(AlarmPlanner.MaxSystemAlarms - 9, rings[0].ChainLength);
        Assert.All(rings.Skip(1), r => Assert.Equal(1, r.ChainLength));

        // Several days: the follow-ups go to the nearest ring first, and the next days still ring.
        var days = Enumerable.Range(0, 3).Select(i => new Alarm { Id = Guid.NewGuid(), Time = new(7, 0), Date = new DateOnly(2026, 12, 1 + i), Mission = Math3 }).ToList();
        var spread = AlarmPlanner.Plan(days, new AlarmRuntime(), Now, Amsterdam, _ => "Alarm", RingStyle.SystemAlarms);
        Assert.Equal([AlarmPlanner.FollowUps + 1, 6, 1], spread.Select(r => r.ChainLength)); // 48 − 3 firsts = 45: 40, then 5
    }

    [Fact]
    public void System_alarms_stop_at_the_budget()
    {
        var alarms = Enumerable.Range(0, 60).Select(i => new Alarm { Id = Guid.NewGuid(), Time = new(0, 0), Date = new DateOnly(2026, 12, 2).AddDays(i), Mission = Math3 }).ToList();
        var rings = AlarmPlanner.Plan(alarms, new AlarmRuntime(), Now, Amsterdam, _ => "Alarm", RingStyle.SystemAlarms);
        Assert.Equal(AlarmPlanner.MaxSystemAlarms, rings.Count);
        Assert.All(rings, r => Assert.Equal(1, r.ChainLength));
    }

    [Fact]
    public void The_ring_in_progress_keeps_its_backup_20_seconds_ahead_on_a_10_second_grid()
    {
        var alarm = new Alarm { Id = Guid.NewGuid(), Time = new(7, 0), RepeatDays = [.. Enum.GetValues<DayOfWeek>()], Mission = Math3 };
        var since = Ams(2026, 12, 1, 7);
        var now = since + TimeSpan.FromSeconds(63);
        var rings = AlarmPlanner.PlanWithActive([alarm], new AlarmRuntime(), now, Amsterdam, _ => "Alarm", RingStyle.SystemAlarms, alarm, since);

        var active = Assert.Single(rings, r => r.IsActive);
        Assert.Same(active, rings[0]);
        Assert.Equal(since + TimeSpan.FromSeconds(90), active.At); // 07:01:03 + 20 s → 07:01:23, up to the grid: 07:01:30
        var times = active.ChainTimes().ToList();
        Assert.Equal(since + TimeSpan.FromSeconds(100), times[1]); // then the follow-ups counted from 07:00
        Assert.Equal(AlarmPlanner.FollowUps + 1, times.Count);
        Assert.Equal(0, active.SnoozeMinutes);

        // A re-arm ten seconds later moves the lead only: the follow-ups keep their times (and AlarmKit ids).
        var later = AlarmPlanner.PlanWithActive([alarm], new AlarmRuntime(), now + TimeSpan.FromSeconds(10), Amsterdam, _ => "Alarm", RingStyle.SystemAlarms, alarm, since);
        var moved = later[0].ChainTimes().ToList();
        Assert.Equal(since + TimeSpan.FromSeconds(100), moved[0]);
        Assert.Equal(times.Skip(2).Take(10), moved.Skip(1).Take(10));

        // Tomorrow's ring still has its first alarm.
        Assert.Contains(rings, r => !r.IsActive && r.At == Ams(2026, 12, 2, 7));
    }

    [Fact]
    public void System_alarm_list_has_stable_ids_follow_up_titles_and_snooze_only_without_mission()
    {
        var snooze = new SnoozeSettings { Enabled = true, Minutes = 9 };
        var mission = new Alarm { Id = Guid.NewGuid(), Time = new(7, 0), Mission = Math3, Snooze = snooze };
        var plain = new Alarm { Id = Guid.NewGuid(), Time = new(9, 0), Snooze = snooze, Mission = NoMission };
        var rings = AlarmPlanner.Plan([mission, plain], new AlarmRuntime(), Now, Amsterdam, _ => "Wake up", RingStyle.SystemAlarms);

        var list = AlarmPlanner.SystemAlarms(rings, Now, "{0} · finish your mission");
        Assert.Equal(AlarmPlanner.FollowUps + 2, list.Count);
        Assert.Equal("Wake up", list[0].Title);
        Assert.False(list[0].IsFollowUp);
        Assert.Equal(0, list[0].SnoozeMinutes); // mission: snooze is in the app, the follow-ups would collide
        Assert.All(list.Skip(1).Take(AlarmPlanner.FollowUps), a => Assert.Equal(("Wake up · finish your mission", true, 0), (a.Title, a.IsFollowUp, a.SnoozeMinutes)));
        Assert.Equal(9, list[^1].SnoozeMinutes);
        Assert.Equal("alarm_sunrise.wav", list[^1].Sound);
        Assert.Equal(list.Count, list.Select(a => a.Id).Distinct().Count());

        // Same input → same ids (re-arming leaves them alone); a change of time or look → a new id.
        Assert.Equal(list.Select(a => a.Id), AlarmPlanner.SystemAlarms(rings, Now, "{0} · finish your mission").Select(a => a.Id));
        var moved = AlarmPlanner.Plan([mission with { Time = new(7, 1) }, plain], new AlarmRuntime(), Now, Amsterdam, _ => "Wake up", RingStyle.SystemAlarms);
        Assert.NotEqual(list[0].Id, AlarmPlanner.SystemAlarms(moved, Now, "{0}")[0].Id);

        // Rings in the past are left out: at 07:02, 8 fast and 26 slow follow-ups are left, plus the 09:00 alarm.
        Assert.Equal(35, AlarmPlanner.SystemAlarms(rings, Ams(2026, 12, 1, 7, 2), "{0}").Count);
    }

    [Fact]
    public void Every_system_alarm_opens_OnCue_when_the_build_can()
    {
        var snooze = new SnoozeSettings { Enabled = true, Minutes = 9 };
        var mission = new Alarm { Id = Guid.NewGuid(), Time = new(7, 0), Mission = Math3, Snooze = snooze };
        var plain = new Alarm { Id = Guid.NewGuid(), Time = new(9, 0), Snooze = snooze, Mission = NoMission };
        var rings = AlarmPlanner.Plan([mission, plain], new AlarmRuntime(), Now, Amsterdam, _ => "Wake up", RingStyle.SystemAlarms);

        var without = AlarmPlanner.SystemAlarms(rings, Now, "{0}");
        Assert.All(without, a => Assert.False(a.OpensApp));

        var with = AlarmPlanner.SystemAlarms(rings, Now, "{0}", canOpenApp: true);
        Assert.All(with, a => Assert.True(a.OpensApp)); // as Alarmy: Stop opens OnCue, with or without a mission
        Assert.Equal(9, with.Single(a => a.AlarmId == plain.Id).SnoozeMinutes); // snooze stays the second button

        // An alarm that now opens OnCue is a new system alarm (AlarmKit can't change buttons).
        Assert.All(without.Zip(with), pair => Assert.NotEqual(pair.First.Id, pair.Second.Id));
    }

    [Fact]
    public void Rings_OnCue_rings_itself_keep_a_silent_system_alarm_and_follow_ups_keep_their_sound()
    {
        var at = Now.AddMinutes(10);
        var alarm = new SystemAlarm(Guid.NewGuid(), Guid.NewGuid(), at, "Wake", "classic.caf", 9, IsFollowUp: false, OpensApp: true);
        var followUp = alarm with { Id = Guid.NewGuid(), At = at.AddSeconds(20), IsFollowUp = true, SnoozeMinutes = 0 };
        var other = alarm with { Id = Guid.NewGuid(), AlarmId = Guid.NewGuid() };

        var result = AlarmPlanner.SilenceRungInApp([alarm, followUp, other], (id, when) => id == alarm.AlarmId, "silent.caf");

        Assert.Equal("silent.caf", result[0].Sound);
        Assert.NotEqual(alarm.Id, result[0].Id); // AlarmKit can't change a sound: a new alarm replaces it
        Assert.Equal(AlarmPlanner.SystemAlarmId(alarm.AlarmId, at, "Wake", "silent.caf", 9, true), result[0].Id);
        Assert.Equal((alarm.Title, alarm.SnoozeMinutes, alarm.OpensApp), (result[0].Title, result[0].SnoozeMinutes, result[0].OpensApp));
        Assert.Same(followUp, result[1]);
        Assert.Same(other, result[2]);
    }

    [Fact]
    public void Volume_ramps_and_stays_full_without_gradual()
    {
        Assert.Equal(RingVolume.RampStart, RingVolume.Level(TimeSpan.Zero, true), 3);
        Assert.Equal(0.01, RingVolume.Level(TimeSpan.Zero, true), 4);
        Assert.Equal(1, RingVolume.Level(TimeSpan.FromSeconds(61), true));
        Assert.Equal(0.1, RingVolume.Level(TimeSpan.FromSeconds(30), true), 4); // -20 dB halfway: it sounds about a quarter as loud
        Assert.True(RingVolume.Level(TimeSpan.FromSeconds(10), true) < RingVolume.Level(TimeSpan.FromSeconds(11), true));
        Assert.Equal(1, RingVolume.Level(TimeSpan.Zero, false));
    }

    [Fact]
    public void Notification_ids_stay_below_reminders_and_are_stable()
    {
        var key = ScheduledRing.MakeKey(Guid.NewGuid(), false);
        var ids = Enumerable.Range(0, 16).Select(i => AlarmNotificationIds.For(key, i)).ToList();
        Assert.Equal(16, ids.Distinct().Count());
        Assert.All(ids, id => Assert.True(AlarmNotificationIds.IsAlarm(id)));
        Assert.All(ids, id => Assert.True(id < ReminderPlanner.IdBase));
        Assert.Equal(ids[3], AlarmNotificationIds.For(key, 3));
    }
}

public class MissionTests
{
    [Theory]
    [InlineData(MissionDifficulty.Easy)]
    [InlineData(MissionDifficulty.Medium)]
    [InlineData(MissionDifficulty.Hard)]
    public void Math_problems_evaluate_to_their_answer(MissionDifficulty difficulty)
    {
        var random = new Random(42);
        for (var i = 0; i < 200; i++)
        {
            var p = MathMission.Generate(difficulty, random);
            Assert.Equal(Evaluate(p.Text), p.Answer);
            Assert.True(p.Answer > 0);
        }
    }

    [Fact]
    public void Harder_problems_have_bigger_answers()
    {
        var random = new Random(7);
        double Avg(MissionDifficulty d) => Enumerable.Range(0, 300).Average(_ => MathMission.Generate(d, random).Answer);
        Assert.True(Avg(MissionDifficulty.Easy) < Avg(MissionDifficulty.Medium));
        Assert.True(Avg(MissionDifficulty.Medium) < Avg(MissionDifficulty.Hard));
    }

    [Fact]
    public void A_new_problem_after_a_wrong_answer_is_different()
    {
        var random = new Random(1);
        var first = MathMission.Generate(MissionDifficulty.Easy, random);
        for (var i = 0; i < 50; i++)
        {
            Assert.NotEqual(first.Text, MathMission.Next(MissionDifficulty.Easy, random, first).Text);
        }
    }

    [Fact]
    public void Shake_counts_peaks_once_with_debounce()
    {
        var d = new ShakeDetector();
        var t = TimeSpan.Zero;
        TimeSpan Tick(int ms) => t += TimeSpan.FromMilliseconds(ms);

        // Lying still (1 g) never counts.
        for (var i = 0; i < 50; i++) d.Add(0, 0, 1, Tick(20));
        Assert.Equal(0, d.Count);

        // One long peak counts once.
        for (var i = 0; i < 10; i++) d.Add(2.5, 0, 1, Tick(20));
        Assert.Equal(1, d.Count);

        // Calm, then another peak too soon after: ignored (debounce).
        d.Add(0, 0, 1, Tick(20));
        d.Add(2.5, 0, 1, Tick(20));
        Assert.Equal(1, d.Count);

        // Calm, then a peak after the debounce: counts.
        d.Add(0, 0, 1, Tick(300));
        d.Add(0, 2.6, 1, Tick(20));
        Assert.Equal(2, d.Count);

        // Walking-level jolts (≈1.5 g) don't count.
        for (var i = 0; i < 20; i++) { d.Add(0, 0, 1, Tick(300)); d.Add(1.1, 0, 1, Tick(20)); }
        Assert.Equal(2, d.Count);
    }

    [Fact]
    public void Steps_fall_back_to_math_and_say_why()
    {
        var steps = new MissionSettings { Kind = MissionKind.Steps, Count = 20, Difficulty = MissionDifficulty.Hard };
        Assert.Equal(MissionFallback.None, MissionResolver.Resolve(steps, SensorAvailability.Available, SensorAvailability.Available).Fallback);

        var denied = MissionResolver.Resolve(steps, SensorAvailability.Denied, SensorAvailability.Available);
        Assert.Equal(MissionFallback.StepsPermissionDenied, denied.Fallback);
        Assert.Equal(MissionKind.Math, denied.Settings.Kind);
        Assert.Equal(MissionDifficulty.Hard, denied.Settings.Difficulty);

        Assert.Equal(MissionFallback.StepsSensorMissing, MissionResolver.Resolve(steps, SensorAvailability.Missing, SensorAvailability.Available).Fallback);
        var shake = new MissionSettings { Kind = MissionKind.Shake, Count = 30 };
        Assert.Equal(MissionFallback.ShakeSensorMissing, MissionResolver.Resolve(shake, SensorAvailability.Available, SensorAvailability.Missing).Fallback);
    }

    [Fact]
    public void Counts_are_clamped()
    {
        Assert.Equal(10, new MissionSettings { Kind = MissionKind.Math, Count = 50 }.Normalized().Count);
        Assert.Equal(1, new MissionSettings { Kind = MissionKind.Math, Count = 0 }.Normalized().Count);
        Assert.Equal(0, new MissionSettings { Kind = MissionKind.None, Count = 5 }.Normalized().Count);
    }

    private static int Evaluate(string text)
    {
        // "a + b" or "a × b + c"
        var parts = text.Split(' ');
        return parts.Length == 3 ? int.Parse(parts[0]) + int.Parse(parts[2]) : int.Parse(parts[0]) * int.Parse(parts[2]) + int.Parse(parts[4]);
    }
}

public class AlarmServiceTests
{
    private sealed class FakeAlarmScheduler(bool chains) : IAlarmScheduler
    {
        public IReadOnlyList<ScheduledRing> Armed { get; private set; } = [];
        public RingingSound? Ringing { get; private set; }
        public bool CanRing => true;
        public RingStyle Style { get; set; } = chains ? RingStyle.NotificationChain : RingStyle.Single;

        public Task ArmAsync(IReadOnlyList<ScheduledRing> rings)
        {
            Armed = rings;
            return Task.CompletedTask;
        }

        public Task<AlarmPermissions> GetPermissionsAsync() => Task.FromResult(new AlarmPermissions());
        public Task<bool> FixAsync(AlarmPermission permission) => Task.FromResult(false);

        public Task StartRingingAsync(RingingSound sound)
        {
            Ringing = sound;
            return Task.CompletedTask;
        }

        public Task StopRingingAsync()
        {
            Ringing = null;
            return Task.CompletedTask;
        }

        public void Duck(TimeSpan duration) { }
        public Task PreviewAsync(string? soundKey) => Task.CompletedTask;
    }

    private sealed class NoNotifications : INotificationScheduler
    {
        public int Capacity => 64;
        public Task<NotificationAccess> GetAccessAsync() => Task.FromResult(NotificationAccess.Granted);
        public Task<NotificationAccess> RequestAccessAsync() => GetAccessAsync();
        public Task<bool> OpenSettingsAsync() => Task.FromResult(false);
        public Task<IReadOnlyCollection<int>> GetPendingIdsAsync() => Task.FromResult<IReadOnlyCollection<int>>([]);
        public Task ScheduleAsync(IReadOnlyList<PlannedNotification> items) => Task.CompletedTask;
        public Task CancelAsync(IReadOnlyCollection<int> ids) => Task.CompletedTask;
        public Task ClearDeliveredAsync(IReadOnlyCollection<int> ids) => Task.CompletedTask;
        public Task ShowNowAsync(PlannedNotification item) => Task.CompletedTask;
    }

    private sealed class Harness
    {
        public FakeTimeProvider Clock { get; } = new(Ams(2026, 12, 1, 6));
        public InMemoryKeyValueStore Storage { get; } = new();
        public FakeAlarmScheduler Scheduler { get; }
        public ReminderService Reminders { get; }
        public AlarmService Service { get; }

        public Harness(bool chains = false)
        {
            Clock.SetLocalTimeZone(Amsterdam);
            Scheduler = new FakeAlarmScheduler(chains);
            Reminders = new ReminderService(new CalendarStore(Storage, new InMemorySecureStore()), new NoNotifications(), Storage, Clock);
            Service = new AlarmService(Storage, Scheduler, Reminders, Clock);
        }

        public AlarmService Restart() => new(Storage, Scheduler, Reminders, Clock);
    }

    private static Alarm New(int h, int m, params DayOfWeek[] days) =>
        new() { Id = Guid.NewGuid(), Time = new TimeOnly(h, m), RepeatDays = days, Mission = new MissionSettings { Kind = MissionKind.Math, Count = 3 } };

    [Fact]
    public async Task Saving_arms_the_next_ring_and_survives_a_restart()
    {
        var h = new Harness();
        var alarm = New(7, 0);
        await h.Service.SaveAsync(alarm);

        Assert.Equal(Ams(2026, 12, 1, 7), Assert.Single(h.Scheduler.Armed).At);

        var restarted = h.Restart();
        await restarted.RearmAsync();
        Assert.Equal(alarm.Id, Assert.Single(restarted.Alarms).Id);
        Assert.Equal(Ams(2026, 12, 1, 7), Assert.Single(h.Scheduler.Armed).At);
    }

    [Fact]
    public async Task One_off_turns_itself_off_when_it_rings()
    {
        var h = new Harness();
        var alarm = New(7, 0);
        await h.Service.SaveAsync(alarm);
        h.Clock.SetUtcNow(Ams(2026, 12, 1, 7));
        Guid? asked = null;
        h.Service.RingRequested += id => asked = id;

        await h.Service.OnRingAsync(alarm.Id);

        Assert.Equal(alarm.Id, asked);
        Assert.False(h.Service.Get(alarm.Id)!.Enabled);
        Assert.Equal(alarm.Id, h.Service.Current!.Alarm.Id);
        Assert.Empty(h.Scheduler.Armed);
    }

    [Fact]
    public async Task Repeating_alarm_arms_tomorrow_while_ringing_today()
    {
        var h = new Harness();
        var alarm = New(7, 0, [.. Enum.GetValues<DayOfWeek>()]);
        await h.Service.SaveAsync(alarm);
        h.Clock.SetUtcNow(Ams(2026, 12, 1, 7));
        await h.Service.OnRingAsync(alarm.Id);

        Assert.True(h.Service.Get(alarm.Id)!.Enabled);
        Assert.Equal(Ams(2026, 12, 2, 7), Assert.Single(h.Scheduler.Armed).At);
    }

    [Fact]
    public async Task Snooze_arms_a_ring_and_is_limited()
    {
        var h = new Harness();
        var alarm = New(7, 0) with { Snooze = new SnoozeSettings { Enabled = true, Minutes = 9, MaxCount = 1 } };
        await h.Service.SaveAsync(alarm);
        h.Clock.SetUtcNow(Ams(2026, 12, 1, 7));
        await h.Service.OnRingAsync(alarm.Id);

        Assert.True(await h.Service.SnoozeAsync());
        Assert.Null(h.Service.Current);
        var snooze = Assert.Single(h.Scheduler.Armed);
        Assert.True(snooze.IsSnooze);
        Assert.Equal(Ams(2026, 12, 1, 7, 9), snooze.At);

        // The snoozed ring comes in: no snoozes left.
        h.Clock.SetUtcNow(Ams(2026, 12, 1, 7, 9));
        await h.Service.OnRingAsync(alarm.Id);
        Assert.False(h.Service.Current!.CanSnooze);
        Assert.Equal(0, h.Service.Current.SnoozesLeft);
        Assert.False(await h.Service.SnoozeAsync());

        await h.Service.CompleteAsync();
        Assert.Null(h.Service.Current);
        Assert.Empty(h.Service.Runtime.SnoozeCount);
    }

    [Fact]
    public async Task Completing_resets_the_snooze_count_for_next_time()
    {
        var h = new Harness();
        var alarm = New(7, 0, [.. Enum.GetValues<DayOfWeek>()]);
        await h.Service.SaveAsync(alarm);
        h.Clock.SetUtcNow(Ams(2026, 12, 1, 7));
        await h.Service.OnRingAsync(alarm.Id);
        await h.Service.SnoozeAsync();
        h.Clock.SetUtcNow(Ams(2026, 12, 1, 7, 5));
        await h.Service.OnRingAsync(alarm.Id);
        Assert.Equal(1, h.Service.Current!.SnoozesUsed);
        await h.Service.CompleteAsync();

        h.Clock.SetUtcNow(Ams(2026, 12, 2, 7));
        await h.Service.OnRingAsync(alarm.Id);
        Assert.Equal(0, h.Service.Current!.SnoozesUsed);
    }

    [Fact]
    public async Task Ios_chain_reserves_slots_for_reminders_and_keeps_going_until_the_mission()
    {
        var h = new Harness(chains: true);
        var alarm = New(7, 0, [.. Enum.GetValues<DayOfWeek>()]);
        await h.Service.SaveAsync(alarm);
        Assert.Equal(AlarmPlanner.MaxChainLength, h.Reminders.ReservedForAlarms);

        // 07:03: the chain is going and the app is opened (no ring was reported): it counts as ringing.
        h.Clock.SetUtcNow(Ams(2026, 12, 1, 7, 3));
        Guid? asked = null;
        h.Service.RingRequested += id => asked = id;
        await h.Service.RearmAsync();
        Assert.Equal(alarm.Id, asked);
        Assert.Equal(alarm.Id, h.Service.Current!.Alarm.Id);
        Assert.Contains(h.Scheduler.Armed, r => r.Key.EndsWith(":active", StringComparison.Ordinal) && r.At == Ams(2026, 12, 1, 7));

        // Mission done: the active chain is gone, tomorrow is armed.
        await h.Service.CompleteAsync();
        var left = Assert.Single(h.Scheduler.Armed);
        Assert.Equal(Ams(2026, 12, 2, 7), left.At);
    }

    [Fact]
    public async Task System_alarms_keep_a_mission_ringing_until_it_is_done_but_not_a_plain_alarm()
    {
        var h = new Harness();
        h.Scheduler.Style = RingStyle.SystemAlarms;
        var mission = New(7, 0);
        var plain = New(7, 30) with { Mission = new MissionSettings { Kind = MissionKind.None } };
        await h.Service.SaveAsync(mission);
        await h.Service.SaveAsync(plain);
        Assert.Equal(0, h.Reminders.ReservedForAlarms); // system alarms aren't notifications
        Assert.Equal(AlarmPlanner.FollowUps, h.Scheduler.Armed.Single(r => r.AlarmId == mission.Id).ChainLength); // the 30:00 one is 07:30's

        // 07:03: "Stop" was pressed on the lock screen and the app is opened: the mission is still due.
        h.Clock.SetUtcNow(Ams(2026, 12, 1, 7, 3));
        Guid? asked = null;
        h.Service.RingRequested += id => asked = id;
        await h.Service.RearmAsync();
        Assert.Equal(mission.Id, asked);
        var active = Assert.Single(h.Scheduler.Armed, r => r.IsActive);
        Assert.Equal(Ams(2026, 12, 1, 7, 3) + TimeSpan.FromSeconds(20), active.At); // rings again if the app is left without finishing
        await h.Service.CompleteAsync();
        Assert.DoesNotContain(h.Scheduler.Armed, r => r.AlarmId == mission.Id);

        // 07:31: the plain alarm was answered on the lock screen: no ringing screen, and the one-off is off.
        asked = null;
        h.Clock.SetUtcNow(Ams(2026, 12, 1, 7, 31));
        await h.Service.RearmAsync();
        Assert.Null(asked);
        Assert.Null(h.Service.Current);
        Assert.False(h.Service.Get(plain.Id)!.Enabled);
    }

    [Fact]
    public async Task One_off_that_rang_while_the_app_was_closed_is_turned_off()
    {
        var h = new Harness();
        var alarm = New(7, 0);
        await h.Service.SaveAsync(alarm);
        h.Clock.SetUtcNow(Ams(2026, 12, 1, 9));
        await h.Service.RearmAsync();
        Assert.False(h.Service.Get(alarm.Id)!.Enabled);
        Assert.Empty(h.Scheduler.Armed);
    }

    [Fact]
    public async Task Re_enabling_a_one_off_after_its_time_rings_tomorrow()
    {
        var h = new Harness();
        var alarm = New(7, 0) with { Enabled = false };
        await h.Service.SaveAsync(alarm);
        h.Clock.SetUtcNow(Ams(2026, 12, 1, 8));
        await h.Service.SetEnabledAsync(alarm.Id, true);
        Assert.Equal(Ams(2026, 12, 2, 7), Assert.Single(h.Scheduler.Armed).At);
    }

    [Fact]
    public async Task Skip_next_skips_only_the_next_ring()
    {
        var h = new Harness();
        var alarm = New(7, 0, [.. Enum.GetValues<DayOfWeek>()]);
        await h.Service.SaveAsync(alarm);
        await h.Service.SkipNextAsync(alarm.Id, true);
        Assert.Equal(Ams(2026, 12, 2, 7), Assert.Single(h.Scheduler.Armed).At);
        await h.Service.SkipNextAsync(alarm.Id, false);
        Assert.Equal(Ams(2026, 12, 1, 7), Assert.Single(h.Scheduler.Armed).At);
    }

    [Fact]
    public async Task Test_alarm_rings_without_touching_stored_alarms()
    {
        var h = new Harness();
        var draft = New(7, 0);
        await h.Service.StartTestAsync(draft);
        Assert.True(h.Service.Current!.IsTest);
        Assert.NotNull(h.Scheduler.Ringing);
        Assert.Empty(h.Service.Alarms);

        await h.Service.CompleteAsync();
        Assert.Null(h.Service.Current);
        Assert.Null(h.Scheduler.Ringing);
    }

    [Fact]
    public async Task Deleting_disarms()
    {
        var h = new Harness();
        var alarm = New(7, 0);
        await h.Service.SaveAsync(alarm);
        await h.Service.DeleteAsync(alarm.Id);
        Assert.Empty(h.Scheduler.Armed);
        Assert.Empty(h.Restart().Alarms);
    }
    [Fact]
    public async Task Quick_alarm_rings_after_the_chosen_time_to_the_second()
    {
        var h = new Harness();
        h.Clock.SetUtcNow(Ams(2026, 12, 1, 6) + TimeSpan.FromSeconds(42));
        var quick = await h.Service.AddQuickAsync(TimeSpan.FromMinutes(30));

        Assert.True(quick.Quick);
        Assert.False(quick.Repeats);
        Assert.Equal(MissionKind.None, quick.Mission.Kind);
        Assert.Equal(Ams(2026, 12, 1, 6, 30) + TimeSpan.FromSeconds(42), Assert.Single(h.Scheduler.Armed).At);
    }

    [Fact]
    public async Task Quick_alarm_past_midnight_rings_tomorrow()
    {
        var h = new Harness();
        h.Clock.SetUtcNow(Ams(2026, 12, 1, 23, 50));
        await h.Service.AddQuickAsync(TimeSpan.FromMinutes(20));
        Assert.Equal(Ams(2026, 12, 2, 0, 10), Assert.Single(h.Scheduler.Armed).At);
    }

    [Fact]
    public async Task Quick_alarm_stays_while_ringing_or_snoozed_and_goes_once_done()
    {
        var h = new Harness();
        var quick = await h.Service.AddQuickAsync(TimeSpan.FromMinutes(5));
        h.Clock.SetUtcNow(Ams(2026, 12, 1, 6, 5));
        await h.Service.OnRingAsync(quick.Id);
        Assert.NotNull(h.Service.Get(quick.Id));

        Assert.True(await h.Service.SnoozeAsync());
        Assert.NotNull(h.Service.Get(quick.Id));

        h.Clock.SetUtcNow(Ams(2026, 12, 1, 6, 14));
        await h.Service.OnRingAsync(quick.Id);
        await h.Service.CompleteAsync();

        Assert.Null(h.Service.Get(quick.Id));
        Assert.Empty(h.Scheduler.Armed);
        var restarted = h.Restart();
        await restarted.RearmAsync();
        Assert.Empty(restarted.Alarms);
    }

    [Fact]
    public async Task Turning_a_quick_alarm_off_removes_it_but_a_normal_one_stays()
    {
        var h = new Harness();
        var quick = await h.Service.AddQuickAsync(TimeSpan.FromHours(1));
        var normal = New(7, 0);
        await h.Service.SaveAsync(normal);

        await h.Service.SetEnabledAsync(quick.Id, false);
        await h.Service.SetEnabledAsync(normal.Id, false);

        Assert.Null(h.Service.Get(quick.Id));
        Assert.NotNull(h.Service.Get(normal.Id));
    }

    // ---------------------------------------------------------------- M25 5.0: the stuck ring

    [Theory]
    [InlineData(RingStyle.SystemAlarms)]
    [InlineData(RingStyle.Single)]
    public async Task A_ring_saved_by_a_process_that_died_opens_its_ringing_screen_on_the_next_start(RingStyle style)
    {
        var h = new Harness();
        h.Scheduler.Style = style;
        var alarm = New(7, 0, [.. Enum.GetValues<DayOfWeek>()]);
        await h.Service.SaveAsync(alarm);
        h.Clock.SetUtcNow(Ams(2026, 12, 1, 7));
        await h.Service.OnRingAsync(alarm.Id);

        // OnCue is closed mid-ring; a follow-up rings; OnCue is opened again eight minutes later.
        h.Clock.SetUtcNow(Ams(2026, 12, 1, 7, 8));
        var restarted = h.Restart();
        Guid? asked = null;
        restarted.RingRequested += id => asked = id;
        await restarted.RearmAsync();

        Assert.Equal(alarm.Id, asked);
        Assert.Equal(alarm.Id, restarted.TakePendingRing()); // also when the UI subscribes later (cold start)
        Assert.Equal(alarm.Id, restarted.Current!.Alarm.Id);

        // The screen starts the sound and shows the mission.
        await restarted.EnsureSoundAsync();
        Assert.Equal(alarm.Id, h.Scheduler.Ringing!.AlarmId);

        // Later re-arms of the same process don't pull the screen up again by themselves.
        asked = null;
        await restarted.RearmAsync();
        Assert.Null(asked);
    }

    [Fact]
    public async Task Resume_ring_raises_the_ring_on_return_unless_its_screen_is_showing()
    {
        var h = new Harness();
        h.Scheduler.Style = RingStyle.SystemAlarms;
        var alarm = New(7, 0);
        await h.Service.SaveAsync(alarm);
        h.Clock.SetUtcNow(Ams(2026, 12, 1, 7));
        await h.Service.OnRingAsync(alarm.Id);

        Guid? asked = null;
        h.Service.RingRequested += id => asked = id;
        h.Service.ResumeRing();
        Assert.Equal(alarm.Id, asked);

        asked = null;
        h.Service.ScreenShowing = true;
        h.Service.ResumeRing();
        Assert.Null(asked);

        // Nothing ringing: nothing to resume.
        h.Service.ScreenShowing = false;
        await h.Service.CompleteAsync();
        h.Service.ResumeRing();
        Assert.Null(asked);
    }

    [Fact]
    public async Task The_follow_ups_end_once_the_mission_is_done_also_after_a_restart()
    {
        var h = new Harness();
        h.Scheduler.Style = RingStyle.SystemAlarms;
        var alarm = New(7, 0, [.. Enum.GetValues<DayOfWeek>()]);
        await h.Service.SaveAsync(alarm);
        h.Clock.SetUtcNow(Ams(2026, 12, 1, 7));
        await h.Service.OnRingAsync(alarm.Id);
        Assert.Contains(h.Scheduler.Armed, r => r.IsActive);

        // Every re-arm (open, resume, refresh) pushes the backup on while the mission is open…
        h.Clock.SetUtcNow(Ams(2026, 12, 1, 7, 20));
        var restarted = h.Restart();
        await restarted.RearmAsync();
        Assert.Equal(Ams(2026, 12, 1, 7, 20) + TimeSpan.FromSeconds(20), Assert.Single(h.Scheduler.Armed, r => r.IsActive).At);

        // …and once it's done, they stop: no active ring, and the next start doesn't bring it back.
        await restarted.CompleteAsync();
        Assert.DoesNotContain(h.Scheduler.Armed, r => r.IsActive);
        Assert.Equal(Ams(2026, 12, 2, 7), Assert.Single(h.Scheduler.Armed).At);

        h.Clock.SetUtcNow(Ams(2026, 12, 1, 7, 21));
        var again = h.Restart();
        Guid? asked = null;
        again.RingRequested += id => asked = id;
        await again.RearmAsync();
        Assert.Null(asked);
        Assert.Null(again.Current);
    }

    [Fact]
    public async Task A_ring_nobody_answers_for_hours_ends_quietly()
    {
        var h = new Harness();
        h.Scheduler.Style = RingStyle.SystemAlarms;
        var alarm = New(7, 0);
        await h.Service.SaveAsync(alarm);
        h.Clock.SetUtcNow(Ams(2026, 12, 1, 7));
        await h.Service.OnRingAsync(alarm.Id);

        h.Clock.SetUtcNow(Ams(2026, 12, 1, 7) + RingGuard.GiveUpAfter);
        var restarted = h.Restart();
        Guid? asked = null;
        restarted.RingRequested += id => asked = id;
        await restarted.RearmAsync();
        Assert.Null(asked);
        Assert.Null(restarted.Current);
        Assert.Empty(h.Scheduler.Armed);
    }

    [Fact]
    public async Task A_follow_up_still_alerting_after_the_mission_is_not_taken_for_a_new_ring()
    {
        // The mission is done while the backup lead was already due (the app was asleep): the next re-arm mustn't
        // treat that backup as a ring still going.
        var h = new Harness();
        h.Scheduler.Style = RingStyle.SystemAlarms;
        var alarm = New(7, 0);
        await h.Service.SaveAsync(alarm);
        h.Clock.SetUtcNow(Ams(2026, 12, 1, 7));
        await h.Service.OnRingAsync(alarm.Id);
        h.Clock.SetUtcNow(Ams(2026, 12, 1, 7, 2));
        await h.Service.CompleteAsync();

        Guid? asked = null;
        h.Service.RingRequested += id => asked = id;
        await h.Service.RearmAsync();
        Assert.Null(asked);
        Assert.Null(h.Service.Current);
    }
}

public class RingGuardTests
{
    private static readonly DateTimeOffset Since = Ams(2026, 12, 1, 7);
    private static readonly RingState Mission = new(Guid.NewGuid(), Since, HasMission: true, IsTest: false);

    [Fact]
    public void Slide_to_stop_without_the_mission_brings_the_alert_back_in_3_seconds()
    {
        var now = Since + TimeSpan.FromMinutes(1);
        Assert.Equal(new RingAction(RingActionKind.AlertAgain, now + TimeSpan.FromSeconds(3)), RingGuard.Decide(Mission, RingEvent.AlertStopped, now, RingPlatform.Ios));

        // A plain alarm is stopped by the system Stop, as before.
        Assert.Equal(RingAction.None, RingGuard.Decide(Mission with { HasMission = false }, RingEvent.AlertStopped, now, RingPlatform.Ios));
    }

    [Fact]
    public void Done_snoozed_and_test_rings_need_nothing()
    {
        var now = Since + TimeSpan.FromMinutes(1);
        foreach (var e in Enum.GetValues<RingEvent>())
        {
            Assert.Equal(RingAction.None, RingGuard.Decide(Mission with { Done = true }, e, now, RingPlatform.Ios));
            Assert.Equal(RingAction.None, RingGuard.Decide(Mission with { Snoozed = true }, e, now, RingPlatform.Android));
            Assert.Equal(RingAction.None, RingGuard.Decide(Mission with { IsTest = true }, e, now, RingPlatform.Android));
        }
    }

    [Fact]
    public void Closing_the_app_mid_ring_rings_again()
    {
        var now = Since + TimeSpan.FromMinutes(2);
        Assert.Equal(new RingAction(RingActionKind.AlertAgain, now + RingGuard.AgainAfter), RingGuard.Decide(Mission, RingEvent.Terminating, now, RingPlatform.Ios));
        Assert.Equal(RingActionKind.Resume, RingGuard.Decide(Mission, RingEvent.Terminating, now, RingPlatform.Android).Kind);
        Assert.Equal(RingActionKind.Resume, RingGuard.Decide(Mission, RingEvent.ProcessRestart, now, RingPlatform.Android).Kind);
    }

    [Fact]
    public void Ticks_keep_the_backup_ahead_per_platform()
    {
        var now = Since + TimeSpan.FromMinutes(3);
        Assert.Equal(new RingAction(RingActionKind.KeepBackup, now + TimeSpan.FromSeconds(20)), RingGuard.Decide(Mission, RingEvent.Tick, now, RingPlatform.Ios));
        Assert.Equal(new RingAction(RingActionKind.KeepBackup, now + TimeSpan.FromSeconds(10)), RingGuard.Decide(Mission, RingEvent.Tick, now, RingPlatform.Android));
    }

    [Fact]
    public void After_30_minutes_the_sound_rests_5_minutes_then_rings_again()
    {
        var resting = Since + TimeSpan.FromMinutes(31);
        Assert.Equal(new RingAction(RingActionKind.Rest, Since + TimeSpan.FromMinutes(35)), RingGuard.Decide(Mission, RingEvent.Tick, resting, RingPlatform.Android));
        Assert.Equal(RingActionKind.Rest, RingGuard.Decide(Mission, RingEvent.ProcessRestart, resting, RingPlatform.Android).Kind);
        Assert.Equal(RingActionKind.KeepBackup, RingGuard.Decide(Mission, RingEvent.Tick, Since + TimeSpan.FromMinutes(35), RingPlatform.Android).Kind);
        Assert.True(RingGuard.IsResting(Since, Since + TimeSpan.FromMinutes(66), out var until));
        Assert.Equal(Since + TimeSpan.FromMinutes(70), until);
        Assert.False(RingGuard.IsResting(Since, Since + TimeSpan.FromMinutes(29), out _));
    }

    [Fact]
    public void After_hours_the_ring_gives_up()
    {
        Assert.Equal(RingActionKind.GiveUp, RingGuard.Decide(Mission, RingEvent.Tick, Since + RingGuard.GiveUpAfter, RingPlatform.Android).Kind);
        Assert.Equal(RingActionKind.GiveUp, RingGuard.Decide(Mission, RingEvent.ProcessRestart, Since + TimeSpan.FromHours(5), RingPlatform.Ios).Kind);
    }
}

public class AlarmPermissionsTests
{
    [Fact]
    public void Appear_on_top_is_a_problem_only_when_missing()
    {
        Assert.Empty(new AlarmPermissions().Problems);
        Assert.Equal([AlarmPermission.Battery, AlarmPermission.AppearOnTop],
            new AlarmPermissions { BatteryUnrestricted = false, AppearOnTop = false }.Problems);
    }
}
