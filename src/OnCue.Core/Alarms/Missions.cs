using System.Globalization;

namespace OnCue.Core.Alarms;

/// <summary>A math problem shown during the mission, e.g. "17 × 6 + 48".</summary>
public sealed record MathProblem(string Text, int Answer);

/// <summary>
/// Problems by difficulty. Easy: two two-digit numbers added. Medium: a teen times a single digit plus a two-digit
/// number. Hard: a two-digit number times a single digit plus a three-digit number. Answers are always positive.
/// </summary>
public static class MathMission
{
    public static MathProblem Generate(MissionDifficulty difficulty, Random random)
    {
        switch (difficulty)
        {
            case MissionDifficulty.Easy:
            {
                var a = random.Next(10, 50);
                var b = random.Next(10, 50);
                return new MathProblem(Format("{0} + {1}", a, b), a + b);
            }

            case MissionDifficulty.Hard:
            {
                var a = random.Next(12, 50);
                var b = random.Next(6, 10);
                var c = random.Next(100, 500);
                return new MathProblem(Format("{0} × {1} + {2}", a, b, c), a * b + c);
            }

            default:
            {
                var a = random.Next(11, 20);
                var b = random.Next(3, 10);
                var c = random.Next(10, 100);
                return new MathProblem(Format("{0} × {1} + {2}", a, b, c), a * b + c);
            }
        }
    }

    /// <summary>A new problem that differs from the previous one (after a wrong answer).</summary>
    public static MathProblem Next(MissionDifficulty difficulty, Random random, MathProblem? previous)
    {
        for (var i = 0; i < 10; i++)
        {
            var p = Generate(difficulty, random);
            if (p.Text != previous?.Text)
            {
                return p;
            }
        }

        return Generate(difficulty, random);
    }

    private static string Format(string format, params object[] args) => string.Format(CultureInfo.InvariantCulture, format, args);
}

/// <summary>
/// Counts shakes from accelerometer samples (in g, gravity included, as MAUI's Accelerometer reports them).
/// A shake is a peak above <see cref="ThresholdG"/>, counted at most once per <see cref="Debounce"/>, so
/// one hard jolt or the phone lying still never counts as many.
/// </summary>
public sealed class ShakeDetector(double thresholdG = ShakeDetector.DefaultThresholdG, TimeSpan? debounce = null)
{
    /// <summary>Tuned on a phone in the hand: a firm wrist shake peaks at 2–3 g; walking stays under 1.6 g.</summary>
    public const double DefaultThresholdG = 1.9;

    public static readonly TimeSpan DefaultDebounce = TimeSpan.FromMilliseconds(280);

    private readonly TimeSpan _debounce = debounce ?? DefaultDebounce;
    private TimeSpan? _lastShake;
    private bool _armed = true;

    public double ThresholdG { get; } = thresholdG;

    public int Count { get; private set; }

    /// <returns>True when this sample completed a shake.</returns>
    public bool Add(double x, double y, double z, TimeSpan timestamp)
    {
        var magnitude = Math.Sqrt(x * x + y * y + z * z);

        // Re-arm once the phone has calmed down below the threshold (hysteresis), so a single long peak counts once.
        if (magnitude < ThresholdG * 0.75)
        {
            _armed = true;
            return false;
        }

        if (!_armed || magnitude < ThresholdG)
        {
            return false;
        }

        if (_lastShake is { } last && timestamp - last < _debounce)
        {
            return false;
        }

        _armed = false;
        _lastShake = timestamp;
        Count++;
        return true;
    }

    public void Reset()
    {
        Count = 0;
        _lastShake = null;
        _armed = true;
    }
}

public enum SensorAvailability
{
    Available,
    /// <summary>The device has no such sensor (most emulators, some tablets).</summary>
    Missing,
    /// <summary>The user refused the permission (Android: physical activity, iOS: motion).</summary>
    Denied,
    /// <summary>Web: sensors are not used.</summary>
    Unsupported,
}

/// <summary>The mission actually shown, after checking sensors: Steps falls back to Math and says why.</summary>
public sealed record ResolvedMission(MissionSettings Settings, MissionFallback Fallback);

public enum MissionFallback
{
    None,
    StepsSensorMissing,
    StepsPermissionDenied,
    ShakeSensorMissing,
}

public static class MissionResolver
{
    public static ResolvedMission Resolve(MissionSettings settings, SensorAvailability steps, SensorAvailability shake)
    {
        var math = new MissionSettings { Kind = MissionKind.Math, Difficulty = settings.Difficulty, Count = MissionSettings.DefaultCount(MissionKind.Math) };
        return settings.Kind switch
        {
            MissionKind.Steps when steps == SensorAvailability.Denied => new(math, MissionFallback.StepsPermissionDenied),
            MissionKind.Steps when steps != SensorAvailability.Available => new(math, MissionFallback.StepsSensorMissing),
            MissionKind.Shake when shake != SensorAvailability.Available => new(math, MissionFallback.ShakeSensorMissing),
            _ => new(settings.Normalized(), MissionFallback.None),
        };
    }
}
