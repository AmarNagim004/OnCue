using OnCue.Core.Abstractions;

namespace OnCue.UI.Services;

/// <summary>The first time an alarm is saved, ask for what ringing needs (once, now, not at 07:00).</summary>
public static class AlarmAccess
{
    /// <summary>
    /// iOS 26+: AlarmKit, which is all an alarm needs there. Elsewhere (and when AlarmKit was refused):
    /// notifications, without which there is no ringing screen. Nothing is asked twice.
    /// </summary>
    public static async Task AskOnceAsync(IPlatformInfo platform, IAlarmScheduler scheduler, INotificationScheduler notifications)
    {
        if (!platform.CanRingAlarms)
        {
            return;
        }

        if ((await scheduler.GetPermissionsAsync()).SystemAlarms == NotificationAccess.NotAsked)
        {
            await scheduler.FixAsync(AlarmPermission.SystemAlarms);
            return;
        }

        if (scheduler.Style != RingStyle.SystemAlarms && await notifications.GetAccessAsync() == NotificationAccess.NotAsked)
        {
            await notifications.RequestAccessAsync();
        }
    }
}
