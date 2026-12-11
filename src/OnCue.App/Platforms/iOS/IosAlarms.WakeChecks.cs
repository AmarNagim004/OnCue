using OnCue.Core.Abstractions;
using OnCue.Core.Alarms;
using Plugin.LocalNotification;
using Plugin.LocalNotification.Core.Models;
using Plugin.LocalNotification.Core.Models.AppleOption;

namespace OnCue;

/// <summary>
/// Wake-up checks on iOS (M28): one local notification per question in the <see cref="NotificationCategoryType.Alarm"/>
/// category, whose "I'm awake" button answers in the background (<c>NotificationBridge</c>). The ring after an
/// unanswered check is an ordinary armed ring (key <c>{id}:check</c>): AlarmKit, a notification chain or the
/// in-app takeover rings it like any other.
/// </summary>
internal sealed partial class IosAlarmScheduler
{
    private const string CheckIdsKey = "oncue.wakechecks.ids";
    internal const string CheckDataPrefix = "wakecheck:";

    public async Task ArmChecksAsync(IReadOnlyList<WakeCheckPrompt> prompts)
    {
        try
        {
            var requests = prompts.Select(p => new NotificationRequest
            {
                NotificationId = CheckNotificationId(p.AlarmId),
                Title = p.Title,
                Description = p.Body,
                CategoryType = NotificationCategoryType.Alarm,
                ReturningData = CheckDataPrefix + p.AlarmId.ToString("N"),
                Schedule = { NotifyTime = (p.At > DateTimeOffset.UtcNow ? p.At : DateTimeOffset.UtcNow.AddSeconds(1)).LocalDateTime },
                Apple =
                {
                    Priority = ApplePriority.TimeSensitive,
                    // OnCue in front asks in its own sheet.
                    HideForegroundAlert = true,
                    PlayForegroundSound = false,
                },
            }).ToList();

            var wanted = requests.Select(r => r.NotificationId).ToHashSet();
            var previous = (Preferences.Default.Get(CheckIdsKey, "") ?? "")
                .Split(',', StringSplitOptions.RemoveEmptyEntries)
                .Select(s => int.TryParse(s, out var id) ? id : 0)
                .Where(id => id != 0)
                .ToHashSet();

            // Gone (answered, rang again, turned off): remove it, also from the notification centre.
            var stale = previous.Where(id => !wanted.Contains(id)).ToArray();
            if (stale.Length > 0)
            {
                LocalNotificationCenter.Current.Cancel(stale);
            }

            // Already shown: leave it alone, or it would pop up again on every re-arm.
            var shown = await LocalNotificationCenter.Current.GetDeliveredNotificationList();
            var showing = shown.Select(n => n.NotificationId).ToHashSet();
            foreach (var request in requests.Where(r => !showing.Contains(r.NotificationId)))
            {
                await LocalNotificationCenter.Current.Show(request);
            }

            Preferences.Default.Set(CheckIdsKey, string.Join(',', wanted));
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"OnCue: wake-up checks not armed: {ex.Message}");
        }
    }

    /// <summary>Below the alarm range (<see cref="AlarmNotificationIds"/>), which re-arming clears of strangers.</summary>
    private static int CheckNotificationId(Guid alarmId) => 0x00E0_0000 + (int)((uint)alarmId.GetHashCode() & 0x000F_FFFF);
}
