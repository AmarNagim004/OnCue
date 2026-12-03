using OnCue.Core.Abstractions;

namespace OnCue.UI.Services;

/// <summary>The first time an alarm is saved, ask for what ringing needs (once, now, not at 07:00).</summary>
public static class AlarmAccess
{
    /// <summary>
    /// iOS 26+: AlarmKit, which is all an alarm needs there. Elsewhere (and when AlarmKit was refused):
    /// notifications, without which there is no ringing screen. Android then explains "Display over other apps"
    /// (without it an unlocked phone only shows a notification) and offers it, once (M25 5h). Nothing is asked twice.
    /// </summary>
    public static async Task AskOnceAsync(IPlatformInfo platform, IAlarmScheduler scheduler, INotificationScheduler notifications,
        AlarmAccessPrompt? prompt = null)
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

        if (prompt is not null && !(await scheduler.GetPermissionsAsync()).AppearOnTop)
        {
            await prompt.OfferAppearOnTopAsync();
        }
    }
}

/// <summary>Shows the "Display over other apps" explainer once per device (<c>Layout/AppearOnTopSheet</c>).</summary>
public sealed class AlarmAccessPrompt(UiInterop ui)
{
    private const string AskedKey = "askedAppearOnTop";

    /// <summary>The sheet should open.</summary>
    public event Action? Requested;

    public async Task OfferAppearOnTopAsync()
    {
        try
        {
            if (await ui.InvokeAsync<string?>("getLocalPref", AskedKey) is not null)
            {
                return;
            }

            await ui.TryInvokeVoidAsync("setLocalPref", AskedKey, "1");
        }
        catch (Exception)
        {
            return; // no page to remember it in: ask another time
        }

        Requested?.Invoke();
    }
}
