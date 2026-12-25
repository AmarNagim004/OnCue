using System.Text.Json;
using System.Text.Json.Serialization;
using OnCue.Core.Alarms;
using OnCue.Core.Calendars.Sync;
using OnCue.Core.Planner;
using OnCue.Core.Storage;
using OnCue.Core.WakeUp;

namespace OnCue.Core.Accounts;

/// <summary>Which document collections travel with the account, and which stay on the device (DECISIONS §23).</summary>
public static class SyncCollections
{
    /// <summary>Subscription URLs (from <see cref="ISecureStore"/>), stored encrypted on the server.</summary>
    public const string Secrets = "secrets";

    /// <summary>Local bookkeeping: the account state (never synced).</summary>
    public const string Account = "_account";

    /// <summary>Local bookkeeping: changes waiting to be pushed (never synced).</summary>
    public const string Outbox = "_outbox";

    /// <summary>
    /// The user's data. Not synced: <c>alarmruntime</c> and <c>reminders</c> (what this device has armed and
    /// scheduled), <c>sounds</c> (imported alarm sounds: their MP3s stay on the device, M27), the theme and the
    /// language (device preferences outside the document store).
    /// </summary>
    public static readonly IReadOnlyList<string> Documents =
    [
        CalendarStore.SourcesCollection,
        CalendarStore.EventsCollection,
        CalendarStore.OverlaysCollection,
        CalendarStore.SettingsCollection,
        CalendarStore.ManualCollection,
        CalendarStore.SeriesCollection,
        CalendarStore.SchedulesCollection,
        AlarmService.AlarmsCollection,
        WakeUpService.Collection,
        PlannerStore.TasksCollection,
        PlannerStore.ProjectsCollection,
        PlannerStore.NotesCollection,
        PlannerStore.RoutinesCollection,
        PlannerStore.RoutineDaysCollection,
        PlannerStore.SprintsCollection,
    ];

    /// <summary>
    /// The documents milestone 15 synced. A device linked then (whose <see cref="AccountState.Collections"/> is
    /// empty) fetches the collections added since once from the start (<c>AccountService</c>), since its cursor
    /// already moved past them while it ignored them.
    /// </summary>
    internal static readonly IReadOnlyList<string> FirstRelease =
    [
        CalendarStore.SourcesCollection,
        CalendarStore.EventsCollection,
        CalendarStore.OverlaysCollection,
        CalendarStore.SettingsCollection,
        CalendarStore.ManualCollection,
        CalendarStore.SeriesCollection,
        CalendarStore.SchedulesCollection,
        AlarmService.AlarmsCollection,
        WakeUpService.Collection,
    ];

    /// <summary>
    /// What this device has armed and scheduled, and the sounds imported on it (M27): never leaves the device (the
    /// server refuses it).
    /// </summary>
    public static readonly IReadOnlyList<string> DeviceOnly = [AlarmService.RuntimeCollection, Reminders.ReminderService.Collection, SoundLibrary.Collection];

    /// <summary>Everything the server accepts: the documents plus the secrets.</summary>
    public static readonly IReadOnlyList<string> All = [.. Documents, Secrets];

    public static bool IsDocument(string collection) => Documents.Contains(collection, StringComparer.Ordinal);

    public static bool IsSynced(string collection) => All.Contains(collection, StringComparer.Ordinal);

