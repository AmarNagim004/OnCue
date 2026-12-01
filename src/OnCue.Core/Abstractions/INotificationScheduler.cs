using OnCue.Core.Reminders;

namespace OnCue.Core.Abstractions;

public enum NotificationAccess
{
    /// <summary>Not asked yet (the onboarding explainer comes first).</summary>
    NotAsked,
    Granted,
    /// <summary>Refused; only the system settings can change it.</summary>
    Denied,
    /// <summary>The platform can't show notifications at all (old browser, insecure origin).</summary>
    Unsupported,
}

/// <summary>
/// Local notifications on the device: Plugin.LocalNotification on Android/iOS, the Notifications API plus page
/// timers on the web (only while the site is open). Callers hand over exact sets; deciding what to schedule is
/// <see cref="ReminderService"/>'s job. User responses (Snooze, Got it, Open) are passed to
/// <see cref="ReminderService.HandleAsync"/> by the platform code.
/// </summary>
public interface INotificationScheduler
{
    /// <summary>Pending notifications this platform keeps reliably (iOS: 64 per app).</summary>
    int Capacity { get; }

    Task<NotificationAccess> GetAccessAsync();

    /// <summary>Shows the system prompt (only call after our own explainer).</summary>
    Task<NotificationAccess> RequestAccessAsync();

    /// <summary>Opens the system notification settings for the app (after a refusal). False when not possible.</summary>
    Task<bool> OpenSettingsAsync();

    Task<IReadOnlyCollection<int>> GetPendingIdsAsync();

    /// <summary>Schedules (or replaces, by id) each notification.</summary>
    Task ScheduleAsync(IReadOnlyList<PlannedNotification> items);

    Task CancelAsync(IReadOnlyCollection<int> ids);

    /// <summary>Removes already delivered notifications from the notification shade.</summary>
    Task ClearDeliveredAsync(IReadOnlyCollection<int> ids);

    /// <summary>Shows a notification right away ("Send a test reminder").</summary>
    Task ShowNowAsync(PlannedNotification item);
}
