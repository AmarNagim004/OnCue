using Android.App;
using Android.Content;
using AndroidX.Core.App;
using OnCue.Core.Abstractions;
using OnCue.Core.Alarms;
using OnCue.UI.Resources;
using Application = Android.App.Application;

namespace OnCue;

/// <summary>
/// Wake-up checks on Android (M28): each question is an exact alarm-manager broadcast to <see cref="WakeCheckReceiver"/>,
/// which posts "Are you awake?" with an "I'm awake" button. The ring after an unanswered check is an ordinary armed
/// ring (key <c>{id}:check</c>), so it rings through <see cref="AlarmRingService"/> like any alarm.
/// </summary>
internal sealed partial class AndroidAlarmScheduler
{
    private const string ArmedChecks = "armed_checks";

    public Task ArmChecksAsync(IReadOnlyList<WakeCheckPrompt> prompts)
    {
        var ctx = Application.Context;
        var manager = (AlarmManager)ctx.GetSystemService(Context.AlarmService)!;
        var prefs = ctx.GetSharedPreferences(PrefsName, FileCreationMode.Private)!;
        var wanted = prompts.Select(p => p.AlarmId.ToString("N")).ToHashSet();

        foreach (var old in prefs.GetStringSet(ArmedChecks, null)?.ToList() ?? [])
        {
            if (!wanted.Contains(old))
            {
                if (WakeCheckReceiver.Broadcast(ctx, old, null, create: false) is { } stale)
                {
                    manager.Cancel(stale);
                    stale.Cancel();
                }

                WakeCheckReceiver.Dismiss(ctx, old);
            }
        }

        foreach (var prompt in prompts)
        {
            var id = prompt.AlarmId.ToString("N");
            var operation = WakeCheckReceiver.Broadcast(ctx, id, prompt, create: true)!;
            var at = prompt.At.ToUnixTimeMilliseconds(); // a time in the past fires straight away (after a restart)
            if (CanScheduleExact(manager))
            {
                manager.SetExactAndAllowWhileIdle(AlarmType.RtcWakeup, at, operation);
            }
            else
            {
                manager.SetAndAllowWhileIdle(AlarmType.RtcWakeup, at, operation);
            }
        }

        prefs.Edit()!.PutStringSet(ArmedChecks, wanted)!.Apply();
        return Task.CompletedTask;
    }
}

/// <summary>Shows a wake-up check's question, and answers it from the notification's "I'm awake" button.</summary>
[BroadcastReceiver(Name = "com.oncue.app.WakeCheckReceiver", Exported = false)]
public sealed class WakeCheckReceiver : BroadcastReceiver
{
    public const string ActionShow = "com.oncue.app.WAKE_CHECK";
    public const string ActionAwake = "com.oncue.app.WAKE_CHECK_AWAKE";
    public const string Channel = "wakecheck";
    private const string ExtraId = "oncue.check.id";
    private const string ExtraTitle = "oncue.check.title";
    private const string ExtraBody = "oncue.check.body";
    private const string ExtraUntil = "oncue.check.until";

    public override void OnReceive(Context? context, Intent? intent)
    {
        if (context is null || intent?.GetStringExtra(ExtraId) is not { } id)
        {
            return;
        }

        if (intent.Action == ActionAwake)
        {
            Dismiss(context, id);
            if (Guid.TryParseExact(id, "N", out var alarmId) && IPlatformApplication.Current?.Services.GetService<AlarmService>() is { } alarms)
            {
                var pending = GoAsync();
                _ = Task.Run(async () =>
                {
                    try
                    {
                        await alarms.ConfirmAwakeAsync(alarmId);
                    }
                    finally
                    {
                        pending?.Finish();
                    }
                });
            }

            return;
        }

        var until = DateTimeOffset.FromUnixTimeMilliseconds(intent.GetLongExtra(ExtraUntil, 0));
        var left = until - DateTimeOffset.UtcNow;
        if (left <= TimeSpan.Zero)
        {
            return; // too late: the alarm rings again (or already did)
        }

        Show(context, id, intent.GetStringExtra(ExtraTitle) ?? Strings.Get("Check_Title"), intent.GetStringExtra(ExtraBody) ?? "", left);
    }

