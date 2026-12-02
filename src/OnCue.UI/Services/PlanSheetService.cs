namespace OnCue.UI.Services;

/// <summary>Opens the shared task sheet and routine sheet from anywhere (Plan, Today, Calendar, event details).</summary>
public sealed class PlanSheetService
{
    public Guid? TaskId { get; private set; }

    /// <summary>A task that was just created: its sheet opens with the title ready to edit.</summary>
    public bool TaskIsNew { get; private set; }

    /// <summary>The page under the task sheet when a linked note was opened from it: the note's back button returns there and reopens the task.</summary>
    public string? NoteReturnHref { get; set; }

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
