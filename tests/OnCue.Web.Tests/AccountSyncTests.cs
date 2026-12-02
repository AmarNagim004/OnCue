using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OnCue.Core.Accounts;
using OnCue.Core.Alarms;
using OnCue.Core.Calendars;
using OnCue.Core.Calendars.Manual;
using OnCue.Core.Planner;
using OnCue.Web.Accounts;

namespace OnCue.Web.Tests;

/// <summary>
/// M15: the phone that already holds everything signs in first, then the web signs in and must show exactly the
/// same data; nothing on either side may be lost. Real Core services against the real server.
/// </summary>
public sealed class AccountSyncTests : IDisposable
{
    private const string Email = "user@example.test";
    private const string Password = "correct horse battery";
    private const string FeedUrl = "https://mobile-web.hr.nl/icalendar/calendar.ics?token=FAKE-TOKEN-0000";
    private readonly ServerFixture _server = new();

    public void Dispose() => _server.Dispose();

    /// <summary>What an iPhone that has been in use holds: settings, an HR subscription, a note, own events, alarms, a wake-up rule.</summary>
    private static async Task FillAsync(TestDevice d)
    {
        await d.Calendar.EnsureLoadedAsync();
        var now = d.Clock.GetUtcNow();
        await d.Calendar.SaveSettingsAsync(d.Calendar.Settings with { OnboardingCompleted = true, UpdatedAt = now });
        var (hr, report) = await d.Import.AddSubscriptionAsync("Hogeschool", new Uri(FeedUrl), SourcePreset.HogeschoolRotterdam);
        Assert.Equal(SyncOutcome.Success, report.Outcome);
        var first = d.Calendar.EventsForSource(hr.Id).OrderBy(e => e.Start).First();
        await d.Calendar.SaveOverlayAsync(new EventOverlay { Id = first.Id, SourceId = hr.Id, Note = "Bring the laptop", UpdatedAt = now });
        await d.Manual.SaveAsync(new ManualEvent
        {
            Id = Guid.NewGuid(),
            Title = "Dentist",
            LocalStart = new DateTime(2026, 11, 20, 9, 0, 0),
            LocalEnd = new DateTime(2026, 11, 20, 9, 30, 0),
            TimeZoneId = "Europe/Amsterdam",
            UpdatedAt = now,
        }, "My events");
        await d.Manual.RegenerateAsync();
        await d.Alarms.SaveAsync(new Alarm { Id = Guid.NewGuid(), Time = new TimeOnly(7, 0), Label = "Gym", RepeatDays = [DayOfWeek.Monday, DayOfWeek.Thursday] });
        await d.WakeUp.SaveRuleAsync(new OnCue.Core.WakeUp.WakeUpRule { Id = Guid.NewGuid(), Name = "School days" });
    }

    [Fact]
    public async Task Phone_signs_up_first_then_web_signs_in_and_sees_exactly_the_same_data()
    {
        using var phone = new TestDevice(_server, cookies: false);
        await FillAsync(phone);
        var before = await phone.SnapshotAsync();
        Assert.True(before.Count > 10);

        await phone.Account.StartAsync();
        await phone.Account.SignInAsync(Email, Password, register: true);

        Assert.Equal(AccountPhase.Linked, phone.Account.Phase);
        Assert.Equal(before, await phone.SnapshotAsync()); // signing in changed nothing on the phone

        using var web = new TestDevice(_server, cookies: true);
        await web.Account.StartAsync();
        await web.Account.SignInAsync(Email, Password, register: false);

        Assert.Equal(AccountPhase.Linked, web.Account.Phase);
        Assert.Equal(before, await web.SnapshotAsync());

        // The in-memory copies were reloaded: the web shows the calendars, alarms and rules straight away.
        Assert.Equal(phone.Calendar.Sources.Select(s => s.Id), web.Calendar.Sources.Select(s => s.Id));
        Assert.Single(web.Alarms.Alarms, a => a.Label == "Gym");
        Assert.Single(web.WakeUp.Settings.Rules);
        Assert.True(web.Calendar.Settings.OnboardingCompleted);

        // The web can refresh the subscription itself: the link came along.
        var hr = web.Calendar.Sources.Single(s => s.Kind == SourceKind.Subscription);
        await web.CalendarSync.SyncAsync(hr.Id, force: true);
        Assert.Equal(FeedUrl, Assert.Single(web.Fetcher.Requested).AbsoluteUri);
    }

