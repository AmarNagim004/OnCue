namespace OnCue.Core.Planner;

public enum LaneKind
{
    Backlog,
    Column,
    Finished,
}

/// <summary>One lane of a board: Backlog, one of the project's <see cref="BoardColumn"/>s, or Finished.</summary>
/// <param name="Name">The column's own name; null for Backlog, Finished and a column with the default name (the UI localises those).</param>
public sealed record BoardLane(Guid Id, LaneKind Kind, string? Name)
{
    /// <summary>The "In progress" column every board starts with (shown by its localised name while unnamed).</summary>
    public bool IsInProgress => Id == BoardColumn.InProgress;
}

/// <summary>Count and story points in a lane.</summary>
public readonly record struct LaneTotals(int Count, int Points);

/// <summary>
/// A professional project's board: Backlog → the project's columns → Finished. Which lane a task is in, the order
/// within a lane (manual rank, then priority, then the usual order), and moving a task (drag and drop).
/// </summary>
public static class ProjectBoard
{
    /// <summary>Lane id of Backlog (tasks without a column).</summary>
    public static readonly Guid Backlog = Guid.Empty;

    /// <summary>Lane id of Finished (done tasks).</summary>
    public static readonly Guid Finished = new("f1a15ed0-0000-4000-8000-000000000f1d");

    /// <summary>Ranks are spaced this far apart when a lane is (re)numbered, leaving room to drop between.</summary>
    public const double Step = 1024;

    public static IReadOnlyList<BoardLane> Lanes(PlanProject project) =>
    [
        new(Backlog, LaneKind.Backlog, null),
        .. project.Columns.Select(c => new BoardLane(c.Id, LaneKind.Column, c.Name)),
        new(Finished, LaneKind.Finished, null),
    ];

    /// <summary>The lane a task is in: Finished when done; its column if the project still has it; else Backlog.</summary>
    public static Guid LaneOf(PlanTask task, PlanProject project) =>
        task.IsDone ? Finished
        : task.ColumnId is { } c && project.Columns.Any(x => x.Id == c) ? c
        : Backlog;

    /// <summary>
    /// Open tasks in board order: ranked ones by rank, then the unranked ones (new tasks) by priority (highest first)
    /// and the usual <see cref="PlanOrder"/>.
    /// </summary>
    public static IReadOnlyList<PlanTask> Order(IEnumerable<PlanTask> tasks)
    {
        var list = tasks.ToList();
        var ranked = list.Where(t => t.Rank is not null).OrderBy(t => t.Rank).ThenBy(t => t.CreatedAt);
        var rest = PlanOrder.Sort(list.Where(t => t.Rank is null)).OrderByDescending(t => t.Priority); // stable: keeps PlanOrder within a priority
        return ranked.Concat(rest).ToList();
    }

    /// <summary>
    /// What belongs on the board: everything except the tasks finished in a sprint that's closed, which are in that
    /// sprint's history.
    /// </summary>
    public static IReadOnlyList<PlanTask> WithoutHistory(IEnumerable<PlanTask> projectTasks, IEnumerable<Sprint> projectSprints)
    {
        var closed = projectSprints.Where(s => s.IsClosed).Select(s => s.Id).ToHashSet();
        return projectTasks.Where(t => !(t.IsDone && t.SprintId is { } s && closed.Contains(s))).ToList();
    }

    /// <summary>The tasks of one lane, in the order the board shows them (Finished: the most recently finished first).</summary>
    public static IReadOnlyList<PlanTask> InLane(IEnumerable<PlanTask> projectTasks, PlanProject project, Guid lane)
    {
        var inLane = projectTasks.Where(t => LaneOf(t, project) == lane);
        return lane == Finished ? inLane.OrderByDescending(t => t.CompletedAt).ToList() : Order(inLane);
    }

    public static IReadOnlyDictionary<Guid, LaneTotals> Totals(IEnumerable<PlanTask> projectTasks, PlanProject project)
    {
        var totals = Lanes(project).ToDictionary(l => l.Id, _ => new LaneTotals(0, 0));
        foreach (var t in projectTasks)
        {
            var lane = LaneOf(t, project);
            var now = totals[lane];
            totals[lane] = new LaneTotals(now.Count + 1, now.Points + (t.Points ?? 0));
        }

        return totals;
    }

    /// <summary>
    /// Moves a task into <paramref name="lane"/>, before the task <paramref name="beforeId"/> (null: at the end).
    /// Returns every task that changed: normally just the moved one, with a rank halfway between its new neighbours;
    /// the whole lane when it still had unranked tasks or no room was left between two ranks.
    /// </summary>
    /// <param name="laneTasks">The lane's tasks in board order (<see cref="InLane"/>); the moved task may be among them.</param>
    public static IReadOnlyList<PlanTask> Move(PlanTask task, PlanProject project, Guid lane, IReadOnlyList<PlanTask> laneTasks, Guid? beforeId, DateTimeOffset now)
    {
        if (lane == Finished)
        {
            // Keeps its column, so unticking it later puts it back there. Its place among the finished doesn't matter.
            return [task.IsDone ? task : task with { CompletedAt = now }];
        }

        var moved = task with
        {
            CompletedAt = null,
            ColumnId = lane == Backlog || project.Columns.All(c => c.Id != lane) ? null : lane,
        };

        var others = laneTasks.Where(t => t.Id != task.Id).ToList();
        var index = beforeId is { } b && others.FindIndex(t => t.Id == b) is var i and >= 0 ? i : others.Count;
        var prev = index > 0 ? others[index - 1].Rank : null;
        var next = index < others.Count ? others[index].Rank : null;
        var neighboursRanked = (index == 0 || prev is not null) && (index == others.Count || next is not null);

        if (neighboursRanked)
        {
            double? rank = (prev, next) switch
            {
                (null, null) => Step,
                (null, { } n) => n - Step,
                ({ } p, null) => p + Step,
                ({ } p, { } n) when n - p > 1e-6 => p + (n - p) / 2,
                _ => null,
            };
            if (rank is { } r)
            {
                return [moved with { Rank = r }];
            }
        }

        // Number the whole lane in its current order, the moved task in its new place.
        others.Insert(index, moved);
        var changed = new List<PlanTask>();
        for (var k = 0; k < others.Count; k++)
        {
            var t = others[k];
            var rank = (k + 1) * Step;
            if (t.Id == task.Id || t.Rank != rank)
            {
                changed.Add(t with { Rank = rank });
            }
        }

        return changed;
    }

    /// <summary>The lane after the task's (the quick "→" on a card): Backlog → first column → … → Finished.</summary>
    public static Guid NextLane(PlanTask task, PlanProject project)
    {
        var lanes = Lanes(project);
        var at = lanes.ToList().FindIndex(l => l.Id == LaneOf(task, project));
        return lanes[Math.Min(at + 1, lanes.Count - 1)].Id;
    }

    /// <summary>The story-point scale.</summary>
    public static readonly IReadOnlyList<int> PointScale = [1, 2, 3, 5, 8, 13, 21];
}
