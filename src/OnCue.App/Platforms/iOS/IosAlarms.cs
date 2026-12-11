using System.Text.Json;
using AudioToolbox;
using AVFoundation;
using CoreGraphics;
using Foundation;
using MediaPlayer;
using OnCue.Core.Abstractions;
using OnCue.Core.Alarms;
using OnCue.Services;
using Plugin.LocalNotification;
using Plugin.LocalNotification.Core.Models;
using Plugin.LocalNotification.Core.Models.AppleOption;
using UIKit;

namespace OnCue;

/// <summary>
/// iOS alarms, two ways (DECISIONS §10, §17):
/// <list type="bullet">
/// <item><b>iOS 26+ with AlarmKit allowed:</b> real system alarms (ring through silent mode and Focus, system alarm UI
/// on the lock screen) through the Swift bridge. A mission alarm also gets follow-up alarms that ring again after
/// "Stop" until the mission is done in the app. When the app is in front, it takes over the ring with its own ringing
/// screen and silences the system alert.</item>
/// <item><b>Otherwise:</b> each ring is a chain of notifications one minute apart, each playing a bundled ≤ 30 s
/// alarm sound. Opening the app from one shows the ringing screen. Notifications don't break through silent mode or
/// Focus.</item>
/// </list>
/// In both, the ringing screen plays the sound in-app (also in silent mode, and on in the background thanks to the
/// audio background mode) until the mission is done. And while OnCue runs in the background it also rings alarms
/// itself, like Alarmy: full volume held, volume buttons can't silence it (IosAlarms.Background.cs, DECISIONS §21).
/// The system alarm always shows its full-screen alert as well (M25, DECISIONS §33); stopped without the mission, it
/// comes back within seconds while OnCue runs.
/// </summary>
internal sealed partial class IosAlarmScheduler(INotificationScheduler notifications) : IAlarmScheduler
{
    public const string DataPrefix = "alarm:";

    private readonly Lock _sync = new();
    private readonly Dictionary<Guid, (Guid AlarmId, DateTimeOffset At)> _systemAlarms = []; // AlarmKit id → alarm (kept an hour)
    private readonly List<SystemAlarm> _again = []; // alerts brought back after a stop without the mission
    private HashSet<Guid> _alerting = []; // alarm ids whose system alert is showing
    private bool _observing;
    private AlarmKitState? _loggedState;

    private AVAudioPlayer? _player;
    private AVAudioPlayer? _preview;
    private Guid? _ringing;
    private DateTime _startedAt;
    private DateTime _duckedUntil;
    private bool _gradual;
    private NSTimer? _timer;
    private MPVolumeView? _volumeView;
    private IDisposable? _volumeObserver;
    private float? _savedVolume;

    public bool CanRing => true;

    public RingStyle Style => IosAlarmKit.State == AlarmKitState.Authorized ? RingStyle.SystemAlarms : RingStyle.NotificationChain;

    public async Task ArmAsync(IReadOnlyList<ScheduledRing> rings)
    {
        EnsureBackgroundRinger();
        lock (_sync)
        {
            _armed = rings;

            // Alerts brought back belong to a ring still going; once it's done (or long past) they go.
            var old = DateTimeOffset.UtcNow - TimeSpan.FromMinutes(1);
            _again.RemoveAll(a => a.At < old || !rings.Any(r => r.IsActive && r.AlarmId == a.AlarmId));
        }

        await ArmPlatformAsync(rings);
        ScheduleTakeover();
    }

    /// <summary>The system alarms or notification chains for these rings, minus the rings OnCue rings itself.</summary>
    private async Task ArmPlatformAsync(IReadOnlyList<ScheduledRing> rings)
    {
        await _armGate.WaitAsync();
        try
        {
            await ArmPlatformCoreAsync(rings);
        }
        finally
        {
            _armGate.Release();
        }
    }