    [Fact]
    public async Task Changes_flow_both_ways_after_linking()
    {
        using var phone = new TestDevice(_server, cookies: false);
        await FillAsync(phone);
        await phone.Account.StartAsync();
        await phone.Account.SignInAsync(Email, Password, register: true);
        using var web = new TestDevice(_server, cookies: true);
        await web.Account.StartAsync();
        await web.Account.SignInAsync(Email, Password, register: false);

        // Web: a new alarm, and the phone's alarm switched off.
        var gym = web.Alarms.Alarms.Single(a => a.Label == "Gym");
        web.Clock.Advance(TimeSpan.FromMinutes(1));
        await web.Alarms.SetEnabledAsync(gym.Id, false);
        await web.Alarms.SaveAsync(new Alarm { Id = Guid.NewGuid(), Time = new TimeOnly(6, 30), Label = "Early" });
        await web.Account.SyncNowAsync(wait: true);

        await phone.Account.SyncNowAsync(wait: true);
        Assert.False(phone.Alarms.Get(gym.Id)!.Enabled);
        Assert.Contains(phone.Alarms.Alarms, a => a.Label == "Early");
        Assert.DoesNotContain(phone.AlarmScheduler.Armed, r => r.AlarmId == gym.Id); // re-armed after the pull

        // Phone: delete the own event's calendar entry and add a note; the web follows.
        var manual = phone.Calendar.ManualEvents.Single();
        await phone.Manual.DeleteAsync(manual.Id);
        await phone.Manual.RegenerateAsync();
        await phone.Account.SyncNowAsync(wait: true);
        await web.Account.SyncNowAsync(wait: true);
        Assert.Empty(web.Calendar.ManualEvents);
        Assert.Equal(await phone.SnapshotAsync(), await web.SnapshotAsync());
    }

    [Fact]
    public async Task An_older_change_loses_to_a_newer_one_and_the_device_takes_the_newer_version()
    {
        using var phone = new TestDevice(_server, cookies: false);
        await FillAsync(phone);
        await phone.Account.StartAsync();
        await phone.Account.SignInAsync(Email, Password, register: true);
        using var web = new TestDevice(_server, cookies: true);
        await web.Account.StartAsync();
        await web.Account.SignInAsync(Email, Password, register: false);
        var id = phone.Alarms.Alarms.Single(a => a.Label == "Gym").Id;

        // Both edit the same alarm while apart; the web's edit is the later one but reaches the server first.
        phone.Clock.Advance(TimeSpan.FromMinutes(1));
        await phone.Alarms.SaveAsync(phone.Alarms.Get(id)! with { Label = "Phone (older)" });
        web.Clock.Advance(TimeSpan.FromMinutes(5));
        await web.Alarms.SaveAsync(web.Alarms.Get(id)! with { Label = "Web (newer)" });
        await web.Account.SyncNowAsync(wait: true);
        Assert.Null(web.Account.LastError);
        Assert.Empty(await web.Store.ReadOutboxAsync());
        var pendingOnPhone = await phone.Store.ReadOutboxAsync();
        await phone.Account.SyncNowAsync(wait: true);
        Assert.Null(phone.Account.LastError);
        Assert.True("Web (newer)" == phone.Alarms.Get(id)!.Label,
            string.Join(" | ", pendingOnPhone.Select(e => $"{e.Collection}/{e.Id}")) + " || " +
            string.Join(" | ", (await phone.Store.ReadOutboxAsync()).Select(e => $"{e.Collection}/{e.Id}")) + " || raw: " +
            string.Join(" | ", (await phone.RawStore.GetEntriesAsync("alarms")).Where(e => e.Key == id.ToString("N")).Select(e => e.Value)));
        Assert.Equal("Web (newer)", web.Alarms.Get(id)!.Label);
        Assert.Empty(await phone.Store.ReadOutboxAsync());
    }

