using System.Text.Json;
using Microsoft.Extensions.Time.Testing;
using OnCue.Core.Calendars;
using OnCue.Core.Calendars.Sync;
using OnCue.Core.Planner;
using OnCue.Core.Storage;
using static OnCue.Core.Tests.Fixtures;

namespace OnCue.Core.Tests.Planner;

/// <summary>Project tags, the project filter, and unfinished tasks going back to their project after the day.</summary>
public sealed class PlanRolloverTests
{
    // Wednesday 2 December 2026, 09:00 in Amsterdam.
    private static readonly DateOnly Wed = new(2026, 12, 2);
    private readonly FakeTimeProvider _clock = new(Ams(2026, 12, 2, 9));
    private readonly InMemoryKeyValueStore _storage = new();
    private readonly PlannerStore _planner;
    private readonly CalendarStore _calendar;
    private static readonly Guid School = Guid.NewGuid();
    private static readonly Guid Work = Guid.NewGuid();

    public PlanRolloverTests()
    {
        _clock.SetLocalTimeZone(Amsterdam);
        _planner = new PlannerStore(_storage, _clock);
        _calendar = new CalendarStore(_storage, new InMemorySecureStore());
    }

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

    private static CalendarEvent Event(Guid source, string key, DateTimeOffset start, double hours, string title, string? course = null) => new()
    {
        SourceId = source,
        Key = key,
        SeriesKey = title,
        Title = title,
        Start = start,
        End = start.AddHours(hours),
        CourseCode = course,
    };

    private Task<PlanTask> AddAsync(string title, DateOnly? date, Guid? project, string? eventId = null) =>
        _planner.SaveTaskAsync(new PlanTask { Title = title, Date = date, ProjectId = project, EventId = eventId });

    private (IReadOnlyList<PlanTask> Due, DateTimeOffset? Next) Plan() =>
        PlanRollover.Plan(_planner.Tasks, _planner.GetProject, _calendar, _clock.GetUtcNow(), Amsterdam);

    // ---------------------------------------------------------------- Tags and filter

    [Fact]
    public async Task Tags_are_cleaned_deduplicated_and_listed_most_used_first()
    {
        await _planner.EnsureLoadedAsync();
        await _planner.SaveProjectAsync(new PlanProject { Name = "Databases", Tags = ["  School ", "#school", "", "Year   2"] });
        await _planner.SaveProjectAsync(new PlanProject { Name = "Thesis", Tags = ["SCHOOL"] });
        await _planner.SaveProjectAsync(new PlanProject { Name = "Shop", Tags = ["Work", new string('x', 40)] });

        Assert.Equal(["School", "Year 2"], _planner.Projects[0].Tags);
        Assert.Equal(PlanTags.MaxLength, _planner.Projects[2].Tags[1].Length);
        Assert.Equal("School", _planner.Tags[0]);
        Assert.Equal(4, _planner.Tags.Count);
        Assert.True(PlanTags.Has(_planner.Projects[1], "school"));
        Assert.Equal(PlanTags.MaxPerProject, PlanTags.Normalize(Enumerable.Range(0, 20).Select(i => $"t{i}")).Count);
    }

    [Fact]
    public async Task A_tag_lists_the_tasks_of_its_active_projects_board_lanes_included()
    {
        await _planner.EnsureLoadedAsync();
        var shop = await _planner.SaveProjectAsync(new PlanProject { Name = "Shop", Tags = ["Work"] });
        var ops = await _planner.SaveProjectAsync(new PlanProject { Name = "Ops", Tags = ["work", "Side"], Mode = ProjectMode.Professional });
        var old = await _planner.SaveProjectAsync(new PlanProject { Name = "Old job", Tags = ["Work"], Archived = true });
        var thesis = await _planner.SaveProjectAsync(new PlanProject { Name = "Thesis", Tags = ["School"] });
        var a = await _planner.SaveTaskAsync(new PlanTask { Title = "Order stock", ProjectId = shop.Id });
        var b = await _planner.SaveTaskAsync(new PlanTask { Title = "Scales", ProjectId = ops.Id, ColumnId = Guid.NewGuid(), Date = new DateOnly(2026, 12, 6) });
        var c = await _planner.SaveTaskAsync(new PlanTask { Title = "Done one", ProjectId = ops.Id, CompletedAt = _clock.GetUtcNow() });
        await _planner.SaveTaskAsync(new PlanTask { Title = "Archived", ProjectId = old.Id });
        await _planner.SaveTaskAsync(new PlanTask { Title = "Chapter 1", ProjectId = thesis.Id });
        await _planner.SaveTaskAsync(new PlanTask { Title = "No project" });

        Assert.Equal(new HashSet<Guid> { a.Id, b.Id, c.Id }, _planner.WithTag("WORK").Select(t => t.Id).ToHashSet());
        Assert.Empty(_planner.WithTag("Nope"));
    }