    private async Task ArmPlatformCoreAsync(IReadOnlyList<ScheduledRing> rings)
    {
        var kit = IosAlarmKit.State;
        if (!_observing && kit != _loggedState)
        {
            // Once per state: shows in the simulator smoke test's console that the Swift bridge is linked.
            _loggedState = kit;
            Console.WriteLine($"OnCue AlarmKit: {kit}");
        }

        if (kit == AlarmKitState.Authorized)
        {
            var (failures, error) = await ArmSystemAlarmsAsync(rings);
            if (failures >= 0)
            {
                await ArmNotificationsAsync([]); // chains from before AlarmKit was allowed
                if (failures > 0)
                {
                    Console.WriteLine($"OnCue AlarmKit: {failures} alarm(s) failed: {error}");
                }

                return;
            }

            // AlarmKit refused everything (it was turned off a moment ago?): notifications keep the alarms going.
            Console.WriteLine($"OnCue AlarmKit unavailable, falling back to notifications: {error}");
        }
        else if (kit == AlarmKitState.Denied)
        {
            await IosAlarmKit.SyncAsync(SyncJson([])); // system alarms from when it was allowed, if iOS kept them
        }

        await ArmNotificationsAsync(rings);
    }

    public async Task<AlarmPermissions> GetPermissionsAsync()
    {
        var access = await notifications.GetAccessAsync();
        return IosAlarmKit.State switch
        {
            AlarmKitState.Authorized => new AlarmPermissions { SystemAlarmState = SystemAlarmState.Allowed },
            // Asking for AlarmKit is the fix; notifications only matter if that's refused.
            AlarmKitState.NotDetermined => new AlarmPermissions { SystemAlarms = NotificationAccess.NotAsked, SystemAlarmState = SystemAlarmState.NotAsked },
            AlarmKitState.Denied => new AlarmPermissions { SystemAlarms = NotificationAccess.Denied, Notifications = access, SystemAlarmState = SystemAlarmState.Denied },
            _ => new AlarmPermissions
            {
                Notifications = access,
                SystemAlarmState = !OperatingSystem.IsIOSVersionAtLeast(26) ? SystemAlarmState.OsTooOld : SystemAlarmState.NotInBuild,
            },
        };
    }

    public async Task<bool> FixAsync(AlarmPermission permission)
    {
        switch (permission)
        {
            case AlarmPermission.SystemAlarms:
                if (IosAlarmKit.State == AlarmKitState.NotDetermined)
                {
                    if (await IosAlarmKit.RequestAsync() == AlarmKitState.Authorized)
                    {
                        // Move the alarms from notifications to system alarms now.
                        if (IPlatformApplication.Current?.Services.GetService<AlarmService>() is { } alarms)
                        {
                            await alarms.RearmAsync();
                        }
                    }
                }
                else
                {
                    // Refused once: only OnCue's page in the Settings app can change it.
                    await MainThread.InvokeOnMainThreadAsync(AppInfo.Current.ShowSettingsUI);
                }

                return true;
            case AlarmPermission.Notifications:
                if (await notifications.RequestAccessAsync() != NotificationAccess.Granted)
                {
                    await notifications.OpenSettingsAsync();
                }

                return true;
            case AlarmPermission.Motion:
                return await new OnCue.Services.MauiMotionSensors().GetStepsAsync(request: true) == SensorAvailability.Available;
            default:
                return false;
        }
    }

    public Task StartRingingAsync(RingingSound sound)
    {
        // In front, the app's ringing screen takes over from a system alarm that is still sounding. In the
        // background the system alert stays: it's the full-screen alarm on the lock screen (M25 5a).
        if (!_background)
        {
            IosAlarmKit.StopAlerting();
        }

        if (_ringing == sound.AlarmId && _player?.Playing == true)
        {
            return Task.CompletedTask;
        }

        StopPlayer();
        StopKeepAlive();
        // Mixable, so the system alarm next to it can't silence it; another route than the speaker switches mode (IosAlarms.Route.cs).
        UseRingSession();

        _player = Load(sound.Sound);
        if (_player is null)
        {
            return Task.CompletedTask;
        }

        _ringing = sound.AlarmId;
        _ringAt = RingStart(sound.AlarmId);
        _lastRouteTry = default;
        _ringingTitle = sound.Title;
        _ringingTest = sound.IsTest;
        MainThread.BeginInvokeOnMainThread(HoldMaxVolume);
        _startedAt = DateTime.UtcNow;
        _gradual = sound.GradualVolume;
        _player.NumberOfLoops = -1;
        ApplyVolume();
        _player.Play();
        RouteToSpeaker("start", force: true);

        _timer = NSTimer.CreateRepeatingScheduledTimer(1.0, _ =>
        {
            ApplyVolume();
            KeepVolumeUp();
            CheckRoute();
            OnRingingTick();
        });
        Vibrate(sound.Pattern); // the alarm's pattern as a rhythm of the standard vibration (M27)
        return Task.CompletedTask;
    }

