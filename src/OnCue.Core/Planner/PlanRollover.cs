using OnCue.Core.Calendars;
using OnCue.Core.Storage;

namespace OnCue.Core.Planner;

/// <summary>
/// Unfinished tasks go back to their project once their day is over, instead of piling up as overdue on Today.
/// Only tasks in a project (unless it's set to <see cref="PlanProject.StayOverdue"/>); tasks without a project stay overdue (they
/// have nowhere to go back to), and so do repeating ones (they come back on their own).
/// <para>
/// "The day is over" is the end of the work/school day: the latest end of the task's own event and of the project's
/// events that day (all events of its calendar, or the matching ones when it's linked by text only). Without any
/// such event it's midnight. A night shift therefore keeps its tasks until the shift ends the next morning.
/// </para>
/// </summary>
public static class PlanRollover
{
    /// <summary>The tasks whose day is over, as they should be saved, and when the next one is due (null: none).</summary>
    public static (IReadOnlyList<PlanTask> Due, DateTimeOffset? Next) Plan(
        IEnumerable<PlanTask> tasks, Func<Guid, PlanProject?> project, CalendarStore calendar, DateTimeOffset now, TimeZoneInfo zone)
    {
        var due = new List<PlanTask>();
        DateTimeOffset? next = null;
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime);
        foreach (var task in tasks)
        {
            if (task.IsDone || task.Reminder is { Repeats: true } || task.Date is not { } day || day > today
                || task.ProjectId is not { } pid || project(pid) is not { CarriesOver: true } p)
            {
                continue;
            }

            var end = DayEnd(task, p, calendar, zone);
            if (end <= now)
            {
                due.Add(Carry(task));
            }
            else if (next is null || end < next)
            {
                next = end;
            }
        }

        return (due, next);
    }

    /// <summary>The task after going back to its project: no day, no event, and a note of the day it was planned for.</summary>
    public static PlanTask Carry(PlanTask task) =>
        task with { Date = null, EventId = null, CarriedOverFrom = task.Date ?? task.CarriedOverFrom };

    /// <summary>When the task's work/school day ends (see the type's summary).</summary>
    public static DateTimeOffset DayEnd(PlanTask task, PlanProject project, CalendarStore calendar, TimeZoneInfo zone)
    {
        var day = task.Date ?? throw new ArgumentException("The task has no day.", nameof(task));
        DateTimeOffset? end = null;
        if (task.EventId is { } id && calendar.GetEvent(id) is { Status: not EventStatus.Cancelled } own)
        {
            end = own.End;
        }

        if (PlanCalendar.IsLinked(project))
        {
            foreach (var e in PlanCalendar.EventsOn(day, calendar, zone))
            {
                if (e.Status == EventStatus.Cancelled || e.LocalStartDate(zone) != day)
                {
                    continue;
                }

                var belongs = project.CalendarId is { } source ? e.SourceId == source : PlanCalendar.Matches(project, e);
                if (belongs && (end is null || e.End > end))
                {
                    end = e.End;
                }
            }
        }

        return end ?? CalendarStore.ToInstant(day.AddDays(1), zone);
    }
}

/// <summary>
/// Runs <see cref="PlanRollover"/> while the app is open: at start, shortly after any change to the Plan or the
/// calendar, and when the next work/school day it knows of ends (at least every midnight).
/// </summary>
public sealed class PlanRolloverService(PlannerStore planner, CalendarStore calendar, TimeProvider clock) : IDisposable
{
    private static readonly TimeSpan Debounce = TimeSpan.FromSeconds(1);
    private readonly Lock _lock = new();
    private readonly SemaphoreSlim _gate = new(1, 1);
    private ITimer? _debounce;
    private ITimer? _due;
    private bool _started;

    /// <summary>Raised with the number of tasks that just went back to their projects.</summary>
    public event Action<int>? CarriedOver;

    /// <summary>Starts following changes and runs now. Safe to call more than once.</summary>
    public void Start()
    {
        lock (_lock)
        {
            if (_started)
            {
                return;
            }

            _started = true;
            _debounce = clock.CreateTimer(_ => _ = SafeRunAsync(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
            _due = clock.CreateTimer(_ => _ = SafeRunAsync(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        }

        planner.Changed += RequestRun;
        calendar.Changed += RequestRun;
        RequestRun();
    }

    /// <summary>Coalesces bursts of changes into one run.</summary>
    public void RequestRun()
    {
        lock (_lock)
        {
            _debounce?.Change(Debounce, Timeout.InfiniteTimeSpan);
        }
    }

    /// <summary>Moves the tasks whose day is over and sets the timer for the next. Returns how many moved.</summary>
    public async Task<int> RunAsync()
    {
        int moved;
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            await planner.EnsureLoadedAsync().ConfigureAwait(false);
            await calendar.EnsureLoadedAsync().ConfigureAwait(false);
            var now = clock.GetUtcNow();
            var zone = clock.LocalTimeZone;
            var (due, next) = PlanRollover.Plan(planner.Tasks, planner.GetProject, calendar, now, zone);
            moved = due.Count == 0 ? 0 : (await planner.CarryOverAsync(due).ConfigureAwait(false)).Count;

            // At least once a day: tomorrow's tasks are only considered once tomorrow is today.
            var midnight = CalendarStore.ToInstant(DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime).AddDays(1), zone);
            var at = next is { } n && n < midnight ? n : midnight;
            lock (_lock)
            {
                _due?.Change(Max(at - now + TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1)), Timeout.InfiniteTimeSpan);
            }
        }
        finally
        {
            _gate.Release();
        }

        if (moved > 0)
        {
            CarriedOver?.Invoke(moved);
        }

        return moved;
    }

    private static TimeSpan Max(TimeSpan a, TimeSpan b) => a > b ? a : b;

    private async Task SafeRunAsync()
    {
        try
        {
            await RunAsync().ConfigureAwait(false);
        }
        catch (Exception)
        {
            // The next change, resume or timer tries again; never crash the app from a timer.
        }
    }

    public void Dispose()
    {
        planner.Changed -= RequestRun;
        calendar.Changed -= RequestRun;
        _debounce?.Dispose();
        _due?.Dispose();
    }
}
