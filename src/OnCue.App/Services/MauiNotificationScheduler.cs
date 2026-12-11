using OnCue.Core.Abstractions;
using OnCue.Core.Reminders;
using OnCue.UI.Resources;
using Plugin.LocalNotification;
using Plugin.LocalNotification.Core.Models;
using Plugin.LocalNotification.Core.Models.AndroidOption;
using Plugin.LocalNotification.Core.Models.AppleOption;
using Plugin.LocalNotification.EventArgs;

namespace OnCue.Services;

/// <summary>
/// Reminder notifications on Android and iOS through Plugin.LocalNotification. Android posts to the
/// <c>reminders</c> channel, or <c>reminders_quiet</c> (no sound or vibration) during quiet hours. The plugin
/// re-registers pending notifications after a reboot or app update.
/// </summary>
internal sealed class MauiNotificationScheduler : INotificationScheduler
{
    public const string ReminderChannel = "reminders";
    public const string QuietChannel = "reminders_quiet";

    public const int ActionSnooze = 101;
    public const int ActionGotIt = 102;
    public const int ActionOpen = 103;

    /// <summary>"I'm awake" on an iOS wake-up check (M28; category <see cref="NotificationCategoryType.Alarm"/>).</summary>
    public const int ActionAwake = 104;

    private const string AskedKey = "oncue.notifications.asked";

    /// <summary>
    /// iOS keeps 64 pending notifications per app. Android has no such limit, but every pending one is an
    /// AlarmManager entry (500 per app), and alarms (M5) need room too.
    /// </summary>
    public int Capacity => DeviceInfo.Current.Platform == DevicePlatform.iOS ? 64 : 250;

    /// <summary>Plugin setup: the reminder category with its actions, and the Android channels.</summary>
    public static void Configure(ILocalNotificationBuilder config)
    {
        config.AddCategory(new NotificationCategory(NotificationCategoryType.Reminder)
        {
            ActionList =
            [
                new NotificationAction(ActionSnooze)
                {
                    Title = Strings.Get("Notify_Snooze"),
                    Android = { LaunchAppWhenTapped = false },
                    Apple = { Action = AppleActionType.None },
                },
                new NotificationAction(ActionGotIt)
                {
                    Title = Strings.Get("Notify_GotIt"),
                    Android = { LaunchAppWhenTapped = false },
                    Apple = { Action = AppleActionType.None },
                },
                new NotificationAction(ActionOpen)
                {
                    Title = Strings.Get("Notify_Open"),
                    Android = { LaunchAppWhenTapped = true },
                    Apple = { Action = AppleActionType.Foreground },
                },
            ],
        });
        config.AddCategory(new NotificationCategory(NotificationCategoryType.Alarm)
        {
            ActionList =
            [
                new NotificationAction(ActionAwake)
                {
                    Title = Strings.Get("Check_Awake"),
                    Android = { LaunchAppWhenTapped = false },
                    Apple = { Action = AppleActionType.None },
                },
            ],
        });
        config.AddAndroid(android =>
        {
            android.AddChannel(new AndroidNotificationChannelRequest
            {
                Id = ReminderChannel,
                Name = Strings.Get("Channel_Reminders"),
                Description = Strings.Get("Channel_RemindersHint"),
                Importance = AndroidImportance.High, // heads-up: "class in 15 min" should be seen
            });
            android.AddChannel(new AndroidNotificationChannelRequest
            {
                Id = QuietChannel,
                Name = Strings.Get("Channel_Quiet"),
                Description = Strings.Get("Channel_QuietHint"),
                Importance = AndroidImportance.Low,
                EnableSound = false,
                EnableVibration = false,
            });
        });
    }

    /// <summary>Routes notification taps and actions to the reminder service (also on a cold start from a tap).</summary>
    public static void OnActionTapped(IServiceProvider services, NotificationActionEventArgs e)
    {
        if (e.Request?.ReturningData is not { Length: > 0 } data || data.StartsWith("alarm:", StringComparison.Ordinal)
            || data.StartsWith("wakecheck:", StringComparison.Ordinal)
            || services.GetService<ReminderService>() is not { } reminders)
        {
            return;
        }

        var action = e.ActionId switch
        {
            ActionSnooze => ReminderAction.Snooze,
            ActionGotIt => ReminderAction.GotIt,
            ActionOpen => ReminderAction.Open,
            _ when e.IsDismissed => ReminderAction.Dismissed,
            _ => ReminderAction.Open, // the notification itself was tapped
        };
        var (key, eventId) = Unpack(data);
        _ = reminders.HandleAsync(new ReminderResponse(action, key, eventId));
    }

