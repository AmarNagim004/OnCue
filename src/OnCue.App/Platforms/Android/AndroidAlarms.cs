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
internal sealed partial class AndroidAlarmScheduler(INotificationScheduler notifications) : IAlarmScheduler
{
    public const string ActionRing = "com.oncue.app.ALARM_RING";
    private const string PrefsName = "oncue_alarms";
    private const string ArmedKeys = "armed_keys";

    private MediaPlayer? _preview;
    private Vibrator? _vibrationPreview;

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
            MakerKeepAwake = MakerSettings().Any(i => i.ResolveActivity(Ctx.PackageManager!) is not null) ? Maker : null,
        };
    }

    private static string Maker => (Build.Manufacturer ?? "").ToLowerInvariant() switch
    {
        var m when m.Contains("samsung") => "samsung",
        var m when m.Contains("xiaomi") || m.Contains("redmi") || m.Contains("poco") => "xiaomi",
        _ => "",
    };

    /// <summary>The phone maker's screen that keeps apps running (killed apps can't ring), newest first.</summary>
    private static IEnumerable<Intent> MakerSettings()
    {
        static Intent Component(string package, string activity) =>
            new Intent().SetComponent(new ComponentName(package, activity)).AddFlags(ActivityFlags.NewTask)!;

        switch (Maker)
        {
            case "samsung":
                // Battery → Background usage limits → Never sleeping apps.
                yield return Component("com.samsung.android.lool", "com.samsung.android.sm.battery.ui.BatteryActivity");
                yield return Component("com.samsung.android.lool", "com.samsung.android.sm.ui.battery.BatteryActivity");
                yield return Component("com.samsung.android.sm", "com.samsung.android.sm.ui.battery.BatteryActivity");
                break;
            case "xiaomi":
                yield return Component("com.miui.securitycenter", "com.miui.permcenter.autostart.AutoStartManagementActivity");
                break;
        }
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
            case AlarmPermission.MakerKeepAwake:
                foreach (var intent in MakerSettings())
                {
                    if (intent.ResolveActivity(Ctx.PackageManager!) is not null && Start(intent))
                    {
                        return true;
                    }
                }

                return Start(new Intent(Android.Provider.Settings.ActionApplicationDetailsSettings, package));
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

        var intent = AlarmRingService.StartIntent(Ctx, sound.AlarmId, sound.Title, sound.Sound, sound.Vibrate, sound.Vibration, sound.GradualVolume, sound.IsTest);
        AndroidX.Core.Content.ContextCompat.StartForegroundService(Ctx, intent);
        return Task.CompletedTask;
    }

    public Task StopRingingAsync()
    {
        // Core settled the ring (mission done, snoozed): nothing may bring it back, also with the service gone.
        AlarmRingService.Forget(Ctx);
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

    /// <summary>A few seconds of a vibration pattern, as the alarm plays it (M27).</summary>
    public Task PreviewVibrationAsync(string? pattern)
    {
        _vibrationPreview?.Cancel();
        _vibrationPreview = null;
        if (pattern is null || AlarmRingService.RingingId is not null)
        {
            return Task.CompletedTask;
        }

        var (timings, amplitudes) = VibrationPatterns.Get(pattern).Waveform(untilMs: 5000);
        _vibrationPreview = AlarmRingService.DefaultVibrator(Ctx);
        AlarmRingService.Vibrate(_vibrationPreview, timings, amplitudes, repeat: -1);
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
                .PutExtra(AlarmRingService.ExtraVibration, ring.Vibration)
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
                if (alarms.Current is { IsTest: false })
                {
                    // A ring still going before the restart (or the update) rings again (M25 5h).
                    await alarms.EnsureSoundAsync();
                }

                if (wakeUp is not null)
                {
                    // A new time zone moves the wall-clock times of wake-up alarms (the events stay put).
                    await wakeUp.RegenerateAsync();
                }

                if (reminders is not null)
                {
                    await reminders.RescheduleAsync();
                }

                // After a reboot, an update or a new time zone the widgets need a snapshot and their schedule (M25).
                if (IPlatformApplication.Current?.Services.GetService<OnCue.Core.Widgets.WidgetService>() is { } widgets)
                {
                    await widgets.RefreshNowAsync();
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
/// <para>
/// It survives being closed (M25 5h, DECISIONS §33): the ring is saved in preferences, so a sticky restart resumes it;
/// swiping OnCue away brings the ringing screen straight back; and an exact alarm kept 10 s ahead (pushed every 5 s)
/// rings again if the process dies. After 30 minutes the sound rests for 5, then rings again (<see cref="RingGuard"/>).
/// </para>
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

    /// <summary>The vibration pattern's key (M27); missing = Basic.</summary>
    public const string ExtraVibration = "oncue.alarm.vibration";
    public const string ExtraGradual = "oncue.alarm.gradual";
    public const string ExtraTest = "oncue.alarm.test";

    /// <summary>The ring is brought back (backup alarm, restart): an alarm that is still ringing carries on as it is.</summary>
    public const string ExtraResume = "oncue.alarm.resume";

    public const string Channel = "alarms";
    private const int NotificationId = 0x0A1A;
    private const int BackupRequestCode = 0x0A1D;
    private const string RingPrefs = "oncue_ring";

    /// <summary>The wake lock is renewed per sound cycle (30 min on, 5 off).</summary>
    private static readonly TimeSpan WakeLockFor = RingGuard.MaxSound + RingGuard.Rest;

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
    private string _title = "";
    private bool _test;
    private VibrationPattern? _pattern;
    private bool _resting;
    private DateTimeOffset _since;
    private DateTime _broughtBackAt;
    private DateTime _backupAt;
    private AudioDeviceCallback? _routeCallback;

    public static AlarmRingService? Current { get; private set; }

    public static Guid? RingingId { get; private set; }

    public static Intent StartIntent(Context context, Guid id, string title, string sound, bool vibrate, string? vibration, bool gradual, bool test) =>
        new Intent(context, typeof(AlarmRingService)).SetAction(ActionStart)
            .PutExtra(ExtraId, id.ToString()).PutExtra(ExtraTitle, title).PutExtra(ExtraSound, sound)
            .PutExtra(ExtraVibrate, vibrate).PutExtra(ExtraVibration, vibration).PutExtra(ExtraGradual, gradual).PutExtra(ExtraTest, test)!;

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

        if (intent is null)
        {
            // A sticky restart after the process was killed mid-ring: resume the saved ring instead of stopping.
            intent = Saved(this);
        }

        if (intent?.GetStringExtra(ExtraId) is not { } idText || !Guid.TryParse(idText, out var id))
        {
            StopRinging();
            return StartCommandResult.NotSticky;
        }

        if (intent.GetBooleanExtra(ExtraResume, false) && RingingId == id)
        {
            // The backup alarm fired while we still ring (or rest: the phone slept through the end of the rest).
            if (_resting)
            {
                _resting = false;
                ResumeSound();
            }

            return StartCommandResult.Sticky;
        }

        var title = intent.GetStringExtra(ExtraTitle) ?? Strings.Get("Alarm_DefaultTitle");
        var test = intent.GetBooleanExtra(ExtraTest, false);
        StartForegroundCompat(BuildNotification(id, title, canSnooze: true));

        if (RingingId != id)
        {
            StopSound();
            RingingId = id;
            _ringingId = id;
            _title = title;
            _test = test;
            _startedAt = DateTime.UtcNow;
            _since = intent.GetLongExtra(ExtraSince, 0) is > 0 and var since ? DateTimeOffset.FromUnixTimeMilliseconds(since) : DateTimeOffset.UtcNow;
            _gradual = intent.GetBooleanExtra(ExtraGradual, true) && !intent.GetBooleanExtra(ExtraResume, false);
            var sound = intent.GetStringExtra(ExtraSound) ?? AlarmSounds.Default;
            var vibration = VibrationPatterns.Effective(intent.GetBooleanExtra(ExtraVibrate, true), intent.GetStringExtra(ExtraVibration));
            _pattern = vibration is null ? null : VibrationPatterns.Get(vibration);
            if (!test)
            {
                Save(this, id, title, sound, vibration, _since);
            }

            StartSound(sound);

            // Straight to the ringing screen (M26): before, the first bring-to-front waited for the first tick.
            _broughtBackAt = default;
            BringBackOnTop();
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
        CancelBackup(this);
        RingingId = null;
        StopForeground(StopForegroundFlags.Remove);
        StopSelf();
    }

    /// <summary>
    /// OnCue was swiped away from recents mid-ring: the ringing screen comes straight back (with "Display over other
    /// apps") and the full-screen notification is posted again. The service itself keeps ringing.
    /// </summary>
    public override void OnTaskRemoved(Intent? rootIntent)
    {
        base.OnTaskRemoved(rootIntent);
        if (RingingId is not { } id || _test
            || RingGuard.Decide(new RingState(id, _since, HasMission: true, IsTest: false), RingEvent.Terminating, DateTimeOffset.UtcNow, RingPlatform.Android).Kind != RingActionKind.Resume)
        {
            return;
        }

        _broughtBackAt = default;
        BringBackOnTop();
        StartForegroundCompat(BuildNotification(id, _title, canSnooze: true));
    }

    public const string ExtraSince = "oncue.alarm.since";

    /// <summary>The ring in progress, saved so a restarted service can resume it.</summary>
    private static void Save(Context context, Guid id, string title, string sound, string? vibration, DateTimeOffset since) =>
        context.GetSharedPreferences(RingPrefs, FileCreationMode.Private)!.Edit()!
            .PutString("id", id.ToString())!
            .PutString("title", title)!
            .PutString("sound", sound)!
            .PutBoolean("vibrate", vibration is not null)!
            .PutString("vibration", vibration)!
            .PutLong("since", since.ToUnixTimeMilliseconds())!
            .Commit(); // before anything can kill us

    /// <summary>The saved ring as a start intent, or null (none, or too old to mean anything: <see cref="RingGuard.GiveUpAfter"/>).</summary>
    public static Intent? Saved(Context context)
    {
        var prefs = context.GetSharedPreferences(RingPrefs, FileCreationMode.Private)!;
        if (!Guid.TryParse(prefs.GetString("id", null), out var id))
        {
            return null;
        }

        var since = DateTimeOffset.FromUnixTimeMilliseconds(prefs.GetLong("since", 0));
        if (RingGuard.Decide(new RingState(id, since, HasMission: true, IsTest: false), RingEvent.ProcessRestart, DateTimeOffset.UtcNow, RingPlatform.Android).Kind == RingActionKind.GiveUp)
        {
            Forget(context);
            return null;
        }

        return new Intent(context, typeof(AlarmRingService)).SetAction(ActionStart)
            .PutExtra(ExtraId, id.ToString())
            .PutExtra(ExtraTitle, prefs.GetString("title", null) ?? Strings.Get("Alarm_DefaultTitle"))
            .PutExtra(ExtraSound, prefs.GetString("sound", null) ?? AlarmSounds.Default)
            .PutExtra(ExtraVibrate, prefs.GetBoolean("vibrate", true))
            .PutExtra(ExtraVibration, prefs.GetString("vibration", null))
            .PutExtra(ExtraGradual, false)
            .PutExtra(ExtraSince, since.ToUnixTimeMilliseconds())
            .PutExtra(ExtraResume, true)!;
    }

    /// <summary>The ring is settled (Core stopped it): forget it and its backup alarm.</summary>
    public static void Forget(Context context)
    {
        context.GetSharedPreferences(RingPrefs, FileCreationMode.Private)!.Edit()!.Clear()!.Commit();
        CancelBackup(context);
    }

    /// <summary>
    /// The dead-man's switch: an exact alarm-clock alarm a few seconds ahead that starts the ring again. While we ring
    /// it's pushed on every few seconds and never fires; if the process dies, it rings within 10 s.
    /// </summary>
    private void PushBackup(DateTimeOffset at)
    {
        if (Saved(this) is not { } intent)
        {
            return;
        }

        var manager = (AlarmManager)GetSystemService(AlarmService)!;
        var broadcast = new Intent(this, typeof(AlarmReceiver)).SetAction(AndroidAlarmScheduler.ActionRing)
            .SetData(Android.Net.Uri.Parse("oncue-alarm://backup"))!
            .PutExtras(intent)!;
        var operation = PendingIntent.GetBroadcast(this, BackupRequestCode, broadcast, PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent)!;
        var show = PendingIntent.GetActivity(this, BackupRequestCode + 1, MainActivity.RingIntent(this, _ringingId),
            PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent)!;
        try
        {
            manager.SetAlarmClock(new AlarmManager.AlarmClockInfo(at.ToUnixTimeMilliseconds(), show), operation);
        }
        catch (Java.Lang.SecurityException)
        {
            manager.SetAndAllowWhileIdle(AlarmType.RtcWakeup, at.ToUnixTimeMilliseconds(), operation);
        }
    }

    private static void CancelBackup(Context context)
    {
        var broadcast = new Intent(context, typeof(AlarmReceiver)).SetAction(AndroidAlarmScheduler.ActionRing)
            .SetData(Android.Net.Uri.Parse("oncue-alarm://backup"));
        if (PendingIntent.GetBroadcast(context, BackupRequestCode, broadcast, PendingIntentFlags.Immutable | PendingIntentFlags.NoCreate) is { } operation)
        {
            ((AlarmManager)context.GetSystemService(AlarmService)!).Cancel(operation);
            operation.Cancel();
        }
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

    private static AudioAttributes AlarmAttributes() => new AudioAttributes.Builder()
        .SetUsage(AudioUsageKind.Alarm)!
        .SetContentType(AudioContentType.Sonification)!
        .Build()!;

    /// <summary>
    /// A player for a sound key: an imported sound's MP3 (M27), or a bundled sound from res/raw. An imported sound that
    /// isn't on this phone, or can't be played, rings the default sound.
    /// </summary>
    public static MediaPlayer? CreatePlayer(Context context, string soundKey, bool loop)
    {
        if (OnCue.Services.MauiSoundFileStore.FileFor(soundKey) is { } mp3)
        {
            var imported = new MediaPlayer();
            try
            {
                imported.SetAudioAttributes(AlarmAttributes());
                imported.SetDataSource(mp3);
                imported.Looping = loop;
                imported.Prepare();
                return imported;
            }
            catch (Exception ex) when (ex is Java.IO.IOException or Java.Lang.IllegalStateException or Java.Lang.IllegalArgumentException)
            {
                Android.Util.Log.Warn("OnCue", $"Imported sound can't play, ringing the default: {ex.Message}");
                imported.Release();
            }
        }

        var name = Path.GetFileNameWithoutExtension(AlarmSounds.FileName(soundKey));
        var resId = context.Resources!.GetIdentifier(name, "raw", context.PackageName);
        if (resId == 0)
        {
            return null;
        }

        var player = new MediaPlayer();
        player.SetAudioAttributes(AlarmAttributes());
        var afd = context.Resources.OpenRawResourceFd(resId)!;
        player.SetDataSource(afd.FileDescriptor, afd.StartOffset, afd.Length);
        afd.Close();
        player.Looping = loop;
        player.Prepare();
        return player;
    }

    private void StartSound(string sound)
    {
        var power = (PowerManager)GetSystemService(PowerService)!;
        _wakeLock = power.NewWakeLock(WakeLockFlags.Partial, "oncue:alarm");
        _wakeLock?.SetReferenceCounted(false); // acquiring again renews the timeout
        _wakeLock?.Acquire((long)WakeLockFor.TotalMilliseconds);

        // Like Alarmy: the alarm volume goes to 100 % while it rings and back to what it was afterwards. Turning it
        // down (volume keys outside the ringing screen, the volume panel) is undone on the next tick.
        _audio = (AudioManager?)GetSystemService(AudioService);
        _savedAlarmVolume = _audio?.GetStreamVolume(Android.Media.Stream.Alarm);
        ForceMaxVolume();

        _player = CreatePlayer(this, sound, loop: true);
        ApplyVolume();
        _handler = new Handler(Looper.MainLooper!);
        PreferSpeaker();
        _player?.Start();
        WatchRoute();

        StartVibrating();

        // Volume ramp, duck recovery, the backup alarm and the rest after a long ring.
        _tick = new Java.Lang.Runnable(Tick);
        _handler.PostDelayed(_tick, 500);
    }

    private void Tick()
    {
        var now = DateTimeOffset.UtcNow;
        if (_test)
        {
            // A test from the editor just stops after the longest stretch.
            if (now - _since > RingGuard.MaxSound)
            {
                StopRinging();
                return;
            }
        }
        else
        {
            var action = RingGuard.Decide(new RingState(_ringingId, _since, HasMission: true, IsTest: false), RingEvent.Tick, now, RingPlatform.Android);
            switch (action.Kind)
            {
                case RingActionKind.GiveUp:
                    // Hours without an answer: nobody is there. End it here and in Core.
                    Forget(this);
                    StopRinging();
                    var alarms = IPlatformApplication.Current?.Services.GetService<AlarmService>();
                    _ = Task.Run(async () => { if (alarms is not null) await alarms.GiveUpStaleRingAsync(); });
                    return;
                case RingActionKind.Rest when action.At is { } until:
                    if (!_resting)
                    {
                        // Half an hour without an answer: the sound rests (a stuck player, a phone left at home), the
                        // ring doesn't end. The backup alarm brings it back if the process dies meanwhile.
                        _resting = true;
                        PauseSound();
                        PushBackup(until);
                    }

                    break;
                default:
                    if (_resting)
                    {
                        _resting = false;
                        ResumeSound();
                    }

                    if (DateTime.UtcNow - _backupAt >= RingGuard.AndroidBackupEvery && action.At is { } at)
                    {
                        _backupAt = DateTime.UtcNow;
                        PushBackup(at);
                    }

                    break;
            }
        }

        if (!_resting)
        {
            ForceMaxVolume();
            ApplyVolume();
            BringBackOnTop();
        }

        _handler?.PostDelayed(_tick!, 500);
    }

    private void PauseSound()
    {
        try
        {
            _player?.Pause();
        }
        catch (Java.Lang.IllegalStateException)
        {
        }

        _vibrator?.Cancel();
        _vibrator = null;
    }

    private void ResumeSound()
    {
        _startedAt = DateTime.UtcNow;
        _wakeLock?.Acquire((long)WakeLockFor.TotalMilliseconds);
        try
        {
            _player?.Start();
        }
        catch (Java.Lang.IllegalStateException)
        {
        }

        StartVibrating();
    }

    /// <summary>The alarm's vibration pattern on repeat (M27; Basic is the 0.8 s on, 0.6 s off of before).</summary>
    private void StartVibrating()
    {
        if (_pattern is { } pattern)
        {
            var (timings, amplitudes, repeat) = pattern.Waveform();
            _vibrator = DefaultVibrator(this);
            Vibrate(_vibrator, timings, amplitudes, repeat);
        }
    }

    public static Vibrator? DefaultVibrator(Context context) =>
        OperatingSystem.IsAndroidVersionAtLeast(31)
            ? ((VibratorManager)context.GetSystemService(VibratorManagerService)!).DefaultVibrator
#pragma warning disable CA1422 // pre-31 service
            : (Vibrator?)context.GetSystemService(VibratorService);
#pragma warning restore CA1422

    /// <summary>
    /// Plays a waveform as an alarm vibration (it goes through Do Not Disturb like the alarm sound). The strengths
    /// only where the motor can vary them; elsewhere every beat is full strength.
    /// </summary>
    public static void Vibrate(Vibrator? vibrator, long[] timings, int[] amplitudes, int repeat)
    {
        if (vibrator is null || !vibrator.HasVibrator)
        {
            return;
        }

        var effect = vibrator.HasAmplitudeControl
            ? VibrationEffect.CreateWaveform(timings, amplitudes, repeat)!
            : VibrationEffect.CreateWaveform(timings, repeat)!;
        if (OperatingSystem.IsAndroidVersionAtLeast(33))
        {
            vibrator.Vibrate(effect, VibrationAttributes.CreateForUsage((int)VibrationAttributesUsageType.Alarm));
        }
        else
        {
#pragma warning disable CA1422
            vibrator.Vibrate(effect, new AudioAttributes.Builder().SetUsage(AudioUsageKind.Alarm)!.Build());
#pragma warning restore CA1422
        }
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

    /// <summary>
    /// The ring plays through the phone's speaker (M26, DECISIONS §34). Alarm attributes already include the speaker,
    /// but a connected headset or Bluetooth device can take the stream; the preferred device keeps it on the speaker
    /// (some phone makers add the headset by policy: then both play). Android 9+; on 8.x the attributes do the work.
    /// </summary>
    private void PreferSpeaker()
    {
        if (_player is null || _audio is null || !OperatingSystem.IsAndroidVersionAtLeast(28))
        {
            return;
        }

        try
        {
            if (_audio.GetDevices(GetDevicesTargets.Outputs)?.FirstOrDefault(d => d.Type == AudioDeviceType.BuiltinSpeaker) is { } speaker)
            {
                _player.SetPreferredDevice(speaker);
            }
        }
        catch (Java.Lang.Exception)
        {
        }
    }

    /// <summary>Headphones or Bluetooth came or went while it rings: the speaker is chosen again, and the route logged.</summary>
    private void WatchRoute()
    {
        if (_audio is null)
        {
            return;
        }

        _routeCallback ??= new RouteCallback(this);
        _audio.RegisterAudioDeviceCallback(_routeCallback, _handler);
        LogRoute("start");
    }

    private void OnDevicesChanged()
    {
        if (RingingId is null || _player is null)
        {
            return;
        }

        PreferSpeaker();
        // The new route settles a moment after the device change.
        _handler?.PostDelayed(new Java.Lang.Runnable(() => LogRoute("route")), 700);
    }

    /// <summary>Where the ring plays now, into the route log (Settings → About → Last alarm).</summary>
    private void LogRoute(string note)
    {
        if (RingingId is not { } id || IPlatformApplication.Current?.Services.GetService<RingRouteLogService>() is not { } log)
        {
            return;
        }

        var outputs = CurrentOutputs();
        _ = Task.Run(() => log.RecordAsync(id, _since, ownSound: true, outputs, note));
    }

    /// <summary>
    /// The device the ring's player is routed to (the speaker, once preferred). Without one yet, Android 13+ says
    /// where alarm audio goes in general (speaker and headset both, where the policy adds it).
    /// </summary>
    private List<RingOutput> CurrentOutputs()
    {
        var list = new List<RingOutput>();
        try
        {
            IEnumerable<AudioDeviceInfo> devices = [];
            if (OperatingSystem.IsAndroidVersionAtLeast(28) && _player?.RoutedDevice is { } routed)
            {
                devices = [routed];
            }
            else if (OperatingSystem.IsAndroidVersionAtLeast(33) && _audio is not null)
            {
                devices = _audio.GetAudioDevicesForAttributes(AlarmAttributes()) ?? [];
            }

            foreach (var device in devices)
            {
                // Newer types are plain constants: comparing against them on an older Android is harmless.
#pragma warning disable CA1416
                var kind = device.Type switch
                {
                    AudioDeviceType.BuiltinSpeaker or AudioDeviceType.BuiltinSpeakerSafe => RingOutputKind.Speaker,
                    AudioDeviceType.BuiltinEarpiece => RingOutputKind.EarSpeaker,
                    AudioDeviceType.WiredHeadset or AudioDeviceType.WiredHeadphones or AudioDeviceType.UsbHeadset
                        or AudioDeviceType.UsbDevice or AudioDeviceType.LineAnalog => RingOutputKind.Headphones,
                    AudioDeviceType.BluetoothA2dp or AudioDeviceType.BluetoothSco or AudioDeviceType.BleHeadset
                        or AudioDeviceType.BleSpeaker or AudioDeviceType.BleBroadcast or AudioDeviceType.HearingAid => RingOutputKind.Bluetooth,
                    _ => RingOutputKind.Other,
                };
#pragma warning restore CA1416
                list.Add(new RingOutput(kind, device.ProductNameFormatted?.ToString()));
            }
        }
        catch (Java.Lang.Exception)
        {
        }

        return list;
    }

    private sealed class RouteCallback(AlarmRingService service) : AudioDeviceCallback
    {
        public override void OnAudioDevicesAdded(AudioDeviceInfo[]? addedDevices) => service.OnDevicesChanged();

        public override void OnAudioDevicesRemoved(AudioDeviceInfo[]? removedDevices) => service.OnDevicesChanged();
    }

    private void StopSound()
    {
        if (_tick is not null)
        {
            _handler?.RemoveCallbacks(_tick);
        }

        if (_routeCallback is not null)
        {
            _audio?.UnregisterAudioDeviceCallback(_routeCallback);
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
