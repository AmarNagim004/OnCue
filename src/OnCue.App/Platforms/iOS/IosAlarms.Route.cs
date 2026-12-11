using AVFoundation;
using Foundation;
using OnCue.Core.Alarms;

namespace OnCue;

/// <summary>
/// Where and how loud OnCue's own ring plays (M26, DECISIONS §34): the phone's speaker, at full volume.
/// <para>
/// The ring starts in a mixable <c>Playback</c> session (with <c>DuckOthers</c>), as in M11-M25. Mixable matters: the
/// system alarm (AlarmKit) alerts next to OnCue's sound in the background, and a session that isn't mixable gets
/// interrupted by it. Then only the system alarm is left, at the ringer volume, which is often far below the media
/// volume OnCue holds at 100 % (the quiet ring of the first M26 build).
/// </para>
/// <para>
/// Only when the route isn't the speaker (the ear speaker because a recording app holds the audio, headphones,
/// AirPods) does the ring switch to <c>PlayAndRecord</c> + <c>DefaultToSpeaker</c> with an output override, not mixable,
/// so the route is OnCue's: iOS only lets an app choose the speaker over those in that mode. An empty route (iOS is
/// still switching) decides nothing. The route is checked at the start, at every route change and every second while it
/// rings; a refusal (a phone call) is tried again every few seconds. After an interruption the ring comes back mixable
/// at once and stays mixable. OnCue never records: <c>NSMicrophoneUsageDescription</c> is only there because iOS wants
/// it for that mode.
/// </para>
/// Every route is written to the route log (<see cref="RingRouteLogService"/>, Settings → About → Last alarm).
/// </summary>
internal sealed partial class IosAlarmScheduler
{
    /// <summary>How often a route that isn't the speaker is tried again.</summary>
    private static readonly TimeSpan RouteRetry = TimeSpan.FromSeconds(3);

    /// <summary>What the system alarm's App Intent leaves behind when it ran (OnCueAlarmKit.swift).</summary>
    private const string OpenIntentKey = "oncue_open_intent";

    private bool _recordMode;
    private bool _interrupted;
    private DateTime _lastRouteTry;
    private DateTimeOffset _ringAt;

    /// <summary>The session OnCue's ring starts in: mixable, so the system alarm next to it can't silence it.</summary>
    private void UseRingSession()
    {
        _recordMode = false;
        _interrupted = false;
        var session = AVAudioSession.SharedInstance();
        session.SetCategory(AVAudioSessionCategory.Playback, AVAudioSessionCategoryOptions.DuckOthers, out _);
        if (!session.SetActive(true, out var error))
        {
            Console.WriteLine($"OnCue ring route: session refused: {error?.LocalizedDescription}");
        }
    }

    /// <summary>When the ring that just started began: Core's ring when it knows this one, otherwise now.</summary>
    private static DateTimeOffset RingStart(Guid alarmId) =>
        IPlatformApplication.Current?.Services.GetService<AlarmService>()?.GuardState() is { } state && state.AlarmId == alarmId
            ? state.Since
            : DateTimeOffset.UtcNow;

    /// <summary>
    /// Makes sure the ring plays through the speaker (main thread). <paramref name="why"/> goes into the route log.
    /// A route that is the speaker is only logged; another one switches OnCue to the mode that may choose the speaker.
    /// </summary>
    private void RouteToSpeaker(string why, bool force = false)
    {
        if (_ringing is null || _player is null)
        {
            return;
        }

        var outputs = CurrentOutputs();
        if (outputs.Count == 0)
        {
            return; // iOS is between routes: the route change or the next tick decides
        }

        if (RingRoute.IsSpeakerOnly(outputs))
        {
            LogRoute(outputs, why + Mode());
            return;
        }

        if (!force && DateTime.UtcNow - _lastRouteTry < RouteRetry)
        {
            return;
        }

        _lastRouteTry = DateTime.UtcNow;
        var before = outputs;
        var session = AVAudioSession.SharedInstance();
        if (!_recordMode)
        {
            _recordMode = true;
            if (!UseRecordMode(session, mixable: _interrupted))
            {
                UseRecordMode(session, mixable: true);
            }
        }

        var overridden = session.OverrideOutputAudioPort(AVAudioSessionPortOverride.Speaker, out var error);
        if (_player is { Playing: false })
        {
            _player.Play(); // a category change can pause the player
        }

        outputs = CurrentOutputs();
        var ok = overridden && RingRoute.IsSpeakerOnly(outputs);
        if (!ok)
        {
            Console.WriteLine($"OnCue ring route: speaker refused ({Describe(before)} → {Describe(outputs)}): {error?.LocalizedDescription}");
        }

        LogRoute(before, why + Mode());
        LogRoute(outputs, (ok ? "speaker" : "speaker refused") + Mode());
    }

    private static bool UseRecordMode(AVAudioSession session, bool mixable)
    {
        var options = AVAudioSessionCategoryOptions.DefaultToSpeaker | (mixable ? AVAudioSessionCategoryOptions.DuckOthers : 0);
        session.SetCategory(AVAudioSessionCategory.PlayAndRecord, options, out var error);
        // In this mode iOS mutes vibration unless asked not to: the alarm's vibration pattern goes on (M27).
        session.SetAllowHapticsAndSystemSoundsDuringRecording(true, out _);
        if (error is null && session.SetActive(true, out error))
        {
            return true;
        }

        Console.WriteLine($"OnCue ring route: play-and-record{(mixable ? " (mixed)" : "")} refused: {error?.LocalizedDescription}");
        return false;
    }

