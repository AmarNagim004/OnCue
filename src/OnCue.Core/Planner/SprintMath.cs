namespace OnCue.Core.Planner;

/// <summary>One day of a burndown: what was left at the end of it (null for days still to come) and the ideal line.</summary>
public sealed record BurndownDay(DateOnly Day, double? Remaining, double Ideal);

/// <summary>
/// A sprint's burndown. Counts story points when any task in the sprint has them (unestimated tasks count 0),
/// otherwise tasks.
/// </summary>
public sealed record Burndown(IReadOnlyList<BurndownDay> Days, double Total, double Done, bool InPoints)
{
    public double Remaining => Total - Done;
}

/// <summary>Numbers for sprints: the burndown of a running one, the velocity of finished ones.</summary>
public static class SprintMath
{
    /// <summary>Weight of a task in a sprint: its points, or 1 when the sprint counts tasks.</summary>
    public static double Weight(PlanTask t, bool inPoints) => inPoints ? t.Points ?? 0 : 1;

    public static bool CountsPoints(IEnumerable<PlanTask> sprintTasks) => sprintTasks.Any(t => t.Points is > 0);

    /// <summary>
    /// The burndown of <paramref name="sprint"/> from its first to its last day. It uses the tasks in the sprint now
    /// (DECISIONS §26: adding or removing tasks mid-sprint isn't replayed; the line shifts with the scope): a task
    /// stops counting on the day it was finished (local time). Days after <paramref name="today"/> have no value.
    /// </summary>
    public static Burndown Of(Sprint sprint, IEnumerable<PlanTask> sprintTasks, DateOnly today, TimeZoneInfo zone)
    {
        var tasks = sprintTasks.ToList();
        var inPoints = CountsPoints(tasks);
        var total = tasks.Sum(t => Weight(t, inPoints));
        var doneOn = tasks
            .Where(t => t.CompletedAt is not null)
            .Select(t => (Day: DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(t.CompletedAt!.Value, zone).DateTime), W: Weight(t, inPoints)))
            .ToList();

        var span = Math.Max(1, sprint.End.DayNumber - sprint.Start.DayNumber);
        var days = new List<BurndownDay>();
        for (var d = sprint.Start; d <= sprint.End; d = d.AddDays(1))
        {
            var ideal = total * (1 - (double)(d.DayNumber - sprint.Start.DayNumber) / span);
            double? remaining = d <= today ? total - doneOn.Where(x => x.Day <= d).Sum(x => x.W) : null;
            days.Add(new BurndownDay(d, remaining, Math.Max(0, ideal)));
        }

        return new Burndown(days, total, doneOn.Sum(x => x.W), inPoints);
    }

    /// <summary>What a closed sprint finished: points when it counted points, otherwise tasks.</summary>
    public static (double Value, bool InPoints) Velocity(IEnumerable<PlanTask> sprintTasks)
    {
        var tasks = sprintTasks.ToList();
        var inPoints = CountsPoints(tasks);
        return (tasks.Where(t => t.IsDone).Sum(t => Weight(t, inPoints)), inPoints);
    }

    /// <summary>Days left in a sprint, today included; 0 once it's past its end.</summary>
    public static int DaysLeft(Sprint sprint, DateOnly today) => Math.Max(0, sprint.End.DayNumber - today.DayNumber + 1);

    /// <summary>A new sprint's default dates: the day after the last one ends (or today), two weeks long.</summary>
    public static (DateOnly Start, DateOnly End) NextDates(IEnumerable<Sprint> projectSprints, DateOnly today)
    {
        var after = projectSprints.Select(s => s.End.AddDays(1)).DefaultIfEmpty(today).Max();
        var start = after < today ? today : after;
        return (start, start.AddDays(13));
    }
}
