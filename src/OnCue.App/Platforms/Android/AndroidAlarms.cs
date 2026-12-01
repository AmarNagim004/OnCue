using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Media;
using Android.OS;
using AndroidX.Core.App;
using OnCue.Core.Abstractions;
using OnCue.Core.Alarms;
using OnCue.UI.Resources;
using Application = Android.App.Application;

namespace OnCue;

/// <summary>
/// Android alarms on the platform APIs: <see cref="AlarmManager.SetAlarmClock"/> per ring (exact, shown in the status
/// bar, allowed in Doze) → <see cref="AlarmReceiver"/> → <see cref="AlarmRingService"/>, a foreground service that
/// plays the sound with alarm audio attributes and posts a full-screen notification that opens the ringing screen
/// over the lock screen. Ring details travel in the intent, so the sound starts before any .NET UI is up.
/// </summary>
internal sealed class AndroidAlarmScheduler(INotificationScheduler notifications) : IAlarmScheduler
{
    public const string ActionRing = "com.oncue.app.ALARM_RING";
    private const string PrefsName = "oncue_alarms";
    private const string ArmedKeys = "armed_keys";

    private MediaPlayer? _preview;

    public bool CanRing => true;

    public RingStyle Style => RingStyle.Single;

    private static Context Ctx => Application.Context;

    public Task ArmAsync(IReadOnlyList<ScheduledRing> rings)
    {
        var manager = (AlarmManager)Ctx.GetSystemService(Context.AlarmService)!;
        var prefs = Ctx.GetSharedPreferences(PrefsName, FileCreationMode.Private)!;
        var previous = prefs.GetStringSet(ArmedKeys, null)?.ToHashSet() ?? [];
        var now = DateTimeOffset.UtcNow;
        var armed = new HashSet<string>();

        foreach (var ring in rings.Where(r => r.At > now))
        {
            var operation = RingIntent(ring.Key, ring, create: true)!;
            var show = PendingIntent.GetActivity(Ctx, RequestCode(ring.Key) + 1, MainActivity.ShowAlarmsIntent(Ctx),
                PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent);
            var at = ring.At.ToUnixTimeMilliseconds();
            if (CanScheduleExact(manager))
            {
                manager.SetAlarmClock(new AlarmManager.AlarmClockInfo(at, show), operation);
            }
            else
            {
                // Exact alarms revoked (Android 12): still ring, possibly a few minutes late. Settings shows the problem.
                manager.SetAndAllowWhileIdle(AlarmType.RtcWakeup, at, operation);
            }

            armed.Add(ring.Key);
        }

        foreach (var key in previous.Except(armed))
        {
            if (RingIntent(key, null, create: false) is { } stale)
            {
                manager.Cancel(stale);
                stale.Cancel();
            }
        }

        prefs.Edit()!.PutStringSet(ArmedKeys, armed)!.Apply();
        return Task.CompletedTask;
    }

    public async Task<AlarmPermissions> GetPermissionsAsync()
    {
        var manager = (AlarmManager)Ctx.GetSystemService(Context.AlarmService)!;
        var notificationManager = (NotificationManager)Ctx.GetSystemService(Context.NotificationService)!;
        var power = (PowerManager)Ctx.GetSystemService(Context.PowerService)!;
        return new AlarmPermissions
        {
            Notifications = await notifications.GetAccessAsync(),
            ExactAlarms = CanScheduleExact(manager),
            FullScreen = !OperatingSystem.IsAndroidVersionAtLeast(34) || notificationManager.CanUseFullScreenIntent(),
            BatteryUnrestricted = power.IsIgnoringBatteryOptimizations(Ctx.PackageName),
            AppearOnTop = Android.Provider.Settings.CanDrawOverlays(Ctx),
        };
    }

