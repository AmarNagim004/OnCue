using OnCue.Core.Widgets;

namespace OnCue.UI.Services;

/// <summary>
/// Widget taps (M25): <c>oncue://open/...</c> links from the native heads to the shell. Native code can hand one over
/// before the UI exists (a tap that launched the app); the shell takes it once it has rendered. Only the newest
/// counts: two taps in a row open the second.
/// </summary>
public sealed class AppLinks
{
    private readonly Lock _gate = new();
    private AppLink? _pending;

    public event Action? Arrived;

    /// <summary>Queues the link when it's one of ours; false for anything else (sign-in's <c>oncue://auth</c>, webcal).</summary>
    public bool Open(string? url)
    {
        if (!AppLink.TryParse(url, out var link))
        {
            return false;
        }

        lock (_gate)
        {
            _pending = link;
        }

        Arrived?.Invoke();
        return true;
    }

    public AppLink? Take()
    {
        lock (_gate)
        {
            var link = _pending;
            _pending = null;
            return link;
        }
    }
}
