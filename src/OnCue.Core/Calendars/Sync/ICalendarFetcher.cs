namespace OnCue.Core.Calendars.Sync;

public sealed record FetchRequest(Uri Url, string? ETag = null, string? LastModified = null);

public enum FetchStatus
{
    Ok,
    NotModified,
    Failed,
}

public sealed record FetchResult(FetchStatus Status, string? Body = null, string? ETag = null, string? LastModified = null, SyncError Error = SyncError.None)
{
    public static FetchResult Fail(SyncError error) => new(FetchStatus.Failed, Error: error);
}

/// <summary>
/// Downloads a subscription. Mobile fetches directly; the browser goes through the web host's proxy
/// (third-party ICS servers don't send CORS headers). Implementations never log the URL.
/// </summary>
public interface ICalendarFetcher
{
    Task<FetchResult> FetchAsync(FetchRequest request, CancellationToken cancellationToken = default);
}
