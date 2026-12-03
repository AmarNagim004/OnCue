using Microsoft.Extensions.Time.Testing;
using OnCue.Core.Abstractions;
using OnCue.Core.Calendars;
using OnCue.Core.Planner;
using OnCue.Core.Reminders;
using OnCue.Core.Storage;
using static OnCue.Core.Tests.Fixtures;

namespace OnCue.Core.Tests.Planner;

/// <summary>Task reminders: when they go off, what's scheduled, and repeating tasks.</summary>
public sealed class TaskReminderTests
{
    // Wednesday 2 December 2026, 09:00 in Amsterdam.
    private static readonly DateOnly Wed = new(2026, 12, 2);
    private readonly FakeTimeProvider _clock = new(Ams(2026, 12, 2, 9));
    private readonly InMemoryKeyValueStore _storage = new();
    private readonly PlannerStore _planner;

    public TaskReminderTests()
    {
        _clock.SetLocalTimeZone(Amsterdam);
        _planner = new PlannerStore(_storage, _clock);
    }

    private static string[] Moments(TaskReminder r, int count, DateTime? from = null) =>
        r.Occurrences(from ?? DateTime.MinValue).Take(count).Select(o => o.ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture)).ToArray();

    private static TaskReminder At(DateOnly date, int hour, ReminderRepeat? repeat = null) => new() { Date = date, Time = new TimeOnly(hour, 0), Repeat = repeat };

    private ReminderPlan Plan(PlanTask task, ReminderState? state = null, ReminderPreferences? prefs = null) =>
        ReminderPlanner.Plan([], state ?? new ReminderState(), prefs ?? new ReminderPreferences(), new ReminderBudget(64), _clock.GetUtcNow(), Amsterdam,
            ReminderStrings.English, [new TaskReminderCandidate(task, "Databases")]);

    // ---------------------------------------------------------------- Occurrences

    [Fact]
    public void Once_is_one_moment_and_without_a_time_it_is_nine()
    {
        Assert.Equal(["2026-12-02 18:00"], Moments(At(Wed, 18), 5));
        Assert.Equal(["2026-12-02 09:00"], Moments(new TaskReminder { Date = Wed }, 5));
    }

    [Fact]
    public void Hourly_and_daily_every_n()
    {
        Assert.Equal(["2026-12-02 22:00", "2026-12-03 01:00", "2026-12-03 04:00"],
            Moments(At(Wed, 22, new() { Frequency = ReminderFrequency.Hourly, Interval = 3 }), 3));
        Assert.Equal(["2026-12-02 08:00", "2026-12-04 08:00", "2026-12-06 08:00"],
            Moments(At(Wed, 8, new() { Frequency = ReminderFrequency.Daily, Interval = 2 }), 3));
    }

    [Fact]
    public void Weekly_on_chosen_days_every_second_week()
    {
        var r = At(Wed, 8, new() { Frequency = ReminderFrequency.Weekly, Interval = 2, Days = [DayOfWeek.Friday, DayOfWeek.Monday] });
        // The first one is the chosen day itself; then this week's Friday, then two weeks on.
        Assert.Equal(["2026-12-02 08:00", "2026-12-04 08:00", "2026-12-14 08:00", "2026-12-18 08:00", "2026-12-28 08:00"], Moments(r, 5));
    }

    [Fact]
    public void Monthly_on_the_31st_uses_the_last_day_of_shorter_months()
    {
        var r = At(new DateOnly(2027, 1, 31), 8, new() { Frequency = ReminderFrequency.Monthly });
        Assert.Equal(["2027-01-31 08:00", "2027-02-28 08:00", "2027-03-31 08:00"], Moments(r, 3));

        // Moving on to February must not turn it into "the 28th".
        Assert.Equal(["2027-02-28 08:00", "2027-03-31 08:00"], Moments(r.StartingAt(new DateTime(2027, 2, 28, 8, 0, 0)), 2));
    }

    [Theory]
    [InlineData(2, OrdinalDay.Tuesday, "2026-12-08 08:00", "2027-01-12 08:00")]
    [InlineData(-1, OrdinalDay.Weekday, "2026-12-31 08:00", "2027-01-29 08:00")]
    [InlineData(1, OrdinalDay.WeekendDay, "2026-12-05 08:00", "2027-01-02 08:00")]
    [InlineData(-1, OrdinalDay.Day, "2026-12-31 08:00", "2027-01-31 08:00")]
    [InlineData(5, OrdinalDay.Thursday, "2026-12-31 08:00", "2027-04-29 08:00")] // months without a fifth are skipped
    public void Monthly_on_the_nth_day(int ordinal, OrdinalDay day, string first, string second)
    {
        var r = At(Wed, 8, new() { Frequency = ReminderFrequency.Monthly, Ordinal = ordinal, OrdinalDay = day });
        Assert.Equal(["2026-12-02 08:00", first, second], Moments(r, 3));
    }

    [Fact]
    public void Monthly_on_several_days_and_yearly_in_several_months()
    {
        Assert.Equal(["2026-12-02 08:00", "2026-12-15 08:00", "2027-01-01 08:00", "2027-01-15 08:00"],
            Moments(At(Wed, 8, new() { Frequency = ReminderFrequency.Monthly, MonthDays = [15, 1] }), 4));
        Assert.Equal(["2026-12-02 08:00", "2027-06-02 08:00", "2027-12-02 08:00"],
            Moments(At(Wed, 8, new() { Frequency = ReminderFrequency.Yearly, Months = [12, 6] }), 3));
    }

    [Fact]
    public void Ends_on_its_last_day_and_a_rule_that_never_matches_ends_too()
    {
        Assert.Equal(["2026-12-02 08:00", "2026-12-03 08:00"],
            Moments(At(Wed, 8, new() { Frequency = ReminderFrequency.Daily, Until = new DateOnly(2026, 12, 3) }), 9));
        Assert.Equal(["2026-12-02 08:00"], Moments(At(Wed, 8, new() { Frequency = ReminderFrequency.Yearly, Interval = 4, Months = [2], Ordinal = 5, OrdinalDay = OrdinalDay.Monday }), 1));
        Assert.Empty(At(Wed, 8, new() { Frequency = ReminderFrequency.Yearly, Months = [13] }).Occurrences(new DateTime(2027, 1, 1)));
    }

    [Theory]
    [InlineData(ReminderFrequency.Hourly, 5)]
    [InlineData(ReminderFrequency.Daily, 3)]
    [InlineData(ReminderFrequency.Weekly, 3)]
    [InlineData(ReminderFrequency.Monthly, 5)]
    [InlineData(ReminderFrequency.Yearly, 2)]
    public void Skipping_ahead_gives_the_same_moments_as_counting_from_the_start(ReminderFrequency frequency, int interval)
    {
        var r = At(new DateOnly(2020, 2, 29), 7, new() { Frequency = frequency, Interval = interval });
        var from = new DateTime(2026, 12, 2, 9, 0, 0);
        var counted = r.Occurrences(DateTime.MinValue).SkipWhile(o => o < from).Take(5);
        Assert.Equal(counted, r.Occurrences(from).Take(5));
    }

    [Theory]
    [InlineData(ReminderUnit.Minutes, 10, "2026-12-31 07:50")]
    [InlineData(ReminderUnit.Hours, 3, "2026-12-31 05:00")]
    [InlineData(ReminderUnit.Days, 2, "2026-12-29 08:00")]
    [InlineData(ReminderUnit.Weeks, 1, "2026-12-24 08:00")]
    [InlineData(ReminderUnit.Months, 1, "2026-11-30 08:00")]
    public void Early_reminder_in_every_unit(ReminderUnit unit, int amount, string expected) =>
        Assert.Equal(DateTime.Parse(expected, System.Globalization.CultureInfo.InvariantCulture),
            (At(new DateOnly(2026, 12, 31), 8) with { EarlyAmount = amount, EarlyUnit = unit }).EarlyFor(new DateTime(2026, 12, 31, 8, 0, 0)));

    // ---------------------------------------------------------------- What is scheduled

    [Fact]
    public void Schedules_the_reminder_and_the_early_one()
    {
        var task = new PlanTask { Title = "Hand in essay", Reminder = At(Wed, 18) with { EarlyAmount = 1, EarlyUnit = ReminderUnit.Hours } };
        var items = Plan(task).Items;

        Assert.Equal([Ams(2026, 12, 2, 17), Ams(2026, 12, 2, 18)], items.Select(i => i.FireAt));
        Assert.Equal(["Hand in essay in 1 h", "Hand in essay"], items.Select(i => i.Title));
        Assert.All(items, i => Assert.Equal("Databases", i.Body));
        Assert.All(items, i => Assert.True(TaskReminder.TryParseTarget(i.EventId, out var id) && id == task.Id));
        Assert.Equal(2, items.Select(i => i.Id).Distinct().Count());
    }

    [Fact]
    public void Early_text_names_the_day_or_the_date()
    {
        var friday = new DateOnly(2026, 12, 4);
        Assert.Equal("Essay tomorrow", Plan(new PlanTask { Title = "Essay", Reminder = new() { Date = friday, EarlyAmount = 1, EarlyUnit = ReminderUnit.Days } }).Items[0].Title);
        Assert.Equal("Essay on 14 Dec", Plan(new PlanTask { Title = "Essay", Reminder = new() { Date = new DateOnly(2026, 12, 14), EarlyAmount = 1, EarlyUnit = ReminderUnit.Weeks } }).Items[0].Title);
    }

    [Fact]
    public void Nothing_for_a_done_task_or_a_passed_moment()
    {
        Assert.Empty(Plan(new PlanTask { Title = "a", Reminder = At(Wed, 18), CompletedAt = _clock.GetUtcNow() }).Items);
        Assert.Empty(Plan(new PlanTask { Title = "a", Reminder = At(Wed, 8) }).Items);
        Assert.Empty(Plan(new PlanTask { Title = "a" }).Items);
    }

    [Fact]
    public void An_hourly_reminder_does_not_take_every_slot()
    {
        var plan = Plan(new PlanTask { Title = "Drink", Reminder = At(Wed, 8, new() { Frequency = ReminderFrequency.Hourly }) });
        Assert.Equal(ReminderPlanner.MaxPerTask, plan.Items.Count);
        Assert.False(plan.Truncated);
        Assert.Equal(Ams(2026, 12, 2, 10), plan.Items[0].FireAt);
    }

    [Fact]
    public void Snooze_and_got_it_apply_to_one_occurrence()
    {
        var task = new PlanTask { Title = "a", Reminder = At(Wed, 10, new() { Frequency = ReminderFrequency.Daily }) };
        var first = Plan(task).Items[0];
        var now = _clock.GetUtcNow();
        var plan = Plan(task, new ReminderState
        {
            Acknowledged = new Dictionary<string, DateTimeOffset> { [first.Key] = now.AddDays(1) },
            Snoozed = new Dictionary<string, DateTimeOffset> { [first.Key] = now.AddMinutes(5) },
        });

        Assert.Equal(ReminderKind.Snooze, plan.Items[0].Kind);
        Assert.Equal(now.AddMinutes(5), plan.Items[0].FireAt);
        Assert.Equal(Ams(2026, 12, 3, 10), plan.Items[1].FireAt);
    }

    [Fact]
    public void Repeats_until_got_it_like_event_reminders()
    {
        var plan = Plan(new PlanTask { Title = "a", Reminder = At(Wed, 10) }, prefs: new ReminderPreferences { RepeatEveryMinutes = 10, RepeatCount = 2 });
        Assert.Equal([Ams(2026, 12, 2, 10), Ams(2026, 12, 2, 10, 10), Ams(2026, 12, 2, 10, 20)], plan.Items.Select(i => i.FireAt));
    }

    [Fact]
    public async Task The_service_follows_the_plan()
    {
        var scheduler = new Scheduler();
        using var service = new ReminderService(new CalendarStore(_storage, new InMemorySecureStore()), scheduler, _storage, _clock, _planner);
        var task = await _planner.SaveTaskAsync(new PlanTask { Title = "Call", Reminder = At(Wed, 18) });
        await service.RescheduleAsync();
        Assert.Equal("Task", Assert.Single(scheduler.Pending.Values).Body);

        string? opened = null;
        service.OpenRequested += id => opened = id;
        var item = scheduler.Pending.Values.Single();
        await service.HandleAsync(new ReminderResponse(ReminderAction.Open, item.Key, item.EventId));
        Assert.Equal(TaskReminder.TargetFor(task.Id), opened);

        await _planner.SetDoneAsync(task.Id, true);
        await service.RescheduleAsync();
        Assert.Empty(scheduler.Pending);
    }

    [Fact]
    public async Task A_finished_project_stays_quiet()
    {
        var scheduler = new Scheduler();
        using var service = new ReminderService(new CalendarStore(_storage, new InMemorySecureStore()), scheduler, _storage, _clock, _planner);
        var project = await _planner.SaveProjectAsync(new PlanProject { Name = "Old", Archived = true });
        await _planner.SaveTaskAsync(new PlanTask { Title = "Call", ProjectId = project.Id, Reminder = At(Wed, 18) });
        await service.RescheduleAsync();
        Assert.Empty(scheduler.Pending);
    }

    // ---------------------------------------------------------------- Repeating tasks and the task's day

    [Fact]
    public async Task Ticking_off_a_repeating_task_adds_the_next_one_once()
    {
        var task = await _planner.SaveTaskAsync(new PlanTask
        {
            Title = "Water plants",
            Date = Wed,
            Notes = "- [x] kitchen\n- [ ] hall",
            Reminder = At(Wed, 18, new() { Frequency = ReminderFrequency.Weekly }),
        });
        await _planner.SetDoneAsync(task.Id, true);

        var next = Assert.Single(_planner.Tasks, t => !t.IsDone);
        Assert.Equal(new DateOnly(2026, 12, 9), next.Date);
        Assert.Equal(new DateOnly(2026, 12, 9), next.Reminder!.Date);
        Assert.Equal("- [ ] kitchen\n- [ ] hall", next.Notes);

        // Unticking takes it back; ticking again makes the same one.
        await _planner.SetDoneAsync(task.Id, false);
        Assert.Equal(task.Id, Assert.Single(_planner.Tasks).Id);
        await _planner.SetDoneAsync(task.Id, true);
        Assert.Equal(next.Id, Assert.Single(_planner.Tasks, t => !t.IsDone).Id);
    }

    [Fact]
    public async Task Ticking_off_a_repeating_task_says_which_next_one_it_made()
    {
        var repeats = await _planner.SaveTaskAsync(new PlanTask { Title = "Water plants", Reminder = At(Wed, 18, new() { Frequency = ReminderFrequency.Daily }) });
        var once = await _planner.SaveTaskAsync(new PlanTask { Title = "Call", Reminder = At(Wed, 18) });
        var seen = new List<(PlanTask Done, PlanTask Next)>();
        _planner.Repeated += (done, next) => seen.Add((done, next));

        await _planner.SetDoneAsync(once.Id, true);
        await _planner.SetDoneAsync(repeats.Id, true);

        var (done, next) = Assert.Single(seen);
        Assert.Equal(repeats.Id, done.Id);
        Assert.True(done.IsDone);
        Assert.Equal(TaskRepeat.NextId(repeats.Id), next.Id);
        Assert.Equal(new DateOnly(2026, 12, 3), next.Reminder!.Date); // an Anytime task: back in Anytime, due tomorrow
        Assert.Null(next.Date);

        // Undo (unticking) drops the untouched next one; ticking again makes it again and says so again.
        await _planner.SetDoneAsync(repeats.Id, false);
        await _planner.SetDoneAsync(repeats.Id, true);
        Assert.Equal(2, seen.Count);
    }

    [Fact]
    public async Task A_next_task_that_was_edited_stays_when_unticking()
    {
        var task = await _planner.SaveTaskAsync(new PlanTask { Title = "a", Date = Wed, Reminder = At(Wed, 18, new() { Frequency = ReminderFrequency.Daily }) });
        await _planner.SetDoneAsync(task.Id, true);
        _clock.Advance(TimeSpan.FromMinutes(1));
        var next = _planner.Tasks.Single(t => !t.IsDone);
        await _planner.SaveTaskAsync(next with { Title = "b" });

        await _planner.SetDoneAsync(task.Id, false);
        Assert.Equal(2, _planner.Tasks.Count);
    }

    [Fact]
    public async Task A_late_tick_skips_the_missed_days_and_an_ended_repeat_adds_nothing()
    {
        var late = await _planner.SaveTaskAsync(new PlanTask { Title = "late", Date = Wed, Reminder = At(Wed, 18, new() { Frequency = ReminderFrequency.Daily }) });
        var over = await _planner.SaveTaskAsync(new PlanTask { Title = "over", Date = Wed, Reminder = At(Wed, 18, new() { Frequency = ReminderFrequency.Daily, Until = Wed }) });
        _clock.SetUtcNow(Ams(2026, 12, 6, 12));
        await _planner.SetDoneAsync(late.Id, true);
        await _planner.SetDoneAsync(over.Id, true);

        Assert.Equal(new DateOnly(2026, 12, 6), Assert.Single(_planner.Tasks, t => !t.IsDone).Date);
    }

    [Fact]
    public async Task Dragging_to_finished_also_adds_the_next_one()
    {
        var project = await _planner.SaveProjectAsync(new PlanProject { Name = "App", Mode = ProjectMode.Professional });
        var task = await _planner.SaveTaskAsync(new PlanTask
        {
            Title = "Release", ProjectId = project.Id, ColumnId = BoardColumn.InProgress, Date = Wed,
            Reminder = At(Wed, 18, new() { Frequency = ReminderFrequency.Monthly }),
        });
        await _planner.MoveTaskAsync(task.Id, ProjectBoard.Finished, null);
        var next = Assert.Single(_planner.Tasks, t => !t.IsDone);
        Assert.Equal(new DateOnly(2027, 1, 2), next.Date);
        Assert.Null(next.ColumnId);

        await _planner.MoveTaskAsync(task.Id, BoardColumn.InProgress, null);
        Assert.Single(_planner.Tasks);
    }

    [Fact]
    public async Task A_reminder_on_the_tasks_day_moves_along_another_does_not()
    {
        var same = await _planner.SaveTaskAsync(new PlanTask { Title = "a", Date = Wed, Reminder = At(Wed, 18) });
        var before = await _planner.SaveTaskAsync(new PlanTask { Title = "b", Date = Wed.AddDays(2), Reminder = At(Wed, 18) });

        Assert.Equal(Wed.AddDays(1), (await _planner.SaveTaskAsync(same with { Date = Wed.AddDays(1) })).Reminder!.Date);
        Assert.Equal(Wed, (await _planner.SaveTaskAsync(before with { Date = Wed.AddDays(3) })).Reminder!.Date);
    }

    [Fact]
    public async Task A_repeating_task_is_not_carried_back_to_its_project()
    {
        var project = await _planner.SaveProjectAsync(new PlanProject { Name = "Home" });
        await _planner.SaveTaskAsync(new PlanTask { Title = "a", ProjectId = project.Id, Date = Wed.AddDays(-1), Reminder = At(Wed.AddDays(-1), 18, new() { Frequency = ReminderFrequency.Daily }) });
        var calendar = new CalendarStore(_storage, new InMemorySecureStore());
        await calendar.EnsureLoadedAsync();
        Assert.Empty(PlanRollover.Plan(_planner.Tasks, _planner.GetProject, calendar, _clock.GetUtcNow(), Amsterdam).Due);
    }

    [Fact]
    public async Task Survives_a_restart()
    {
        var reminder = At(Wed, 18, new() { Frequency = ReminderFrequency.Monthly, Interval = 2, Ordinal = -1, OrdinalDay = OrdinalDay.Friday, Until = new DateOnly(2027, 5, 1) })
            with { EarlyAmount = 3, EarlyUnit = ReminderUnit.Weeks };
        var task = await _planner.SaveTaskAsync(new PlanTask { Title = "a", Reminder = reminder });

        var restarted = new PlannerStore(_storage, _clock);
        await restarted.EnsureLoadedAsync();
        Assert.Equal(reminder.Occurrences(DateTime.MinValue).Take(4), restarted.GetTask(task.Id)!.Reminder!.Occurrences(DateTime.MinValue).Take(4));
        Assert.Equal((3, ReminderUnit.Weeks), (restarted.GetTask(task.Id)!.Reminder!.EarlyAmount, restarted.GetTask(task.Id)!.Reminder!.EarlyUnit));
        Assert.Equal(new DateOnly(2027, 5, 1), restarted.GetTask(task.Id)!.Reminder!.Repeat!.Until);
    }

    private sealed class Scheduler : INotificationScheduler
    {
        public Dictionary<int, PlannedNotification> Pending { get; } = [];

        public int Capacity => 64;

        public Task<NotificationAccess> GetAccessAsync() => Task.FromResult(NotificationAccess.Granted);

        public Task<NotificationAccess> RequestAccessAsync() => GetAccessAsync();

        public Task<bool> OpenSettingsAsync() => Task.FromResult(false);

        public Task<IReadOnlyCollection<int>> GetPendingIdsAsync() => Task.FromResult<IReadOnlyCollection<int>>(Pending.Keys.ToList());

        public Task ScheduleAsync(IReadOnlyList<PlannedNotification> items)
        {
            foreach (var i in items)
            {
                Pending[i.Id] = i;
            }

            return Task.CompletedTask;
        }

        public Task CancelAsync(IReadOnlyCollection<int> ids)
        {
            foreach (var id in ids)
            {
                Pending.Remove(id);
            }

            return Task.CompletedTask;
        }

        public Task ClearDeliveredAsync(IReadOnlyCollection<int> ids) => Task.CompletedTask;

        public Task ShowNowAsync(PlannedNotification item) => Task.CompletedTask;
    }
}
