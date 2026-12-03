using Microsoft.Extensions.Time.Testing;
using OnCue.Core.Accounts;
using OnCue.Core.Calendars;
using OnCue.Core.Calendars.Sync;
using OnCue.Core.Planner;
using OnCue.Core.Storage;
using static OnCue.Core.Tests.Fixtures;

namespace OnCue.Core.Tests.Planner;

/// <summary>The Plan tab: tasks, projects and progress, notes, routines, the calendar link and quick add.</summary>
public sealed class PlannerTests
{
    // Wednesday 2 December 2026, 09:00 in Amsterdam.
    private static readonly DateOnly Wed = new(2026, 12, 2);
    private readonly FakeTimeProvider _clock = new(Ams(2026, 12, 2, 9));
    private readonly InMemoryKeyValueStore _storage = new();
    private readonly PlannerStore _planner;
    private readonly CalendarStore _calendar;
    private static readonly Guid School = Guid.NewGuid();
    private static readonly Guid Work = Guid.NewGuid();

    public PlannerTests()
    {
        _clock.SetLocalTimeZone(Amsterdam);
        _planner = new PlannerStore(_storage, _clock);
        _calendar = new CalendarStore(_storage, new InMemorySecureStore());
    }

    private async Task<PlanTask> AddAsync(string title, DateOnly? date = null, Guid? project = null, bool starred = false) =>
        await _planner.SaveTaskAsync(new PlanTask { Title = title, Date = date, ProjectId = project, Starred = starred });

    private async Task EventsAsync(params CalendarEvent[] events)
    {
        await _calendar.EnsureLoadedAsync();
        foreach (var (id, name) in new[] { (School, "Timetable"), (Work, "Work") })
        {
            if (_calendar.GetSource(id) is null)
            {
                await _calendar.SaveSourceAsync(new CalendarSource { Id = id, Name = name, Kind = SourceKind.Subscription });
            }
        }

        await _calendar.ApplySyncAsync(new SyncPlan
        {
            UpsertEvents = events,
            DeleteEventIds = [],
            UpsertOverlays = [],
            DeleteOverlayIds = [],
            Changes = new SyncChanges(events.Length, 0, 0, 0),
        });
    }

    private static CalendarEvent Event(Guid source, string key, DateTimeOffset start, string title, string? course = null) => new()
    {
        SourceId = source,
        Key = key,
        SeriesKey = title,
        Title = title,
        Start = start,
        End = start.AddHours(2),
        CourseCode = course,
    };

    // ---------------------------------------------------------------- Tasks

    [Fact]
    public async Task Today_holds_what_is_due_and_overdue_starred_first()
    {
        await _planner.EnsureLoadedAsync();
        var late = await AddAsync("Late", Wed.AddDays(-2));
        var today = await AddAsync("Today", Wed);
        var star = await AddAsync("Star", Wed, starred: true);
        await AddAsync("Friday", Wed.AddDays(2));
        await AddAsync("Someday");

        Assert.Equal([star.Id, late.Id, today.Id], _planner.OpenForToday(Wed).Select(t => t.Id));
        Assert.Equal("Friday", Assert.Single(Assert.Single(_planner.Upcoming(Wed, Wed.AddDays(7)))).Title);
        Assert.Equal("Someday", Assert.Single(_planner.Anytime()).Title);
    }

    [Fact]
    public async Task Ticking_off_moves_a_todo_to_done_today_and_survives_a_restart()
    {
        await _planner.EnsureLoadedAsync();
        var task = await AddAsync("Hand in report", Wed);
        await _planner.SetDoneAsync(task.Id, true);

        Assert.Empty(_planner.OpenForToday(Wed));
        Assert.Equal(task.Id, Assert.Single(_planner.DoneOn(Wed, Amsterdam)).Id);

        var restarted = new PlannerStore(_storage, _clock);
        await restarted.EnsureLoadedAsync();
        Assert.True(restarted.GetTask(task.Id)!.IsDone);

        await restarted.SetDoneAsync(task.Id, false);
        Assert.Single(restarted.OpenForToday(Wed));
    }

    [Fact]
    public async Task Deleting_a_project_takes_its_todos_and_notes_and_undo_brings_them_back()
    {
        await _planner.EnsureLoadedAsync();
        var project = await _planner.SaveProjectAsync(new PlanProject { Name = "Databases" });
        await AddAsync("ERD", project: project.Id);
        await _planner.SaveNoteAsync(new PlanNote { Title = "Lecture 1", ProjectId = project.Id });
        await AddAsync("Other");

        var removed = await _planner.DeleteProjectAsync(project.Id);
        Assert.NotNull(removed);
        Assert.Equal("Other", Assert.Single(_planner.Tasks).Title);
        Assert.Empty(_planner.Notes);

        await _planner.RestoreAsync(removed.Value.Tasks, removed.Value.Notes, removed.Value.Project);
        Assert.Equal(2, _planner.Tasks.Count);
        Assert.Single(_planner.NotesIn(project.Id));
        Assert.NotNull(_planner.GetProject(project.Id));
    }

