using AVFoundation;
using Foundation;
using OnCue.Core.Abstractions;
using OnCue.Core.Alarms;
using Plugin.LocalNotification;
using Plugin.LocalNotification.Core.Models;
using Plugin.LocalNotification.Core.Models.AppleOption;
using UIKit;

namespace OnCue;

/// <summary>
/// Alarmy-style ringing on iOS (DECISIONS §21). While OnCue is in the background it keeps itself running with a silent,
/// mixable audio loop (the audio background mode), so at an alarm's time it can ring the alarm itself instead of
/// leaving it to the system: its own sound at 100 % volume that stays there (the volume buttons turn it down for a
/// moment only, and can't stop it), until the alarm is stopped in OnCue. A notification on the lock screen and as a
/// banner every half minute leads back to the ringing screen; iOS lets no app draw over others.
/// <para>
/// A few seconds before the ring OnCue claims it. With notification chains the chain for that ring is cancelled; a
/// system alarm (AlarmKit) stays, so its full-screen alert shows on the lock screen too (M25 5a). While OnCue rings,
/// the backup (AlarmKit follow-up or chain) is kept 20 s ahead and pushed on every 10 s, so if OnCue is closed
/// mid-ring the system alarm takes over within 20 s (3 s when iOS says it's closing). If OnCue isn't running at the
/// alarm's time (swiped away, phone restarted), nothing is claimed and the system alarm or notifications ring as before.
/// </para>
/// </summary>
internal sealed partial class IosAlarmScheduler
{
    /// <summary>How long before a ring OnCue takes it over from the system alarm.</summary>
    private static readonly TimeSpan ClaimLead = TimeSpan.FromSeconds(5);

    /// <summary>While OnCue rings, the system backup for the ring stays at least this far ahead…</summary>
    private static readonly TimeSpan InAppBackupLead = RingGuard.IosBackupLead;

    private static readonly TimeSpan NudgeEvery = TimeSpan.FromSeconds(30);

    /// <summary>…pushed on this often (only while OnCue rings), so a kill without warning is silent for 20 s at most.</summary>
    private static readonly TimeSpan RearmEvery = RingGuard.IosBackupEvery;

    /// <summary>Long waits are re-checked against the clock (timers can drift while the phone sleeps).</summary>
    private static readonly TimeSpan MaxTimerWait = TimeSpan.FromMinutes(1);

    /// <summary>"Tap to stop" while OnCue rings in the background (just below the alarm chain ids).</summary>
    private const int NudgeId = AlarmNotificationIds.Base - 1;

    private readonly SemaphoreSlim _armGate = new(1, 1);
    private readonly HashSet<(Guid AlarmId, long At)> _claims = [];
    private readonly List<NSObject> _observers = [];
    private IReadOnlyList<ScheduledRing> _armed = [];
    private bool _lifecycle;
    private bool _background;
    private AVAudioPlayer? _silence;
    private NSTimer? _takeover;
    private string _ringingTitle = "";
    private bool _ringingTest;
    private DateTime _lastNudge;
    private DateTime _lastRearm;

    private bool IsClaimed(Guid alarmId, DateTimeOffset at)
    {
        lock (_sync)
        {
            return _claims.Contains((alarmId, at.ToUnixTimeSeconds()));
        }
    }

    private bool HasUpcoming
    {
        get
        {
            var now = DateTimeOffset.UtcNow;
            lock (_sync)
            {
                return _armed.Any(r => !r.IsActive && r.At > now);
            }
        }
    }

    private void EnsureBackgroundRinger()
    {
        if (_lifecycle)
        {
            return;
        }

        _lifecycle = true;
        MainThread.BeginInvokeOnMainThread(() =>
        {
            _background = UIApplication.SharedApplication.ApplicationState == UIApplicationState.Background;
            _observers.Add(UIApplication.Notifications.ObserveDidEnterBackground((_, _) => OnBackground()));
            _observers.Add(UIApplication.Notifications.ObserveWillEnterForeground((_, _) => OnForeground()));
            _observers.Add(UIApplication.Notifications.ObserveWillTerminate((_, _) => OnTerminate()));
            // The system alarm's App Intent may run just before or just after OnCue comes up: look on both sides.
            _observers.Add(UIApplication.Notifications.ObserveDidBecomeActive((_, _) =>
            {
                CheckOpenIntent();
                NSTimer.CreateScheduledTimer(3, _ => CheckOpenIntent());
            }));
            _observers.Add(AVAudioSession.Notifications.ObserveInterruption((_, e) => OnInterruption(e)));
            _observers.Add(AVAudioSession.Notifications.ObserveRouteChange((_, e) => OnRouteChange(e)));
            NSTimer.CreateScheduledTimer(3, _ => CheckOpenIntent()); // a cold start by the intent
            if (_background)
            {
                OnBackground();
            }
        });
    }

    // ---------------------------------------------------------------- Lifecycle

