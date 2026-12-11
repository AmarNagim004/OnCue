using AudioToolbox;
using Foundation;
using OnCue.Core.Alarms;

namespace OnCue;

/// <summary>Vibration patterns while OnCue rings, and their previews in the editor (M27, DECISIONS §36).</summary>
internal sealed partial class IosAlarmScheduler
{
    /// <summary>How long a preview plays: a few beats of every pattern.</summary>
    private static readonly TimeSpan VibrationPreview = TimeSpan.FromSeconds(6);

    private IosVibrator? _vibrator;
    private IosVibrator? _vibrationPreview;

    public Task PreviewVibrationAsync(string? pattern)
    {
        MainThread.BeginInvokeOnMainThread(() =>
        {
            _vibrationPreview?.Stop();
            _vibrationPreview = pattern is not null && _ringing is null ? IosVibrator.Start(VibrationPatterns.Get(pattern), VibrationPreview) : null;
        });
        return Task.CompletedTask;
    }

    /// <summary>Starts the ring's vibration (main thread); null stops it.</summary>
    private void Vibrate(VibrationPattern? pattern)
    {
        _vibrator?.Stop();
        _vibrationPreview?.Stop();
        _vibrationPreview = null;
        _vibrator = pattern is null ? null : IosVibrator.Start(pattern);
    }
}

/// <summary>
/// A pattern's rhythm with the iPhone's standard vibration (<see cref="VibrationPattern.Pulses"/>): apps can't set
/// its length or strength. Driven by a timer on the main run loop, which keeps running in the background while
/// OnCue rings (audio background mode).
/// </summary>
internal sealed class IosVibrator
{
    private readonly IEnumerator<int> _pulses;
    private readonly DateTime _start = DateTime.UtcNow;
    private readonly NSTimer _timer;
    private int? _next;

    private IosVibrator(VibrationPattern pattern, TimeSpan? limit)
    {
        _pulses = pattern.Pulses(limit is { } l ? (int)l.TotalMilliseconds : int.MaxValue).GetEnumerator();
        _next = _pulses.MoveNext() ? _pulses.Current : null;
        _timer = NSTimer.CreateRepeatingScheduledTimer(0.04, _ => Tick());
        Tick();
    }

    public static IosVibrator Start(VibrationPattern pattern, TimeSpan? limit = null) => new(pattern, limit);

    public void Stop()
    {
        _timer.Invalidate();
        _next = null;
    }

    private void Tick()
    {
        var elapsed = (DateTime.UtcNow - _start).TotalMilliseconds;
        var due = false;
        while (_next is { } at && at <= elapsed)
        {
            // Pulses the run loop missed while it was busy play once, not as a burst.
            due = true;
            _next = _pulses.MoveNext() ? _pulses.Current : null;
        }

        if (due)
        {
            SystemSound.Vibrate.PlaySystemSound();
        }

        if (_next is null)
        {
            _timer.Invalidate();
        }
    }
}
