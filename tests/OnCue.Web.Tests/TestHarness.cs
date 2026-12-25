using System.Net;
using OnCue.Core.Planner;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Mvc.Testing.Handlers;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using OnCue.Core.Abstractions;
using OnCue.Core.Accounts;
using OnCue.Core.Alarms;
using OnCue.Core.Calendars.Import;
using OnCue.Core.Calendars.Manual;
using OnCue.Core.Calendars.Sync;
using OnCue.Core.Reminders;
using OnCue.Core.Storage;
using OnCue.Core.WakeUp;

namespace OnCue.Web.Tests;

/// <summary>The real server on a fresh SQLite database in a temp folder.</summary>
public sealed class ServerFixture : IDisposable
{
    private readonly WebApplicationFactory<Program> _factory;

    /// <param name="services">Replaces server services (the sound import's tools, M27).</param>
    /// <param name="settings">Extra configuration: settings and environment variables.</param>
    public ServerFixture(string? allowedEmails = null, Action<IServiceCollection>? services = null, Dictionary<string, string>? settings = null)
    {
        DataDirectory = Path.Combine(Path.GetTempPath(), "oncue-tests", Guid.NewGuid().ToString("N"));
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseSetting("OnCue:DataDirectory", DataDirectory);
            b.UseSetting("OnCue:AuthRequestsPerMinute", "10000");
            b.UseSetting("OnCue:Mail:Folder", ""); // no mail unless a test sets it up (MailServer)
            if (allowedEmails is not null)
            {
                b.UseSetting("OnCue:AllowedEmails", allowedEmails);
            }

            foreach (var (key, value) in settings ?? [])
            {
                b.UseSetting(key, value);
            }

            if (services is not null)
            {
                b.ConfigureTestServices(services);
            }
        });
    }

    public string DataDirectory { get; }

    public IServiceProvider Services => _factory.Services;

    /// <summary>A client with its own cookie jar (one per device).</summary>
    public HttpClient CreateClient() => _factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true, AllowAutoRedirect = false });

    /// <summary>A client on a given cookie jar, with something in between (another tab acting while a call is under way).</summary>
    public HttpClient CreateClient(CookieContainer cookies, DelegatingHandler between) =>
        _factory.CreateDefaultClient(between, new CookieContainerHandler(cookies));

    public Uri BaseAddress => _factory.Server.BaseAddress;

    /// <summary>One request built by hand, for what a client can't set itself: the address it connects from.</summary>
    public Task<HttpContext> SendAsync(Action<HttpContext> request, CancellationToken cancellationToken) =>
        _factory.Server.SendAsync(request, cancellationToken);

    public void Dispose()
    {
        _factory.Dispose();
        try
        {
            Directory.Delete(DataDirectory, recursive: true);
        }
        catch (IOException)
        {
            // SQLite may still hold the file for a moment; it's a temp folder.
        }
    }
}

/// <summary>One install of OnCue: the real Core services on in-memory stores, talking to the test server.</summary>
public sealed class TestDevice : IDisposable
{
    /// <param name="tabOf">Another tab of that device's browser: the same storage, cookies and clock, its own memory.</param>
    public TestDevice(ServerFixture server, bool cookies, FakeTimeProvider? clock = null, string? name = null, HttpClient? http = null,
        TestDevice? tabOf = null)
    {
        Name = name ?? (cookies ? "web" : "phone");
        RawStore = tabOf?.RawStore ?? new InMemoryKeyValueStore();
        RawSecrets = tabOf?.RawSecrets ?? new InMemorySecureStore();
        Clock = clock ?? tabOf?.Clock ?? new FakeTimeProvider(new DateTimeOffset(2026, 11, 5, 8, 0, 0, TimeSpan.Zero));
        Clock.SetLocalTimeZone(TimeZoneInfo.FindSystemTimeZoneById("Europe/Amsterdam"));
        Platform = new TestPlatform(cookies, server.BaseAddress);
        Http = http ?? tabOf?.Http ?? server.CreateClient();
        Store = new SyncingKeyValueStore(RawStore, Clock);
        Secrets = new SyncingSecureStore(RawSecrets, Store);
        Calendar = new CalendarStore(Store, Secrets);
        Fetcher = new FakeFetcher();
        CalendarSync = new CalendarSyncService(Calendar, Fetcher, Secrets, Clock);
        Import = new CalendarImportService(Calendar, CalendarSync, Secrets, Clock);
        Manual = new ManualEventService(Calendar, Clock);
        Notifications = new FakeNotifications();
        Reminders = new ReminderService(Calendar, Notifications, Store, Clock);
        AlarmScheduler = new FakeAlarmScheduler();
        Alarms = new AlarmService(Store, AlarmScheduler, Reminders, Clock);
        WakeUp = new WakeUpService(Calendar, Alarms, Notifications, Store, Clock, CalendarSync);
        Api = new AccountApi(Http);
        Planner = new PlannerStore(Store, Clock);
        Account = new AccountService(Store, Secrets, Api, Platform, Calendar, Alarms, WakeUp, Planner, Clock);
    }

    public string Name { get; }

