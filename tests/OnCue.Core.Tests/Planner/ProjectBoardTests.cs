using System.Text.Json;
using Microsoft.Extensions.Time.Testing;
using OnCue.Core.Planner;
using OnCue.Core.Storage;
using static OnCue.Core.Tests.Fixtures;

namespace OnCue.Core.Tests.Planner;

/// <summary>Professional projects: the board's lanes, ordering and drag and drop.</summary>
public sealed class ProjectBoardTests
{
    private readonly FakeTimeProvider _clock = new(Ams(2026, 12, 2, 9));
    private readonly InMemoryKeyValueStore _storage = new();
    private readonly PlannerStore _planner;
    private static readonly Guid Review = Guid.NewGuid();

    public ProjectBoardTests()
    {
        _clock.SetLocalTimeZone(Amsterdam);
        _planner = new PlannerStore(_storage, _clock);
    }

    private Task<PlanProject> ProjectAsync() => _planner.SaveProjectAsync(new PlanProject
    {
        Name = "App",
        Mode = ProjectMode.Professional,
        Columns = [new BoardColumn { Id = BoardColumn.InProgress }, new BoardColumn { Id = Review, Name = "Review" }],
    });

    private async Task<PlanTask> AddAsync(PlanProject p, string title, TaskPriority priority = TaskPriority.None)
    {
        _clock.Advance(TimeSpan.FromMinutes(1));
        return await _planner.SaveTaskAsync(new PlanTask { Title = title, ProjectId = p.Id, Priority = priority });
    }

    private IEnumerable<string> Lane(PlanProject p, Guid lane) =>
        ProjectBoard.InLane(_planner.InProject(p.Id), p, lane).Select(t => t.Title);

    [Fact]
    public void A_project_from_before_boards_is_standard_with_an_in_progress_column()
    {
        var project = JsonSerializer.Deserialize("""{"id":"6f1c0f5e-8d0a-4c4e-9a43-2b1f5a0d9e11","name":"Old"}""", CoreJson.Default.PlanProject)!;
        Assert.Equal(ProjectMode.Standard, project.Mode);
        Assert.Equal([BoardColumn.InProgress], project.Columns.Select(c => c.Id));
        Assert.Equal([LaneKind.Backlog, LaneKind.Column, LaneKind.Finished], ProjectBoard.Lanes(project).Select(l => l.Kind));

        var task = JsonSerializer.Deserialize("""{"id":"7f1c0f5e-8d0a-4c4e-9a43-2b1f5a0d9e11","title":"Old","projectId":"6f1c0f5e-8d0a-4c4e-9a43-2b1f5a0d9e11"}""", CoreJson.Default.PlanTask)!;
        Assert.Equal(ProjectBoard.Backlog, ProjectBoard.LaneOf(task, project));
        Assert.Equal(TaskPriority.None, task.Priority);
        Assert.Null(task.Points);
    }

    [Fact]
    public async Task New_tasks_land_in_the_backlog_by_priority_then_the_usual_order()
    {
        var p = await ProjectAsync();
        await AddAsync(p, "Low", TaskPriority.Low);
        await AddAsync(p, "Plain");
        await AddAsync(p, "Urgent", TaskPriority.Urgent);
        await AddAsync(p, "High", TaskPriority.High);

        Assert.Equal(["Urgent", "High", "Low", "Plain"], Lane(p, ProjectBoard.Backlog));
    }

    [Fact]
    public async Task Dragging_ranks_between_neighbours_and_moves_between_lanes()
    {
        var p = await ProjectAsync();
        var a = await AddAsync(p, "A");
        var b = await AddAsync(p, "B");
        var c = await AddAsync(p, "C");

        // The first drag into an unranked lane numbers the whole lane.
        await _planner.MoveTaskAsync(c.Id, ProjectBoard.Backlog, a.Id);
        Assert.Equal(["C", "A", "B"], Lane(p, ProjectBoard.Backlog));
        Assert.All(_planner.InProject(p.Id), t => Assert.NotNull(t.Rank));

        // After that a drop only rewrites the moved task.
        var before = _planner.InProject(p.Id).ToDictionary(t => t.Id, t => t.UpdatedAt);
        _clock.Advance(TimeSpan.FromMinutes(1));
        await _planner.MoveTaskAsync(b.Id, ProjectBoard.Backlog, a.Id);
        Assert.Equal(["C", "B", "A"], Lane(p, ProjectBoard.Backlog));
        Assert.Equal([b.Id], _planner.InProject(p.Id).Where(t => t.UpdatedAt != before[t.Id]).Select(t => t.Id));

        // Into a column, then to the end of Review.
        await _planner.MoveTaskAsync(a.Id, BoardColumn.InProgress, null);
        await _planner.MoveTaskAsync(c.Id, Review, null);
        Assert.Equal(["B"], Lane(p, ProjectBoard.Backlog));
        Assert.Equal(["A"], Lane(p, BoardColumn.InProgress));
        Assert.Equal(["C"], Lane(p, Review));
    }

