using System.Text.Json;
using Microsoft.Extensions.Time.Testing;
using OnCue.Core.Abstractions;
using OnCue.Core.Alarms;
using OnCue.Core.Calendars;
using OnCue.Core.Reminders;
using OnCue.Core.Storage;
using OnCue.Core.Tests.Reminders;
using OnCue.Core.Tests.WakeUp;
using OnCue.Core.WakeUp;
using static OnCue.Core.Tests.Fixtures;

namespace OnCue.Core.Tests.Alarms;

/// <summary>The wake-up check (M28): asked a few minutes after a stop; unanswered, the alarm rings again.</summary>
public class WakeCheckTests
{
    private sealed class Scheduler(RingStyle style) : IAlarmScheduler
    {
        public IReadOnlyList<ScheduledRing> Armed { get; private set; } = [];
        public IReadOnlyList<WakeCheckPrompt> Prompts { get; private set; } = [];
        public bool CanRing => true;
        public RingStyle Style => style;

        public Task ArmAsync(IReadOnlyList<ScheduledRing> rings)
        {
            Armed = rings;
            return Task.CompletedTask;
        }

        public Task ArmChecksAsync(IReadOnlyList<WakeCheckPrompt> prompts)
        {
            Prompts = prompts;
            return Task.CompletedTask;
        }

        public Task<AlarmPermissions> GetPermissionsAsync() => Task.FromResult(new AlarmPermissions());
        public Task<bool> FixAsync(AlarmPermission permission) => Task.FromResult(false);
        public Task StartRingingAsync(RingingSound sound) => Task.CompletedTask;
        public Task StopRingingAsync() => Task.CompletedTask;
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
        public Scheduler Scheduler { get; }
        public ReminderService Reminders { get; }
        public AlarmService Service { get; }

        public Harness(RingStyle style = RingStyle.Single)
        {
            Clock.SetLocalTimeZone(Amsterdam);
            Scheduler = new Scheduler(style);
            Reminders = new ReminderService(new CalendarStore(Storage, new InMemorySecureStore()), new NoNotifications(), Storage, Clock);
            Service = new AlarmService(Storage, Scheduler, Reminders, Clock);
        }

        public AlarmService Restart() => new(Storage, Scheduler, Reminders, Clock);

        /// <summary>Saves the alarm, lets it ring at 07:00 and stops it there.</summary>
        public async Task RingAndStopAsync(Alarm alarm)
        {
            await Service.SaveAsync(alarm);
            Clock.SetUtcNow(Ams(2026, 12, 1, 7));
            await Service.OnRingAsync(alarm.Id);
            await Service.CompleteAsync();
        }
    }

    private static Alarm Checked(int minutes = 5, MissionKind mission = MissionKind.None) => new()
    {
        Id = Guid.NewGuid(),
        Time = new TimeOnly(7, 0),
        Mission = new MissionSettings { Kind = mission },
        WakeCheckMinutes = minutes,
    };

    [Fact]
    public async Task Stopping_asks_after_the_chosen_minutes_and_arms_the_ring_again()
    {
        var h = new Harness();
        var alarm = Checked();
        await h.RingAndStopAsync(alarm);

        Assert.Equal(Ams(2026, 12, 1, 7, 5), h.Service.CheckAt(alarm.Id));
        var prompt = Assert.Single(h.Scheduler.Prompts);
        Assert.Equal((alarm.Id, Ams(2026, 12, 1, 7, 5), Ams(2026, 12, 1, 7, 7)), (prompt.AlarmId, prompt.At, prompt.Until));
        Assert.Contains("Alarm", prompt.Body);

        var again = Assert.Single(h.Scheduler.Armed, r => r.IsCheck);
        Assert.Equal(ScheduledRing.CheckKey(alarm.Id), again.Key);
        Assert.Equal(Ams(2026, 12, 1, 7, 7), again.At);
        Assert.False(again.IsSnooze);
    }

    [Fact]
    public async Task Without_a_check_nothing_is_asked()
    {
        var h = new Harness();
        await h.RingAndStopAsync(Checked() with { WakeCheckMinutes = null });

        Assert.Empty(h.Scheduler.Prompts);
        Assert.DoesNotContain(h.Scheduler.Armed, r => r.IsCheck);
    }

