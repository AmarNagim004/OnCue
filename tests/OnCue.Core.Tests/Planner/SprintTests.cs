using Microsoft.Extensions.Time.Testing;
using OnCue.Core.Accounts;
using OnCue.Core.Planner;
using OnCue.Core.Storage;
using static OnCue.Core.Tests.Fixtures;

namespace OnCue.Core.Tests.Planner;

/// <summary>Sprints of professional projects: planning, one running at a time, closing, burndown and velocity.</summary>
public sealed class SprintTests
{
    // Monday 30 November 2026, 09:00 in Amsterdam.
    private static readonly DateOnly Mon = new(2026, 11, 30);
    private readonly FakeTimeProvider _clock = new(Ams(2026, 11, 30, 9));
    private readonly InMemoryKeyValueStore _storage = new();
    private readonly PlannerStore _planner;

    public SprintTests()
    {
        _clock.SetLocalTimeZone(Amsterdam);
        _planner = new PlannerStore(_storage, _clock);
    }

    private DateOnly Today => DateOnly.FromDateTime(_clock.GetLocalNow().DateTime);

    private async Task<(PlanProject Project, Sprint Sprint, PlanTask[] Tasks)> PlannedAsync(params int?[] points)
    {
        var project = await _planner.SaveProjectAsync(new PlanProject { Name = "App", Mode = ProjectMode.Professional });
        var tasks = new List<PlanTask>();
        foreach (var p in points)
        {
            tasks.Add(await _planner.SaveTaskAsync(new PlanTask { Title = $"T{tasks.Count}", ProjectId = project.Id, Points = p }));
        }

        var sprint = await _planner.SaveSprintAsync(new Sprint { ProjectId = project.Id, Name = "Sprint 1", Start = Mon, End = Mon.AddDays(4) });
        await _planner.SetSprintTasksAsync(sprint.Id, tasks.Select(t => t.Id).ToHashSet());
        return (project, sprint, tasks.ToArray());
    }

    [Fact]
    public async Task Planning_picks_tasks_and_only_one_sprint_runs_at_a_time()
    {
        var (project, sprint, tasks) = await PlannedAsync(3, 5, null);
        Assert.Equal(3, _planner.InSprint(sprint.Id).Count);

        // Re-planning drops what was unticked.
        await _planner.SetSprintTasksAsync(sprint.Id, new HashSet<Guid> { tasks[0].Id, tasks[1].Id });
        Assert.Null(_planner.GetTask(tasks[2].Id)!.SprintId);

        Assert.NotNull(await _planner.StartSprintAsync(sprint.Id));
        Assert.Equal(sprint.Id, _planner.ActiveSprint(project.Id)!.Id);

        var second = await _planner.SaveSprintAsync(new Sprint { ProjectId = project.Id, Name = "Sprint 2", Start = Mon.AddDays(7), End = Mon.AddDays(11) });
        Assert.Null(await _planner.StartSprintAsync(second.Id));
    }

    [Fact]
    public async Task Closing_keeps_the_finished_and_hands_the_rest_to_the_backlog_or_the_next_sprint()
    {
        var (project, sprint, tasks) = await PlannedAsync(3, 5, 2);
        await _planner.StartSprintAsync(sprint.Id);
        await _planner.SetDoneAsync(tasks[0].Id, true);
        var next = await _planner.SaveSprintAsync(new Sprint { ProjectId = project.Id, Name = "Sprint 2", Start = Mon.AddDays(7), End = Mon.AddDays(11) });

        var closed = await _planner.CloseSprintAsync(sprint.Id, next.Id);
        Assert.True(closed!.IsClosed);
        Assert.Null(_planner.ActiveSprint(project.Id));
        Assert.Equal([tasks[0].Id], _planner.InSprint(sprint.Id).Select(t => t.Id));
        Assert.Equal(2, _planner.InSprint(next.Id).Count);
        Assert.Equal((3.0, true), SprintMath.Velocity(_planner.InSprint(sprint.Id)));

        // Closing to the backlog.
        await _planner.StartSprintAsync(next.Id);
        await _planner.CloseSprintAsync(next.Id, null);
        Assert.All(_planner.InProject(project.Id).Where(t => !t.IsDone), t => Assert.Null(t.SprintId));
    }

    [Fact]
    public async Task The_burndown_counts_points_down_by_the_day_they_were_finished()
    {
        var (_, sprint, tasks) = await PlannedAsync(3, 5, 2);
        await _planner.StartSprintAsync(sprint.Id);
        await _planner.SetDoneAsync(tasks[0].Id, true);          // Monday: 3
        _clock.Advance(TimeSpan.FromDays(2));
        await _planner.SetDoneAsync(tasks[1].Id, true);          // Wednesday: 5

        var b = SprintMath.Of(_planner.GetSprint(sprint.Id)!, _planner.InSprint(sprint.Id), Today, Amsterdam);
        Assert.True(b.InPoints);
        Assert.Equal(10, b.Total);
        Assert.Equal([7.0, 7.0, 2.0, null, null], b.Days.Select(d => d.Remaining));
        Assert.Equal([10.0, 7.5, 5.0, 2.5, 0.0], b.Days.Select(d => d.Ideal));
        Assert.Equal(2, b.Remaining);
        Assert.Equal(3, SprintMath.DaysLeft(sprint, Today));
    }

    [Fact]
    public async Task Without_estimates_the_burndown_counts_tasks()
    {
        var (_, sprint, tasks) = await PlannedAsync(null, null);
        await _planner.SetDoneAsync(tasks[1].Id, true);
        var b = SprintMath.Of(sprint, _planner.InSprint(sprint.Id), Today, Amsterdam);
        Assert.False(b.InPoints);
        Assert.Equal(2, b.Total);
        Assert.Equal(1, b.Days[0].Remaining);
    }

    [Fact]
    public async Task Deleting_a_project_takes_its_sprints_and_undo_brings_them_back()
    {
        var (project, sprint, _) = await PlannedAsync(1);
        var removed = (await _planner.DeleteProjectAsync(project.Id))!.Value;
        Assert.Empty(_planner.SprintsOf(project.Id));

        await _planner.RestoreAsync(removed.Tasks, removed.Notes, removed.Project, removed.Sprints);
        Assert.Equal(sprint.Id, _planner.SprintsOf(project.Id).Single().Id);
        Assert.Single(_planner.InSprint(sprint.Id));
    }

    [Fact]
    public void Sprints_sync_with_the_account_and_default_to_two_weeks_after_the_last()
    {
        Assert.Contains(PlannerStore.SprintsCollection, SyncCollections.Documents);
        Assert.Contains(PlannerStore.SprintsCollection, PlannerStore.Collections);

        var last = new Sprint { Start = Mon, End = Mon.AddDays(13) };
        Assert.Equal((Mon.AddDays(14), Mon.AddDays(27)), SprintMath.NextDates([last], Mon));
        Assert.Equal((Mon, Mon.AddDays(13)), SprintMath.NextDates([], Mon));
    }
}