    public async Task<bool> FixAsync(AlarmPermission permission)
    {
        var package = Android.Net.Uri.Parse("package:" + Ctx.PackageName);
        switch (permission)
        {
            case AlarmPermission.Notifications:
                if (await notifications.RequestAccessAsync() != NotificationAccess.Granted)
                {
                    await notifications.OpenSettingsAsync();
                }

                return true;
            case AlarmPermission.ExactAlarms when OperatingSystem.IsAndroidVersionAtLeast(31):
                return Start(new Intent(Android.Provider.Settings.ActionRequestScheduleExactAlarm, package));
            case AlarmPermission.FullScreen when OperatingSystem.IsAndroidVersionAtLeast(34):
                return Start(new Intent(Android.Provider.Settings.ActionManageAppUseFullScreenIntent, package));
            case AlarmPermission.Battery:
                // The direct "allow" dialog (REQUEST_IGNORE_BATTERY_OPTIMIZATIONS): alarm-clock apps qualify.
                return Start(new Intent(Android.Provider.Settings.ActionRequestIgnoreBatteryOptimizations, package));
            case AlarmPermission.AppearOnTop:
                return Start(new Intent(Android.Provider.Settings.ActionManageOverlayPermission, package));
            case AlarmPermission.Motion:
                return await new OnCue.Services.MauiMotionSensors().GetStepsAsync(request: true) == SensorAvailability.Available;
            default:
                return false;
        }
    }

    public Task StartRingingAsync(RingingSound sound)
    {
        if (AlarmRingService.RingingId == sound.AlarmId)
        {
            return Task.CompletedTask;
        }

        var intent = AlarmRingService.StartIntent(Ctx, sound.AlarmId, sound.Title, sound.Sound, sound.Vibrate, sound.GradualVolume, sound.IsTest);
        AndroidX.Core.Content.ContextCompat.StartForegroundService(Ctx, intent);
        return Task.CompletedTask;
    }

    public Task StopRingingAsync()
    {
        AlarmRingService.Current?.StopRinging();
        MainThread.BeginInvokeOnMainThread(() => (Platform.CurrentActivity as MainActivity)?.ShowOverLockScreen(false));
        return Task.CompletedTask;
    }

    public void Duck(TimeSpan duration) => AlarmRingService.Current?.DuckFor(duration);

    public Task PreviewAsync(string? soundKey)
    {
        _preview?.Stop();
        _preview?.Release();
        _preview = null;
        if (soundKey is null)
        {
            return Task.CompletedTask;
        }

        _preview = AlarmRingService.CreatePlayer(Ctx, soundKey, loop: false);
        _preview?.Start();
        return Task.CompletedTask;
    }

    private static PendingIntent? RingIntent(string key, ScheduledRing? ring, bool create)
    {
        var intent = new Intent(Ctx, typeof(AlarmReceiver))
            .SetAction(ActionRing)
            .SetData(Android.Net.Uri.Parse("oncue-alarm://" + key));
        if (ring is not null)
        {
            intent.PutExtra(AlarmRingService.ExtraId, ring.AlarmId.ToString())
                .PutExtra(AlarmRingService.ExtraTitle, ring.Title)
                .PutExtra(AlarmRingService.ExtraSound, ring.Sound)
                .PutExtra(AlarmRingService.ExtraVibrate, ring.Vibrate)
                .PutExtra(AlarmRingService.ExtraGradual, ring.GradualVolume);
        }

        var flags = PendingIntentFlags.Immutable | (create ? PendingIntentFlags.UpdateCurrent : PendingIntentFlags.NoCreate);
        return PendingIntent.GetBroadcast(Ctx, RequestCode(key), intent, flags);
    }

    private static int RequestCode(string key)
    {
        var hash = 2166136261u;
        foreach (var ch in key)
        {
            hash = (hash ^ ch) * 16777619u;
        }

        return (int)(hash & 0x3FFF_FFFE); // even: +1 is the "show" intent
    }

    private static bool CanScheduleExact(AlarmManager manager) => !OperatingSystem.IsAndroidVersionAtLeast(31) || manager.CanScheduleExactAlarms();

    private static bool Start(Intent intent)
    {
        try
        {
            var activity = Platform.CurrentActivity;
            if (activity is null)
            {
                intent.AddFlags(ActivityFlags.NewTask);
            }

            (activity ?? Ctx).StartActivity(intent);
            return true;
        }
        catch (ActivityNotFoundException)
        {
            return false;
        }
    }
}

