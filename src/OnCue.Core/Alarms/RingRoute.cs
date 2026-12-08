using System.Text.Json;
using OnCue.Core.Storage;

namespace OnCue.Core.Alarms;

/// <summary>What kind of output a ring's sound went to (M26, DECISIONS §34).</summary>
public enum RingOutputKind
{
    /// <summary>The phone's own loudspeaker (iOS "Speaker", Android TYPE_BUILTIN_SPEAKER).</summary>
    Speaker,

    /// <summary>The ear speaker used for calls (iOS "Receiver", Android TYPE_BUILTIN_EARPIECE).</summary>
    EarSpeaker,

    /// <summary>Wired headphones or a wired / USB headset.</summary>
    Headphones,

    /// <summary>A Bluetooth device (AirPods, earbuds, a speaker, the car); its name says which.</summary>
    Bluetooth,

    /// <summary>AirPlay, HDMI, line out, CarPlay: anything else with a name.</summary>
    Other,
}

/// <summary>One output of an audio route, as the platform reports it.</summary>
/// <param name="Name">The device's own name ("AirPods Pro"), when the platform gives one.</param>
public sealed record RingOutput(RingOutputKind Kind, string? Name = null);

/// <summary>
/// Where a ring's sound went at one moment: when it started, and at each route change while it rang. Kept on the
/// device only (not in <c>SyncCollections</c>): it says something about this phone, not about the alarm.
/// </summary>
public sealed record RingRouteEntry
{
    public Guid AlarmId { get; init; }

    /// <summary>When the ring began (the same for every entry of one ring).</summary>
    public DateTimeOffset RingAt { get; init; }

    /// <summary>When this route was seen.</summary>
    public DateTimeOffset At { get; init; }

    /// <summary>OnCue's own sound played. False: only the system alarm (AlarmKit) rang while OnCue looked on.</summary>
    public bool OwnSound { get; init; }

    public List<RingOutput> Outputs { get; init; } = [];

    /// <summary>Why the route was looked at, for the log: "start", "route", "speaker refused", "interrupted".</summary>
    public string? Note { get; init; }
}

/// <summary>The last rings' routes, newest last.</summary>
public sealed record RingRouteLog
{
    public const string DocumentId = "log";

    public List<RingRouteEntry> Entries { get; init; } = [];
}

/// <summary>A ring as the Settings row shows it: when, and every place its sound went, in order.</summary>
/// <param name="Routes">Each route's outputs (see <see cref="RingRoute.Parts"/>), without repeats in a row.</param>
/// <param name="Interrupted">iOS paused OnCue's own sound during the ring (a call, Siri, another app's audio).</param>
/// <param name="OpenedApp">Stop (or "Open OnCue") on the system alarm ran OnCue's App Intent (iPhone).</param>
public sealed record RingRouteSummary(
    DateTimeOffset RingAt, bool OwnSound, IReadOnlyList<IReadOnlyList<RingOutput>> Routes, bool Interrupted = false, bool OpenedApp = false);

/// <summary>The pure part of the route log: what a route is called, and which entries belong to the last ring.</summary>
public static class RingRoute
{
    /// <summary>At most this many entries are kept (a few rings' worth).</summary>
    public const int Keep = 40;

    /// <summary>The note of an entry that says iOS paused OnCue's own sound.</summary>
    public const string InterruptedNote = "interrupted";

    /// <summary>The note of an entry that says the system alarm's Stop ran OnCue's App Intent.</summary>
    public const string OpenedAppNote = "opened OnCue";

    /// <summary>Notes that are kept even when the route didn't change (they mark something that happened).</summary>
    private static bool IsMarker(string? note) => note is InterruptedNote or OpenedAppNote;

    /// <summary>
    /// The outputs worth naming, in a stable order: the speaker first, then named devices, without repeats. An
    /// iPhone reports its ear speaker next to the loudspeaker for stereo; that pair is just "Speaker". Empty means
    /// nothing was playing (iOS refused, or the route was being changed).
    /// </summary>
    public static IReadOnlyList<RingOutput> Parts(IEnumerable<RingOutput> outputs)
    {
        var list = outputs.Select(o => o with { Name = string.IsNullOrWhiteSpace(o.Name) ? null : o.Name.Trim() }).ToList();
        if (list.Any(o => o.Kind == RingOutputKind.Speaker))
        {
            list.RemoveAll(o => o.Kind == RingOutputKind.EarSpeaker);
        }

        // Named devices keep their name; unnamed ones of a kind collapse into one.
        return list
            .DistinctBy(o => (o.Kind, o.Kind is RingOutputKind.Speaker or RingOutputKind.EarSpeaker ? null : o.Name))
            .OrderBy(o => o.Kind)
            .ToList();
    }

    /// <summary>The route is the phone's loudspeaker (other outputs may play along, as Android does for alarms).</summary>
    public static bool IncludesSpeaker(IEnumerable<RingOutput> outputs) => outputs.Any(o => o.Kind == RingOutputKind.Speaker);

    /// <summary>The route is the loudspeaker and nothing else (what iOS should give an alarm).</summary>
    public static bool IsSpeakerOnly(IEnumerable<RingOutput> outputs)
    {
        var parts = Parts(outputs);
        return parts.Count > 0 && parts.All(o => o.Kind == RingOutputKind.Speaker);
    }

