namespace OnCue.Core.Abstractions;

/// <summary>Haptic patterns used by the UI. Implemented natively on MAUI; a no-op on the web.</summary>
public enum HapticKind
{
    /// <summary>Light tick: toggles, segmented control, wheel detents.</summary>
    Selection,
    /// <summary>Soft bump: sheet snapping, pull-to-refresh threshold.</summary>
    Impact,
    /// <summary>Mission completed, item saved.</summary>
    Success,
    /// <summary>Wrong answer, blocked action.</summary>
    Error,
}

public interface IHaptics
{
    void Play(HapticKind kind);
}