/// <summary>An armed ring fired: start ringing straight away (sound first, UI follows).</summary>
[BroadcastReceiver(Name = "com.oncue.app.AlarmReceiver", Exported = false)]
public sealed class AlarmReceiver : BroadcastReceiver
{
    public override void OnReceive(Context? context, Intent? intent)
    {
        if (context is null || intent?.GetStringExtra(AlarmRingService.ExtraId) is not { } id)
        {
            return;
        }

        var start = new Intent(context, typeof(AlarmRingService)).PutExtras(intent)!.SetAction(AlarmRingService.ActionStart);
        AndroidX.Core.Content.ContextCompat.StartForegroundService(context, start);
    }
}

/// <summary>Alarms don't survive a reboot, and a time or zone change moves wall-clock alarms: re-arm them all.</summary>
[BroadcastReceiver(Name = "com.oncue.app.AlarmSystemReceiver", Exported = true)]
[IntentFilter([Intent.ActionBootCompleted, Intent.ActionTimeChanged, Intent.ActionTimezoneChanged, Intent.ActionMyPackageReplaced])]
public sealed class AlarmSystemReceiver : BroadcastReceiver
{
    public override void OnReceive(Context? context, Intent? intent)
    {
        var alarms = IPlatformApplication.Current?.Services.GetService<AlarmService>();
        var reminders = IPlatformApplication.Current?.Services.GetService<OnCue.Core.Reminders.ReminderService>();
        var wakeUp = IPlatformApplication.Current?.Services.GetService<OnCue.Core.WakeUp.WakeUpService>();
        if (alarms is null)
        {
            return;
        }

        var pending = GoAsync();
        _ = Task.Run(async () =>
        {
            try
            {
                await alarms.RearmAsync();
                if (wakeUp is not null)
                {
                    // A new time zone moves the wall-clock times of wake-up alarms (the events stay put).
                    await wakeUp.RegenerateAsync();
                }

                if (reminders is not null)
                {
                    await reminders.RescheduleAsync();
                }
            }
            catch (Exception)
            {
                // The next app start re-arms again.
            }
            finally
            {
                pending?.Finish();
            }
        });
    }
}

/// <summary>
/// Rings: plays the alarm sound (alarm audio attributes, so it follows the alarm volume and plays in silent/DND
/// alarm mode), vibrates, keeps the CPU awake and shows a full-screen notification. Keeps going until the mission
/// is done in the app (<see cref="StopRinging"/>); leaving the ringing screen doesn't stop it.
/// </summary>
[Service(Name = "com.oncue.app.AlarmRingService", Exported = false, ForegroundServiceType = ForegroundService.TypeSystemExempted | ForegroundService.TypeMediaPlayback)]
public sealed class AlarmRingService : Service
{
    public const string ActionStart = "com.oncue.app.RING_START";
    public const string ActionSnooze = "com.oncue.app.RING_SNOOZE";
    public const string ExtraId = "oncue.alarm.id";
    public const string ExtraTitle = "oncue.alarm.title";
    public const string ExtraSound = "oncue.alarm.sound";
    public const string ExtraVibrate = "oncue.alarm.vibrate";
    public const string ExtraGradual = "oncue.alarm.gradual";
    public const string ExtraTest = "oncue.alarm.test";
    public const string Channel = "alarms";
    private const int NotificationId = 0x0A1A;

    /// <summary>Safety net: an alarm nobody answers stops after this long (battery).</summary>
    private static readonly TimeSpan MaxRing = TimeSpan.FromMinutes(30);

    private MediaPlayer? _player;
    private Vibrator? _vibrator;
    private PowerManager.WakeLock? _wakeLock;
    private Handler? _handler;
    private Java.Lang.IRunnable? _tick;
    private DateTime _startedAt;
    private DateTime _duckedUntil;
    private bool _gradual;
    private AudioManager? _audio;
    private int? _savedAlarmVolume;
    private Guid _ringingId;
    private DateTime _broughtBackAt;

    public static AlarmRingService? Current { get; private set; }

    public static Guid? RingingId { get; private set; }

