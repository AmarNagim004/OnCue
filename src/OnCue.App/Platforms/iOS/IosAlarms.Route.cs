using AVFoundation;
using Foundation;
using OnCue.Core.Alarms;

namespace OnCue;

/// <summary>
/// Where OnCue's own ring plays (M26, DECISIONS §34): always the phone's speaker.
/// <para>
/// The ring's session is <c>Playback</c> and not mixable, so it takes the audio over from whatever played before
/// (a sleep tracker's recording session would otherwise carry it into the ear speaker). <c>Playback</c> still follows
/// headphones and AirPods; iOS only lets an app choose the speaker over those in <c>PlayAndRecord</c>, with
/// <c>DefaultToSpeaker</c> and an output override. So when the route isn't the speaker, the ring switches to that mode
/// (no Bluetooth or AirPlay options, still not mixable). The route is checked when the ring starts, at every route
/// change and every second while it rings; a refusal (a phone call) is tried again every few seconds. OnCue never
/// records: <c>NSMicrophoneUsageDescription</c> is only there because iOS wants it for that mode.
/// </para>
/// Every route is written to the route log (<see cref="RingRouteLogService"/>, Settings → About → Last alarm).
/// </summary>
internal sealed partial class IosAlarmScheduler
{
    /// <summary>How often a route that isn't the speaker is tried again.</summary>
    private static readonly TimeSpan RouteRetry = TimeSpan.FromSeconds(3);

    private bool _recordMode;
    private bool _mixedFallback;
    private DateTime _lastRouteTry;
    private DateTimeOffset _ringAt;

    /// <summary>
    /// The session OnCue's ring plays in: its own (not mixable), so the route is OnCue's. iOS may refuse a
    /// non-mixable session started from the background (CannotInterruptOthers); then the ring falls back to the
    /// mixable session of M11-M25, so it still sounds, and the log notes it.
    /// </summary>
    private void UseRingSession()
    {
        var session = AVAudioSession.SharedInstance();
        _mixedFallback = false;
        session.SetCategory(AVAudioSessionCategory.Playback, (AVAudioSessionCategoryOptions)0, out _);
        if (session.SetActive(true, out var error))
        {
            return;
        }

        Console.WriteLine($"OnCue ring route: own session refused, mixing instead: {error?.LocalizedDescription}");
        _mixedFallback = true;
        session.SetCategory(AVAudioSessionCategory.Playback, AVAudioSessionCategoryOptions.DuckOthers, out _);
        session.SetActive(true, out _);
    }

    /// <summary>When the ring that just started began: Core's ring when it knows this one, otherwise now.</summary>
    private static DateTimeOffset RingStart(Guid alarmId) =>
        IPlatformApplication.Current?.Services.GetService<AlarmService>()?.GuardState() is { } state && state.AlarmId == alarmId
            ? state.Since
            : DateTimeOffset.UtcNow;

    /// <summary>
    /// Makes sure the ring plays through the speaker (main thread). <paramref name="why"/> goes into the route log.
    /// A route that is already the speaker is only logged; otherwise OnCue switches to the mode that may choose it.
    /// </summary>
    private void RouteToSpeaker(string why, bool force = false)
    {
        if (_ringing is null || _player is null)
        {
            return;
        }

        var session = AVAudioSession.SharedInstance();
        var outputs = CurrentOutputs();
        if (RingRoute.IsSpeakerOnly(outputs))
        {
            LogRoute(outputs, _mixedFallback ? why + " (mixed)" : why);
            return;
        }

        if (!force && DateTime.UtcNow - _lastRouteTry < RouteRetry)
        {
            return;
        }

        _lastRouteTry = DateTime.UtcNow;
        var before = outputs;
        if (!_recordMode)
        {
            _recordMode = true;
            // Mixable only where the own session was refused (see UseRingSession): the speaker override still applies.
            var options = AVAudioSessionCategoryOptions.DefaultToSpeaker | (_mixedFallback ? AVAudioSessionCategoryOptions.DuckOthers : 0);
            session.SetCategory(AVAudioSessionCategory.PlayAndRecord, options, out var categoryError);
            if (categoryError is not null || !session.SetActive(true, out categoryError))
            {
                Console.WriteLine($"OnCue ring route: play-and-record refused: {categoryError?.LocalizedDescription}");
                session.SetCategory(AVAudioSessionCategory.PlayAndRecord, AVAudioSessionCategoryOptions.DefaultToSpeaker | AVAudioSessionCategoryOptions.DuckOthers, out _);
                session.SetActive(true, out _);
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

        LogRoute(before, why);
        LogRoute(outputs, (ok ? "speaker" : "speaker refused") + (_mixedFallback ? " (mixed)" : ""));
    }

    /// <summary>Every second while ringing: a route that drifted away from the speaker is moved back (throttled).</summary>
    private void CheckRoute()
    {
        if (!RingRoute.IsSpeakerOnly(CurrentOutputs()))
        {
            RouteToSpeaker("check");
        }
    }

    /// <summary>The ring ended: the output override and the recording mode go, so the next audio routes as usual.</summary>
    private void ReleaseRoute()
    {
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

    private void LogRoute(IReadOnlyList<RingOutput> outputs, string note)
    {
        if (_ringing is { } id)
        {
            _ = IPlatformApplication.Current?.Services.GetService<RingRouteLogService>()?.RecordAsync(id, _ringAt, ownSound: true, outputs, note);
        }
    }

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