    [Fact]
    public async Task Progress_counts_open_done_overdue_and_the_last_seven_days()
    {
        await _planner.EnsureLoadedAsync();
        var project = await _planner.SaveProjectAsync(new PlanProject { Name = "Thesis" });
        var a = await AddAsync("Outline", project: project.Id);
        var b = await AddAsync("Sources", project: project.Id);
        await AddAsync("Chapter 1", Wed.AddDays(-1), project.Id);
        await AddAsync("Chapter 2", Wed.AddDays(3), project.Id);

        await _planner.SaveTaskAsync(a with { CompletedAt = Ams(2026, 11, 30, 20) }); // done on Monday
        await _planner.SetDoneAsync(b.Id, true);                                    // and today

        var p = _planner.ProgressOf(project.Id, Wed, Amsterdam);
        Assert.Equal((2, 2, 1), (p.Open, p.Done, p.Overdue));
        Assert.Equal(0.5, p.Fraction);
        Assert.Equal([0, 0, 0, 0, 1, 0, 1], p.LastSevenDays);
        Assert.Equal(2, p.DoneThisWeek);

        await _planner.ClearDoneAsync(project.Id);
        Assert.Equal(2, _planner.InProject(project.Id).Count);
    }

    // ---------------------------------------------------------------- The calendar link

    [Fact]
    public async Task A_project_matches_its_course_and_knows_its_next_class()
    {
        await _planner.EnsureLoadedAsync();
        await EventsAsync(
            Event(School, "db1", Ams(2026, 12, 2, 10), "Databases", "INFDB01"),
            Event(School, "web", Ams(2026, 12, 2, 13), "Web development", "INFWEB01"),
            Event(School, "db2", Ams(2026, 12, 4, 10), "Databases", "INFDB01"),
            Event(Work, "shift", Ams(2026, 12, 3, 9), "Shift"));
        var databases = await _planner.SaveProjectAsync(new PlanProject { Name = "Databases", CalendarId = School, Match = "infdb01" });
        await _planner.SaveProjectAsync(new PlanProject { Name = "Job", CalendarId = Work });
        await _planner.SaveProjectAsync(new PlanProject { Name = "Unlinked" });

        Assert.Equal(["Databases"], PlanCalendar.ProjectsOn(Wed, _planner, _calendar, Amsterdam).Select(p => p.Name));
        Assert.Equal(["Job"], PlanCalendar.ProjectsOn(Wed.AddDays(1), _planner, _calendar, Amsterdam).Select(p => p.Name));
        Assert.Equal("db1", PlanCalendar.NextEvent(databases, _calendar, _clock.GetUtcNow(), Amsterdam)!.Key);
        Assert.Equal("db2", PlanCalendar.NextEventStartingAfter(databases, _calendar, Ams(2026, 12, 2, 11), Amsterdam)!.Key);
    }

    [Fact]
    public async Task A_routine_is_on_for_its_calendar_days_or_weekdays_with_fresh_ticks_each_day()
    {
        await _planner.EnsureLoadedAsync();
        await EventsAsync(Event(Work, "thu", Ams(2026, 12, 3, 9), "Shift"));
        var item = new RoutineItem { Text = "Badge" };
        var work = await _planner.SaveRoutineAsync(new Routine { Name = "Before work", CalendarId = Work, Items = [item] });
        var gym = await _planner.SaveRoutineAsync(new Routine { Name = "Gym", Days = [DayOfWeek.Wednesday], Items = [new RoutineItem { Text = "Shoes" }] });
        var empty = await _planner.SaveRoutineAsync(new Routine { Name = "Nothing in it" });

        Assert.Equal(["Gym"], PlanCalendar.RoutinesOn(Wed, _planner, _calendar, Amsterdam).Select(r => r.Name));
        Assert.Equal(["Before work"], PlanCalendar.RoutinesOn(Wed.AddDays(1), _planner, _calendar, Amsterdam).Select(r => r.Name));
        Assert.False(PlanCalendar.IsOn(empty, Wed, _calendar, Amsterdam));

        await _planner.SetCheckedAsync(work.Id, Wed.AddDays(1), item.Id, true);
        Assert.Equal([item.Id], _planner.CheckedOn(work.Id, Wed.AddDays(1)));
        Assert.Empty(_planner.CheckedOn(work.Id, Wed.AddDays(8)));

        // Old ticks are tidied away at start-up; deleting the routine removes its ticks too.
        _clock.SetUtcNow(Ams(2027, 2, 1, 9));
        var later = new PlannerStore(_storage, _clock);
        await later.EnsureLoadedAsync();
        Assert.Empty(await _storage.GetAllAsync(PlannerStore.RoutineDaysCollection));
        Assert.NotNull(await later.DeleteRoutineAsync(gym.Id));
        Assert.Equal(2, later.Routines.Count);
    }

