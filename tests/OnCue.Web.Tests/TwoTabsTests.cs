using System.Net;
using OnCue.Core.Accounts;
using OnCue.Core.Planner;

namespace OnCue.Web.Tests;

/// <summary>
/// Two tabs of one browser share the storage and the session cookie, but each keeps its own account and data in
/// memory. One tab signs out and in with another account; the other was open all along and knows nothing.
/// </summary>
public sealed class TwoTabsTests : IDisposable
{
    private const string Anna = "anna@example.test";
    private const string Bob = "bob@example.test";
    private const string Password = "correct horse battery";
    private readonly ServerFixture _server = new();

    public void Dispose() => _server.Dispose();

    /// <summary>A tab signed in as Anna, with a task of hers.</summary>
    private async Task<(TestDevice Tab, PlanTask Task)> AnnasTabAsync(HttpClient? http = null)
    {
        var tab = new TestDevice(_server, cookies: true, name: "old tab", http: http);
        await tab.Planner.EnsureLoadedAsync();
        await tab.Account.StartAsync();
        await tab.Account.SignInAsync(Anna, Password, register: true);
        var task = await tab.Planner.SaveTaskAsync(new PlanTask { Title = "Anna's task" });
        await tab.Account.SyncNowAsync(wait: true);
        return (tab, task);
    }

    /// <summary>A second tab: "Sign out and clear this device", then Bob signs in there.</summary>
    private async Task<TestDevice> BobTakesOverAsync(TestDevice old, bool register = true)
    {
        var tab = await OpenTabAsync(old);
        await tab.Account.SignOutAsync(removeData: true);
        await tab.Account.SignInAsync(Bob, Password, register);
        Assert.Equal(AccountPhase.Linked, tab.Account.Phase);
        return tab;
    }

    private async Task<TestDevice> OpenTabAsync(TestDevice browser)
    {
        var tab = new TestDevice(_server, cookies: true, name: "new tab", tabOf: browser);
        await tab.Planner.EnsureLoadedAsync();
        await tab.Account.StartAsync();
        return tab;
    }

    private async Task<TestDevice> PhoneAsync(string email, bool register = false)
    {
        var phone = new TestDevice(_server, cookies: false);
        await phone.Planner.EnsureLoadedAsync();
        await phone.Account.StartAsync();
        await phone.Account.SignInAsync(email, Password, register);
        return phone;
    }

    private static async Task<IReadOnlyList<string>> TasksOnDiskAsync(TestDevice device) =>
        await device.RawStore.GetAllAsync(PlannerStore.TasksCollection);

    [Fact]
    public async Task An_old_tab_puts_nothing_of_its_account_into_the_next_one()
    {
        var (old, task) = await AnnasTabAsync();
        using var _ = old;
        using var tab = await BobTakesOverAsync(old);

        await old.Planner.SetDoneAsync(task.Id, true); // a click, or one of its background jobs
        await old.Account.SyncNowAsync(wait: true);
        await tab.Account.SyncNowAsync(wait: true);

        using var bobsPhone = await PhoneAsync(Bob);
        Assert.Empty(bobsPhone.Planner.Tasks);
        Assert.Empty(await TasksOnDiskAsync(tab)); // the browser was cleared, and stays clear
        Assert.Equal(1, old.Platform.Restarts); // the old tab loads again, once
        Assert.Equal(0, tab.Platform.Restarts);
        Assert.Equal(2, tab.Platform.Announcements); // signed out, and Bob in: open tabs hear it straight away
    }

    [Fact]
    public async Task An_old_tab_does_not_put_its_account_back()
    {
        using var bobsPhone = await PhoneAsync(Bob, register: true);
        var (old, _) = await AnnasTabAsync();
        using var _1 = old;
        for (var i = 0; i < 5; i++)
        {
            await old.Planner.SaveTaskAsync(new PlanTask { Title = $"More {i}" });
        }

        await old.Account.SyncNowAsync(wait: true);
        using var tab = await BobTakesOverAsync(old, register: false);
        await old.Account.SyncNowAsync(wait: true); // its two-minute sync, with Bob's cookie

        // Bob adds something elsewhere and opens OnCue here again.
        await bobsPhone.Planner.SaveTaskAsync(new PlanTask { Title = "From the phone" });
        await bobsPhone.Account.SyncNowAsync(wait: true);
        using var reopened = await OpenTabAsync(old);
        await reopened.Account.SyncNowAsync(wait: true);

        Assert.Equal(Bob, reopened.Account.State.Email);
        Assert.Equal("From the phone", Assert.Single(reopened.Planner.Tasks).Title);
    }