    public Task StopRingingAsync()
    {
        IosAlarmKit.StopAlerting();
        StopPlayer();
        ReleaseRoute();
        MainThread.BeginInvokeOnMainThread(ReleaseVolume);
        AVAudioSession.SharedInstance().SetActive(false, AVAudioSessionSetActiveOptions.NotifyOthersOnDeactivation, out _);
        OnRingingStopped();
        return Task.CompletedTask;
    }

    public void Duck(TimeSpan duration)
    {
        _duckedUntil = DateTime.UtcNow + duration;
        ApplyVolume();
    }

    public Task PreviewAsync(string? soundKey)
    {
        _preview?.Stop();
        _preview = null;
        if (soundKey is not null && _ringing is null)
        {
            // The normal route (headphones play it): a preview is not an alarm.
            AVAudioSession.SharedInstance().SetCategory(AVAudioSessionCategory.Playback, (AVAudioSessionCategoryOptions)0, out _);
            _preview = Load(soundKey);
            _preview?.Play();
        }

        return Task.CompletedTask;
    }

    // ---------------------------------------------------------------- System alarms (AlarmKit)

    private async Task<(int Failures, string? Error)> ArmSystemAlarmsAsync(IReadOnlyList<ScheduledRing> rings)
    {
        StartObserving();
        // Rings OnCue claimed stay armed too: AlarmKit presents every ring (full screen on the lock screen, a banner
        // in use, the Dynamic Island), next to OnCue's own sound. In front the app silences it (M25 5a). Their sound is
        // silence: while a system alarm sounds, iOS turns OnCue's sound down to the ringer volume (fix of 11 Dec).
        var now = DateTimeOffset.UtcNow;
        IEnumerable<SystemAlarm> planned = AlarmPlanner.SystemAlarms(rings, now, OnCue.UI.Resources.Strings.Get("Alarm_FollowUpTitle"),
            IosAlarmKit.CanOpenApp, IosSoundFiles.SystemFileName);
        if (IosSoundFiles.SilentFileName() is { } silent)
        {
            planned = AlarmPlanner.SilenceRungInApp(planned, IsClaimed, silent);
        }

        var alarms = planned.ToList();
        lock (_sync)
        {
            alarms.AddRange(_again.Where(a => a.At > now && alarms.All(x => x.Id != a.Id)));
            var old = now - TimeSpan.FromHours(1);
            foreach (var stale in _systemAlarms.Where(p => p.Value.At < old).Select(p => p.Key).ToList())
            {
                _systemAlarms.Remove(stale);
            }

            foreach (var a in alarms)
            {
                _systemAlarms[a.Id] = (a.AlarmId, a.At);
            }
        }

        return await IosAlarmKit.SyncAsync(SyncJson(alarms));
    }

    private static string SyncJson(IReadOnlyList<SystemAlarm> alarms)
    {
        using var buffer = new MemoryStream();
        using (var json = new Utf8JsonWriter(buffer))
        {
            json.WriteStartObject();
            json.WriteString("tint", OnCue.Services.BrandColors.AccentHex);
            json.WriteString("ink", OnCue.Services.BrandColors.InkHex);
            json.WriteString("stop", OnCue.UI.Resources.Strings.Get("Ring_Stop"));
            json.WriteString("snooze", OnCue.UI.Resources.Strings.Get("Alarm_Snooze"));
            json.WriteString("open", OnCue.UI.Resources.Strings.Get("Alarm_OpenOnCue"));
            json.WriteStartArray("alarms");
            foreach (var a in alarms)
            {
                json.WriteStartObject();
                json.WriteString("id", a.Id.ToString("D"));
                json.WriteNumber("at", a.At.ToUnixTimeMilliseconds() / 1000.0);
                json.WriteString("title", a.Title);
                json.WriteString("sound", a.Sound);
                json.WriteNumber("snooze", a.SnoozeMinutes);
                json.WriteBoolean("opens", a.OpensApp);
                json.WriteEndObject();
            }

            json.WriteEndArray();
            json.WriteEndObject();
        }

        return System.Text.Encoding.UTF8.GetString(buffer.ToArray());
    }

