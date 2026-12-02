using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using OnCue.Core.Accounts;

namespace OnCue.Web.Accounts;

/// <summary>
/// The sync API (DECISIONS §23). Every accepted change gets the account's next version number; a device pulls
/// everything after its cursor. Per item the newest <c>updatedAt</c> wins: an older change is rejected and the
/// server's version goes back to that device. Writes run one at a time (a single small server, SQLite).
/// </summary>
public static class SyncEndpoints
{
    public const string SecretsPurpose = "OnCue.Sync.Secrets.v1";

    /// <summary>One writer at a time keeps each account's version counter gap-free and in order.</summary>
    internal static readonly SemaphoreSlim WriteGate = new(1, 1);

    public static RouteGroupBuilder MapSyncApi(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/sync")
            .RequireAuthorization()
            .AddEndpointFilter(ApiHeaderFilter.Instance);

        group.MapGet("/summary", SummaryAsync);
        group.MapGet("/pull", PullAsync);
        group.MapPost("/push", PushAsync);
        return group;
    }

    private static async Task<IResult> SummaryAsync(ClaimsPrincipal principal, OnCueDb db, CancellationToken ct)
    {
        var userId = UserId(principal);
        var counts = await db.Documents
            .Where(d => d.UserId == userId && !d.Deleted)
            .GroupBy(d => d.Collection)
            .Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Count, ct);
        return Results.Ok(new SyncSummary { Counts = counts });
    }

    private static async Task<IResult> PullAsync(ClaimsPrincipal principal, OnCueDb db, IDataProtectionProvider protection,
        long since = 0, int limit = 500, string? device = null, CancellationToken ct = default)
    {
        var userId = UserId(principal);
        limit = Math.Clamp(limit, 1, SyncLimits.MaxPullLimit);
        var rows = await db.Documents.AsNoTracking()
            .Where(d => d.UserId == userId && d.Version > since)
            .OrderBy(d => d.Version)
            .Take(limit + 1)
            .ToListAsync(ct);
        var more = rows.Count > limit;
        if (more)
        {
            rows.RemoveAt(rows.Count - 1);
        }

        long version;
        if (more)
        {
            version = rows[^1].Version;
        }
        else
        {
            var latest = await db.Users.Where(u => u.Id == userId).Select(u => u.SyncVersion).FirstOrDefaultAsync(ct);
            version = Math.Max(since, Math.Max(latest, rows.Count > 0 ? rows[^1].Version : 0));
        }

        var protector = protection.CreateProtector(SecretsPurpose);
        var changes = rows
            .Where(r => device is null || r.Origin != device)
            .Select(r => ToChange(r, protector))
            .OfType<SyncChange>()
            .ToList();
        return Results.Ok(new PullResponse { Changes = changes, Version = version, More = more });
    }

    private static async Task<IResult> PushAsync(ClaimsPrincipal principal, PushRequest request, OnCueDb db, IDataProtectionProvider protection,
        TimeProvider clock, CancellationToken ct)
    {
        var userId = UserId(principal);
        if (request.Changes.Count > SyncLimits.MaxChangesPerPush || string.IsNullOrEmpty(request.Device) || request.Device.Length > 64)
        {
            return Error("TooLarge");
        }

        // Validate everything before writing anything.
        var parsed = new List<(PushChange Change, long? At)>(request.Changes.Count);
        foreach (var change in request.Changes)
        {
            if (!SyncCollections.IsAcceptedByServer(change.Collection) || string.IsNullOrEmpty(change.Id) || change.Id.Length > SyncLimits.MaxIdLength)
            {
                return Error("InvalidChange");
            }

            if (change.Deleted)
            {
                parsed.Add((change, change.At.UtcTicks));
                continue;
            }

            if (change.Json is null || change.Json.Length > SyncLimits.MaxJsonLength || !TryReadUpdatedAt(change.Json, out var at))
            {
                return Error("InvalidChange");
            }

            if (change.Collection == SyncCollections.Secrets && !SyncCollections.IsSyncedSecret(change.Id))
            {
                return Error("InvalidChange");
            }

            parsed.Add((change, at));
        }

        var protector = protection.CreateProtector(SecretsPurpose);
        var now = clock.GetUtcNow().UtcTicks;
        var rejected = new List<SyncChange>();

        await WriteGate.WaitAsync(ct);
        try
        {
            var user = await db.Users.FirstOrDefaultAsync(u => u.Id == userId, ct);
            if (user is null)
            {
                return Results.Unauthorized();
            }

            var existing = new Dictionary<(string, string), SyncDocument>();
            foreach (var byCollection in parsed.GroupBy(p => p.Change.Collection))
            {
                var ids = byCollection.Select(p => p.Change.Id).Distinct().ToList();
                foreach (var chunk in ids.Chunk(500))
                {
                    var rows = await db.Documents
                        .Where(d => d.UserId == userId && d.Collection == byCollection.Key && chunk.Contains(d.DocId))
                        .ToListAsync(ct);
                    foreach (var row in rows)
                    {
                        existing[(row.Collection, row.DocId)] = row;
                    }
                }
            }

            foreach (var (change, at) in parsed)
            {
                existing.TryGetValue((change.Collection, change.Id), out var doc);

                // The server has a newer version: keep it and send it back.
                if (doc?.ChangedAtTicks is { } current && at is { } incoming && incoming < current)
                {
                    if (ToChange(doc, protector) is { } back)
                    {
                        rejected.Add(back);
                    }

                    continue;
                }

                var stored = change.Deleted ? null : change.Collection == SyncCollections.Secrets ? protector.Protect(change.Json!) : change.Json;
                if (doc is null && change.Deleted)
                {
                    continue; // nothing to delete anywhere
                }

                if (doc is not null && doc.Deleted == change.Deleted && change.Collection != SyncCollections.Secrets && doc.Json == stored)
                {
                    continue; // identical (two devices refreshed the same feed): no new version
                }

                if (doc is null)
                {
                    doc = new SyncDocument { UserId = userId, Collection = change.Collection, DocId = change.Id };
                    db.Documents.Add(doc);
                    existing[(change.Collection, change.Id)] = doc;
                }

                doc.Json = stored;
                doc.Deleted = change.Deleted;
                doc.ChangedAtTicks = at;
                doc.Origin = request.Device;
                doc.ServerTicks = now;
                doc.Version = ++user.SyncVersion;
            }

            await db.SaveChangesAsync(ct);
            return Results.Ok(new PushResponse { Version = user.SyncVersion, Rejected = rejected });
        }
        finally
        {
            WriteGate.Release();
        }
    }

    private static SyncChange? ToChange(SyncDocument doc, IDataProtector protector)
    {
        var json = doc.Json;
        if (json is not null && doc.Collection == SyncCollections.Secrets)
        {
            try
            {
                json = protector.Unprotect(json);
            }
            catch (CryptographicException)
            {
                return null; // the key ring was lost: the device keeps its own copy
            }
        }

        return new SyncChange { Collection = doc.Collection, Id = doc.DocId, Json = json, Deleted = doc.Deleted, Version = doc.Version };
    }

    /// <summary>Checks the JSON and reads its <c>updatedAt</c> (null when the document has none, e.g. event occurrences).</summary>
    internal static bool TryReadUpdatedAt(string json, out long? ticks)
    {
        ticks = null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                return false;
            }

            if (doc.RootElement.TryGetProperty("updatedAt", out var value) && value.ValueKind == JsonValueKind.String &&
                value.TryGetDateTimeOffset(out var at) && at != default)
            {
                ticks = at.UtcTicks;
            }

            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    internal static string UserId(ClaimsPrincipal principal) =>
        principal.FindFirstValue(ClaimTypes.NameIdentifier) ?? throw new InvalidOperationException("Authenticated without a user id.");

    private static IResult Error(string code) => Results.BadRequest(new ApiError { Error = code });
}

/// <summary>
/// API calls must carry <c>X-OnCue-Api: 1</c>. Browsers only send a custom header cross-site after a CORS preflight,
/// which this server never allows, so a cookie-signed-in browser can't be made to call the API from another site.
/// </summary>
public sealed class ApiHeaderFilter : IEndpointFilter
{
    public static readonly ApiHeaderFilter Instance = new();

    public ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next) =>
        context.HttpContext.Request.Headers[AccountApi.ApiHeader] == "1"
            ? next(context)
            : ValueTask.FromResult<object?>(Results.BadRequest(new ApiError { Error = "MissingHeader" }));
}