    [Fact]
    public async Task Snoozing_and_tests_dont_ask()
    {
        var h = new Harness();
        var alarm = Checked();
        await h.Service.SaveAsync(alarm);
        h.Clock.SetUtcNow(Ams(2026, 12, 1, 7));
        await h.Service.OnRingAsync(alarm.Id);
        Assert.True(await h.Service.SnoozeAsync());
        Assert.Null(h.Service.CheckAt(alarm.Id));

        await h.Service.StartTestAsync(alarm with { Id = Guid.NewGuid() });
        await h.Service.CompleteAsync();
        Assert.Empty(h.Scheduler.Prompts);
    }

    [Fact]
    public async Task Im_awake_ends_the_check()
    {
        var h = new Harness();
        var alarm = Checked();
        await h.RingAndStopAsync(alarm);
        h.Clock.SetUtcNow(Ams(2026, 12, 1, 7, 5).AddSeconds(30));
        Assert.Equal(alarm.Id, h.Service.OpenCheck()?.Alarm.Id);
        Guid? confirmed = null;
        h.Service.AwakeConfirmed += id => confirmed = id;

        Assert.True(await h.Service.ConfirmAwakeAsync(alarm.Id));

        Assert.Equal(alarm.Id, confirmed);
        Assert.Null(h.Service.CheckAt(alarm.Id));
        Assert.Null(h.Service.OpenCheck());
        Assert.Empty(h.Scheduler.Prompts);
        Assert.DoesNotContain(h.Scheduler.Armed, r => r.IsCheck);
        Assert.False(await h.Service.ConfirmAwakeAsync(alarm.Id)); // nothing left to answer
    }

    [Fact]
    public async Task An_unanswered_check_rings_again_and_the_next_stop_asks_again()
    {
        var h = new Harness();
        var alarm = Checked(3);
        await h.RingAndStopAsync(alarm);

        h.Clock.SetUtcNow(Ams(2026, 12, 1, 7, 5));
        await h.Service.OnRingAsync(alarm.Id); // the ring again (one-off: off since 07:00, it rings anyway)

        Assert.True(h.Service.Current!.AfterMissedCheck);
        Assert.Null(h.Service.CheckAt(alarm.Id));
        Assert.Empty(h.Scheduler.Prompts);
        Assert.False(await h.Service.ConfirmAwakeAsync(alarm.Id)); // too late: stop the ring

        await h.Service.CompleteAsync();
        Assert.Equal(Ams(2026, 12, 1, 7, 8), h.Service.CheckAt(alarm.Id));

        h.Clock.SetUtcNow(Ams(2026, 12, 2, 7));
        await h.Service.OnRingAsync(alarm.Id);
        Assert.False(h.Service.Current!.AfterMissedCheck); // a fresh ring, not a missed check
    }

    [Fact]
    public async Task A_re_arm_just_before_the_ring_arrives_keeps_it_a_missed_check()
    {
        // Android: a background re-arm can run between the ring again being due and its broadcast reaching the app.
        var h = new Harness();
        var alarm = Checked(3);
        await h.RingAndStopAsync(alarm);

        h.Clock.SetUtcNow(Ams(2026, 12, 1, 7, 5).AddSeconds(1));
        await h.Service.RearmAsync();
        Assert.Null(h.Service.CheckAt(alarm.Id)); // nothing asks any more
        Assert.Empty(h.Scheduler.Prompts);

        h.Clock.SetUtcNow(Ams(2026, 12, 1, 7, 5).AddSeconds(3));
        await h.Service.OnRingAsync(alarm.Id);
        Assert.True(h.Service.Current!.AfterMissedCheck);
    }

