namespace OnCue.Core.Abstractions;

public enum AppPlatform
{
    Web,
    Android,
    iOS,
}

/// <summary>What the current head can do. The UI uses this to show "available in the mobile app" states.</summary>
public interface IPlatformInfo
{
    AppPlatform Platform { get; }

    bool IsNative => Platform != AppPlatform.Web;

    /// <summary>Alarms can ring (full-screen, through silent mode). Mobile only.</summary>
    bool CanRingAlarms { get; }

    /// <summary>Reminders fire even when the app is closed. Mobile only.</summary>
    bool HasReliableNotifications { get; }

    string AppVersion { get; }
}
