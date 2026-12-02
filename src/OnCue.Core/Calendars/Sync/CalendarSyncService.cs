using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using OnCue.Core.Calendars.Import;
using OnCue.Core.Net;
using OnCue.Core.Storage;

namespace OnCue.Core.Calendars.Sync;

public sealed record SyncReport(Guid SourceId, SyncOutcome Outcome, SyncError Error = SyncError.None, SyncChanges? Changes = null, int Skipped = 0);

/// <summary>
/// Refreshes subscription sources: fetch (conditional) → skip if unchanged → import → diff → write.
/// Overlays always survive (see <see cref="SyncDiff"/>). One sync per source at a time.
/// Triggers: app open, pull-to-refresh, the refresh interval (default 6 h) and OS background refresh.
/// </summary>
public sealed class CalendarSyncService(CalendarStore store, ICalendarFetcher fetcher, ISecureStore secrets, TimeProvider clock)
{
    private readonly ConcurrentDictionary<Guid, SemaphoreSlim> _locks = new();
    private readonly ConcurrentDictionary<Guid, byte> _running = new();

    /// <summary>Raised when a source starts or finishes syncing (for spinners and status lines).</summary>
    public event Action<Guid>? StateChanged;

    /// <summary>Raised after a sync that changed events (reminders and wake-up alarms reschedule on this).</summary>
    public event Action<SyncReport>? Synced;

    public bool IsSyncing(Guid sourceId) => _running.ContainsKey(sourceId);

    public bool IsAnySyncing => !_running.IsEmpty;

    public const string SecretKeyPrefix = "source-url:";

    public static string SecretKeyFor(Guid sourceId) => $"{SecretKeyPrefix}{sourceId:N}";

    /// <summary>Syncs every enabled subscription that is due (or all of them when <paramref name="force"/>).</summary>
    public async Task<IReadOnlyList<SyncReport>> SyncDueAsync(bool force = false, CancellationToken cancellationToken = default)
    {
        await store.EnsureLoadedAsync().ConfigureAwait(false);
        var now = clock.GetUtcNow();
        var due = store.Sources.Where(s => s.Kind == SourceKind.Subscription && s.Enabled && (force || s.IsDueForRefresh(now))).ToList();
        var reports = await Task.WhenAll(due.Select(s => SyncAsync(s.Id, force, cancellationToken))).ConfigureAwait(false);
        return reports;
    }