    public Task<NotificationAccess> GetAccessAsync()
    {
#if ANDROID
        var context = Platform.AppContext;
        if (AndroidX.Core.App.NotificationManagerCompat.From(context)?.AreNotificationsEnabled() == true)
        {
            return Task.FromResult(NotificationAccess.Granted);
        }

        // Before Android 13 notifications are on unless the user turned them off in Settings.
        return Task.FromResult(!OperatingSystem.IsAndroidVersionAtLeast(33) || Preferences.Default.Get(AskedKey, false)
            ? NotificationAccess.Denied
            : NotificationAccess.NotAsked);
#elif IOS
        var tcs = new TaskCompletionSource<NotificationAccess>();
        UserNotifications.UNUserNotificationCenter.Current.GetNotificationSettings(settings =>
            tcs.TrySetResult(settings.AuthorizationStatus switch
            {
                UserNotifications.UNAuthorizationStatus.NotDetermined => NotificationAccess.NotAsked,
                UserNotifications.UNAuthorizationStatus.Denied => NotificationAccess.Denied,
                _ => NotificationAccess.Granted, // authorised, provisional, ephemeral
            }));
        return tcs.Task;
#else
        return Task.FromResult(NotificationAccess.Unsupported);
#endif
    }

    public async Task<NotificationAccess> RequestAccessAsync()
    {
        try
        {
            await LocalNotificationCenter.Current.RequestNotificationPermission(new NotificationPermission
            {
                Android = { RequestPermissionToScheduleExactAlarm = false }, // USE_EXACT_ALARM is declared (alarm-clock app)
            });
        }
        finally
        {
            Preferences.Default.Set(AskedKey, true);
        }

        return await GetAccessAsync();
    }

    public Task<bool> OpenSettingsAsync()
    {
#if ANDROID
        var context = Platform.CurrentActivity ?? Platform.AppContext;
        var intent = new Android.Content.Intent(Android.Provider.Settings.ActionAppNotificationSettings)
            .PutExtra(Android.Provider.Settings.ExtraAppPackage, context.PackageName);
        if (Platform.CurrentActivity is null)
        {
            intent.AddFlags(Android.Content.ActivityFlags.NewTask);
        }

        context.StartActivity(intent);
        return Task.FromResult(true);
#elif IOS
        var url = OperatingSystem.IsIOSVersionAtLeast(16)
            ? UIKit.UIApplication.OpenNotificationSettingsUrl
            : UIKit.UIApplication.OpenSettingsUrlString;
        UIKit.UIApplication.SharedApplication.OpenUrl(new Foundation.NSUrl(url), new UIKit.UIApplicationOpenUrlOptions(), null);
        return Task.FromResult(true);
#else
        return Task.FromResult(false);
#endif
    }

    public async Task<IReadOnlyCollection<int>> GetPendingIdsAsync()
    {
        var pending = await LocalNotificationCenter.Current.GetPendingNotificationList();
        return pending.Select(p => p.NotificationId).ToList();
    }

    public async Task ScheduleAsync(IReadOnlyList<PlannedNotification> items)
    {
        foreach (var item in items)
        {
            await LocalNotificationCenter.Current.Show(ToRequest(item, scheduled: true));
        }
    }

    public Task CancelAsync(IReadOnlyCollection<int> ids)
    {
        LocalNotificationCenter.Current.Cancel([.. ids]);
        return Task.CompletedTask;
    }

    public Task ClearDeliveredAsync(IReadOnlyCollection<int> ids)
    {
        LocalNotificationCenter.Current.Clear([.. ids]);
        return Task.CompletedTask;
    }

    public Task ShowNowAsync(PlannedNotification item) => LocalNotificationCenter.Current.Show(ToRequest(item, scheduled: false));

    private static NotificationRequest ToRequest(PlannedNotification item, bool scheduled)
    {
        var request = new NotificationRequest
        {
            NotificationId = item.Id,
            Title = item.Title,
            Description = item.Body,
            CategoryType = item.Kind is ReminderKind.Nudge or ReminderKind.Notice ? NotificationCategoryType.None : NotificationCategoryType.Reminder,
            ReturningData = Pack(item.Key, item.EventId),
            Silent = item.Silent,
            Group = ReminderChannel,
            Android =
            {
                ChannelId = item.Silent ? QuietChannel : ReminderChannel,
                IconSmallName = { ResourceName = "ic_stat_oncue" },
                Priority = item.Silent ? AndroidPriority.Low : AndroidPriority.High,
                AutoCancel = true,
            },
            Apple =
            {
                PresentAsBanner = true,
                PlayForegroundSound = !item.Silent,
                Priority = item.Silent ? ApplePriority.Passive : ApplePriority.Active,
            },
        };

        if (scheduled)
        {
            request.Schedule.NotifyTime = item.FireAt.LocalDateTime;
            request.Schedule.Android.ScheduleMode = AndroidScheduleMode.ExactAllowWhileIdle;
        }

        return request;
    }

    // Key and event id travel with the notification; neither contains secrets (ids are source GUID + event key).
    private static string Pack(string key, string? eventId) => $"{key}\n{eventId}";

    private static (string Key, string? EventId) Unpack(string data)
    {
        var parts = data.Split('\n', 2);
        return (parts[0], parts.Length > 1 && parts[1].Length > 0 ? parts[1] : null);
    }
}