    [Fact]
    public async Task Deleting_the_account_in_an_old_tab_leaves_the_next_account_alone()
    {
        var (old, _) = await AnnasTabAsync();
        using var _1 = old;
        using var tab = await BobTakesOverAsync(old);
        await tab.Planner.SaveTaskAsync(new PlanTask { Title = "Bob's task" });
        await tab.Account.SyncNowAsync(wait: true);

        var error = await Assert.ThrowsAsync<AccountException>(old.Account.DeleteAccountAsync);
        Assert.Equal(AccountErrorKind.Unauthorized, error.Kind);

        using var bobsPhone = await PhoneAsync(Bob);
        Assert.Equal("Bob's task", Assert.Single(bobsPhone.Planner.Tasks).Title);
    }

    [Fact]
    public async Task Signing_out_in_an_old_tab_leaves_the_next_account_signed_in_and_its_data_here()
    {
        var (old, _) = await AnnasTabAsync();
        using var _1 = old;
        using var tab = await BobTakesOverAsync(old);
        await tab.Planner.SaveTaskAsync(new PlanTask { Title = "Bob's task" });

        await old.Account.SignOutAsync(removeData: true);

        Assert.Single(await TasksOnDiskAsync(tab));
        await tab.Account.SyncNowAsync(wait: true);
        Assert.Null(tab.Account.LastError);
        using var reopened = await OpenTabAsync(old);
        Assert.Equal(Bob, reopened.Account.State.Email);
    }

    [Fact]
    public async Task The_account_changes_while_an_old_tab_is_in_the_middle_of_a_sync()
    {
        using var annasPhone = await PhoneAsync(Anna, register: true);
        var cookies = new CookieContainer();
        var between = new Between();
        using var old = new TestDevice(_server, cookies: true, http: _server.CreateClient(cookies, between));
        await old.Planner.EnsureLoadedAsync();
        await old.Account.StartAsync();
        await old.Account.SignInAsync(Anna, Password, register: false);
        await annasPhone.Planner.SaveTaskAsync(new PlanTask { Title = "Anna's task" });
        await annasPhone.Account.SyncNowAsync(wait: true);

        // Anna's answer is on its way to the old tab when Bob takes over in the other one.
        TestDevice? tab = null;
        between.AfterPull = async () => tab = await BobTakesOverAsync(old);
        await old.Account.SyncNowAsync(wait: true);
        Assert.NotNull(tab);
        using var _ = tab;
        await tab.Account.SyncNowAsync(wait: true);

        Assert.Empty(await TasksOnDiskAsync(tab));
        using var bobsPhone = await PhoneAsync(Bob);
        Assert.Empty(bobsPhone.Planner.Tasks);
        using var reopened = await OpenTabAsync(tab);
        Assert.Equal(Bob, reopened.Account.State.Email);
    }

    [Fact]
    public async Task Signing_in_again_from_the_old_tab_brings_that_accounts_data_back_whole()
    {
        var (old, _) = await AnnasTabAsync();
        using var _1 = old;
        using var tab = await BobTakesOverAsync(old);

        await old.Account.SignInAsync(Anna, Password, register: false);
        Assert.Equal(AccountPhase.Linked, old.Account.Phase); // Bob had nothing here to choose between

        using var reopened = await OpenTabAsync(old);
        await reopened.Account.SyncNowAsync(wait: true);
        Assert.Equal(Anna, reopened.Account.State.Email);
        Assert.Equal("Anna's task", Assert.Single(reopened.Planner.Tasks).Title);
    }

    [Fact]
    public async Task Two_tabs_with_the_same_account_keep_working_side_by_side()
    {
        var (first, _) = await AnnasTabAsync();
        using var _1 = first;
        using var second = await OpenTabAsync(first);

        await first.Planner.SaveTaskAsync(new PlanTask { Title = "In the first" });
        await second.Planner.SaveTaskAsync(new PlanTask { Title = "In the second" });
        await first.Account.SyncNowAsync(wait: true);
        await second.Account.SyncNowAsync(wait: true);

        using var phone = await PhoneAsync(Anna);
        Assert.Equal(["Anna's task", "In the first", "In the second"], phone.Planner.Tasks.Select(t => t.Title).Order());
        Assert.Null(first.Account.LastError);
        Assert.Null(second.Account.LastError);
        Assert.Equal((0, 0), (first.Platform.Restarts, second.Platform.Restarts));
    }