    private void OnBackground()
    {
        _background = true;
        if (_ringing is null && HasUpcoming)
        {
            StartKeepAlive();
        }
    }

    private void OnForeground()
    {
        _background = false;
        StopKeepAlive();
        ClearNudge();

        // Back in OnCue while a ring is going (also one saved by a process that died, M25 5.0): straight to the
        // ringing screen, which starts the sound and shows the mission.
        IPlatformApplication.Current?.Services.GetService<AlarmService>()?.ResumeRing();
        if (_ringing is null && _preview is null)
        {
            AVAudioSession.SharedInstance().SetActive(false, AVAudioSessionSetActiveOptions.NotifyOthersOnDeactivation, out _);
        }
    }

    /// <summary>
    /// Swiped away in the app switcher (OnCue gets this because it was running in the background). The alarms still
    /// ring as system alarms or notifications, without the volume hold. No notification about it: the user found it
    /// noise (it used to say "OnCue was closed").
    /// </summary>
    private void OnTerminate()
    {
        // Mid-ring without the mission done: the system alert comes back in 3 s (M25 5e). A kill without this call
        // (memory, a crash) is covered by the backup kept 20 s ahead.
        var again = Task.CompletedTask;
        if (Style == RingStyle.SystemAlarms
            && IPlatformApplication.Current?.Services.GetService<AlarmService>() is { } alarms
            && alarms.GuardState() is { } state && alarms.Get(state.AlarmId) is { } alarm
            && RingGuard.Decide(state, RingEvent.Terminating, DateTimeOffset.UtcNow, RingPlatform.Ios) is { Kind: RingActionKind.AlertAgain, At: { } at })
        {
            var title = alarms.TitleOf(alarm);
            again = Task.Run(() => AlertAgainAsync(alarm, title, at));
        }

        try
        {
            // The process ends right after this returns: wait (briefly) for iOS to take the request.
            again.Wait(TimeSpan.FromSeconds(2));
        }
        catch (Exception)
        {
        }
    }

    /// <summary>
    /// A call, Siri or another app's audio took the audio: the ring tries to come back at once (mixable), else when the
    /// interruption ends; the keep-alive resumes after it. The route log marks the ring as interrupted.
    /// </summary>
    private void OnInterruption(AVAudioSessionInterruptionEventArgs e)
    {
        if (e.InterruptionType != AVAudioSessionInterruptionType.Ended)
        {
            MainThread.BeginInvokeOnMainThread(() =>
            {
                LogRoute([], RingRoute.InterruptedNote);
                ResumeAfterInterruption("resumed at once");
            });
            return;
        }

        MainThread.BeginInvokeOnMainThread(() =>
        {
            if (_ringing is not null && _player is not null)
            {
                ResumeAfterInterruption("resumed");
            }
            else if (_background && HasUpcoming)
            {
                StartKeepAlive();
            }
        });
    }

    // ---------------------------------------------------------------- Keep-alive

    private void StartKeepAlive()
    {
        if (_ringing is not null || _silence?.Playing == true)
        {
            return;
        }

        var session = AVAudioSession.SharedInstance();
        // Mixable: music, podcasts and calls go on as usual, and other apps' audio never interrupts it.
        session.SetCategory(AVAudioSessionCategory.Playback, AVAudioSessionCategoryOptions.MixWithOthers, out _);
        session.SetActive(true, out _);
        _silence ??= AVAudioPlayer.FromUrl(NSUrl.FromFilename(SilenceFile()), out _);
        if (_silence is null)
        {
            return;
        }

        _silence.NumberOfLoops = -1;
        _silence.Volume = 0.01f;
        _silence.Play();
    }

    private void StopKeepAlive() => _silence?.Stop();

    /// <summary>One second of silence (8 kHz, 16-bit mono WAV), written once.</summary>
    private static string SilenceFile()
    {
        var path = Path.Combine(Path.GetTempPath(), "oncue-silence.wav");
        if (File.Exists(path))
        {
            return path;
        }

        const int rate = 8000;
        const int bytes = rate * 2;
        using var file = new BinaryWriter(File.Create(path));
        file.Write("RIFF"u8);
        file.Write(36 + bytes);
        file.Write("WAVEfmt "u8);
        file.Write(16);
        file.Write((short)1); // PCM
        file.Write((short)1); // mono
        file.Write(rate);
        file.Write(rate * 2);
        file.Write((short)2);
        file.Write((short)16);
        file.Write("data"u8);
        file.Write(bytes);
        file.Write(new byte[bytes]);
        return path;
    }

    // ---------------------------------------------------------------- Taking over a ring