    /// <summary>
    /// A system alarm starts ringing while OnCue is open: the app's ringing screen takes over (with the mission),
    /// like a notification arriving in the app does. In the background, the system alarm UI handles it.
    /// </summary>
    private void StartObserving()
    {
        if (_observing)
        {
            return;
        }

        _observing = true;
        IosAlarmKit.Observe(ids =>
        {
            var alerting = new HashSet<Guid>();
            List<Guid> stopped;
            lock (_sync)
            {
                foreach (var part in ids.Split(',', StringSplitOptions.RemoveEmptyEntries))
                {
                    if (Guid.TryParse(part, out var kitId) && _systemAlarms.TryGetValue(kitId, out var alarm))
                    {
                        alerting.Add(alarm.AlarmId);
                    }
                }

                stopped = _alerting.Except(alerting).ToList();
                _alerting = alerting;
            }

            MainThread.BeginInvokeOnMainThread(() =>
            {
                foreach (var id in stopped)
                {
                    _ = OnAlertStoppedAsync(id);
                }

                if (alerting.Count > 0)
                {
                    OnAlerting(alerting.First());
                }
            });
        });
    }

    /// <summary>One of our system alarms started alerting (main thread).</summary>
    private void OnAlerting(Guid ringing)
    {
        var inFront = UIApplication.SharedApplication.ApplicationState == UIApplicationState.Active;
        if (_ringing == ringing)
        {
            // OnCue rings this one itself. In front its ringing screen is the alarm; in the background the system
            // alert stays on the lock screen (silent) next to OnCue's sound, which is made sure of again.
            if (inFront)
            {
                IosAlarmKit.StopAlerting();
            }
            else
            {
                KeepRingLoud("system alarm shows");
            }

            return;
        }

        if (!inFront)
        {
            if (IsClaimedNow(ringing))
            {
                // OnCue claimed this ring, so its system alarm is silent: OnCue's sound must play. The takeover
                // starts it at the ring's time; if it hasn't a moment later, start it here.
                _ = Task.Delay(TimeSpan.FromSeconds(1.5)).ContinueWith(_ => MainThread.BeginInvokeOnMainThread(() => _ = RingClaimedAsync(ringing)));
                return;
            }

            // iOS plays this one and picks its route; OnCue's sound may take over (OnAlertStoppedAsync).
            LogSystemOnly(ringing);
            return;
        }

        if (IPlatformApplication.Current?.Services.GetService<AlarmService>() is not { } alarms)
        {
            return;
        }

        if (alarms.Current?.Alarm.Id != ringing)
        {
            _ = alarms.OnRingAsync(ringing);
        }
        else if (alarms.ScreenShowing)
        {
            IosAlarmKit.StopAlerting(); // a follow-up while the mission is on screen
        }
        else
        {
            // A ring OnCue knows but doesn't show (it was closed mid-ring): open the mission; its sound takes over.
            alarms.ResumeRing();
        }
    }