    [Fact]
    public async Task When_both_sides_have_data_the_person_chooses_and_merge_keeps_everything()
    {
        using var phone = new TestDevice(_server, cookies: false);
        await FillAsync(phone);
        await phone.Account.StartAsync();
        await phone.Account.SignInAsync(Email, Password, register: true);

        // A second phone that was used on its own.
        using var other = new TestDevice(_server, cookies: false, name: "other");
        await other.Calendar.EnsureLoadedAsync();
        await other.Alarms.SaveAsync(new Alarm { Id = Guid.NewGuid(), Time = new TimeOnly(8, 15), Label = "Only here" });
        await other.Calendar.SaveSettingsAsync(other.Calendar.Settings with { UpdatedAt = other.Clock.GetUtcNow().AddDays(1) });
        await other.Account.StartAsync();
        await other.Account.SignInAsync(Email, Password, register: false);
        Assert.Equal(AccountPhase.NeedsChoice, other.Account.Phase);

        await other.Account.LinkAsync(LinkChoice.Merge);
        Assert.Equal(AccountPhase.Linked, other.Account.Phase);
        Assert.Contains(other.Alarms.Alarms, a => a.Label == "Only here");
        Assert.Contains(other.Alarms.Alarms, a => a.Label == "Gym");
        Assert.True(other.Calendar.Settings.OnboardingCompleted); // the account's settings won the tie

        await phone.Account.SyncNowAsync(wait: true);
        Assert.Contains(phone.Alarms.Alarms, a => a.Label == "Only here");
        Assert.Equal(await phone.SnapshotAsync(), await other.SnapshotAsync());
    }

    [Fact]
    public async Task Use_account_replaces_the_devices_own_data()
    {
        using var phone = new TestDevice(_server, cookies: false);
        await FillAsync(phone);
        await phone.Account.StartAsync();
        await phone.Account.SignInAsync(Email, Password, register: true);

        using var web = new TestDevice(_server, cookies: true);
        await web.Calendar.EnsureLoadedAsync();
        await web.Alarms.SaveAsync(new Alarm { Id = Guid.NewGuid(), Time = new TimeOnly(8, 15), Label = "Test junk" });
        await web.Account.StartAsync();
        await web.Account.SignInAsync(Email, Password, register: false);
        Assert.Equal(AccountPhase.NeedsChoice, web.Account.Phase);

        await web.Account.LinkAsync(LinkChoice.UseAccount);
        Assert.Equal(await phone.SnapshotAsync(), await web.SnapshotAsync());
        Assert.DoesNotContain(web.Alarms.Alarms, a => a.Label == "Test junk");
    }

