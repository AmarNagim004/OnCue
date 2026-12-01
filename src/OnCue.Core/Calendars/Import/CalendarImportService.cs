using OnCue.Core.Calendars.Sync;
using OnCue.Core.Net;
using OnCue.Core.Security;
using OnCue.Core.Storage;

namespace OnCue.Core.Calendars.Import;

public enum FileFormat
{
    Unknown,
    ICalendar,
    VCalendar,
    Csv,
}

public abstract record FileImportOutcome
{
    public sealed record Imported(CalendarSource Source, int EventCount, int Skipped) : FileImportOutcome;

    /// <summary>CSV whose headers we don't recognise: the UI asks the user to map the columns.</summary>
    public sealed record NeedsMapping(CsvTable Table) : FileImportOutcome;

    public sealed record Failed(FileImportError Error) : FileImportOutcome;
}

public enum FileImportError
{
    UnknownFormat,
    Empty,
    NoEvents,
    TooLarge,
}

/// <summary>Adds calendars: subscriptions (HR preset or any link) and one-off files (.ics, .vcs, .csv).</summary>
public sealed class CalendarImportService(CalendarStore store, CalendarSyncService sync, ISecureStore secrets, TimeProvider clock)
{
    public const long MaxFileBytes = 5 * 1024 * 1024;

    /// <summary>Creates a subscription source (URL goes to the secure store) and runs the first sync.</summary>
    public async Task<(CalendarSource Source, SyncReport Report)> AddSubscriptionAsync(string name, Uri url, SourcePreset preset, CancellationToken cancellationToken = default)
    {
        await store.EnsureLoadedAsync().ConfigureAwait(false);
        var now = clock.GetUtcNow();
        var id = Guid.NewGuid();
        var secretKey = CalendarSyncService.SecretKeyFor(id);
        await secrets.SetAsync(secretKey, url.AbsoluteUri).ConfigureAwait(false);

        var source = new CalendarSource
        {
            Id = id,
            Name = string.IsNullOrWhiteSpace(name) ? url.IdnHost : name.Trim(),
            Kind = SourceKind.Subscription,
            Preset = preset,
            Color = EventColors.NextUnused(store.Sources.Select(s => s.Color)),
            DefaultReminders = store.Settings.Reminders.NewCalendarDefaults,
            Identity = preset == SourcePreset.HogeschoolRotterdam ? IdentityStrategy.Composite : IdentityStrategy.Uid,
            SecretRef = secretKey,
            MaskedUrl = SafeUrl.Masked(url.AbsoluteUri),
            CreatedAt = now,
            UpdatedAt = now,
        };
        await store.SaveSourceAsync(source).ConfigureAwait(false);
        var report = await sync.SyncAsync(id, force: true, cancellationToken).ConfigureAwait(false);
        return (store.GetSource(id) ?? source, report);
    }

    /// <summary>Replaces the stored subscription link (e.g. after the user regenerated their HR token).</summary>
    public async Task UpdateSubscriptionUrlAsync(Guid sourceId, Uri url)
    {
        var source = store.GetSource(sourceId) ?? throw new InvalidOperationException("Unknown calendar.");
        var key = source.SecretRef ?? CalendarSyncService.SecretKeyFor(sourceId);
        await secrets.SetAsync(key, url.AbsoluteUri).ConfigureAwait(false);
        await store.SaveSourceAsync(source with
        {
            SecretRef = key,
            MaskedUrl = SafeUrl.Masked(url.AbsoluteUri),
            ETag = null,
            LastModified = null,
            ContentHash = null,
            UpdatedAt = clock.GetUtcNow(),
        }).ConfigureAwait(false);
    }

    public static FileFormat DetectFormat(string fileName, string text)
    {
        var extension = Path.GetExtension(fileName).ToLowerInvariant();
        if (text.Contains("BEGIN:VCALENDAR", StringComparison.OrdinalIgnoreCase))
        {
            return VCalendarConverter.LooksLikeVCalendar(text) ? FileFormat.VCalendar : FileFormat.ICalendar;
        }

        return extension is ".csv" or ".txt" || text.Contains(',') || text.Contains(';') ? FileFormat.Csv : FileFormat.Unknown;
    }

    public async Task<FileImportOutcome> ImportFileAsync(string fileName, string text, CsvColumnMapping? mapping = null, string? name = null)
    {
        await store.EnsureLoadedAsync().ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(text))
        {
            return new FileImportOutcome.Failed(FileImportError.Empty);
        }

        if (text.Length > MaxFileBytes)
        {
            return new FileImportOutcome.Failed(FileImportError.TooLarge);
        }

        var now = clock.GetUtcNow();
        var id = Guid.NewGuid();
        var (windowStart, windowEnd) = ImportOptions.DefaultWindow(now);
        var options = new ImportOptions
        {
            SourceId = id,
            Preset = Parsing.LocationParsers.DetectPreset(text),
            Identity = IdentityStrategy.Uid,
            WindowStart = windowStart.AddYears(-1), // files are often archives: keep a bit more history
            WindowEnd = windowEnd,
            FloatingZone = clock.LocalTimeZone,
        };

        ImportResult result;
        try
        {
            switch (DetectFormat(fileName, text))
            {
                case FileFormat.ICalendar:
                    result = IcsImporter.Import(text, options);
                    break;
                case FileFormat.VCalendar:
                    result = IcsImporter.Import(VCalendarConverter.ToICalendar(text), options);
                    break;
                case FileFormat.Csv:
                    var table = CsvImporter.ReadTable(text);
                    var resolved = mapping ?? CsvImporter.DetectMapping(table.Headers);
                    if (resolved is null)
                    {
                        return new FileImportOutcome.NeedsMapping(table);
                    }

                    result = CsvImporter.Import(table, resolved, options);
                    break;
                default:
                    return new FileImportOutcome.Failed(FileImportError.UnknownFormat);
            }
        }
        catch (CalendarFormatException)
        {
            return new FileImportOutcome.Failed(FileImportError.UnknownFormat);
        }

        if (result.Events.Count == 0)
        {
            return new FileImportOutcome.Failed(FileImportError.NoEvents);
        }

        var source = new CalendarSource
        {
            Id = id,
            Name = !string.IsNullOrWhiteSpace(name) ? name.Trim() : result.CalendarName ?? Path.GetFileNameWithoutExtension(fileName),
            Kind = SourceKind.File,
            Preset = options.Preset,
            Color = EventColors.NextUnused(store.Sources.Select(s => s.Color)),
            DefaultReminders = store.Settings.Reminders.NewCalendarDefaults,
            FileName = Path.GetFileName(fileName),
            LastOutcome = SyncOutcome.Success,
            LastSuccessAt = now,
            LastAttemptAt = now,
            EventCount = result.Events.Count,
            SkippedCount = result.Warnings.Count,
            CreatedAt = now,
            UpdatedAt = now,
        };
        await store.SaveSourceAsync(source).ConfigureAwait(false);
        await store.ApplySyncAsync(SyncDiff.Compute([], result.Events, [], now, clock.LocalTimeZone)).ConfigureAwait(false);
        return new FileImportOutcome.Imported(source, result.Events.Count, result.Warnings.Count);
    }
}