    [Fact]
    public async Task Turning_the_check_off_or_deleting_the_alarm_drops_a_waiting_check()
    {
        var h = new Harness();
        var alarm = Checked();
        await h.RingAndStopAsync(alarm);
        await h.Service.SaveAsync(h.Service.Get(alarm.Id)! with { WakeCheckMinutes = null });
        Assert.Null(h.Service.CheckAt(alarm.Id));

        var other = Checked() with { Time = new TimeOnly(8, 0) };
        await h.Service.SaveAsync(other);
        h.Clock.SetUtcNow(Ams(2026, 12, 1, 8));
        await h.Service.OnRingAsync(other.Id);
        await h.Service.CompleteAsync();
        Assert.NotNull(h.Service.CheckAt(other.Id));

        await h.Service.DeleteAsync(other.Id);
        Assert.Empty(h.Scheduler.Prompts);
        Assert.Empty(h.Scheduler.Armed);
    }

    [Fact]
    public async Task A_check_survives_a_restart_and_is_dropped_once_its_ring_again_has_passed()
    {
        var h = new Harness();
        var alarm = Checked();
        await h.RingAndStopAsync(alarm);

        var restarted = h.Restart();
        await restarted.RearmAsync();
        Assert.Equal(Ams(2026, 12, 1, 7, 5), restarted.CheckAt(alarm.Id));
        Assert.Single(h.Scheduler.Prompts);

        h.Clock.SetUtcNow(Ams(2026, 12, 1, 9));
        await restarted.RearmAsync();
        Assert.Empty(restarted.Runtime.Checks);
        Assert.Empty(h.Scheduler.Prompts);
    }

    [Fact]
    public async Task A_quick_alarm_with_a_waiting_check_stays_in_the_list()
    {
        var h = new Harness();
        var quick = Checked() with { Quick = true };
        await h.RingAndStopAsync(quick);

        await h.Service.RearmAsync();
        Assert.NotNull(h.Service.Get(quick.Id));

        await h.Service.ConfirmAwakeAsync(quick.Id);
        Assert.Null(h.Service.Get(quick.Id));
    }

    [Fact]
    public async Task A_check_makes_the_ring_stop_in_the_app()
    {
        var plain = Checked() with { WakeCheckMinutes = null };
        var check = Checked();
        Assert.False(plain.StopsInApp);
        Assert.True(check.StopsInApp);
        Assert.Equal(TimeSpan.Zero, AlarmPlanner.RingWindow(plain, RingStyle.SystemAlarms));
        Assert.True(AlarmPlanner.RingWindow(check, RingStyle.SystemAlarms) > TimeSpan.Zero);

        var rings = AlarmPlanner.Plan([check], new AlarmRuntime(), Ams(2026, 12, 1, 6), Amsterdam, _ => "Alarm", RingStyle.SystemAlarms);
        var ring = rings[0];
        Assert.True(ring.HasMission);
        Assert.True(ring.ChainLength > 1); // follow-ups after the lock-screen Stop

        var h = new Harness(RingStyle.SystemAlarms);
        await h.Service.SaveAsync(check);
        h.Clock.SetUtcNow(Ams(2026, 12, 1, 7));
        await h.Service.OnRingAsync(check.Id);
        Assert.True(h.Service.GuardState()!.HasMission);
    }

    [Fact]
    public async Task With_system_alarms_a_ring_again_that_nobody_answered_counts_as_ringing()
    {
        var h = new Harness(RingStyle.SystemAlarms);
        var alarm = Checked();
        await h.RingAndStopAsync(alarm);
        Assert.Contains(h.Scheduler.Armed, r => r.IsCheck);

        // OnCue wasn't running when the ring again sounded at 07:07.
        h.Clock.SetUtcNow(Ams(2026, 12, 1, 7, 9));
        var restarted = h.Restart();
        await restarted.RearmAsync();

        Assert.Equal(alarm.Id, restarted.Current?.Alarm.Id);
        Assert.True(restarted.Current!.AfterMissedCheck);
        Assert.Empty(restarted.Runtime.Checks);
    }

