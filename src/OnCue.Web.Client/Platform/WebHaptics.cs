using OnCue.Core.Abstractions;

namespace OnCue.Web.Client.Platform;

/// <summary>No haptics on the web (navigator.vibrate is Android-Chrome-only and feels cheap). Intentionally a no-op.</summary>
internal sealed class WebHaptics : IHaptics
{
    public void Play(HapticKind kind)
    {
    }
}