    // ---------------------------------------------------------------- Quick add

    [Theory]
    [InlineData("Hand in report friday", "Hand in report", 2026, 12, 4)]
    [InlineData("Hand in report on friday", "Hand in report", 2026, 12, 4)]
    [InlineData("Verslag inleveren voor vrijdag", "Verslag inleveren", 2026, 12, 4)]
    [InlineData("tomorrow call the bank", "call the bank", 2026, 12, 3)]
    [InlineData("Boodschappen morgen", "Boodschappen", 2026, 12, 3)]
    [InlineData("Plan sprint next week", "Plan sprint", 2026, 12, 7)]
    [InlineData("Weekly review wednesday", "Weekly review", 2026, 12, 9)]
    [InlineData("Read chapter today", "Read chapter", 2026, 12, 2)]
    public void Quick_add_reads_a_day_word(string input, string title, int y, int m, int d)
    {
        var parsed = QuickTaskParser.Parse(input, Wed, []);
        Assert.Equal(title, parsed.Title);
        Assert.Equal(new DateOnly(y, m, d), parsed.Date);
    }

    [Theory]
    [InlineData("Tomorrow")]
    [InlineData("Monday's party planning")]
    [InlineData("Call mom about the sunday lunch plans")]
    public void Quick_add_leaves_a_title_alone_when_a_day_word_is_part_of_it(string input)
    {
        var parsed = QuickTaskParser.Parse(input, Wed, []);
        Assert.Equal(input, parsed.Title);
        Assert.Null(parsed.Date);
    }

    [Fact]
    public void Quick_add_finds_the_project_and_the_star()
    {
        var projects = new[]
        {
            new PlanProject { Name = "Databases" },
            new PlanProject { Name = "Data science" },
            new PlanProject { Name = "Web App" },
            new PlanProject { Name = "Old", Archived = true },
        };

        var parsed = QuickTaskParser.Parse("ERD #webapp friday !", Wed, projects);
        Assert.Equal(("ERD", projects[2].Id, true), (parsed.Title, parsed.ProjectId, parsed.Starred));
        Assert.Equal(new DateOnly(2026, 12, 4), parsed.Date);

        Assert.Equal(projects[0].Id, QuickTaskParser.Parse("Normalise #databases", Wed, projects).ProjectId);
        Assert.Null(QuickTaskParser.Parse("Ambiguous #data", Wed, projects).ProjectId); // two projects start with it
        Assert.Equal("Tag #old", QuickTaskParser.Parse("Tag #old", Wed, projects).Title); // finished projects aren't offered
        Assert.False(QuickTaskParser.Parse("!", Wed, projects).Starred); // a lone ! is the title
    }

    // ---------------------------------------------------------------- Sync

    [Fact]
    public void Plan_data_travels_with_the_account_and_counts_as_user_data()
    {
        foreach (var collection in PlannerStore.Collections)
        {
            Assert.Contains(collection, SyncCollections.Documents);
            Assert.True(SyncCollections.IsAcceptedByServer(collection));
        }

        Assert.True(SyncCollections.IsAcceptedByServer("somethingnew"));
        Assert.False(SyncCollections.IsAcceptedByServer("_outbox"));
        Assert.False(SyncCollections.IsAcceptedByServer("alarmruntime"));
        Assert.False(SyncCollections.IsAcceptedByServer("Bad Name"));
    }

