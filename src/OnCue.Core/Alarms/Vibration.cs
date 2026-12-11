namespace OnCue.Core.Alarms;

/// <summary>One beat of a vibration pattern: the motor on, then off. <paramref name="Strength"/> 0–1 (Android only).</summary>
public readonly record struct VibrationStep(int OnMs, int OffMs, double Strength = 1)
{
    public int Length => OnMs + OffMs;
}

/// <summary>
/// How an alarm vibrates (M27, DECISIONS §36): <see cref="Steps"/> play once, then the steps from
/// <see cref="RepeatFrom"/> on repeat until the ring ends. Both phones play the same definition: Android exactly
/// (with strength where the motor allows it), the iPhone as the same rhythm of its standard vibration
/// (<see cref="Pulses"/>), the browser through <c>navigator.vibrate</c> where it exists.
/// </summary>
public sealed record VibrationPattern(string Key, IReadOnlyList<VibrationStep> Steps, int RepeatFrom = 0)
{
    /// <summary>The iPhone's standard vibration lasts about this long; pulses closer together merge into one.</summary>
    public const int IosPulseGapMs = 450;

    /// <summary>The part that plays once before the loop.</summary>
    public IReadOnlyList<VibrationStep> Intro => Steps.Take(RepeatFrom).ToList();

    /// <summary>The part that repeats.</summary>
    public IReadOnlyList<VibrationStep> Loop => Steps.Skip(RepeatFrom).ToList();

    public int IntroMs => Intro.Sum(s => s.Length);

    public int LoopMs => Loop.Sum(s => s.Length);

    /// <summary>The steps in playing order, forever (the intro once, then the loop).</summary>
    public IEnumerable<VibrationStep> Timeline()
    {
        foreach (var step in Intro)
        {
            yield return step;
        }

        var loop = Loop;
        if (loop.Count == 0 || loop.Sum(s => s.Length) <= 0)
        {
            yield break;
        }

        while (true)
        {
            foreach (var step in loop)
            {
                yield return step;
            }
        }
    }

    /// <summary>
    /// Android's waveform: <c>timings</c> start with a zero wait, then on/off pairs; <c>amplitudes</c> 1–255 while
    /// on and 0 while off; <c>repeat</c> is the index the waveform loops back to.
    /// </summary>
    public (long[] Timings, int[] Amplitudes, int Repeat) Waveform()
    {
        var timings = new long[1 + Steps.Count * 2];
        var amplitudes = new int[timings.Length];
        for (var i = 0; i < Steps.Count; i++)
        {
            var step = Steps[i];
            timings[1 + i * 2] = Math.Max(1, step.OnMs);
            amplitudes[1 + i * 2] = Math.Clamp((int)Math.Round(step.Strength * 255), 1, 255);
            timings[2 + i * 2] = Math.Max(0, step.OffMs);
        }

        return (timings, amplitudes, 1 + Math.Clamp(RepeatFrom, 0, Math.Max(0, Steps.Count - 1)) * 2);
    }

    /// <summary>
    /// The waveform played once for <paramref name="untilMs"/> (the editor's preview): the intro and as many loops as
    /// fit, ending on a whole beat. Same layout as <see cref="Waveform()"/>.
    /// </summary>
    public (long[] Timings, int[] Amplitudes) Waveform(int untilMs)
    {
        var timings = new List<long> { 0 };
        var amplitudes = new List<int> { 0 };
        var at = 0;
        foreach (var step in Timeline())
        {
            if (at >= untilMs)
            {
                break;
            }

            timings.Add(Math.Max(1, step.OnMs));
            amplitudes.Add(Math.Clamp((int)Math.Round(step.Strength * 255), 1, 255));
            timings.Add(Math.Max(0, step.OffMs));
            amplitudes.Add(0);
            at += step.Length;
        }

        return (timings.ToArray(), amplitudes.ToArray());
    }

    /// <summary>
    /// When the iPhone starts its standard vibration, in milliseconds from the start, up to
    /// <paramref name="untilMs"/>. It can't vary the length or the strength, so each beat becomes one pulse (a long
    /// beat a pulse every <paramref name="gapMs"/>), and a beat that comes too soon after the last pulse waits for the
    /// gap, or is left out when that would run into the next beat.
    /// </summary>
    public IEnumerable<int> Pulses(int untilMs, int gapMs = IosPulseGapMs)
    {
        var start = 0;
        var last = int.MinValue / 2;
        foreach (var step in Timeline())
        {
            if (start >= untilMs)
            {
                yield break;
            }

            var slotEnd = start + step.Length;
            for (var want = start; want < start + Math.Max(1, step.OnMs); want += gapMs)
            {
                var at = Math.Max(want, last + gapMs);
                if (at >= slotEnd || at >= untilMs)
                {
                    break;
                }

                yield return at;
                last = at;
            }

            start = slotEnd;
        }
    }