    [Fact]
    public async Task A_change_of_the_previous_account_left_in_the_outbox_is_never_pushed()
    {
        var (old, task) = await AnnasTabAsync();
        using var _ = old;
        await old.Planner.SetDoneAsync(task.Id, true);
        var left = Assert.Single(await old.RawStore.GetEntriesAsync(SyncCollections.Outbox));
        using var tab = await BobTakesOverAsync(old);

        // The old tab's write landed just after the browser changed hands.
        await old.RawStore.WriteAsync(SyncCollections.Outbox, [left], []);
        await tab.Account.SyncNowAsync(wait: true);

        Assert.Empty(await old.RawStore.GetEntriesAsync(SyncCollections.Outbox));
        using var bobsPhone = await PhoneAsync(Bob);
        Assert.Empty(bobsPhone.Planner.Tasks);
    }

    [Fact]
    public async Task A_signed_out_tab_starts_over_when_another_tab_signs_in()
    {
        using var bobsPhone = await PhoneAsync(Bob, register: true);
        await bobsPhone.Planner.SaveTaskAsync(new PlanTask { Title = "From the phone" });
        await bobsPhone.Account.SyncNowAsync(wait: true);

        using var signedOut = new TestDevice(_server, cookies: true);
        await signedOut.Planner.EnsureLoadedAsync();
        await signedOut.Account.StartAsync();
        using var tab = await OpenTabAsync(signedOut);
        await tab.Account.SignInAsync(Bob, Password, register: false);

        // It still shows an empty Plan. A write from there would stay here only, or undo what came down.
        await signedOut.Planner.SaveTaskAsync(new PlanTask { Title = "Typed in the old tab" });
        Assert.Equal(1, signedOut.Platform.Restarts);
        Assert.Contains("From the phone", Assert.Single(await TasksOnDiskAsync(tab)), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Coming_back_from_Google_with_another_account_is_a_sign_in_and_mixes_nothing()
    {
        using var bobsPhone = await PhoneAsync(Bob, register: true);
        await bobsPhone.Planner.SaveTaskAsync(new PlanTask { Title = "Bob's task" });
        await bobsPhone.Account.SyncNowAsync(wait: true);
        var (old, task) = await AnnasTabAsync();
        using var _ = old;

        // The page left for Google and the server set the cookie of the account chosen there. OnCue then starts with Anna's link.
        await new AccountApi(old.Http) { Server = _server.BaseAddress }.LoginAsync(Bob, Password, useCookies: true);
        using var back = await OpenTabAsync(old);
        await back.Planner.SetDoneAsync(task.Id, true);
        await back.Account.SyncNowAsync(wait: true);

        Assert.Equal(Bob, back.Account.State.Email);
        Assert.Equal(AccountPhase.NeedsChoice, back.Account.Phase); // both have tasks: the person decides
        await bobsPhone.Account.SyncNowAsync(wait: true);
        Assert.Equal("Bob's task", Assert.Single(bobsPhone.Planner.Tasks).Title);
    }

    [Fact]
    public async Task The_server_refuses_a_cookie_of_another_account_than_the_tab_is_in()
    {
        var (tab, _) = await AnnasTabAsync();
        using var _1 = tab;
        using var bobsPhone = await PhoneAsync(Bob, register: true);
        var anna = tab.Account.State.UserId!;
        var bob = bobsPhone.Account.State.UserId!;

        Assert.Equal(HttpStatusCode.OK, await SummaryAsync(tab.Http, anna));
        Assert.Equal(HttpStatusCode.Unauthorized, await SummaryAsync(tab.Http, bob));
        Assert.Equal(HttpStatusCode.OK, await SummaryAsync(tab.Http, null)); // a tab from before this header existed

        static async Task<HttpStatusCode> SummaryAsync(HttpClient http, string? account)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, "api/sync/summary");
            request.Headers.Add(AccountApi.ApiHeader, "1");
            if (account is not null)
            {
                request.Headers.Add(AccountApi.AccountHeader, account);
            }

            using var response = await http.SendAsync(request);
            return response.StatusCode;
        }
    }

    /// <summary>Runs something once, after the server answered a pull and before the tab gets to see it.</summary>
    private sealed class Between : DelegatingHandler
    {
        public Func<Task>? AfterPull { get; set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var response = await base.SendAsync(request, cancellationToken);
            if (request.RequestUri!.AbsolutePath == "/api/sync/pull" && AfterPull is { } action)
            {
                AfterPull = null;
                await action();
            }

            return response;
        }
    }
}
