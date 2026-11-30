using OnCue.UI.Services;

namespace OnCue;

public partial class App : Application
{
    private readonly MainPage _mainPage;
    private readonly SyncCoordinator _sync;

    public App(MainPage mainPage, SyncCoordinator sync)
    {
        InitializeComponent();
        _mainPage = mainPage;
        _sync = sync;
    }

    protected override Window CreateWindow(IActivationState? activationState)
    {
        var window = new Window(_mainPage) { Title = OnCue.Core.AppInfo.Name };
        // Refresh due calendars whenever the app comes back to the foreground.
        window.Resumed += (_, _) => _sync.OnResumed();
        return window;
    }
}
