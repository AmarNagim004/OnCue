namespace OnCue.UI.Services;

/// <summary>Opens the shared to-do sheet and routine sheet from anywhere (Plan, Today, Calendar, event details).</summary>
public sealed class PlanSheetService
{
    public Guid? TaskId { get; private set; }

    /// <summary>A to-do that was just created: its sheet opens with the title ready to edit.</summary>
    public bool TaskIsNew { get; private set; }

    public Guid? RoutineId { get; private set; }

    public DateOnly RoutineDay { get; private set; }

    public event Action? Changed;

    public void OpenTask(Guid id, bool isNew = false)
    {
        TaskId = id;
        TaskIsNew = isNew;
        RoutineId = null;
        Changed?.Invoke();
    }

    public void CloseTask()
    {
        if (TaskId is null)
        {
            return;
        }

        TaskId = null;
        TaskIsNew = false;
        Changed?.Invoke();
    }

    public void OpenRoutine(Guid id, DateOnly day)
    {
        RoutineId = id;
        RoutineDay = day;
        TaskId = null;
        Changed?.Invoke();
    }

    public void CloseRoutine()
    {
        if (RoutineId is null)
        {
            return;
        }

        RoutineId = null;
        Changed?.Invoke();
    }
}
