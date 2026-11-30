namespace OnCue.Core.Abstractions;

/// <summary>Insets in CSS pixels.</summary>
/// <param name="Keyboard">Height of the on-screen keyboard covering the web view (Android; 0 elsewhere).</param>
public readonly record struct SafeInsets(double Top, double Right, double Bottom, double Left, double Keyboard = 0);

/// <summary>
/// Native window chrome around the web UI: status/navigation bar icon colours and the parts of the
/// web view that system bars overlap. The web implementation is a no-op (boot.js handles theme-color).
/// </summary>
public interface ISystemChrome
{
    /// <param name="isDark">True when the UI currently renders the dark theme.</param>
    void ApplyTheme(bool isDark);

    /// <summary>
    /// Where system bars overlap the web view and <c>env(safe-area-inset-*)</c> doesn't report it
    /// (Android WebView). Applied as <c>--native-inset-*</c>. iOS and web return zero.
    /// </summary>
    SafeInsets GetOverlayInsets();

    /// <summary>Raised when the overlay insets change (rotation, bar visibility).</summary>
    event Action? InsetsChanged;
}
