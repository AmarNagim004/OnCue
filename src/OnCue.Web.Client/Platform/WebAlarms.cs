using Microsoft.JSInterop;
using OnCue.Core.Abstractions;
using OnCue.Core.Alarms;

namespace OnCue.Web.Client.Platform;

/// <summary>
/// Browsers can't wake a device or ring with the tab closed, so nothing is armed here (the UI says alarms ring in
/// the mobile app). "Test alarm" and sound previews play in the page (wwwroot/js/alarm.js), imported sounds from
/// IndexedDB (M27); vibration only where the browser has <c>navigator.vibrate</c> (Android).
/// </summary>
internal sealed class WebAlarmScheduler(IJSRuntime js, WebSoundFileStore sounds) : IAlarmScheduler
{
    /// <summary>How much of a pattern goes to navigator.vibrate at once (alarm.js repeats it while ringing).</summary>
    private const int VibrationMs = 60_000;

    private Task<IJSObjectReference>? _module;

    public bool CanRing => false;

    public RingStyle Style => RingStyle.Single;

    private Task<IJSObjectReference> Module() => _module ??= js.InvokeAsync<IJSObjectReference>("import", "./js/alarm.js").AsTask();

    public Task ArmAsync(IReadOnlyList<ScheduledRing> rings) => Task.CompletedTask;

    public Task<AlarmPermissions> GetPermissionsAsync() => Task.FromResult(new AlarmPermissions());

    public Task<bool> FixAsync(AlarmPermission permission) => Task.FromResult(false);

    public async Task StartRingingAsync(RingingSound sound) =>
        await (await Module()).InvokeAsync<bool>("start", await sounds.UrlAsync(sound.Sound), sound.GradualVolume,
            sound.Pattern?.WebSequence(VibrationMs).ToArray(), sound.Pattern?.WebRepeatFrom ?? 0);

    public async Task StopRingingAsync() => await (await Module()).InvokeVoidAsync("stop");

    public async void Duck(TimeSpan duration)
    {
        try
        {
            await (await Module()).InvokeVoidAsync("duck", (int)duration.TotalMilliseconds);
        }
        catch (JSException)
        {
            // Ducking is cosmetic.
        }
    }

    public async Task PreviewAsync(string? soundKey) =>
        await (await Module()).InvokeVoidAsync("previewSound", soundKey is null ? null : await sounds.UrlAsync(soundKey));

    public async Task PreviewVibrationAsync(string? pattern) =>
        await (await Module()).InvokeVoidAsync("previewVibration", (object?)(pattern is null ? null : VibrationPatterns.Get(pattern).WebSequence(5000).ToArray()));
}

/// <summary>No motion sensors on the web: Shake and Steps fall back to Math in a test.</summary>
internal sealed class WebMotionSensors : IMotionSensors
{
    public SensorAvailability Shake => SensorAvailability.Unsupported;

    public Task<SensorAvailability> GetStepsAsync(bool request) => Task.FromResult(SensorAvailability.Unsupported);

    public IDisposable StartShake(Action<double, double, double, TimeSpan> onSample) => new Nothing();

    public IDisposable StartSteps(Action<int> onSteps) => new Nothing();

    private sealed class Nothing : IDisposable
    {
        public void Dispose()
        {
        }
    }
}