    public async Task<SyncReport> SyncAsync(Guid sourceId, bool force = false, CancellationToken cancellationToken = default)
    {
        var gate = _locks.GetOrAdd(sourceId, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        _running[sourceId] = 0;
        StateChanged?.Invoke(sourceId);
        try
        {
            var report = await SyncCoreAsync(sourceId, force, cancellationToken).ConfigureAwait(false);
            if (report.Changes?.Any == true)
            {
                Synced?.Invoke(report);
            }

            return report;
        }
        finally
        {
            _running.TryRemove(sourceId, out _);
            gate.Release();
            StateChanged?.Invoke(sourceId);
        }
    }

    private async Task<SyncReport> SyncCoreAsync(Guid sourceId, bool force, CancellationToken cancellationToken)
    {
        await store.EnsureLoadedAsync().ConfigureAwait(false);
        var source = store.GetSource(sourceId);
        if (source is null || source.Kind != SourceKind.Subscription)
        {
            return new SyncReport(sourceId, SyncOutcome.Never);
        }

        var now = clock.GetUtcNow();
        var url = source.SecretRef is null ? null : await secrets.GetAsync(source.SecretRef).ConfigureAwait(false);
        if (SubscriptionUrl.TryNormalize(url, out var uri) != UrlProblem.None)
        {
            return await FailAsync(source, SyncError.MissingSecret, now).ConfigureAwait(false);
        }

        var request = force ? new FetchRequest(uri!) : new FetchRequest(uri!, source.ETag, source.LastModified);
        var fetched = await fetcher.FetchAsync(request, cancellationToken).ConfigureAwait(false);
        if (fetched.Status == FetchStatus.Failed)
        {
            return await FailAsync(source, fetched.Error, now).ConfigureAwait(false);
        }

        if (fetched.Status == FetchStatus.NotModified)
        {
            return await NotModifiedAsync(source, now).ConfigureAwait(false);
        }

        var hash = ContentHash(fetched.Body!);
        if (!force && hash == source.ContentHash && source.LastOutcome != SyncOutcome.Failed)
        {
            return await NotModifiedAsync(source with { ETag = fetched.ETag, LastModified = fetched.LastModified }, now).ConfigureAwait(false);
        }

        var zone = clock.LocalTimeZone;
        var (windowStart, windowEnd) = ImportOptions.DefaultWindow(now);
        ImportOptions Options(IdentityStrategy identity) => new()
        {
            SourceId = source.Id,
            Preset = source.Preset,
            Identity = identity,
            WindowStart = windowStart,
            WindowEnd = windowEnd,
            FloatingZone = zone,
        };

        ImportResult imported;
        try
        {
            imported = IcsImporter.Import(fetched.Body!, Options(source.Identity));
            var existing = store.EventsForSource(source.Id);
            if (source.Identity == IdentityStrategy.Uid && SyncDiff.ShouldSwitchToComposite(existing, imported.Events))
            {
                // This feed regenerates UIDs on every fetch: match by title + start + course code from now on.
                source = source with { Identity = IdentityStrategy.Composite };
                imported = IcsImporter.Import(fetched.Body!, Options(IdentityStrategy.Composite));
            }
        }
        catch (CalendarFormatException)
        {
            return await FailAsync(source, SyncError.NotACalendar, now).ConfigureAwait(false);
        }

        var plan = SyncDiff.Compute(store.EventsForSource(source.Id), imported.Events, store.OverlaysForSource(source.Id), now, zone);
        await store.ApplySyncAsync(plan).ConfigureAwait(false);
        await store.SaveSourceAsync(source with
        {
            LastOutcome = SyncOutcome.Success,
            LastError = SyncError.None,
            LastAttemptAt = now,
            LastSuccessAt = now,
            ETag = fetched.ETag,
            LastModified = fetched.LastModified,
            ContentHash = hash,
            EventCount = imported.Events.Count,
            SkippedCount = imported.Warnings.Count,
            UpdatedAt = now,
        }).ConfigureAwait(false);

        return new SyncReport(source.Id, SyncOutcome.Success, Changes: plan.Changes, Skipped: imported.Warnings.Count);
    }

    private async Task<SyncReport> NotModifiedAsync(CalendarSource source, DateTimeOffset now)
    {
        await store.SaveSourceAsync(source with
        {
            LastOutcome = SyncOutcome.NotModified,
            LastError = SyncError.None,
            LastAttemptAt = now,
            LastSuccessAt = now,
            UpdatedAt = now,
        }).ConfigureAwait(false);
        return new SyncReport(source.Id, SyncOutcome.NotModified);
    }

    private async Task<SyncReport> FailAsync(CalendarSource source, SyncError error, DateTimeOffset now)
    {
        await store.SaveSourceAsync(source with
        {
            LastOutcome = SyncOutcome.Failed,
            LastError = error,
            LastAttemptAt = now,
            UpdatedAt = now,
        }).ConfigureAwait(false);
        return new SyncReport(source.Id, SyncOutcome.Failed, error);
    }

    /// <summary>
    /// Hash of the body without lines that change on every fetch (DTSTAMP, and UID for feeds that regenerate
    /// them), so an unchanged timetable doesn't trigger a re-import.
    /// </summary>
    public static string ContentHash(string body)
    {
        var builder = new StringBuilder(body.Length);
        foreach (var line in body.Split('\n'))
        {
            var trimmed = line.TrimEnd('\r');
            if (trimmed.StartsWith("DTSTAMP", StringComparison.OrdinalIgnoreCase) ||
                trimmed.StartsWith("UID", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            builder.Append(trimmed).Append('\n');
        }

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(builder.ToString())));
    }
}
