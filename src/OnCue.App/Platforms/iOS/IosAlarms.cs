using AudioToolbox;
using AVFoundation;
using Foundation;
using OnCue.Core.Abstractions;
using OnCue.Core.Alarms;
using Plugin.LocalNotification;
using Plugin.LocalNotification.Core.Models;
using Plugin.LocalNotification.Core.Models.AppleOption;

namespace OnCue;

/// <summary>
/// iOS alarms without AlarmKit (it isn't bound in the .NET iOS SDK and needs a Mac to wrap; see DECISIONS §10):
/// each ring is a chain of notifications one minute apart, each playing a bundled ≤ 30 s alarm sound. Opening the
/// app from one shows the ringing screen, which plays the sound in-app (also in silent mode, and on in the
/// background thanks to the audio background mode) until the mission is done; then the rest of the chain is
/// cancelled. Honest limits: notifications don't break through the ring/silent switch or Focus.
/// </summary>
internal sealed class IosAlarmScheduler(INotificationScheduler notifications) : IAlarmScheduler
{
    public const string DataPrefix = "alarm:";

    private AVAudioPlayer? _player;
    private AVAudioPlayer? _preview;
    private Guid? _ringing;
    private DateTime _startedAt;
    private DateTime _duckedUntil;
    private bool _gradual;
    private bool _vibrate;
    private NSTimer? _timer;

    public bool CanRing => true;

    public bool UsesNotificationChains => true;

    public async Task ArmAsync(IReadOnlyList<ScheduledRing> rings)
    {
        var now = DateTimeOffset.UtcNow;
        var requests = new List<NotificationRequest>();
        foreach (var ring in rings)
        {
            for (var i = 0; i < ring.ChainLength; i++)
            {
                var at = ring.At + TimeSpan.FromMinutes(i);
                if (at <= now)
                {
                    continue;
                }

                requests.Add(new NotificationRequest
                {
                    NotificationId = AlarmNotificationIds.For(ring.Key, i),
                    Title = ring.Title,
                    Description = OnCue.UI.Resources.Strings.Get(i == 0 ? "Alarm_RingingBody" : "Alarm_ChainBody"),
                    ReturningData = DataPrefix + ring.AlarmId.ToString("N"),
                    Sound = AlarmSounds.FileName(ring.Sound),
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

    public async Task<AlarmPermissions> GetPermissionsAsync() =>
        new() { Notifications = await notifications.GetAccessAsync() };

    public async Task<bool> FixAsync(AlarmPermission permission)
    {
        switch (permission)
        {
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
        if (_ringing == sound.AlarmId && _player?.Playing == true)
        {
            return Task.CompletedTask;
        }

        StopPlayer();
        var session = AVAudioSession.SharedInstance();
        session.SetCategory(AVAudioSessionCategory.Playback, AVAudioSessionCategoryOptions.DuckOthers, out _);
        session.SetActive(true, out _);

        _player = Load(sound.Sound);
        if (_player is null)
        {
            return Task.CompletedTask;
        }

        _ringing = sound.AlarmId;
        _startedAt = DateTime.UtcNow;
        _gradual = sound.GradualVolume;
        _vibrate = sound.Vibrate;
        _player.NumberOfLoops = -1;
        ApplyVolume();
        _player.Play();

        _timer = NSTimer.CreateRepeatingScheduledTimer(1.0, _ =>
        {
            ApplyVolume();
            if (_vibrate && (DateTime.UtcNow - _startedAt).TotalSeconds % 2 < 1)
            {
                SystemSound.Vibrate.PlaySystemSound();
            }
        });
        return Task.CompletedTask;
    }

    public Task StopRingingAsync()
    {
        StopPlayer();
        AVAudioSession.SharedInstance().SetActive(false, AVAudioSessionSetActiveOptions.NotifyOthersOnDeactivation, out _);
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
        if (soundKey is not null)
        {
            AVAudioSession.SharedInstance().SetCategory(AVAudioSessionCategory.Playback, (AVAudioSessionCategoryOptions)0, out _);
            _preview = Load(soundKey);
            _preview?.Play();
        }

        return Task.CompletedTask;
    }

    private static AVAudioPlayer? Load(string soundKey)
    {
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

    private void StopPlayer()
    {
        _timer?.Invalidate();
        _timer = null;
        _player?.Stop();
        _player = null;
        _ringing = null;
    }
}