    /// <summary>The broadcast that shows (and keeps the details of) one alarm's question.</summary>
    internal static PendingIntent? Broadcast(Context ctx, string id, WakeCheckPrompt? prompt, bool create)
    {
        var intent = new Intent(ctx, typeof(WakeCheckReceiver))
            .SetAction(ActionShow)!
            .SetData(Android.Net.Uri.Parse($"oncue-check://{id}"))!
            .PutExtra(ExtraId, id)!;
        if (prompt is not null)
        {
            intent.PutExtra(ExtraTitle, prompt.Title)!
                .PutExtra(ExtraBody, prompt.Body)!
                .PutExtra(ExtraUntil, prompt.Until.ToUnixTimeMilliseconds());
        }

        var flags = PendingIntentFlags.Immutable | (create ? PendingIntentFlags.UpdateCurrent : PendingIntentFlags.NoCreate);
        return PendingIntent.GetBroadcast(ctx, Code(id), intent, flags);
    }

    internal static void Dismiss(Context ctx, string id) => NotificationManagerCompat.From(ctx).Cancel(NotificationId(id));

    private static void Show(Context ctx, string id, string title, string body, TimeSpan left)
    {
        EnsureChannel(ctx);
        var awake = new Intent(ctx, typeof(WakeCheckReceiver))
            .SetAction(ActionAwake)!
            .SetData(Android.Net.Uri.Parse($"oncue-check://{id}/awake"))!
            .PutExtra(ExtraId, id)!;
        var answer = PendingIntent.GetBroadcast(ctx, Code(id) + 1, awake, PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent)!;
        var launch = ctx.PackageManager!.GetLaunchIntentForPackage(ctx.PackageName!)!;
        var open = PendingIntent.GetActivity(ctx, Code(id) + 2, launch, PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent)!;

        var notification = new NotificationCompat.Builder(ctx, Channel)
            .SetSmallIcon(Resource.Drawable.ic_stat_oncue)!
            .SetContentTitle(title)!
            .SetContentText(body)!
            .SetStyle(new NotificationCompat.BigTextStyle().BigText(body))!
            .SetCategory(NotificationCompat.CategoryReminder)!
            .SetPriority(NotificationCompat.PriorityHigh)!
            .SetVisibility(NotificationCompat.VisibilityPublic)!
            .SetOnlyAlertOnce(true)!
            .SetAutoCancel(true)!
            .SetTimeoutAfter((long)left.TotalMilliseconds)!
            .SetContentIntent(open)!
            .AddAction(0, Strings.Get("Check_Awake"), answer)!
            .Build()!;
        NotificationManagerCompat.From(ctx).Notify(NotificationId(id), notification);
    }

    /// <summary>A heads-up channel with the default sound: loud enough to notice, not an alarm.</summary>
    private static void EnsureChannel(Context ctx)
    {
        var manager = (NotificationManager)ctx.GetSystemService(Context.NotificationService)!;
        if (manager.GetNotificationChannel(Channel) is { } existing)
        {
            if (existing.Name != Strings.Get("Channel_WakeCheck"))
            {
                existing.Name = Strings.Get("Channel_WakeCheck");
                existing.Description = Strings.Get("Channel_WakeCheckHint");
                manager.CreateNotificationChannel(existing);
            }

            return;
        }

        manager.CreateNotificationChannel(new NotificationChannel(Channel, Strings.Get("Channel_WakeCheck"), NotificationImportance.High)
        {
            Description = Strings.Get("Channel_WakeCheckHint"),
            LockscreenVisibility = NotificationVisibility.Public,
        });
    }

    private static int Code(string id)
    {
        var hash = 2166136261u;
        foreach (var ch in "check:" + id)
        {
            hash = (hash ^ ch) * 16777619u;
        }

        return (int)(hash & 0x3FFF_FFFC) | 0x4000_0000; // own range, +1/+2 free for the button and the tap
    }

    /// <summary>Outside the plugin's reminder (0x1000_0000+) and alarm (0x0100_0000+) ranges and the ring's own id.</summary>
    private static int NotificationId(string id) => 0x00E0_0000 + (Code(id) & 0x000F_FFFF);
}
