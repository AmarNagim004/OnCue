using OnCue.Core.Abstractions;

namespace OnCue.Web.Client.Platform;

/// <summary>The browser's theme-color meta tag is updated by js/boot.js; safe areas come from env(). Nothing native to do.</summary>
internal sealed class WebSystemChrome : ISystemChrome
{
    public event Action? InsetsChanged
    {
        add { }
        remove { }
    }

    public void ApplyTheme(bool isDark)
    {
    }

    public SafeInsets GetOverlayInsets() => default;
}