    [Fact]
    public async Task Signing_out_keeps_the_data_unless_asked_and_signing_in_again_loses_nothing()
    {
        using var phone = new TestDevice(_server, cookies: false);
        await FillAsync(phone);
        await phone.Account.StartAsync();
        await phone.Account.SignInAsync(Email, Password, register: true);
        var before = await phone.SnapshotAsync();

        await phone.Account.SignOutAsync(removeData: false);
        Assert.Equal(AccountPhase.SignedOut, phone.Account.Phase);
        Assert.Equal(before, await phone.SnapshotAsync());
        Assert.Null(await phone.RawSecrets.GetAsync(AccountService.TokensKey));

        // An edit while signed out isn't tracked, but signing in again merges it up.
        await phone.Alarms.SaveAsync(new Alarm { Id = Guid.NewGuid(), Time = new TimeOnly(9, 0), Label = "Offline" });
        Assert.Empty(await phone.Store.ReadOutboxAsync());
        await phone.Account.SignInAsync(Email, Password, register: false);
        await phone.Account.LinkAsync(LinkChoice.Merge); // both sides have data now
        using var web = new TestDevice(_server, cookies: true);
        await web.Account.StartAsync();
        await web.Account.SignInAsync(Email, Password, register: false);
        Assert.Contains(web.Alarms.Alarms, a => a.Label == "Offline");

        await web.Account.SignOutAsync(removeData: true);
        Assert.Empty(await web.SnapshotAsync());
        Assert.Empty(web.Calendar.Sources);
    }

    [Fact]
    public async Task A_restart_continues_where_it_was()
    {
        using var phone = new TestDevice(_server, cookies: false);
        await FillAsync(phone);
        await phone.Account.StartAsync();
        await phone.Account.SignInAsync(Email, Password, register: true);

        // Same storage, new services (the app was closed and opened again).
        using var reopened = new TestDevice(_server, cookies: false);
        foreach (var collection in SyncCollections.Documents.Append(SyncCollections.Account))
        {
            await reopened.RawStore.WriteAsync(collection, await phone.RawStore.GetEntriesAsync(collection), []);
        }

        await reopened.RawSecrets.SetAsync(AccountService.TokensKey, (await phone.RawSecrets.GetAsync(AccountService.TokensKey))!);
        await reopened.Account.StartAsync();
        Assert.Equal(AccountPhase.Linked, reopened.Account.Phase);
        Assert.True(reopened.Store.Tracking);
        await reopened.Account.SyncNowAsync(wait: true);
        Assert.Null(reopened.Account.LastError);
    }

    [Fact]
    public async Task An_expired_access_token_is_refreshed()
    {
        using var phone = new TestDevice(_server, cookies: false);
        await phone.Account.StartAsync();
        await phone.Account.SignInAsync(Email, Password, register: true);
        var refreshed = false;
        phone.Api.TokensRefreshed += _ =>
        {
            refreshed = true;
            return Task.CompletedTask;
        };
        phone.Api.Tokens = phone.Api.Tokens! with { AccessToken = "garbage" };

        var me = await phone.Account.GetAccountInfoAsync();
        Assert.Equal(Email, me.Email);
        Assert.True(refreshed);
        Assert.Contains(phone.Api.Tokens!.AccessToken, (await phone.RawSecrets.GetAsync(AccountService.TokensKey))!);
    }

    [Fact]
    public async Task Calendar_links_are_encrypted_on_the_server()
    {
        using var phone = new TestDevice(_server, cookies: false);
        await FillAsync(phone);
        await phone.Account.StartAsync();
        await phone.Account.SignInAsync(Email, Password, register: true);

        using var scope = _server.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<OnCueDb>();
        var secret = await db.Documents.SingleAsync(d => d.Collection == SyncCollections.Secrets);
        Assert.DoesNotContain("FAKE-TOKEN", secret.Json);
        Assert.DoesNotContain("hr.nl", secret.Json);
    }

    [Fact]
    public async Task Sign_in_errors_are_specific()
    {
        using var phone = new TestDevice(_server, cookies: false);
        await phone.Account.StartAsync();
        await phone.Account.SignInAsync(Email, Password, register: true);
        await phone.Account.SignOutAsync(removeData: false);

        var wrong = await Assert.ThrowsAsync<AccountException>(() => phone.Account.SignInAsync(Email, "not the password", register: false));
        Assert.Equal(AccountErrorKind.InvalidCredentials, wrong.Kind);
        var taken = await Assert.ThrowsAsync<AccountException>(() => phone.Account.SignInAsync(Email, Password, register: true));
        Assert.Equal(AccountErrorKind.EmailTaken, taken.Kind);
        var weak = await Assert.ThrowsAsync<AccountException>(() => phone.Account.SignInAsync("new@example.test", "short", register: true));
        Assert.Equal(AccountErrorKind.WeakPassword, weak.Kind);
        Assert.Equal(AccountPhase.SignedOut, phone.Account.Phase);
    }

