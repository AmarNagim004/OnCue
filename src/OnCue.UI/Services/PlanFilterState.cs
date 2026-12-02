using OnCue.Core.Planner;

namespace OnCue.UI.Services;

/// <summary>The project filter on the Plan tab, kept while the app is open (opening a project and coming back keeps it).</summary>
public sealed class PlanFilterState
{
    public ProjectFilter Projects { get; set; } = ProjectFilter.None;

    /// <summary>What the main column shows: null is Today; a project id shows that project's backlog (list or board).</summary>
    public Guid? View { get; set; }
}