    /// <summary>
    /// What the server stores: the known collections, and any other plain lower-case name, so a newer app's new
    /// collection syncs before the server is updated. Refused: device state (<see cref="DeviceOnly"/>) and
    /// bookkeeping (names starting with "_").
    /// </summary>
    public static bool IsAcceptedByServer(string collection) =>
        IsSynced(collection) ||
        (!DeviceOnly.Contains(collection, StringComparer.Ordinal) && collection.Length is > 0 and <= 32 && collection[0] is >= 'a' and <= 'z' && collection.All(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-'));

    /// <summary>Only subscription URLs sync; the account's own tokens never do.</summary>
    public static bool IsSyncedSecret(string key) => key.StartsWith(CalendarSyncService.SecretKeyPrefix, StringComparison.Ordinal);

    /// <summary>The collections holding things a person made (as opposed to defaults): decides "this device has data".</summary>
    internal static readonly IReadOnlyList<string> UserMade =
    [
        CalendarStore.SourcesCollection,
        CalendarStore.ManualCollection,
        CalendarStore.SchedulesCollection,
        AlarmService.AlarmsCollection,
        PlannerStore.TasksCollection,
        PlannerStore.ProjectsCollection,
        PlannerStore.NotesCollection,
        PlannerStore.RoutinesCollection,
    ];
}

// ---------------------------------------------------------------- Wire format (shared with the server)

/// <summary>One document version as the server hands it out. <see cref="Json"/> is null for a deletion.</summary>
public sealed record SyncChange
{
    [JsonPropertyName("c")]
    public required string Collection { get; init; }

    public required string Id { get; init; }

    public string? Json { get; init; }

    [JsonPropertyName("del")]
    public bool Deleted { get; init; }

    [JsonPropertyName("v")]
    public long Version { get; init; }
}

public sealed record PullResponse
{
    public IReadOnlyList<SyncChange> Changes { get; init; } = [];

    /// <summary>The cursor for the next pull.</summary>
    public long Version { get; init; }

    public bool More { get; init; }
}

/// <summary>A local change. <see cref="At"/> is when it was made (deletions) so the server can keep the newest.</summary>
public sealed record PushChange
{
    [JsonPropertyName("c")]
    public required string Collection { get; init; }

    public required string Id { get; init; }

    public string? Json { get; init; }

    [JsonPropertyName("del")]
    public bool Deleted { get; init; }

    public DateTimeOffset At { get; init; }
}

public sealed record PushRequest
{
    public required string Device { get; init; }

    public IReadOnlyList<PushChange> Changes { get; init; } = [];
}

/// <summary><see cref="Rejected"/>: the server kept a newer version; these are it, for the device to take over.</summary>
public sealed record PushResponse
{
    public long Version { get; init; }

    public IReadOnlyList<SyncChange> Rejected { get; init; } = [];
}

/// <summary>How many live documents the account holds, per collection.</summary>
public sealed record SyncSummary
{
    public IReadOnlyDictionary<string, int> Counts { get; init; } = new Dictionary<string, int>();

    public bool HasUserData(bool countWakeUp = true) =>
        SyncCollections.UserMade.Any(c => Counts.GetValueOrDefault(c) > 0) ||
        (countWakeUp && Counts.GetValueOrDefault(WakeUpService.Collection) > 0);
}

public sealed record SecretDocument
{
    public required string Value { get; init; }

    public DateTimeOffset UpdatedAt { get; init; }
}

public sealed record CredentialsRequest
{
    public required string Email { get; init; }

    public required string Password { get; init; }

    /// <summary>"en" or "nl", for the confirmation mail after creating an account.</summary>
    public string? Language { get; init; }
}

/// <summary>"Forgot password": the server answers the same whether or not the address has an account.</summary>
public sealed record ForgotPasswordRequest
{
    public required string Email { get; init; }

    /// <summary>"en" or "nl": the language of the mail.</summary>
    public string? Language { get; init; }
}

/// <summary>The new password, with the account and token from the link in the mail.</summary>
public sealed record ResetPasswordRequest
{
    public required string UserId { get; init; }

    public required string Token { get; init; }

    public required string Password { get; init; }
}

public sealed record ConfirmEmailRequest
{
    public required string UserId { get; init; }

    public required string Token { get; init; }
}

/// <summary>Send the confirmation mail again.</summary>
public sealed record ConfirmationMailRequest
{
    public string? Language { get; init; }
}

public sealed record RefreshRequest
{
    public required string RefreshToken { get; init; }
}

public sealed record ExchangeRequest
{
    public required string Code { get; init; }

    public required string Verifier { get; init; }
}

/// <summary>What the bearer-token sign-in returns (ASP.NET Identity's <c>AccessTokenResponse</c>).</summary>
public sealed record TokenResponse
{
    public string TokenType { get; init; } = "Bearer";

    public required string AccessToken { get; init; }

    public long ExpiresIn { get; init; }

    public required string RefreshToken { get; init; }
}

public sealed record AccountInfo
{
    public required string UserId { get; init; }

    public required string Email { get; init; }

    /// <summary>They opened a link from a mail to this address, or came in with Google. Asked for, never required.</summary>
    public bool EmailConfirmed { get; init; }

    public bool HasPassword { get; init; }

    public bool HasGoogle { get; init; }
}

public sealed record ProvidersInfo
{
    public bool Google { get; init; }

    /// <summary>False when the server only lets listed email addresses create an account.</summary>
    public bool OpenRegistration { get; init; } = true;

    /// <summary>The server can send mail, so "Forgot password" and confirming the email address work. False from an older server.</summary>
    public bool Mail { get; init; }
}

public sealed record ApiError
{
    public string? Error { get; init; }
}

public sealed record TicketResponse
{
    public required string Ticket { get; init; }
}

/// <summary>A link to turn into an alarm sound (M27, <see cref="SoundImportApi"/>).</summary>
public sealed record SoundImportRequest
{
    public string? Url { get; init; }
}

// ---------------------------------------------------------------- Local bookkeeping

/// <summary>This device's account link, in the local-only <c>_account</c> collection. Tokens live in the secure store.</summary>
public sealed record AccountState
{
    public const string DocumentId = "account";

    /// <summary>Identifies this install to the server, so a pull skips the device's own changes.</summary>
    public string DeviceId { get; init; } = Guid.NewGuid().ToString("N");

    /// <summary>The server this device uses (also kept while signed out, so the sign-in form remembers it).</summary>
    public string? Server { get; init; }

    public string? UserId { get; init; }

    public string? Email { get; init; }

    /// <summary>The first merge with the account finished: from here on changes are pushed and pulled.</summary>
    public bool Linked { get; init; }

    /// <summary>The server version this device has pulled up to.</summary>
    public long Cursor { get; init; }

    public DateTimeOffset? LastSyncAt { get; init; }

    /// <summary>The document collections this device has fully fetched. Empty: those of milestone 15.</summary>
    /// <remarks>Null-safe: a state saved by milestone 15 has no such property, and source-generated JSON then sets it to null.</remarks>
    public IReadOnlyList<string> Collections
    {
        get => _collections ?? [];
        init => _collections = value;
    }

    private readonly IReadOnlyList<string>? _collections;

    public DateTimeOffset UpdatedAt { get; init; }
}

/// <summary>A change waiting to be pushed. The newest value is kept (secrets: none, read at push time).</summary>
public sealed record OutboxEntry
{
    public required string Collection { get; init; }

    public required string Id { get; init; }

    public string? Json { get; init; }

    public bool Deleted { get; init; }

    public DateTimeOffset At { get; init; }

    /// <summary>Changes with every write, so a push only clears entries that weren't rewritten meanwhile.</summary>
    public required string Stamp { get; init; }

    /// <summary>The account this change was made in: it's never pushed to another one. Null: written before DECISIONS §43.</summary>
    public string? Account { get; init; }

    public static string KeyOf(string collection, string id) => $"{collection}:{id}";
}

public sealed record StoredTokens
{
    public required string AccessToken { get; init; }

    public required string RefreshToken { get; init; }

    public DateTimeOffset ExpiresAt { get; init; }
}

[JsonSourceGenerationOptions(
    JsonSerializerDefaults.Web,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(PullResponse))]
[JsonSerializable(typeof(PushRequest))]
[JsonSerializable(typeof(PushResponse))]
[JsonSerializable(typeof(SyncSummary))]
[JsonSerializable(typeof(SecretDocument))]
[JsonSerializable(typeof(CredentialsRequest))]
[JsonSerializable(typeof(ForgotPasswordRequest))]
[JsonSerializable(typeof(ResetPasswordRequest))]
[JsonSerializable(typeof(ConfirmEmailRequest))]
[JsonSerializable(typeof(ConfirmationMailRequest))]
[JsonSerializable(typeof(RefreshRequest))]
[JsonSerializable(typeof(ExchangeRequest))]
[JsonSerializable(typeof(TokenResponse))]
[JsonSerializable(typeof(AccountInfo))]
[JsonSerializable(typeof(ProvidersInfo))]
[JsonSerializable(typeof(ApiError))]
[JsonSerializable(typeof(TicketResponse))]
[JsonSerializable(typeof(AccountState))]
[JsonSerializable(typeof(OutboxEntry))]
[JsonSerializable(typeof(StoredTokens))]
[JsonSerializable(typeof(SoundImportRequest))]
public sealed partial class AccountJson : JsonSerializerContext;