    [Fact]
    public async Task The_api_refuses_calls_without_its_header_or_without_signing_in()
    {
        using var client = _server.CreateClient();
        var noHeader = await client.GetAsync("api/auth/providers");
        Assert.Equal(HttpStatusCode.BadRequest, noHeader.StatusCode);

        using var request = new HttpRequestMessage(HttpMethod.Get, "api/sync/pull?since=0");
        request.Headers.Add(AccountApi.ApiHeader, "1");
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(request)).StatusCode);
    }

    [Fact]
    public async Task Pushes_with_unknown_collections_are_refused()
    {
        using var phone = new TestDevice(_server, cookies: false);
        await phone.Account.StartAsync();
        await phone.Account.SignInAsync(Email, Password, register: true);
        var bad = await Assert.ThrowsAsync<AccountException>(() => phone.Api.PushAsync(new PushRequest
        {
            Device = "x",
            Changes = [new PushChange { Collection = "alarmruntime", Id = "runtime", Json = "{}" }],
        }));
        Assert.Equal("InvalidChange", bad.Code);
    }

    [Fact]
    public async Task Google_sign_in_on_a_phone_needs_the_verifier_of_the_app_that_started_it()
    {
        // No Google client configured in tests: the start endpoint reports that back to the app.
        using var phone = new TestDevice(_server, cookies: false);
        phone.Platform.Browser = url =>
        {
            var response = phone.Http.GetAsync(url).GetAwaiter().GetResult();
            Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
            var location = response.Headers.Location!.ToString();
            Assert.StartsWith(AuthEndpoints.AppCallback, location, StringComparison.Ordinal);
            return location.Split('?')[1].Split('&').Select(p => p.Split('=')).ToDictionary(p => p[0], p => Uri.UnescapeDataString(p[1]));
        };
        var providers = await phone.Account.GetProvidersAsync();
        Assert.False(providers.Google);
        var error = await Assert.ThrowsAsync<AccountException>(() => phone.Account.SignInWithGoogleAsync());
        Assert.Equal("GoogleUnavailable", error.Code);

        // A made-up code can't be exchanged.
        var exchange = await Assert.ThrowsAsync<AccountException>(() => phone.Api.ExchangeAsync("nope", "verifier"));
        Assert.Equal(AccountErrorKind.Unauthorized, exchange.Kind);
    }

    [Fact]
    public async Task Registration_can_be_limited_to_listed_emails()
    {
        using var server = new ServerFixture(allowedEmails: "me@example.test");
        using var phone = new TestDevice(server, cookies: false);
        await phone.Account.StartAsync();
        Assert.False((await phone.Account.GetProvidersAsync()).OpenRegistration);
        var refused = await Assert.ThrowsAsync<AccountException>(() => phone.Account.SignInAsync("someone@example.test", Password, register: true));
        Assert.Equal(AccountErrorKind.NotAllowed, refused.Kind);
        await phone.Account.SignInAsync("ME@example.test", Password, register: true);
        Assert.Equal(AccountPhase.Linked, phone.Account.Phase);
    }

    [Fact]
    public async Task Deleting_the_account_removes_it_from_the_server_and_keeps_the_device_data()
    {
        using var phone = new TestDevice(_server, cookies: false);
        await FillAsync(phone);
        await phone.Account.StartAsync();
        await phone.Account.SignInAsync(Email, Password, register: true);
        var before = await phone.SnapshotAsync();

        await phone.Account.DeleteAccountAsync();
        Assert.Equal(before, await phone.SnapshotAsync());
        using var scope = _server.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<OnCueDb>();
        Assert.Empty(await db.Documents.ToListAsync());
        Assert.Empty(await db.Users.ToListAsync());
    }

    [Fact]
    public async Task Identical_writes_from_two_devices_do_not_bounce_back_and_forth()
    {
        using var phone = new TestDevice(_server, cookies: false);
        await FillAsync(phone);
        await phone.Account.StartAsync();
        await phone.Account.SignInAsync(Email, Password, register: true);
        using var web = new TestDevice(_server, cookies: true);
        await web.Account.StartAsync();
        await web.Account.SignInAsync(Email, Password, register: false);
        await phone.Account.SyncNowAsync(wait: true);
        var cursor = phone.Account.State.Cursor;

        // The web refreshed the same feed and wrote the very same occurrence: no new version for the phone.
        var (id, json) = (await web.RawStore.GetEntriesAsync("events")).First();
        await web.Api.PushAsync(new PushRequest
        {
            Device = web.Account.State.DeviceId,
            Changes = [new PushChange { Collection = "events", Id = id, Json = json, At = web.Clock.GetUtcNow() }],
        });
        var response = await phone.Api.PullAsync(cursor, phone.Account.State.DeviceId, 500);
        Assert.Empty(response.Changes);
        Assert.Equal(cursor, response.Version);
    }

    [Fact]
    public async Task The_web_picks_up_a_session_it_finds_at_start_like_after_a_google_round_trip()
    {
        using var phone = new TestDevice(_server, cookies: false);
        await FillAsync(phone);
        await phone.Account.StartAsync();
        await phone.Account.SignInAsync(Email, Password, register: true);

        // The browser got its cookie elsewhere (the Google callback); the app then starts with empty storage.
        using var cookieJar = _server.CreateClient();
        using var login = new HttpRequestMessage(HttpMethod.Post, "api/auth/login?useCookies=true")
        {
            Content = JsonContent.Create(new CredentialsRequest { Email = Email, Password = Password }),
        };
        login.Headers.Add(AccountApi.ApiHeader, "1");
        Assert.True((await cookieJar.SendAsync(login)).IsSuccessStatusCode);

        using var web = new TestDevice(_server, cookies: true, http: cookieJar);
        await web.Account.StartAsync();
        for (var i = 0; i < 100 && web.Account.Phase != AccountPhase.Linked; i++)
        {
            await Task.Delay(50);
        }

        Assert.Equal(AccountPhase.Linked, web.Account.Phase);
        Assert.Equal(await phone.SnapshotAsync(), await web.SnapshotAsync());

        // Signed out: the start-up check answers quietly instead of with a 401.
        using var anonymous = new TestDevice(_server, cookies: true);
        await anonymous.Account.StartAsync();
        Assert.Null(await anonymous.Api.SessionAsync());
        Assert.Equal(AccountPhase.SignedOut, anonymous.Account.Phase);
    }

    [Fact]
    public async Task The_health_check_answers_without_signing_in()
    {
        using var client = _server.CreateClient();
        var response = await client.GetAsync("healthz");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("ok", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task A_cookie_sign_in_needs_the_api_header_so_other_sites_cannot_trigger_it()
    {
        using var client = _server.CreateClient();
        var response = await client.PostAsJsonAsync("api/auth/login?useCookies=true", new CredentialsRequest { Email = Email, Password = Password });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("MissingHeader", (await response.Content.ReadFromJsonAsync<ApiError>())?.Error);
    }

    // ---------------------------------------------------------------- Plan (tasks, projects, notes, routines)

    [Fact]
    public async Task Plan_projects_todos_notes_and_routine_ticks_reach_the_web_and_come_back()
    {
        using var phone = new TestDevice(_server, cookies: false);
        await FillAsync(phone);
        await phone.Planner.EnsureLoadedAsync();
        var project = await phone.Planner.SaveProjectAsync(new PlanProject { Name = "Databases", Emoji = "📚", Match = "INFDB01" });
        var task = await phone.Planner.SaveTaskAsync(new PlanTask { Title = "ERD", ProjectId = project.Id, Date = new DateOnly(2026, 11, 6) });
        await phone.Planner.SaveNoteAsync(new PlanNote { Title = "Lecture 1", Body = "- [ ] read ch. 1", ProjectId = project.Id });
        var routine = await phone.Planner.SaveRoutineAsync(new Routine { Name = "Before work", Items = [new RoutineItem { Text = "Badge" }] });
        await phone.Planner.SetCheckedAsync(routine.Id, new DateOnly(2026, 11, 5), routine.Items[0].Id, true);

        await phone.Account.StartAsync();
        await phone.Account.SignInAsync(Email, Password, register: true);

        using var web = new TestDevice(_server, cookies: true);
        await web.Account.StartAsync();
        await web.Account.SignInAsync(Email, Password, register: false);
        Assert.Equal(await phone.SnapshotAsync(), await web.SnapshotAsync());
        Assert.Equal("ERD", Assert.Single(web.Planner.InProject(project.Id)).Title); // reloaded in memory
        Assert.Equal([routine.Items[0].Id], web.Planner.CheckedOn(routine.Id, new DateOnly(2026, 11, 5)));

        // Ticked off on the web: done on the phone after its next sync.
        await web.Planner.SetDoneAsync(task.Id, true);
        await web.Account.SyncNowAsync(wait: true);
        await phone.Account.SyncNowAsync(wait: true);
        Assert.True(phone.Planner.GetTask(task.Id)!.IsDone);
    }

    [Fact]
    public async Task A_phone_linked_before_plan_existed_fetches_plan_data_once_after_updating()
    {
        using var web = new TestDevice(_server, cookies: true);
        await web.Account.StartAsync();
        await web.Account.SignInAsync(Email, Password, register: true);

        using var phone = new TestDevice(_server, cookies: false);
        await phone.Account.StartAsync();
        await phone.Account.SignInAsync(Email, Password, register: false);

        // Made on the web while the phone still ran the M15 version (which skipped these and moved its cursor on).
        await web.Planner.EnsureLoadedAsync();
        await web.Planner.SaveProjectAsync(new PlanProject { Name = "Thesis" });
        await web.Account.SyncNowAsync(wait: true);
        await phone.Account.SyncNowAsync(wait: true);
        phone.Account.Dispose();
        foreach (var collection in PlannerStore.Collections)
        {
            var ids = (await phone.RawStore.GetEntriesAsync(collection)).Select(e => e.Key).ToList();
            await phone.RawStore.WriteAsync(collection, [], ids);
        }

        var stateJson = Assert.Single(await phone.RawStore.GetAllAsync(SyncCollections.Account));
        // As M15 saved it: the document has no "collections" at all (not an empty list).
        var state = System.Text.Json.Nodes.JsonNode.Parse(stateJson)!.AsObject();
        Assert.True(state.Remove("collections"));
        await phone.RawStore.WriteAsync(SyncCollections.Account, [new(AccountState.DocumentId, state.ToJsonString())], []);

        // The updated app starts: it fetches the new collections from the start once.
        var planner = new PlannerStore(phone.Store, phone.Clock);
        using var updated = new AccountService(phone.Store, phone.Secrets, phone.Api, phone.Platform, phone.Calendar, phone.Alarms, phone.WakeUp, planner, phone.Clock);
        await updated.StartAsync();
        await updated.SyncNowAsync(wait: true);
        Assert.Null(updated.LastError);
        await planner.EnsureLoadedAsync();
        Assert.Equal("Thesis", Assert.Single(planner.Projects).Name);
        Assert.Equal(SyncCollections.Documents, updated.State.Collections);
    }
}