    /// <summary>The newest ring in the log: its time, whether OnCue's sound played, and where it went.</summary>
    public static RingRouteSummary? Last(IReadOnlyList<RingRouteEntry> entries)
    {
        if (entries.Count == 0)
        {
            return null;
        }

        var newest = entries.MaxBy(e => (e.RingAt, e.At))!;
        var ring = entries.Where(e => e.AlarmId == newest.AlarmId && e.RingAt == newest.RingAt).OrderBy(e => e.At).ToList();
        var routes = new List<IReadOnlyList<RingOutput>>();
        foreach (var entry in ring)
        {
            var parts = Parts(entry.Outputs ?? []);
            if (parts.Count == 0 || (routes.Count > 0 && routes[^1].SequenceEqual(parts)))
            {
                continue;
            }

            routes.Add(parts);
        }

        return new RingRouteSummary(newest.RingAt, ring.Any(e => e.OwnSound), routes,
            Interrupted: ring.Any(e => e.Note == InterruptedNote), OpenedApp: ring.Any(e => e.Note == OpenedAppNote));
    }

    /// <summary>
    /// The log with one more entry, trimmed to <see cref="Keep"/>; a repeat of the ring's last route adds nothing. A
    /// marker (interrupted, opened OnCue) is kept once per ring whatever the route.
    /// </summary>
    public static List<RingRouteEntry> Append(IReadOnlyList<RingRouteEntry> entries, RingRouteEntry entry)
    {
        var list = entries.ToList();
        var ring = list.Where(e => e.AlarmId == entry.AlarmId && e.RingAt == entry.RingAt).ToList();
        if (IsMarker(entry.Note))
        {
            if (ring.Any(e => e.Note == entry.Note))
            {
                return list;
            }
        }
        else if (ring.LastOrDefault(e => !IsMarker(e.Note)) is { } previous && previous.OwnSound == entry.OwnSound
                 && Parts(previous.Outputs ?? []).SequenceEqual(Parts(entry.Outputs ?? [])))
        {
            return list;
        }

        list.Add(entry);
        return list.Count > Keep ? list[^Keep..] : list;
    }
}

/// <summary>
/// The route log on this device (M26): the phones record where each ring's sound went; Settings → About shows the
/// last one ("07:15 · Speaker"). Writes are serialised and never throw: a log must not get in the way of a ring.
/// </summary>
public sealed class RingRouteLogService(IKeyValueStore storage, TimeProvider clock)
{
    /// <summary>Device-local (not in <c>SyncCollections</c>).</summary>
    public const string Collection = "ringlog";

    private readonly SemaphoreSlim _gate = new(1, 1);
    private List<RingRouteEntry>? _entries;

    /// <summary>A new entry was written.</summary>
    public event Action? Changed;

    public IReadOnlyList<RingRouteEntry> Entries => _entries ?? [];

    public RingRouteSummary? Last => RingRoute.Last(Entries);

    public async Task EnsureLoadedAsync()
    {
        if (_entries is not null)
        {
            return;
        }

        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            _entries ??= await LoadAsync().ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Records where the sound of the ring that began at <paramref name="ringAt"/> goes now.</summary>
    public async Task RecordAsync(Guid alarmId, DateTimeOffset ringAt, bool ownSound, IReadOnlyList<RingOutput> outputs, string? note = null)
    {
        try
        {
            await _gate.WaitAsync().ConfigureAwait(false);
            try
            {
                _entries ??= await LoadAsync().ConfigureAwait(false);
                var entry = new RingRouteEntry
                {
                    AlarmId = alarmId,
                    RingAt = ringAt,
                    At = clock.GetUtcNow(),
                    OwnSound = ownSound,
                    Outputs = outputs.ToList(),
                    Note = note,
                };
                var next = RingRoute.Append(_entries, entry);
                if (next.Count == _entries.Count && next.LastOrDefault() == _entries.LastOrDefault())
                {
                    return;
                }

                _entries = next;
                var json = JsonSerializer.Serialize(new RingRouteLog { Entries = next }, CoreJson.Default.RingRouteLog);
                await storage.WriteAsync(Collection, [new(RingRouteLog.DocumentId, json)], []).ConfigureAwait(false);
            }
            finally
            {
                _gate.Release();
            }

            Changed?.Invoke();
        }
        catch (Exception)
        {
            // A log that can't be written is no reason to disturb a ring.
        }
    }

    /// <summary>Marks the newest ring in the log (<see cref="RingRoute.OpenedAppNote"/>); nothing without one.</summary>
    public async Task MarkLastAsync(string note)
    {
        await EnsureLoadedAsync().ConfigureAwait(false);
        if (Entries.Count > 0 && Entries.MaxBy(e => (e.RingAt, e.At)) is { } newest)
        {
            await RecordAsync(newest.AlarmId, newest.RingAt, ownSound: false, [], note).ConfigureAwait(false);
        }
    }

    private async Task<List<RingRouteEntry>> LoadAsync()
    {
        try
        {
            var docs = await storage.GetAllAsync(Collection).ConfigureAwait(false);
            return docs.Count == 0 ? [] : JsonSerializer.Deserialize(docs[0], CoreJson.Default.RingRouteLog)?.Entries ?? [];
        }
        catch (Exception)
        {
            return [];
        }
    }
}