    public static Intent StartIntent(Context context, Guid id, string title, string sound, bool vibrate, bool gradual, bool test) =>
        new Intent(context, typeof(AlarmRingService)).SetAction(ActionStart)
            .PutExtra(ExtraId, id.ToString()).PutExtra(ExtraTitle, title).PutExtra(ExtraSound, sound)
            .PutExtra(ExtraVibrate, vibrate).PutExtra(ExtraGradual, gradual).PutExtra(ExtraTest, test)!;

    public override IBinder? OnBind(Intent? intent) => null;

    public override StartCommandResult OnStartCommand(Intent? intent, StartCommandFlags flags, int startId)
    {
        Current = this;
        if (intent?.Action == ActionSnooze)
        {
            var alarms = IPlatformApplication.Current?.Services.GetService<AlarmService>();
            _ = Task.Run(async () =>
            {
                if (alarms is null || !await alarms.SnoozeAsync())
                {
                    // Not allowed (any more): keep ringing; the screen says why.
                }
            });
            return StartCommandResult.NotSticky;
        }

        if (intent?.GetStringExtra(ExtraId) is not { } idText || !Guid.TryParse(idText, out var id))
        {
            StopRinging();
            return StartCommandResult.NotSticky;
        }

        var title = intent.GetStringExtra(ExtraTitle) ?? Strings.Get("Alarm_DefaultTitle");
        var test = intent.GetBooleanExtra(ExtraTest, false);
        StartForegroundCompat(BuildNotification(id, title, canSnooze: true));

        if (RingingId != id)
        {
            StopSound();
            RingingId = id;
            _ringingId = id;
            _startedAt = DateTime.UtcNow;
            _gradual = intent.GetBooleanExtra(ExtraGradual, true);
            StartSound(intent.GetStringExtra(ExtraSound) ?? AlarmSounds.Default, intent.GetBooleanExtra(ExtraVibrate, true));
        }

        if (!test)
        {
            // Settle the ring in Core (turn a one-off off, arm the next one, tell the UI) and refresh the actions.
            var alarms = IPlatformApplication.Current?.Services.GetService<AlarmService>();
            _ = Task.Run(async () =>
            {
                if (alarms is null)
                {
                    return;
                }

                await alarms.OnRingAsync(id);
                if (alarms.Current is { } session && RingingId == id)
                {
                    StartForegroundCompat(BuildNotification(id, title, session.CanSnooze));
                }
            });
        }

        return StartCommandResult.Sticky;
    }

    public void DuckFor(TimeSpan duration)
    {
        _duckedUntil = DateTime.UtcNow + duration;
        ApplyVolume();
    }

    public void StopRinging()
    {
        StopSound();
        RingingId = null;
        StopForeground(StopForegroundFlags.Remove);
        StopSelf();
    }

    public override void OnDestroy()
    {
        StopSound();
        RingingId = null;
        if (Current == this)
        {
            Current = null;
        }

        base.OnDestroy();
    }

    public static MediaPlayer? CreatePlayer(Context context, string soundKey, bool loop)
    {
        var name = Path.GetFileNameWithoutExtension(AlarmSounds.FileName(soundKey));
        var resId = context.Resources!.GetIdentifier(name, "raw", context.PackageName);
        if (resId == 0)
        {
            return null;
        }

        var player = new MediaPlayer();
        player.SetAudioAttributes(new AudioAttributes.Builder()
            .SetUsage(AudioUsageKind.Alarm)!
            .SetContentType(AudioContentType.Sonification)!
            .Build()!);
        var afd = context.Resources.OpenRawResourceFd(resId)!;
        player.SetDataSource(afd.FileDescriptor, afd.StartOffset, afd.Length);
        afd.Close();
        player.Looping = loop;
        player.Prepare();
        return player;
    }

