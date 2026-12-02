using System.Globalization;
using Microsoft.Extensions.Localization;
using OnCue.Core.Planner;
using OnCue.UI.Resources;

namespace OnCue.UI.Services;

/// <summary>Labels for the Plan tab: due days, deadlines, project marks.</summary>
public static class PlanFormat
{
    /// <summary>"Today", "Tomorrow", "Friday" (this week), "3 Dec" (later), "Yesterday" / "Mon 1 Dec" (overdue).</summary>
    public static string Due(DateOnly date, DateOnly today, IStringLocalizer<Strings> L)
    {
        var c = CultureInfo.CurrentCulture;
        var days = date.DayNumber - today.DayNumber;
        return days switch
        {
            0 => L["Day_Today"],
            1 => L["Day_Tomorrow"],
            -1 => L["Day_Yesterday"],
            > 1 and < 7 => UiFormat.Capitalize(date.ToString("dddd", c)),
            _ when date.Year == today.Year => UiFormat.Capitalize(date.ToString("ddd d MMM", c)),
            _ => UiFormat.Capitalize(date.ToString("d MMM yyyy", c)),
        };
    }

    /// <summary>A deadline as a countdown: "Due today", "Tomorrow", "5 days left", "2 days late".</summary>
    public static string Countdown(DateOnly deadline, DateOnly today, IStringLocalizer<Strings> L)
    {
        var days = deadline.DayNumber - today.DayNumber;
        return days switch
        {
            0 => L["Plan_DeadlineToday"],
            1 => L["Plan_DeadlineTomorrow"],
            > 1 => L["Plan_DaysLeft", days],
            -1 => L["Plan_DayLate"],
            _ => L["Plan_DaysLate", -days],
        };
    }

    /// <summary>A project's or routine's emoji or letter; the UI draws known emoji as OnCue marks via OcMark.</summary>
    public static string Mark(string? emoji, string name) =>
        !string.IsNullOrWhiteSpace(emoji) ? emoji
        : name.Length > 0 ? StringInfoFirst(name).ToUpper(CultureInfo.CurrentCulture)
        : "•";

    public static string Mark(PlanProject p) => Mark(p.Emoji, p.Name);

    /// <summary>A board lane's name: its own, or "Backlog", "In progress", "Finished", "Column".</summary>
    public static string LaneName(BoardLane lane, IStringLocalizer<Strings> L) => lane.Kind switch
    {
        LaneKind.Backlog => L["Board_Backlog"],
        LaneKind.Finished => L["Board_Finished"],
        _ when lane.Name is { } name => name,
        _ when lane.IsInProgress => L["Board_InProgress"],
        _ => L["Board_Column"],
    };

    /// <summary>The lane's icon on the board and in the task sheet.</summary>
    public static string LaneIcon(BoardLane lane) => lane.Kind switch
    {
        LaneKind.Backlog => "inbox",
        LaneKind.Finished => "check",
        _ => "columns",
    };

    public static string PriorityLabel(TaskPriority p, IStringLocalizer<Strings> L) => L[$"Priority_{p}"];

    /// <summary>"1 task" / "3 tasks".</summary>
    public static string TaskCount(int n, IStringLocalizer<Strings> L) => n == 1 ? L["Note_TaskCountOne"] : L["Note_TaskCount", n];

    /// <summary>"1 point" / "8 points" / "6,5 points" (averages keep one decimal).</summary>
    public static string PointCount(double n, IStringLocalizer<Strings> L) =>
        n == 1 ? L["Sprint_PointOne"] : L["Sprint_Points", Math.Round(n, 1).ToString("0.#", CultureInfo.CurrentCulture)];

    /// <summary>A sprint's size: "4 tasks · 18 points", or just the tasks when nothing is estimated.</summary>
    public static string SprintSize(int tasks, int points, IStringLocalizer<Strings> L) =>
        points > 0 ? L["Sprint_TasksAndPoints", TaskCount(tasks, L), PointCount(points, L)] : TaskCount(tasks, L);

    /// <summary>First text element, so an emoji or accented letter isn't cut in half.</summary>
    private static string StringInfoFirst(string s)
    {
        var e = StringInfo.GetTextElementEnumerator(s.TrimStart());
        return e.MoveNext() ? (string)e.Current : "";
    }

    /// <summary>Keeps only the first text element (one emoji) of what was typed in an emoji field.</summary>
    public static string? OneEmoji(string? typed)
    {
        if (string.IsNullOrWhiteSpace(typed))
        {
            return null;
        }

        var e = StringInfo.GetTextElementEnumerator(typed.Trim());
        return e.MoveNext() ? (string)e.Current : null;
    }

    /// <summary>Emoji offered when making a project or routine (school, work, life).</summary>
    public static readonly IReadOnlyList<string> ProjectEmoji =
        ["📚", "💼", "🧪", "💻", "📊", "✍️", "🎓", "🧠", "🎨", "🏗️", "📈", "🗂️", "🚀", "🔬", "📝", "🌱",
         "🎵", "🌍", "📷", "🎮", "💰", "❤️"];

    public static readonly IReadOnlyList<string> RoutineEmoji =
        ["☀️", "🎒", "💼", "🏃", "🍳", "🌙", "🧹", "💊", "📦", "🚲", "☕", "✅",
         "🏋️", "💧", "🐾", "🛍️", "🏠", "✈️"];

    /// <summary>Progress of a task's steps (its note's checkboxes), or null when it has none.</summary>
    public static (int Done, int Total)? Steps(PlanTask t)
    {
        var (done, total) = Core.Notes.NoteDocument.CheckProgress(t.Notes);
        return total == 0 ? null : (done, total);
    }
}