    /// <summary>Sets a timer for the next ring OnCue will ring itself; keeps the keep-alive running while there is one.</summary>
    private void ScheduleTakeover() => MainThread.BeginInvokeOnMainThread(() =>
    {
        _takeover?.Invalidate();
        _takeover = null;

        var now = DateTimeOffset.UtcNow;
        ScheduledRing? next;
        lock (_sync)
        {
            var old = (now - TimeSpan.FromHours(1)).ToUnixTimeSeconds();
            _claims.RemoveWhere(c => c.At < old);
            next = _armed
                .Where(r => !r.IsActive && r.At > now && !_claims.Contains((r.AlarmId, r.At.ToUnixTimeSeconds())))
                .MinBy(r => r.At);
        }

        if (next is null)
        {
            StopKeepAlive();
            return;
        }

        if (_background)
        {
            StartKeepAlive();
        }

        var wait = next.At - ClaimLead - now;
        var ring = next;
        if (wait > MaxTimerWait)
        {
            _takeover = NSTimer.CreateScheduledTimer(MaxTimerWait.TotalSeconds, _ => ScheduleTakeover());
        }
        else
        {
            _takeover = NSTimer.CreateScheduledTimer(Math.Max(0.01, wait.TotalSeconds), timer => { _ = TakeOverAsync(ring); });
        }

        _takeover.Tolerance = 0;
    });

    private async Task TakeOverAsync(ScheduledRing ring)
    {
        try
        {
            var key = (ring.AlarmId, ring.At.ToUnixTimeSeconds());
            IReadOnlyList<ScheduledRing> armed;
            lock (_sync)
            {
                // Too late (OnCue was asleep; the system alarm has it), or changed meanwhile.
                if (DateTimeOffset.UtcNow > ring.At + TimeSpan.FromSeconds(2) || !_armed.Any(r => r.Key == ring.Key && r.At == ring.At))
                {
                    armed = [];
                }
                else
                {
                    _claims.Add(key);
                    armed = _armed;
                }
            }

            if (armed.Count == 0)
            {
                ScheduleTakeover();
                return;
            }

            // Cancel the system alarm / notifications for this ring: OnCue rings it.
            await ArmPlatformAsync(armed);
            var wait = ring.At - DateTimeOffset.UtcNow;
            if (wait > TimeSpan.Zero)
            {
                await Task.Delay(wait);
            }

            lock (_sync)
            {
                // Deleted or changed in the last seconds: nothing to ring (the re-arm already set up the rest).
                if (!_claims.Contains(key) || !_armed.Any(r => r.AlarmId == ring.AlarmId && r.At == ring.At))
                {
                    return;
                }
            }

            if (IPlatformApplication.Current?.Services.GetService<AlarmService>() is not { } alarms)
            {
                return;
            }

            await MainThread.InvokeOnMainThreadAsync(() =>
                StartRingingAsync(new RingingSound(ring.AlarmId, ring.Title, ring.Sound, ring.Vibrate, ring.GradualVolume, IsTest: false, ring.Vibration)));
            await alarms.OnRingAsync(ring.AlarmId);
        }
        catch (Exception ex)
        {
            // The system alarm comes back with the next re-arm.
            Console.WriteLine($"OnCue background ring failed: {ex.Message}");
            lock (_sync)
            {
                _claims.Remove((ring.AlarmId, ring.At.ToUnixTimeSeconds()));
            }

            ScheduleTakeover();
        }
    }

    // ---------------------------------------------------------------- While OnCue rings

    /// <summary>Every second while ringing (main thread).</summary>
    private void OnRingingTick()
    {
        if (_ringing is not { } id || _ringingTest)
        {
            return;
        }

        var now = DateTime.UtcNow;
        if (UIApplication.SharedApplication.ApplicationState != UIApplicationState.Active && now - _lastNudge >= NudgeEvery)
        {
            _lastNudge = now;
            Nudge(id);
        }

        if (now - _lastRearm >= RearmEvery)
        {
            // Pushes the backup (system follow-up or chain) a minute further ahead.
            _lastRearm = now;
            _ = RearmQuietlyAsync();
        }
    }

    private void OnRingingStopped()
    {
        _lastNudge = default;
        _lastRearm = default;
        ClearNudge();
        ScheduleTakeover();
    }

    /// <summary>The alarm's name and "Tap to stop" on the lock screen, and as a banner over other apps.</summary>
    private void Nudge(Guid alarmId) =>
        _ = LocalNotificationCenter.Current.Show(new NotificationRequest
        {
            NotificationId = NudgeId,
            Title = _ringingTitle,
            Description = OnCue.UI.Resources.Strings.Get("Alarm_RingingBody"),
            ReturningData = DataPrefix + alarmId.ToString("N"),
            Silent = true, // the alarm itself is loud enough
            Apple =
            {
                Priority = ApplePriority.TimeSensitive,
                HideForegroundAlert = true,
                PlayForegroundSound = false,
            },
        });

    private static void ClearNudge() => LocalNotificationCenter.Current.Clear(NudgeId);

    private static async Task RearmQuietlyAsync()
    {
        try
        {
            if (IPlatformApplication.Current?.Services.GetService<AlarmService>() is { } alarms)
            {
                await alarms.RearmAsync();
            }
        }
        catch (Exception)
        {
            // The next tick tries again.
        }
    }
}