    [Fact]
    public async Task Finished_is_done_and_unticking_returns_the_task_to_its_column()
    {
        var p = await ProjectAsync();
        var t = await AddAsync(p, "Ship");
        await _planner.MoveTaskAsync(t.Id, Review, null);

        await _planner.MoveTaskAsync(t.Id, ProjectBoard.Finished, null);
        Assert.True(_planner.GetTask(t.Id)!.IsDone);
        Assert.Equal(["Ship"], Lane(p, ProjectBoard.Finished));

        await _planner.SetDoneAsync(t.Id, false);
        Assert.Equal(["Ship"], Lane(p, Review));

        // Ticking it off anywhere (Today, the list) also finishes it on the board.
        await _planner.SetDoneAsync(t.Id, true);
        Assert.Equal(ProjectBoard.Finished, ProjectBoard.LaneOf(_planner.GetTask(t.Id)!, p));

        // Dragging out of Finished opens it again.
        await _planner.MoveTaskAsync(t.Id, BoardColumn.InProgress, null);
        Assert.False(_planner.GetTask(t.Id)!.IsDone);
        Assert.Equal(["Ship"], Lane(p, BoardColumn.InProgress));
    }

    [Fact]
    public async Task A_removed_column_falls_back_to_the_backlog_or_hands_its_tasks_on()
    {
        var p = await ProjectAsync();
        var t = await AddAsync(p, "Test");
        var u = await AddAsync(p, "Docs");
        await _planner.MoveTaskAsync(t.Id, Review, null);
        await _planner.MoveTaskAsync(u.Id, Review, null);

        var without = await _planner.SaveProjectAsync(p with { Columns = [new BoardColumn { Id = BoardColumn.InProgress }] });
        Assert.Equal(["Test", "Docs"], Lane(without, ProjectBoard.Backlog)); // still ranked from the drag

        await _planner.MoveColumnTasksAsync(p.Id, Review, BoardColumn.InProgress);
        Assert.Equal(2, ProjectBoard.InLane(_planner.InProject(p.Id), without, BoardColumn.InProgress).Count);
    }

    [Fact]
    public async Task Totals_count_tasks_and_points_per_lane_and_next_lane_steps_along()
    {
        var p = await ProjectAsync();
        var a = await _planner.SaveTaskAsync((await AddAsync(p, "A")) with { Points = 3 });
        await _planner.SaveTaskAsync((await AddAsync(p, "B")) with { Points = 5 });
        await _planner.MoveTaskAsync(a.Id, BoardColumn.InProgress, null);

        var totals = ProjectBoard.Totals(_planner.InProject(p.Id), p);
        Assert.Equal(new LaneTotals(1, 5), totals[ProjectBoard.Backlog]);
        Assert.Equal(new LaneTotals(1, 3), totals[BoardColumn.InProgress]);
        Assert.Equal(new LaneTotals(0, 0), totals[ProjectBoard.Finished]);

        Assert.Equal(Review, ProjectBoard.NextLane(_planner.GetTask(a.Id)!, p));
    }

    [Fact]
    public async Task A_carried_over_task_keeps_its_column_and_priority()
    {
        var p = await ProjectAsync();
        var t = await _planner.SaveTaskAsync((await AddAsync(p, "Standup notes", TaskPriority.High)) with { Date = new DateOnly(2026, 12, 1), Points = 2 });
        await _planner.MoveTaskAsync(t.Id, Review, null);

        var carried = PlanRollover.Carry(_planner.GetTask(t.Id)!);
        Assert.Null(carried.Date);
        Assert.Equal(Review, carried.ColumnId);
        Assert.Equal(TaskPriority.High, carried.Priority);
        Assert.Equal(2, carried.Points);
    }
}