    [Fact]
    public async Task Projects_filter_by_tag_and_by_calendar_including_text_links()
    {
        await EventsAsync(
            Event(School, "db", Ams(2026, 12, 3, 9), 2, "Databases", "INFDB01"),
            Event(Work, "shift", Ams(2026, 12, 4, 9), 8, "Shift"));
        await _planner.EnsureLoadedAsync();
        var byCalendar = await _planner.SaveProjectAsync(new PlanProject { Name = "School stuff", CalendarId = School, Tags = ["School"] });
        var byText = await _planner.SaveProjectAsync(new PlanProject { Name = "Databases", Match = "INFDB01", Tags = ["School"] });
        var work = await _planner.SaveProjectAsync(new PlanProject { Name = "Shop", CalendarId = Work, Tags = ["Work"] });
        var loose = await _planner.SaveProjectAsync(new PlanProject { Name = "Garden" });

        var calendars = ProjectFilter.CalendarsOf(_planner.Projects, _calendar, _clock.GetUtcNow(), Amsterdam);
        IReadOnlyList<Guid> Pick(ProjectFilter f) => _planner.Projects.Where(p => f.Matches(p, calendars[p.Id])).Select(p => p.Id).ToList();

        Assert.Equal([byCalendar.Id, byText.Id, work.Id, loose.Id], Pick(ProjectFilter.None));
        Assert.Equal([byCalendar.Id, byText.Id], Pick(new ProjectFilter(Tag: "school")));
        Assert.Equal([byCalendar.Id, byText.Id], Pick(new ProjectFilter(CalendarId: School)));
        Assert.Equal([work.Id], Pick(new ProjectFilter(CalendarId: Work)));
        Assert.Empty(Pick(new ProjectFilter("School", Work)));
    }

    [Fact]
    public void A_project_saved_before_tags_and_carry_over_reads_with_both()
    {
        var old = JsonSerializer.Deserialize("""{"id":"6f1c1f7e-8a5e-4d0f-9d0c-0e7e5c3b1a11","name":"Old","color":"iris"}""", CoreJson.Default.PlanProject)!;
        Assert.True(old.CarriesOver);
        Assert.Empty(old.Tags);

        var keep = old with { StayOverdue = true, Tags = ["School"] };
        var json = JsonSerializer.Serialize(keep, CoreJson.Default.PlanProject);
        Assert.DoesNotContain("carriesOver", json, StringComparison.Ordinal);
        var back = JsonSerializer.Deserialize(json, CoreJson.Default.PlanProject)!;
        Assert.False(back.CarriesOver);
        Assert.Equal(["School"], back.Tags);
    }

    // ---------------------------------------------------------------- Carry over

    [Fact]
    public async Task An_unfinished_todo_goes_back_to_its_project_when_the_school_day_ends()
    {
        await EventsAsync(
            Event(School, "a", Ams(2026, 12, 2, 9), 2, "Databases", "INFDB01"),
            Event(School, "b", Ams(2026, 12, 2, 13), 2, "Networks", "INFNW01"));
        await _planner.EnsureLoadedAsync();
        var project = await _planner.SaveProjectAsync(new PlanProject { Name = "Databases", Match = "INFDB01" });
        var school = await _planner.SaveProjectAsync(new PlanProject { Name = "School", CalendarId = School, Match = "INFNW01" });
        var task = await AddAsync("Ask about the ERD", Wed, project.Id);
        var other = await AddAsync("Print the reader", Wed, school.Id);

        // Linked to a calendar: the day runs until that calendar's last event (15:00), whatever the match text.
        // Linked by text only: until the last matching event (11:00).
        Assert.Equal(Ams(2026, 12, 2, 11), PlanRollover.DayEnd(task, project, _calendar, Amsterdam));
        Assert.Equal(Ams(2026, 12, 2, 15), PlanRollover.DayEnd(other, school, _calendar, Amsterdam));

        _clock.SetUtcNow(Ams(2026, 12, 2, 12));
        var (due, next) = Plan();
        Assert.Equal(task.Id, Assert.Single(due).Id);
        Assert.Equal(Ams(2026, 12, 2, 15), next);

        Assert.Single(await _planner.CarryOverAsync(due));
        var moved = _planner.GetTask(task.Id)!;
        Assert.Null(moved.Date);
        Assert.Equal(Wed, moved.CarriedOverFrom);
        Assert.DoesNotContain(_planner.OpenForToday(Wed), t => t.Id == task.Id);
        Assert.Contains(_planner.InProject(project.Id), t => t.Id == task.Id);
        Assert.Equal(0, _planner.ProgressOf(project.Id, Wed, Amsterdam).Overdue);

        // Planned again: no longer "back from Wednesday".
        var replanned = await _planner.SaveTaskAsync(moved with { Date = Wed.AddDays(1) });
        Assert.Null(replanned.CarriedOverFrom);
    }