    private void StartSound(string sound, bool vibrate)
    {
        var power = (PowerManager)GetSystemService(PowerService)!;
        _wakeLock = power.NewWakeLock(WakeLockFlags.Partial, "oncue:alarm");
        _wakeLock?.Acquire((long)MaxRing.TotalMilliseconds);

        // Like Alarmy: the alarm volume goes to 100 % while it rings and back to what it was afterwards. Turning it
        // down (volume keys outside the ringing screen, the volume panel) is undone on the next tick.
        _audio = (AudioManager?)GetSystemService(AudioService);
        _savedAlarmVolume = _audio?.GetStreamVolume(Android.Media.Stream.Alarm);
        ForceMaxVolume();

        _player = CreatePlayer(this, sound, loop: true);
        ApplyVolume();
        _player?.Start();

        if (vibrate)
        {
            _vibrator = OperatingSystem.IsAndroidVersionAtLeast(31)
                ? ((VibratorManager)GetSystemService(VibratorManagerService)!).DefaultVibrator
#pragma warning disable CA1422 // pre-31 service
                : (Vibrator?)GetSystemService(VibratorService);
#pragma warning restore CA1422
            var effect = VibrationEffect.CreateWaveform([0, 800, 600], 0)!;
            if (OperatingSystem.IsAndroidVersionAtLeast(33))
            {
                _vibrator?.Vibrate(effect, VibrationAttributes.CreateForUsage((int)VibrationAttributesUsageType.Alarm));
            }
            else
            {
#pragma warning disable CA1422
                _vibrator?.Vibrate(effect, new AudioAttributes.Builder().SetUsage(AudioUsageKind.Alarm)!.Build());
#pragma warning restore CA1422
            }
        }

        // Volume ramp, duck recovery and the safety stop.
        _handler = new Handler(Looper.MainLooper!);
        _tick = new Java.Lang.Runnable(() =>
        {
            if (DateTime.UtcNow - _startedAt > MaxRing)
            {
                StopRinging();
                return;
            }

            ForceMaxVolume();
            ApplyVolume();
            BringBackOnTop();
            _handler?.PostDelayed(_tick!, 500);
        });
        _handler.PostDelayed(_tick, 500);
    }

    /// <summary>
    /// Like Alarmy: leaving the ringing screen (home, recents, another app) doesn't get you out of the alarm. While
    /// it rings and OnCue isn't on screen, the ringing screen is brought back on top. Android only lets an app start
    /// its screen from the background with "Display over other apps"; without it the alarm keeps ringing and its
    /// notification opens the screen. A permission dialog over OnCue (Steps mission) doesn't count as leaving.
    /// </summary>
    private void BringBackOnTop()
    {
        if (MainActivity.IsVisible || DateTime.UtcNow - _broughtBackAt < TimeSpan.FromSeconds(1.5)
            || !Android.Provider.Settings.CanDrawOverlays(this))
        {
            return;
        }

        _broughtBackAt = DateTime.UtcNow;
        try
        {
            StartActivity(MainActivity.RingIntent(this, _ringingId).AddFlags(ActivityFlags.ReorderToFront));
        }
        catch (Android.Util.AndroidRuntimeException)
        {
        }
    }

    private void ApplyVolume()
    {
        var level = (float)RingVolume.Level(DateTime.UtcNow - _startedAt, _gradual);
        if (DateTime.UtcNow < _duckedUntil)
        {
            level = (float)Math.Min(level, RingVolume.Ducked);
        }

        _player?.SetVolume(level, level);
    }

    /// <summary>Alarm stream at its maximum (no volume panel). Some devices refuse it in Do Not Disturb: then it rings as set.</summary>
    private void ForceMaxVolume()
    {
        if (_audio is null)
        {
            return;
        }

        try
        {
            var max = _audio.GetStreamMaxVolume(Android.Media.Stream.Alarm);
            if (_audio.GetStreamVolume(Android.Media.Stream.Alarm) < max)
            {
                _audio.SetStreamVolume(Android.Media.Stream.Alarm, max, VolumeNotificationFlags.RemoveSoundAndVibrate);
            }
        }
        catch (Java.Lang.SecurityException)
        {
        }
    }

    private void RestoreVolume()
    {
        if (_audio is not null && _savedAlarmVolume is { } saved)
        {
            try
            {
                _audio.SetStreamVolume(Android.Media.Stream.Alarm, saved, VolumeNotificationFlags.RemoveSoundAndVibrate);
            }
            catch (Java.Lang.SecurityException)
            {
            }
        }

        _savedAlarmVolume = null;
        _audio = null;
    }