    [Fact]
    public async Task Answering_a_wake_up_alarms_check_quiets_the_rest_of_its_series()
    {
        var h = new Harness();
        var ruleId = Guid.NewGuid();
        var day = new DateOnly(2026, 12, 1);
        Alarm Slot(int index, int minute) => new()
        {
            Id = Guid.NewGuid(),
            Time = new TimeOnly(7, minute),
            Date = day,
            Mission = new MissionSettings { Kind = MissionKind.None },
            WakeCheckMinutes = 5,
            WakeUp = new WakeUpLink
            {
                RuleId = ruleId, Day = day, Index = index, Count = 2, EventId = "e", EventTitle = "Work", EventStart = Ams(2026, 12, 1, 9),
            },
        };

        var first = Slot(0, 0);
        var second = Slot(1, 30);
        await h.Service.ApplyWakeUpAsync((_, _) => new WakeUpChanges([first, second], [], []));
        h.Clock.SetUtcNow(Ams(2026, 12, 1, 7));
        await h.Service.OnRingAsync(first.Id);
        await h.Service.CompleteAsync();
        Assert.True(h.Service.Get(second.Id)!.Enabled); // stopping alone doesn't end the series

        h.Clock.SetUtcNow(Ams(2026, 12, 1, 7, 5));
        await h.Service.ConfirmAwakeAsync(first.Id);
        Assert.False(h.Service.Get(second.Id)!.Enabled);
    }

    [Fact]
    public void An_alarm_or_runtime_saved_before_M28_has_no_check()
    {
        var alarm = JsonSerializer.Deserialize("""{"id":"0f8fad5b-d9cb-469f-a165-70867728950e","time":"07:00:00"}""", CoreJson.Default.Alarm)!;
        Assert.Null(alarm.WakeCheckMinutes);
        Assert.False(alarm.HasWakeCheck);

        var runtime = JsonSerializer.Deserialize("""{"ringing":null}""", CoreJson.Default.AlarmRuntime)!;
        Assert.Empty(runtime.Checks);
        Assert.False(runtime.RingingAfterCheck);
    }

    [Fact]
    public void A_rule_gives_the_check_to_the_last_alarm_and_to_alarms_with_a_mission()
    {
        var rule = W.Rule() with { WakeCheckMinutes = 10, AlarmCount = 3, MissionOnLastOnly = true };
        var plan = new WakeUpDayPlan
        {
            Rule = rule,
            Day = new DateOnly(2026, 12, 2),
            Anchor = R.Timed("e", Ams(2026, 12, 2, 9)),
            Times = [Ams(2026, 12, 2, 7, 50), Ams(2026, 12, 2, 7, 55), Ams(2026, 12, 2, 8)],
        };

        var slots = Enumerable.Range(0, 3).Select(i => WakeUpPlanner.Baseline(plan, i, Ams(2026, 12, 1, 6), Amsterdam)).ToList();
        Assert.Equal(new int?[] { null, null, 10 }, slots.Select(a => a.WakeCheckMinutes).ToArray());

        var everyMission = WakeUpPlanner.Baseline(plan with { Rule = rule with { MissionOnLastOnly = false } }, 0, Ams(2026, 12, 1, 6), Amsterdam);
        Assert.Equal(10, everyMission.WakeCheckMinutes);
    }

    [Fact]
    public void A_wake_up_alarm_keeps_a_check_the_user_changed()
    {
        var day = new DateOnly(2026, 12, 2);
        var link = new WakeUpLink
        {
            RuleId = Guid.NewGuid(), Day = day, Index = 0, Count = 1, EventId = "e", EventTitle = "Work", EventStart = Ams(2026, 12, 2, 9),
        };
        var baseline = new Alarm { Id = Guid.NewGuid(), Time = new(7, 0), Date = day, WakeUp = link, WakeCheckMinutes = 5 };

        var edited = WakeUpPlanner.RecordEdits(baseline, baseline with { WakeCheckMinutes = null }, Amsterdam);
        Assert.True(edited.WakeUp!.Edits.HasFlag(WakeUpEdits.WakeCheck));
        Assert.Null(WakeUpPlanner.Merge(baseline with { WakeCheckMinutes = 15 }, edited, Ams(2026, 12, 1, 6), Amsterdam).WakeCheckMinutes);
        Assert.Equal(15, WakeUpPlanner.Merge(baseline with { WakeCheckMinutes = 15 }, baseline, Ams(2026, 12, 1, 6), Amsterdam).WakeCheckMinutes);
    }
}
