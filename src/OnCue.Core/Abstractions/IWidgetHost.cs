using OnCue.Core.Widgets;

namespace OnCue.Core.Abstractions;

/// <summary>
/// Home-screen widgets (M25): where the snapshot goes and how the widgets are told. Android: <c>files/widgets.json</c>
/// and <c>AppWidgetManager</c>. iOS: the App Group container and <c>WidgetCenter</c> (through the Swift bridge). The
/// web has none (<see cref="NoWidgets"/>).
/// </summary>
public interface IWidgetHost
{
    bool Supported { get; }

    /// <summary>Writes the snapshot where the widgets read it.</summary>
    Task WriteAsync(string json);

    /// <summary>Asks the system to redraw these widgets (iOS: reload their timelines; counts against a daily budget in the background).</summary>
    void Reload(WidgetKinds kinds);

    /// <summary>Takes (and clears) what the widgets queued while OnCue wasn't running: iOS task ticks.</summary>
    Task<IReadOnlyList<WidgetAction>> TakeActionsAsync();

    /// <summary>iOS: the App Groups of the app and the widget extension, and the one OnCue writes to (M26). Null elsewhere.</summary>
    WidgetGroups? Groups => null;
}

/// <summary>No widgets here (the web).</summary>
public sealed class NoWidgets : IWidgetHost
{
    public bool Supported => false;

    public Task WriteAsync(string json) => Task.CompletedTask;

    public void Reload(WidgetKinds kinds)
    {
    }

    public Task<IReadOnlyList<WidgetAction>> TakeActionsAsync() => Task.FromResult<IReadOnlyList<WidgetAction>>([]);
}