    public FakeTimeProvider Clock { get; }

    public TestPlatform Platform { get; }

    public HttpClient Http { get; }

    public InMemoryKeyValueStore RawStore { get; }

    public InMemorySecureStore RawSecrets { get; }

    public SyncingKeyValueStore Store { get; }

    public SyncingSecureStore Secrets { get; }

    public CalendarStore Calendar { get; }

    public FakeFetcher Fetcher { get; }

    public CalendarSyncService CalendarSync { get; }

    public CalendarImportService Import { get; }

    public ManualEventService Manual { get; }

    public FakeNotifications Notifications { get; }

    public ReminderService Reminders { get; }

    public FakeAlarmScheduler AlarmScheduler { get; }

    public AlarmService Alarms { get; }

    public WakeUpService WakeUp { get; }

    public PlannerStore Planner { get; }

    public AccountApi Api { get; }

    public AccountService Account { get; }

    /// <summary>Every synced document on this device, as "collection/id" → JSON, plus the calendar links.</summary>
    public async Task<SortedDictionary<string, string>> SnapshotAsync()
    {
        var all = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var collection in SyncCollections.Documents)
        {
            foreach (var (id, json) in await RawStore.GetEntriesAsync(collection))
            {
                all[$"{collection}/{id}"] = json;
            }
        }

        foreach (var source in Calendar.Sources.Where(s => s.SecretRef is not null))
        {
            all[$"secret/{source.SecretRef}"] = await RawSecrets.GetAsync(source.SecretRef!) ?? "<missing>";
        }

        return all;
    }

    public void Dispose()
    {
        Account.Dispose();
        WakeUp.Dispose();
        Http.Dispose();
    }
}

public sealed class TestPlatform(bool cookies, Uri server) : IAccountPlatform
{
    public bool UsesCookies => cookies;

    public Uri? DefaultServer => server;

    public bool CanChangeServer => !cookies;

    public Func<Uri, IReadOnlyDictionary<string, string>?>? Browser { get; set; }

    public Task<IReadOnlyDictionary<string, string>?> OpenSignInAsync(Uri url, CancellationToken cancellationToken = default) =>
        Task.FromResult(Browser?.Invoke(url));

    /// <summary>How often this tab was told to load again.</summary>
    public int Restarts { get; private set; }

    /// <summary>How often this tab told the others that the account changed.</summary>
    public int Announcements { get; private set; }

    public Task RestartAsync()
    {
        Restarts++;
        return Task.CompletedTask;
    }

    public Task AccountChangedAsync()
    {
        Announcements++;
        return Task.CompletedTask;
    }
}

public sealed class FakeFetcher : ICalendarFetcher
{
    public string Body { get; set; } = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures", "hr-sample.ics"));

    public List<Uri> Requested { get; } = [];

    public Task<FetchResult> FetchAsync(FetchRequest request, CancellationToken cancellationToken = default)
    {
        Requested.Add(request.Url);
        return Task.FromResult(new FetchResult(FetchStatus.Ok, Body));
    }
}

public sealed class FakeNotifications : INotificationScheduler
{
    public Dictionary<int, PlannedNotification> Pending { get; } = [];

    public int Capacity => 64;

    public Task<NotificationAccess> GetAccessAsync() => Task.FromResult(NotificationAccess.Granted);

    public Task<NotificationAccess> RequestAccessAsync() => Task.FromResult(NotificationAccess.Granted);

    public Task<bool> OpenSettingsAsync() => Task.FromResult(false);

    public Task<IReadOnlyCollection<int>> GetPendingIdsAsync() => Task.FromResult<IReadOnlyCollection<int>>(Pending.Keys.ToList());

    public Task ScheduleAsync(IReadOnlyList<PlannedNotification> items)
    {
        foreach (var i in items)
        {
            Pending[i.Id] = i;
        }

        return Task.CompletedTask;
    }

    public Task CancelAsync(IReadOnlyCollection<int> ids)
    {
        foreach (var id in ids)
        {
            Pending.Remove(id);
        }

        return Task.CompletedTask;
    }

    public Task ClearDeliveredAsync(IReadOnlyCollection<int> ids) => Task.CompletedTask;

    public Task ShowNowAsync(PlannedNotification item) => Task.CompletedTask;
}

public sealed class FakeAlarmScheduler : IAlarmScheduler
{
    public IReadOnlyList<ScheduledRing> Armed { get; private set; } = [];

    public bool CanRing => true;

    public RingStyle Style => RingStyle.Single;

    public Task ArmAsync(IReadOnlyList<ScheduledRing> rings)
    {
        Armed = rings;
        return Task.CompletedTask;
    }

    public Task<AlarmPermissions> GetPermissionsAsync() => Task.FromResult(new AlarmPermissions());

    public Task<bool> FixAsync(AlarmPermission permission) => Task.FromResult(false);

    public Task StartRingingAsync(RingingSound sound) => Task.CompletedTask;

    public Task StopRingingAsync() => Task.CompletedTask;

    public void Duck(TimeSpan duration)
    {
    }

    public Task PreviewAsync(string? soundKey) => Task.CompletedTask;
}