    [Fact]
    public async Task An_event_knows_how_many_of_its_tasks_are_done()
    {
        var first = await _planner.SaveTaskAsync(new PlanTask { Title = "Bring laptop", EventId = "shift-1", Date = Wed });
        await _planner.SaveTaskAsync(new PlanTask { Title = "Ask about X", EventId = "shift-1", Date = Wed });
        await _planner.SaveTaskAsync(new PlanTask { Title = "Hand in", EventId = "class-1", Date = Wed });
        await AddAsync("No event", Wed);
        await _planner.SetDoneAsync(first.Id, true);

        var tallies = _planner.EventTasks();
        Assert.Equal(["class-1", "shift-1"], tallies.Keys.Order());
        Assert.Equal(new TaskTally(1, 2), tallies["shift-1"]);
        Assert.False(tallies["shift-1"].AllDone);
        Assert.Equal(tallies["shift-1"], _planner.EventTasks("shift-1"));

        foreach (var t in _planner.ForEvent("shift-1"))
        {
            await _planner.SetDoneAsync(t.Id, true);
        }

        Assert.True(_planner.EventTasks("shift-1").AllDone);
        Assert.False(_planner.EventTasks("elsewhere").Any);
        Assert.False(_planner.EventTasks("elsewhere").AllDone);
    }

    [Fact]
    public async Task Every_plan_document_carries_updatedAt_for_newest_wins()
    {
        await _planner.EnsureLoadedAsync();
        var project = await _planner.SaveProjectAsync(new PlanProject { Name = "P" });
        await AddAsync("T", project: project.Id);
        await _planner.SaveNoteAsync(new PlanNote { Title = "N" });
        var routine = await _planner.SaveRoutineAsync(new Routine { Name = "R", Items = [new RoutineItem { Text = "x" }] });
        await _planner.SetCheckedAsync(routine.Id, Wed, routine.Items[0].Id, true);
        await _planner.SaveSprintAsync(new Sprint { ProjectId = project.Id, Name = "S", Start = Wed, End = Wed.AddDays(13) });

        foreach (var collection in PlannerStore.Collections)
        {
            var json = Assert.Single(await _storage.GetAllAsync(collection));
            Assert.Contains("\"updatedAt\":", json, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Today_shows_pinned_notes_first_then_the_latest_general_notes()
    {
        await _planner.EnsureLoadedAsync();
        var project = await _planner.SaveProjectAsync(new PlanProject { Name = "Thesis" });
        var archived = await _planner.SaveProjectAsync(new PlanProject { Name = "Old", Archived = true });
        await _planner.SaveNoteAsync(new PlanNote { Title = "old general" });
        _clock.Advance(TimeSpan.FromMinutes(1));
        await _planner.SaveNoteAsync(new PlanNote { Title = "project, not pinned", ProjectId = project.Id });
        await _planner.SaveNoteAsync(new PlanNote { Title = "pinned project", ProjectId = project.Id, Pinned = true });
        await _planner.SaveNoteAsync(new PlanNote { Title = "pinned in archived", ProjectId = archived.Id, Pinned = true });
        _clock.Advance(TimeSpan.FromMinutes(1));
        await _planner.SaveNoteAsync(new PlanNote { Title = "new general" });

        Assert.Equal(["pinned project", "new general", "old general"], _planner.NotesForToday(10).Select(n => n.Title));
        Assert.Equal(["pinned project", "new general"], _planner.NotesForToday(2).Select(n => n.Title));
        Assert.Empty(_planner.NotesForToday(0));
    }

    [Fact]
    public async Task A_tick_saved_while_sync_reloads_the_plan_is_not_lost()
    {
        var storage = new PausingStore(new InMemoryKeyValueStore());
        var planner = new PlannerStore(storage, _clock);
        var task = await planner.SaveTaskAsync(new PlanTask { Title = "Hand in report", Date = Wed });

        // The reload has read the tasks (not yet ticked) and is still reading the rest when the tick is saved.
        storage.PauseAt = PlannerStore.ProjectsCollection;
        var reload = planner.ReloadAsync();
        await storage.Paused.Task;
        await planner.SetDoneAsync(task.Id, true);
        storage.Resume();
        await reload;

        Assert.True(planner.GetTask(task.Id)!.IsDone);
    }

    /// <summary>Holds the first read of one collection until <see cref="Resume"/>; writes go straight through.</summary>
    private sealed class PausingStore(IKeyValueStore inner) : IKeyValueStore
    {
        private readonly TaskCompletionSource _resume = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public string? PauseAt { get; set; }

        public TaskCompletionSource Paused { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void Resume() => _resume.TrySetResult();

        public async Task<IReadOnlyList<string>> GetAllAsync(string collection)
        {
            if (collection == PauseAt)
            {
                PauseAt = null;
                Paused.TrySetResult();
                await _resume.Task;
            }

            return await inner.GetAllAsync(collection);
        }

        public Task<IReadOnlyList<KeyValuePair<string, string>>> GetEntriesAsync(string collection) => inner.GetEntriesAsync(collection);

        public Task WriteAsync(string collection, IReadOnlyList<KeyValuePair<string, string>> puts, IReadOnlyList<string> deletes) =>
            inner.WriteAsync(collection, puts, deletes);
    }
}