    [Fact]
    public async Task Without_events_the_day_ends_at_midnight_and_only_projects_with_carry_over_move()
    {
        await _planner.EnsureLoadedAsync();
        var garden = await _planner.SaveProjectAsync(new PlanProject { Name = "Garden" });
        var keep = await _planner.SaveProjectAsync(new PlanProject { Name = "Taxes", StayOverdue = true });
        var a = await AddAsync("Water plants", Wed, garden.Id);
        await AddAsync("File return", Wed, keep.Id);
        await AddAsync("Call mom", Wed, null);
        await AddAsync("Buy seeds", Wed.AddDays(1), garden.Id);
        var done = await AddAsync("Mow", Wed, garden.Id);
        await _planner.SetDoneAsync(done.Id, true);

        _clock.SetUtcNow(Ams(2026, 12, 2, 23, 59));
        var (none, next) = Plan();
        Assert.Empty(none);
        Assert.Equal(Ams(2026, 12, 3), next);

        _clock.SetUtcNow(Ams(2026, 12, 3, 0, 1));
        var due = Plan().Due;
        Assert.Equal(a.Id, Assert.Single(due).Id);
    }

    [Fact]
    public async Task A_night_shift_keeps_its_todos_until_it_ends_the_next_morning()
    {
        await EventsAsync(Event(Work, "night", Ams(2026, 12, 2, 22), 8, "Night shift"));
        await _planner.EnsureLoadedAsync();
        var work = await _planner.SaveProjectAsync(new PlanProject { Name = "Work", CalendarId = Work });
        var shift = _calendar.EventsBetween(Ams(2026, 12, 2), Ams(2026, 12, 3), Amsterdam).Single();
        var task = await AddAsync("Hand over keys", Wed, work.Id, shift.Id);

        Assert.Equal(Ams(2026, 12, 3, 6), PlanRollover.DayEnd(task, work, _calendar, Amsterdam));
        _clock.SetUtcNow(Ams(2026, 12, 3, 5));
        Assert.Empty(Plan().Due);
        _clock.SetUtcNow(Ams(2026, 12, 3, 6));
        var moved = Assert.Single(Plan().Due);
        Assert.Null(moved.EventId);
        Assert.Equal(Wed, moved.CarriedOverFrom);
    }

    [Fact]
    public async Task A_todo_ticked_off_in_the_meantime_is_not_carried_over()
    {
        await _planner.EnsureLoadedAsync();
        var garden = await _planner.SaveProjectAsync(new PlanProject { Name = "Garden" });
        var task = await AddAsync("Water plants", Wed.AddDays(-1), garden.Id);
        var due = Plan().Due;
        await _planner.SetDoneAsync(task.Id, true);

        Assert.Empty(await _planner.CarryOverAsync(due));
        Assert.Equal(Wed.AddDays(-1), _planner.GetTask(task.Id)!.Date);
    }

    [Fact]
    public async Task The_service_moves_todos_at_start_and_when_the_day_ends()
    {
        await EventsAsync(Event(Work, "day", Ams(2026, 12, 2, 9), 8, "Shift"));
        await _planner.EnsureLoadedAsync();
        var work = await _planner.SaveProjectAsync(new PlanProject { Name = "Work", CalendarId = Work, Tags = ["Work"] });
        var yesterday = await AddAsync("Old one", Wed.AddDays(-1), work.Id);
        var today = await AddAsync("Ask about rota", Wed, work.Id);

        using var service = new PlanRolloverService(_planner, _calendar, _clock);
        var moved = 0;
        service.CarriedOver += n => moved += n;
        service.Start();
        _clock.Advance(TimeSpan.FromSeconds(2));
        await WaitForAsync(() => _planner.GetTask(yesterday.Id)!.Date is null);
        Assert.Equal(Wed, _planner.GetTask(today.Id)!.Date);

        // The shift ends at 17:00.
        _clock.SetUtcNow(Ams(2026, 12, 2, 17).AddSeconds(2));
        await WaitForAsync(() => _planner.GetTask(today.Id)!.Date is null);
        Assert.Equal(2, moved);
    }

    private static async Task WaitForAsync(Func<bool> condition)
    {
        for (var i = 0; i < 200 && !condition(); i++)
        {
            await Task.Delay(10);
        }

        Assert.True(condition());
    }
}