    /// <summary>The most entries browsers take in one <c>navigator.vibrate</c> call.</summary>
    public const int MaxWebEntries = 128;

    /// <summary>
    /// The browser's <c>navigator.vibrate</c> list (on, off, on, …) for about the first <paramref name="untilMs"/>,
    /// at most <see cref="MaxWebEntries"/> entries. Once past the intro it ends on a whole loop, so the part from
    /// <see cref="WebRepeatFrom"/> on can be played again and again without breaking the rhythm.
    /// </summary>
    public IReadOnlyList<int> WebSequence(int untilMs)
    {
        var list = new List<int>();
        var at = 0;
        var played = 0;
        var wholeLoops = 0; // the list's length after the last whole loop
        var loop = Math.Max(1, Loop.Count);
        foreach (var step in Timeline())
        {
            if (at >= untilMs || list.Count + 2 > MaxWebEntries)
            {
                break;
            }

            list.Add(Math.Max(1, step.OnMs));
            list.Add(Math.Max(0, step.OffMs));
            at += step.Length;
            played++;
            if (played > RepeatFrom && (played - RepeatFrom) % loop == 0)
            {
                wholeLoops = list.Count;
            }
        }

        return wholeLoops > 0 ? list[..wholeLoops] : list;
    }

    /// <summary>Where the loop starts in <see cref="WebSequence"/>: what to repeat after the first play.</summary>
    public int WebRepeatFrom => Math.Clamp(RepeatFrom, 0, Steps.Count) * 2;
}

/// <summary>The vibration patterns an alarm can use, like Alarmy's list (M27).</summary>
public static class VibrationPatterns
{
    /// <summary>The pattern alarms had before M27: 0.8 s on, 0.6 s off.</summary>
    public const string Default = "basic";

    /// <summary>The name of "no vibration" in the UI. Never stored: the alarm's <c>Vibrate</c> is false then.</summary>
    public const string Off = "off";

    public static readonly VibrationPattern Basic = new(Default, [new(800, 600)]);

    /// <summary>Lub-dub, rest.</summary>
    public static readonly VibrationPattern Heartbeat = new("heartbeat", [new(120, 120), new(160, 900, 0.7)]);

    /// <summary>Short and urgent, nearly continuous.</summary>
    public static readonly VibrationPattern Rapid = new("rapid", [new(180, 120)]);

    /// <summary>A clock: a firm tick and a soft tock, a second apart.</summary>
    public static readonly VibrationPattern Ticktock = new("ticktock", [new(70, 930), new(70, 930, 0.45)]);

    /// <summary>ONE two three.</summary>
    public static readonly VibrationPattern Waltz = new("waltz", [new(400, 200), new(160, 240, 0.6), new(160, 640, 0.6)]);

    /// <summary>· · · — — — · · ·</summary>
    public static readonly VibrationPattern Sos = new("sos",
    [
        new(150, 150), new(150, 150), new(150, 450),
        new(450, 150), new(450, 150), new(450, 450),
        new(150, 150), new(150, 150), new(150, 1500),
    ]);

    /// <summary>Long buzzes with short breaks.</summary>
    public static readonly VibrationPattern Long = new("long", [new(2000, 800)]);

    /// <summary>Starts with a soft tap every few seconds and builds up to Basic in about 16 s (gentle, like gradual volume).</summary>
    public static readonly VibrationPattern Rising = new("rising",
    [
        new(100, 3900, 0.2), new(120, 3380, 0.3), new(150, 2850, 0.4),
        new(200, 2300, 0.55), new(300, 1700, 0.7), new(400, 1100, 0.85),
        new(800, 600),
    ], RepeatFrom: 6);

    /// <summary>In display order (after "Off").</summary>
    public static readonly IReadOnlyList<VibrationPattern> All = [Basic, Heartbeat, Rapid, Ticktock, Waltz, Sos, Long, Rising];

    public static IReadOnlyList<string> Keys { get; } = All.Select(p => p.Key).ToList();

    /// <summary>The pattern for a key; Basic for null or a key this version doesn't know (a newer device's).</summary>
    public static VibrationPattern Get(string? key) => All.FirstOrDefault(p => p.Key == key) ?? Basic;

    /// <summary>The pattern a ring plays: null when vibration is off.</summary>
    public static string? Effective(bool vibrate, string? key) => vibrate ? Get(key).Key : null;

    /// <summary>
    /// The value stored on an alarm: null for Basic, so alarms that never picked a pattern (and devices from before
    /// M27) stay alike.
    /// </summary>
    public static string? Stored(string? key) => Get(key).Key == Default ? null : Get(key).Key;
}