    private void StopSound()
    {
        if (_tick is not null)
        {
            _handler?.RemoveCallbacks(_tick);
        }

        _tick = null;
        try
        {
            _player?.Stop();
        }
        catch (Java.Lang.IllegalStateException)
        {
        }

        _player?.Release();
        _player = null;
        RestoreVolume();
        _vibrator?.Cancel();
        _vibrator = null;
        if (_wakeLock?.IsHeld == true)
        {
            _wakeLock.Release();
        }

        _wakeLock = null;
    }

    private Notification BuildNotification(Guid id, string title, bool canSnooze)
    {
        EnsureChannel(this);
        var open = PendingIntent.GetActivity(this, 0x0A1B, MainActivity.RingIntent(this, id),
            PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent)!;
        var builder = new NotificationCompat.Builder(this, Channel)
            .SetSmallIcon(Resource.Drawable.ic_stat_oncue)!
            .SetContentTitle(title)!
            .SetContentText(Strings.Get("Alarm_RingingBody"))!
            .SetCategory(NotificationCompat.CategoryAlarm)!
            .SetPriority(NotificationCompat.PriorityMax)!
            .SetOngoing(true)!
            .SetAutoCancel(false)!
            .SetVisibility(NotificationCompat.VisibilityPublic)!
            .SetContentIntent(open)!
            .SetFullScreenIntent(open, true)!;
        if (canSnooze)
        {
            var snooze = PendingIntent.GetService(this, 0x0A1C, new Intent(this, typeof(AlarmRingService)).SetAction(ActionSnooze),
                PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent);
            builder.AddAction(0, Strings.Get("Alarm_Snooze"), snooze);
        }

        return builder.Build()!;
    }

    private void StartForegroundCompat(Notification notification)
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(29))
        {
            StartForeground(NotificationId, notification);
            return;
        }

        try
        {
            // systemExempted: allowed for apps holding the exact-alarm permission (Android 14+). mediaPlayback as well,
            // so Android 16's background-audio hardening treats the ringing sound as foreground playback.
            ServiceCompat.StartForeground(this, NotificationId, notification,
                OperatingSystem.IsAndroidVersionAtLeast(34)
                    ? (int)(ForegroundService.TypeSystemExempted | ForegroundService.TypeMediaPlayback)
                    : (int)ForegroundService.TypeMediaPlayback);
        }
        catch (Java.Lang.Exception)
        {
            ServiceCompat.StartForeground(this, NotificationId, notification, (int)ForegroundService.TypeMediaPlayback);
        }
    }

    /// <summary>The alarms channel: high importance for the full-screen intent; silent, because the service plays the sound.</summary>
    public static void EnsureChannel(Context context)
    {
        var manager = (NotificationManager)context.GetSystemService(NotificationService)!;
        if (manager.GetNotificationChannel(Channel) is { } existing)
        {
            // Only the name and description may change (the app language); importance and sound stay the user's.
            if (existing.Name != Strings.Get("Channel_Alarms"))
            {
                existing.Name = Strings.Get("Channel_Alarms");
                existing.Description = Strings.Get("Channel_AlarmsHint");
                manager.CreateNotificationChannel(existing);
            }

            return;
        }

        var channel = new NotificationChannel(Channel, Strings.Get("Channel_Alarms"), NotificationImportance.High)
        {
            Description = Strings.Get("Channel_AlarmsHint"),
            LockscreenVisibility = NotificationVisibility.Public,
        };
        channel.SetSound(null, null);
        channel.EnableVibration(false);
        channel.SetBypassDnd(true);
        manager.CreateNotificationChannel(channel);
    }
}

/// <summary>Android 10+ "physical activity" runtime permission, for the step detector (Steps mission).</summary>
internal sealed class ActivityRecognitionPermission : Permissions.BasePlatformPermission
{
    public override (string androidPermission, bool isRuntime)[] RequiredPermissions =>
        OperatingSystem.IsAndroidVersionAtLeast(29) ? [(Android.Manifest.Permission.ActivityRecognition, true)] : [];
}