    /// <summary>Every second while ringing: a route that drifted away from the speaker is moved back (throttled).</summary>
    private void CheckRoute()
    {
        var outputs = CurrentOutputs();
        if (outputs.Count > 0 && !RingRoute.IsSpeakerOnly(outputs))
        {
            RouteToSpeaker("check");
        }
    }

    /// <summary>
    /// iOS paused the ring (a call, Siri, or the system alarm while OnCue held the audio on its own): back at once,
    /// mixable from now on, so it can play next to whatever took over. A call refuses; then the end of the
    /// interruption brings it back.
    /// </summary>
    private void ResumeAfterInterruption(string why)
    {
        if (_ringing is null || _player is null)
        {
            return;
        }

        _interrupted = true;
        var session = AVAudioSession.SharedInstance();
        bool active;
        if (_recordMode)
        {
            active = UseRecordMode(session, mixable: true);
        }
        else
        {
            session.SetCategory(AVAudioSessionCategory.Playback, AVAudioSessionCategoryOptions.DuckOthers, out var error);
            active = error is null && session.SetActive(true, out _);
        }

        if (!active)
        {
            return;
        }

        if (_recordMode)
        {
            session.OverrideOutputAudioPort(AVAudioSessionPortOverride.Speaker, out _);
        }

        _player.Play();
        KeepVolumeUp();
        RouteToSpeaker(why, force: true);
    }

    /// <summary>The ring ended: the output override and the recording mode go, so the next audio routes as usual.</summary>
    private void ReleaseRoute()
    {
        _interrupted = false;
        if (!_recordMode)
        {
            return;
        }

        _recordMode = false;
        var session = AVAudioSession.SharedInstance();
        session.OverrideOutputAudioPort(AVAudioSessionPortOverride.None, out _);
        session.SetCategory(AVAudioSessionCategory.Playback, (AVAudioSessionCategoryOptions)0, out _);
    }

    /// <summary>AirPods or headphones came or went, a call or Siri ended, or our own switch went through.</summary>
    private void OnRouteChange(AVAudioSessionRouteChangeEventArgs e) =>
        MainThread.BeginInvokeOnMainThread(() => RouteToSpeaker("route " + e.Reason, force: e.Reason is
            AVAudioSessionRouteChangeReason.NewDeviceAvailable or AVAudioSessionRouteChangeReason.OldDeviceUnavailable));

    /// <summary>A system alarm of ours alerts while OnCue's own sound doesn't play: the log says "system alarm only".</summary>
    private static void LogSystemOnly(Guid alarmId) =>
        _ = IPlatformApplication.Current?.Services.GetService<RingRouteLogService>()
            ?.RecordAsync(alarmId, RingStart(alarmId), ownSound: false, [], "system alarm");

    /// <summary>
    /// The system alarm's Stop ran OnCue's App Intent (it leaves a note in UserDefaults): the route log marks the last
    /// ring, so Settings shows whether iOS ran it, whether or not OnCue came to the front.
    /// </summary>
    private static void CheckOpenIntent()
    {
        var defaults = NSUserDefaults.StandardUserDefaults;
        if (defaults.StringForKey(OpenIntentKey) is not { Length: > 0 } ran)
        {
            return;
        }

        defaults.RemoveObject(OpenIntentKey);
        Console.WriteLine($"OnCue AlarmKit: the open-app intent ran ({ran})");
        _ = IPlatformApplication.Current?.Services.GetService<RingRouteLogService>()?.MarkLastAsync(RingRoute.OpenedAppNote);
    }

    private void LogRoute(IReadOnlyList<RingOutput> outputs, string note)
    {
        if (_ringing is { } id)
        {
            _ = IPlatformApplication.Current?.Services.GetService<RingRouteLogService>()?.RecordAsync(id, _ringAt, ownSound: true, outputs, note);
        }
    }

    private string Mode() => _recordMode ? (_interrupted ? " (record, mixed)" : " (record)") : " (mixed)";

    private static List<RingOutput> CurrentOutputs()
    {
        var list = new List<RingOutput>();
        foreach (var port in AVAudioSession.SharedInstance().CurrentRoute?.Outputs ?? [])
        {
            // Port types as strings (AVAudioSessionPort…): stable across iOS versions and bindings.
            var kind = port.PortType?.ToString() switch
            {
                "Speaker" => RingOutputKind.Speaker,
                "Receiver" => RingOutputKind.EarSpeaker,
                "Headphones" or "USBAudio" or "LineOut" => RingOutputKind.Headphones,
                "BluetoothA2DPOutput" or "BluetoothHFP" or "BluetoothLE" => RingOutputKind.Bluetooth,
                _ => RingOutputKind.Other,
            };
            list.Add(new RingOutput(kind, port.PortName));
        }

        return list;
    }

    private static string Describe(IReadOnlyList<RingOutput> outputs) =>
        outputs.Count == 0 ? "none" : string.Join(" + ", outputs.Select(o => $"{o.Kind} {o.Name}"));
}
