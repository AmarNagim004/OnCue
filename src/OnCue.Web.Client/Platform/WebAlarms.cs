using Microsoft.JSInterop;
using OnCue.Core.Abstractions;
using OnCue.Core.Alarms;

namespace OnCue.Web.Client.Platform;

/// <summary>
/// Browsers can't wake a device or ring with the tab closed, so nothing is armed here (the UI says alarms ring in
/// the mobile app). "Test alarm" and sound previews play in the page (wwwroot/js/alarm.js).
/// </summary>
internal sealed class WebAlarmScheduler(IJSRuntime js) : IAlarmScheduler
{
    private Task<IJSObjectReference>? _module;

    public bool CanRing => false;

    public bool UsesNotificationChains => false;

    private Task<IJSObjectReference> Module() => _module ??= js.InvokeAsync<IJSObjectReference>("import", "./js/alarm.js").AsTask();

    public Task ArmAsync(IReadOnlyList<ScheduledRing> rings) => Task.CompletedTask;

    public Task<AlarmPermissions> GetPermissionsAsync() => Task.FromResult(new AlarmPermissions());

    public Task<bool> FixAsync(AlarmPermission permission) => Task.FromResult(false);

    public async Task StartRingingAsync(RingingSound sound) =>
        await (await Module()).InvokeAsync<bool>("start", Url(sound.Sound), sound.GradualVolume);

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
        await (await Module()).InvokeVoidAsync("previewSound", soundKey is null ? null : Url(soundKey));

    private static string Url(string key) => "sounds/" + AlarmSounds.FileName(key);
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