    /// <summary>
    /// A system alert of ours stopped ("slide to stop", a volume or side button) while OnCue runs in the background.
    /// Without the mission done it comes back in seconds, and OnCue keeps (or starts) its own sound with the volume
    /// held and nudges (M25 5c). In front, the app stops alerts itself: nothing to do.
    /// </summary>
    private async Task OnAlertStoppedAsync(Guid alarmId)
    {
        try
        {
            if (!_background || IPlatformApplication.Current?.Services.GetService<AlarmService>() is not { } alarms)
            {
                return;
            }

            if (alarms.Current is null)
            {
                // A ring OnCue didn't take over: the re-arm settles it (a mission alarm counts as ringing).
                await alarms.RearmAsync();
            }

            if (alarms.GuardState() is not { } state || state.AlarmId != alarmId || alarms.Get(alarmId) is not { } alarm)
            {
                return;
            }

            var action = RingGuard.Decide(state, RingEvent.AlertStopped, DateTimeOffset.UtcNow, RingPlatform.Ios);
            if (action is not { Kind: RingActionKind.AlertAgain, At: { } at })
            {
                return;
            }

            var title = alarms.TitleOf(alarm);
            // OnCue's sound first, so the alert that comes back is silent next to it (AlertAgainAsync).
            await MainThread.InvokeOnMainThreadAsync(async () =>
            {
                if (_ringing != alarmId)
                {
                    await StartRingingAsync(new RingingSound(alarmId, title, alarm.Sound, alarm.Vibrate, GradualVolume: false, IsTest: false, alarm.Vibration));
                }

                Nudge(alarmId);
            });
            await AlertAgainAsync(alarm, title, at);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"OnCue alert stop: {ex.Message}");
        }
    }

    /// <summary>Arms one more system alert for a ring still going, at <paramref name="at"/>.</summary>
    private Task AlertAgainAsync(Alarm alarm, string title, DateTimeOffset at)
    {
        var text = string.Format(System.Globalization.CultureInfo.CurrentCulture, OnCue.UI.Resources.Strings.Get("Alarm_FollowUpTitle"), title);
        // Silent while OnCue's own sound plays this alarm (it would be turned down otherwise); the backup follow-ups
        // armed for the ring keep their sound in case OnCue is closed.
        var sound = (_ringing == alarm.Id && _player?.Playing == true ? IosSoundFiles.SilentFileName() : null)
            ?? IosSoundFiles.SystemFileName(alarm.Sound);
        var opens = IosAlarmKit.CanOpenApp;
        var again = new SystemAlarm(AlarmPlanner.SystemAlarmId(alarm.Id, at, text, sound, 0, opens), alarm.Id, at, text, sound, 0, IsFollowUp: true, opens);
        IReadOnlyList<ScheduledRing> armed;
        lock (_sync)
        {
            _again.Add(again);
            armed = _armed;
        }

        return ArmPlatformAsync(armed);
    }

    /// <summary>OnCue claimed a ring of this alarm that is due about now (its system alarm is the silent one).</summary>
    private bool IsClaimedNow(Guid alarmId)
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        lock (_sync)
        {
            return _claims.Any(c => c.AlarmId == alarmId && Math.Abs(c.At - now) <= 30);
        }
    }

    /// <summary>
    /// A claimed ring's (silent) system alarm shows but OnCue's sound doesn't play (the takeover was late or failed):
    /// OnCue rings it now, so the alarm is never silent.
    /// </summary>
    private async Task RingClaimedAsync(Guid alarmId)
    {
        try
        {
            bool alerting;
            lock (_sync)
            {
                alerting = _alerting.Contains(alarmId);
            }

            if (!alerting || (_ringing == alarmId && _player?.Playing == true)
                || IPlatformApplication.Current?.Services.GetService<AlarmService>() is not { } alarms || alarms.Get(alarmId) is not { } alarm)
            {
                if (_ringing == alarmId)
                {
                    KeepRingLoud("system alarm shows");
                }

                return;
            }

            await StartRingingAsync(new RingingSound(alarmId, alarms.TitleOf(alarm), alarm.Sound, alarm.Vibrate, alarm.GradualVolume, IsTest: false,
                alarm.Vibration));
            if (alarms.Current?.Alarm.Id != alarmId)
            {
                await alarms.OnRingAsync(alarmId);
            }

            Nudge(alarmId);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"OnCue claimed ring: {ex.Message}");
        }
    }

    /// <summary>
    /// A system alarm came up next to OnCue's own sound: OnCue's session starts afresh after it (stopped, made
    /// inactive, active again) and the sound plays on with the volume back at 100 %. An app whose audio starts after
    /// the alert has begun isn't the "other audio" iOS turned down when it began; Alarmy, too, is silent for about the
    /// first second and then loud. A gap of a fraction of a second, once per alert.
    /// </summary>
    private void KeepRingLoud(string why)
    {
        if (_player is null)
        {
            return;
        }

        var session = AVAudioSession.SharedInstance();
        _player.Pause();
        session.SetActive(false, out _);
        UseRingSession(); // mixable Playback again; RouteToSpeaker below switches mode if the route isn't the speaker
        _player.Play();
        KeepVolumeUp();
        RouteToSpeaker(why + " (restarted)", force: true);
    }

    // ---------------------------------------------------------------- Notification chains

    private async Task ArmNotificationsAsync(IReadOnlyList<ScheduledRing> rings)
    {
        var now = DateTimeOffset.UtcNow;
        var requests = new List<NotificationRequest>();
        foreach (var ring in rings)
        {
            // While OnCue itself rings this alarm, its chain stays a minute or more ahead: the backup for when OnCue
            // is closed, without notification sounds on top of the alarm (re-armed every minute while it rings).
            var inApp = ring.IsActive && _ringing == ring.AlarmId;
            var i = 0;
            foreach (var at in ring.ChainTimes())
            {
                var index = i++;
                if (at <= now || IsClaimed(ring.AlarmId, at) || (inApp && at < now + InAppBackupLead))
                {
                    continue;
                }

                requests.Add(new NotificationRequest
                {
                    NotificationId = AlarmNotificationIds.For(ring.Key, index),
                    Title = ring.Title,
                    Description = OnCue.UI.Resources.Strings.Get(index == 0 ? "Alarm_RingingBody" : "Alarm_ChainBody"),
                    ReturningData = DataPrefix + ring.AlarmId.ToString("N"),
                    Sound = IosSoundFiles.SystemFileName(ring.Sound),
                    Schedule = { NotifyTime = at.LocalDateTime },
                    Apple =
                    {
                        // Time-sensitive needs a paid-account entitlement; without it iOS delivers as "active".
                        Priority = ApplePriority.TimeSensitive,
                        // In the app, the ringing screen takes over (its own sound); no banner on top.
                        HideForegroundAlert = true,
                        PlayForegroundSound = false,
                    },
                });
            }
        }

        var wanted = requests.Select(r => r.NotificationId).ToHashSet();
        var pending = await notifications.GetPendingIdsAsync();
        var stale = pending.Where(id => AlarmNotificationIds.IsAlarm(id) && !wanted.Contains(id)).ToArray();
        if (stale.Length > 0)
        {
            LocalNotificationCenter.Current.Cancel(stale);
        }

        foreach (var request in requests)
        {
            await LocalNotificationCenter.Current.Show(request);
        }
    }

    // ---------------------------------------------------------------- In-app sound

    private static AVAudioPlayer? Load(string soundKey)
    {
        // An imported sound (M27) plays its MP3; one that isn't on this phone (or can't be read) rings the default.
        if (MauiSoundFileStore.FileFor(soundKey) is { } mp3 && AVAudioPlayer.FromUrl(NSUrl.FromFilename(mp3), out _) is { } imported)
        {
            return imported;
        }

        var file = AlarmSounds.FileName(soundKey);
        var path = NSBundle.MainBundle.PathForResource(Path.GetFileNameWithoutExtension(file), "wav");
        return path is null ? null : AVAudioPlayer.FromUrl(NSUrl.FromFilename(path), out _);
    }

    private void ApplyVolume()
    {
        if (_player is null)
        {
            return;
        }

        var level = RingVolume.Level(DateTime.UtcNow - _startedAt, _gradual);
        if (DateTime.UtcNow < _duckedUntil)
        {
            level = Math.Min(level, RingVolume.Ducked);
        }

        _player.Volume = (float)level;
    }

    // ---------------------------------------------------------------- System volume while the ringing screen rings

    /// <summary>
    /// Like Alarmy: the phone's volume goes to 100 % while OnCue rings, and turning it down with the buttons doesn't
    /// stick (it goes back up within a second). iOS has no API for the system volume; the slider of an
    /// <see cref="MPVolumeView"/> in the window is the accepted way, and while it's there iOS shows no volume pop-up.
    /// The volume goes back to what it was when the ring ends. A system alarm on the lock screen (AlarmKit) is
    /// outside the app: it rings at the ringer volume, and the volume buttons silence it (OnCue's own sound goes on).
    /// </summary>
    private void HoldMaxVolume()
    {
        _savedVolume ??= AVAudioSession.SharedInstance().OutputVolume;
        EnsureVolumeView();

        // The slider appears inside the view a moment after it's added; the ring timer keeps pushing every second.
        NSTimer.CreateScheduledTimer(0.15, _ => KeepVolumeUp());
        _volumeObserver ??= AVAudioSession.SharedInstance().AddObserver("outputVolume", NSKeyValueObservingOptions.New,
            _ => MainThread.BeginInvokeOnMainThread(KeepVolumeUp));
    }

    /// <summary>
    /// Back up to 100 %, every second while ringing. Neither reading can be trusted: since iOS 18 outputVolume isn't
    /// updated while OnCue is in the background, and the hidden slider can lag behind the buttons. So in the
    /// background, or when either reads lower, the slider is set again, nudged down a hair first: a slider that
    /// already shows 100 % ignores being set to 100 % and the phone would stay where the buttons left it.
    /// </summary>
    private void KeepVolumeUp()
    {
        if (_ringing is null || !EnsureVolumeView() || VolumeSlider(_volumeView) is not { } slider)
        {
            return;
        }

        if (!_background && slider.Value >= 0.99f && AVAudioSession.SharedInstance().OutputVolume >= 0.99f)
        {
            return;
        }

        SetSlider(slider, 0.95f);
        SetSlider(slider, 1f);
    }

    /// <summary>The hidden volume view, added to the window if it isn't in one (also in the background: through the scenes).</summary>
    private bool EnsureVolumeView()
    {
        if (_volumeView?.Window is not null)
        {
            return true;
        }

        if (AppWindow() is not { } window)
        {
            return false;
        }

        // Inside the window (one point, nearly transparent): a view outside it may not count as shown.
        _volumeView ??= new MPVolumeView(new CGRect(0, 0, 1, 1)) { Alpha = 0.01f, UserInteractionEnabled = false, ClipsToBounds = true };
        window.AddSubview(_volumeView);
        return false; // its slider appears a moment later
    }

    private void ReleaseVolume()
    {
        _volumeObserver?.Dispose();
        _volumeObserver = null;
        if (_savedVolume is { } saved && VolumeSlider(_volumeView) is { } slider)
        {
            SetSlider(slider, saved);
        }

        _savedVolume = null;
        var view = _volumeView;
        _volumeView = null;
        // Remove it after the restore went through, or iOS shows its volume pop-up for the change.
        NSTimer.CreateScheduledTimer(0.5, _ => view?.RemoveFromSuperview());
    }

    private static UIWindow? AppWindow()
    {
        var windows = UIApplication.SharedApplication.ConnectedScenes.ToArray()
            .OfType<UIWindowScene>()
            .SelectMany(scene => scene.Windows)
            .ToList();
        return windows.FirstOrDefault(w => w.IsKeyWindow) ?? windows.FirstOrDefault();
    }

    /// <summary>The slider inside the volume view, searched at any depth (newer iOS versions nest it).</summary>
    private static UISlider? VolumeSlider(UIView? view)
    {
        if (view is null)
        {
            return null;
        }

        foreach (var child in view.Subviews)
        {
            if ((child as UISlider ?? VolumeSlider(child)) is { } found)
            {
                return found;
            }
        }

        return null;
    }

    private static void SetSlider(UISlider slider, float value)
    {
        slider.SetValue(value, false);
        slider.SendActionForControlEvents(UIControlEvent.ValueChanged);
    }

    private void StopPlayer()
    {
        _timer?.Invalidate();
        _timer = null;
        Vibrate(null);
        _player?.Stop();
        _player = null;
        _ringing = null;
        _ringingTest = false;
    }
}
