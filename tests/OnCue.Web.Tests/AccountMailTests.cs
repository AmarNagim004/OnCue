using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Channels;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OnCue.Core.Accounts;
using OnCue.Core.Alarms;
using OnCue.UI.Services;
using OnCue.Web.Accounts;
using OnCue.Web.Mail;

namespace OnCue.Web.Tests;

/// <summary>Holds the mails the server sends, in order. <see cref="Fail"/> can refuse one first.</summary>
public sealed class FakeMailSender : IMailSender
{
    private readonly Channel<MailMessage> _sent = Channel.CreateUnbounded<MailMessage>();

    public Func<MailMessage, Exception?>? Fail { get; set; }

    public ConcurrentQueue<MailMessage> Attempts { get; } = new();

    public Task SendAsync(MailMessage message, CancellationToken cancellationToken)
    {
        Attempts.Enqueue(message);
        if (Fail?.Invoke(message) is { } error)
        {
            throw error;
        }

        _sent.Writer.TryWrite(message);
        return Task.CompletedTask;
    }

    public async Task<MailMessage> NextAsync()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        return await _sent.Reader.ReadAsync(timeout.Token);
    }
}

/// <summary>Password reset and email confirmation (DECISIONS §41): the real server and devices, with a fake mail sender.</summary>
public sealed class AccountMailTests : IDisposable
{
    private const string Email = "user@example.test";
    private const string Other = "other@example.test";
    private const string Password = "correct horse battery";
    private const string NewPassword = "staple battery horse";
    private const string PublicUrl = "https://oncue.test";
    private readonly FakeMailSender _mail = new();
    private readonly LogCapture _logs = new();
    private readonly ServerFixture _server;

    public AccountMailTests() => _server = MailServer();

    public void Dispose() => _server.Dispose();

    private ServerFixture MailServer(Dictionary<string, string>? settings = null, Action<IServiceCollection>? services = null) => new(
        services: s =>
        {
            s.AddSingleton<IMailSender>(_mail);
            s.AddSingleton<ILoggerProvider>(_logs);
            services?.Invoke(s);
        },
        settings: new Dictionary<string, string>(settings ?? []) { ["OnCue:PublicUrl"] = PublicUrl });

    /// <summary>A device with a new account; the confirmation mail that comes with it is returned too.</summary>
    private async Task<(TestDevice Device, MailMessage Confirmation)> SignUpAsync(string email = Email, bool cookies = false, ServerFixture? server = null)
    {
        var device = new TestDevice(server ?? _server, cookies);
        await device.Account.StartAsync();
        await device.Account.SignInAsync(email, Password, register: true, "en");
        Assert.Equal(AccountPhase.Linked, device.Account.Phase);
        return (device, await _mail.NextAsync());
    }

    private async Task<MailLink> AskForLinkAsync(TestDevice device, string email = Email)
    {
        await device.Account.ForgotPasswordAsync(email, "en");
        var mail = await _mail.NextAsync();
        Assert.Equal(email, mail.To);
        return LinkIn(mail, "/account/reset");
    }

    /// <summary>What a person's browser opens: the link from the mail, read the way the page reads it.</summary>
    private static MailLink LinkIn(MailMessage mail, string page)
    {
        var url = mail.Text.Split('\n').Single(l => l.StartsWith("http", StringComparison.Ordinal));
        Assert.StartsWith($"{PublicUrl}{page}#", url, StringComparison.Ordinal);
        Assert.Contains(WebUtility.HtmlEncode(url), mail.Html, StringComparison.Ordinal);
        Assert.Matches("^[A-Za-z0-9:/.#=&_-]+$", url); // nothing a mail program could mangle
        return MailLink.Parse(url)!;
    }

    private static async Task<AccountException> RefusedAsync(Func<Task> action) => await Assert.ThrowsAsync<AccountException>(action);

    private static async Task AssertLinkExpiredAsync(TestDevice device, MailLink link, string password = NewPassword) =>
        Assert.Equal(AccountErrorKind.LinkExpired, (await RefusedAsync(() => device.Account.ResetPasswordAsync(link.UserId, link.Token, password))).Kind);

    private static async Task<bool> CanSignInAsync(ServerFixture server, string password, string email = Email)
    {
        using var http = server.CreateClient();
        try
        {
            return await new AccountApi(http) { Server = server.BaseAddress }.LoginAsync(email, password, useCookies: false) is not null;
        }
        catch (AccountException e) when (e.Kind == AccountErrorKind.InvalidCredentials)
        {
            return false;
        }
    }

    // ---------------------------------------------------------------- Forgot password

    [Fact]
    public async Task A_forgotten_password_is_replaced_and_every_other_session_ends_at_once()
    {
        var (phone, _) = await SignUpAsync();
        using var _1 = phone;
        using var web = new TestDevice(_server, cookies: true);
        await web.Account.StartAsync();
        await web.Account.SignInAsync(Email, Password, register: false);

        // Somewhere else, not signed in: ask, open the link, choose.
        using var browser = new TestDevice(_server, cookies: true);
        await browser.Account.StartAsync();
        Assert.True((await browser.Account.GetProvidersAsync()).Mail);
        var link = await AskForLinkAsync(browser);
        Assert.True(await CanSignInAsync(_server, Password)); // asking changes nothing
        await browser.Account.ResetPasswordAsync(link.UserId, link.Token, NewPassword);

        Assert.False(await CanSignInAsync(_server, Password));
        Assert.True(await CanSignInAsync(_server, NewPassword));
        Assert.Equal(AccountPhase.SignedOut, browser.Account.Phase); // the link itself signs nobody in

        // The phone's token and the web's cookie are both still "valid" by date, and refused all the same.
        await phone.Account.SyncNowAsync(wait: true);
        Assert.Equal(AccountErrorKind.Unauthorized, phone.Account.LastError);
        await web.Account.SyncNowAsync(wait: true);
        Assert.Equal(AccountErrorKind.Unauthorized, web.Account.LastError);
        Assert.Null(await web.Api.SessionAsync());

        // Nothing on the phone is lost: a change made meanwhile goes up after signing in again.
        await phone.Alarms.SaveAsync(new Alarm { Id = Guid.NewGuid(), Time = new TimeOnly(7, 0), Label = "Meanwhile" });
        await phone.Account.SignInAsync(Email, NewPassword, register: false);
        Assert.Equal(AccountPhase.Linked, phone.Account.Phase);
        Assert.Null(phone.Account.LastError);
        await web.Account.SignInAsync(Email, NewPassword, register: false);
        Assert.Contains(web.Alarms.Alarms, a => a.Label == "Meanwhile");
    }

    [Fact]
    public async Task A_reset_link_works_once_and_takes_earlier_links_with_it()
    {
        var (phone, _) = await SignUpAsync();
        using var _1 = phone;
        var earlier = await AskForLinkAsync(phone);
        var link = await AskForLinkAsync(phone);
        await phone.Account.ResetPasswordAsync(link.UserId, link.Token, NewPassword);
        Assert.Equal(AccountErrorKind.Unauthorized, phone.Account.LastError); // the device that did it knows at once

        await AssertLinkExpiredAsync(phone, link, "yet another password");
        await AssertLinkExpiredAsync(phone, earlier, "yet another password");
        Assert.True(await CanSignInAsync(_server, NewPassword));
        Assert.False(await CanSignInAsync(_server, "yet another password"));
    }

    [Fact]
    public async Task A_reset_link_expires()
    {
        var options = _server.Services.GetRequiredService<IOptions<PasswordResetTokenOptions>>().Value;
        Assert.Equal(TimeSpan.FromHours(1), options.TokenLifespan);
        var (phone, _) = await SignUpAsync();
        using var _1 = phone;
        var link = await AskForLinkAsync(phone);

        options.TokenLifespan = TimeSpan.Zero; // the hour is over (Identity reads the system clock)
        await AssertLinkExpiredAsync(phone, link);
        Assert.True(await CanSignInAsync(_server, Password));

        options.TokenLifespan = AccountMails.ResetLifetime; // the same link within its hour: it was the time, not the link
        await phone.Account.ResetPasswordAsync(link.UserId, link.Token, NewPassword);
        Assert.True(await CanSignInAsync(_server, NewPassword));
    }

    [Fact]
    public async Task An_unknown_address_gets_the_same_answer_and_no_mail()
    {
        var (phone, _) = await SignUpAsync();
        using var _1 = phone;

        async Task<(HttpStatusCode, string, string)> AskAsync(string email)
        {
            using var client = _server.CreateClient();
            using var request = new HttpRequestMessage(HttpMethod.Post, "api/auth/password/forgot")
            {
                Content = JsonContent.Create(new ForgotPasswordRequest { Email = email }, AccountJson.Default.ForgotPasswordRequest),
            };
            request.Headers.Add(AccountApi.ApiHeader, "1");
            using var response = await client.SendAsync(request);
            return (response.StatusCode, await response.Content.ReadAsStringAsync(),
                string.Join(",", response.Headers.Concat(response.Content.Headers).Select(h => h.Key).Order()));
        }

        var unknown = await AskAsync("nobody@example.test");
        var known = await AskAsync(Email);
        Assert.Equal(HttpStatusCode.NoContent, unknown.Item1);
        Assert.Equal(known, unknown);

        // Mails go out in order: when the known address has its mail, the unknown one was dealt with.
        Assert.Equal(Email, (await _mail.NextAsync()).To);
        Assert.DoesNotContain(_mail.Attempts, m => m.To == "nobody@example.test");
    }

    [Fact]
    public async Task A_password_that_is_too_short_does_not_use_up_the_link()
    {
        var (phone, _) = await SignUpAsync();
        using var _1 = phone;
        var link = await AskForLinkAsync(phone);
        var weak = await RefusedAsync(() => phone.Account.ResetPasswordAsync(link.UserId, link.Token, "short"));
        Assert.Equal(AccountErrorKind.WeakPassword, weak.Kind);
        await phone.Account.ResetPasswordAsync(link.UserId, link.Token, NewPassword);
        Assert.True(await CanSignInAsync(_server, NewPassword));
    }

    [Fact]
    public async Task A_reset_ends_the_lockout_after_wrong_passwords()
    {
        var (phone, _) = await SignUpAsync();
        using var _1 = phone;
        for (var i = 0; i < 5; i++)
        {
            await RefusedAsync(() => phone.Api.LoginAsync(Email, "wrong password", useCookies: false));
        }

        Assert.Equal("LockedOut", (await RefusedAsync(() => phone.Api.LoginAsync(Email, Password, useCookies: false))).Code);
        var link = await AskForLinkAsync(phone);
        await phone.Account.ResetPasswordAsync(link.UserId, link.Token, NewPassword);
        Assert.True(await CanSignInAsync(_server, NewPassword));
    }

    [Fact]
    public async Task Only_the_right_link_for_the_right_account_resets_a_password()
    {
        var (phone, confirmation) = await SignUpAsync();
        using var _1 = phone;
        var (second, _) = await SignUpAsync(Other);
        using var _2 = second;
        var link = await AskForLinkAsync(phone);

        await AssertLinkExpiredAsync(phone, link with { UserId = second.Account.State.UserId! }); // someone else's account
        await AssertLinkExpiredAsync(phone, link with { UserId = "nobody" });
        await AssertLinkExpiredAsync(phone, link with { Token = link.Token[..^4] });
        await AssertLinkExpiredAsync(phone, link with { Token = "not/base64url!" });
        await AssertLinkExpiredAsync(phone, LinkIn(confirmation, "/account/confirm")); // a confirmation link is not a reset link
        Assert.True(await CanSignInAsync(_server, Password));
        Assert.True(await CanSignInAsync(_server, Password, Other));
    }

    [Fact]
    public async Task The_link_never_leads_to_the_host_named_in_the_request()
    {
        var (phone, _) = await SignUpAsync();
        using var _1 = phone;
        using var request = new HttpRequestMessage(HttpMethod.Post, "api/auth/password/forgot")
        {
            Content = JsonContent.Create(new ForgotPasswordRequest { Email = Email }, AccountJson.Default.ForgotPasswordRequest),
        };
        request.Headers.Add(AccountApi.ApiHeader, "1");
        request.Headers.Add("X-Forwarded-Host", "evil.example");
        request.Headers.Host = "evil.example";
        Assert.True((await phone.Http.SendAsync(request)).IsSuccessStatusCode);
        var mail = await _mail.NextAsync();
        LinkIn(mail, "/account/reset"); // starts with the server's own address
        Assert.DoesNotContain("evil.example", mail.Html + mail.Text);
    }

    [Fact]
    public async Task One_account_gets_a_few_reset_mails_an_hour_and_no_more()
    {
        var (phone, _) = await SignUpAsync();
        using var _1 = phone;
        var (second, _) = await SignUpAsync(Other);
        using var _2 = second;
        for (var i = 0; i < AccountMails.PerAccountPerHour + 4; i++)
        {
            await phone.Account.ForgotPasswordAsync(Email, "en"); // never says that it stopped
        }

        await phone.Account.ForgotPasswordAsync(Other, "en");
        for (var i = 0; i < AccountMails.PerAccountPerHour; i++)
        {
            Assert.Equal(Email, (await _mail.NextAsync()).To);
        }

        Assert.Equal(Other, (await _mail.NextAsync()).To);
    }

    [Theory]
    [InlineData("api/auth/password/forgot", """{"email":"user@example.test"}""")]
    [InlineData("api/auth/password/reset", """{"userId":"x","token":"x","password":"long enough"}""")]
    [InlineData("api/auth/email/confirm", """{"userId":"x","token":"x"}""")]
    public async Task The_mail_endpoints_share_the_sign_in_rate_limit(string path, string body)
    {
        using var server = MailServer(new() { ["OnCue:AuthRequestsPerMinute"] = "3" });
        using var client = server.CreateClient();
        client.DefaultRequestHeaders.Add(AccountApi.ApiHeader, "1");
        async Task<HttpStatusCode> PostAsync() =>
            (await client.PostAsync(path, new StringContent(body, System.Text.Encoding.UTF8, "application/json"))).StatusCode;
        for (var i = 0; i < 3; i++)
        {
            Assert.NotEqual(HttpStatusCode.TooManyRequests, await PostAsync());
        }

        Assert.Equal(HttpStatusCode.TooManyRequests, await PostAsync());
    }

    [Theory]
    [InlineData(false, 0)] // never confirmed: someone else may have made the account and connected their own Google
    [InlineData(true, 1)]
    public async Task A_reset_keeps_connected_sign_ins_only_when_the_address_was_confirmed(bool confirmed, int left)
    {
        var (phone, confirmation) = await SignUpAsync();
        using var _1 = phone;
        if (confirmed)
        {
            var confirm = LinkIn(confirmation, "/account/confirm");
            await phone.Account.ConfirmEmailAsync(confirm.UserId, confirm.Token);
        }

        await WithUserAsync((users, user) => users.AddLoginAsync(user, new UserLoginInfo(AuthEndpoints.GoogleScheme, "google-id", "Google")));
        var link = await AskForLinkAsync(phone);
        await phone.Account.ResetPasswordAsync(link.UserId, link.Token, NewPassword);

        await WithUserAsync(async (users, user) =>
        {
            Assert.Equal(left, (await users.GetLoginsAsync(user)).Count);
            Assert.True(user.EmailConfirmed); // the link came from that inbox
            return true;
        });
    }

    [Fact]
    public async Task An_account_made_with_Google_can_get_a_password_and_keeps_Google()
    {
        using (var scope = _server.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<OnCueUser>>();
            var user = new OnCueUser { UserName = Email, Email = Email, EmailConfirmed = true };
            Assert.True((await users.CreateAsync(user)).Succeeded);
            Assert.True((await users.AddLoginAsync(user, new UserLoginInfo(AuthEndpoints.GoogleScheme, "google-id", "Google"))).Succeeded);
        }

        using var phone = new TestDevice(_server, cookies: false);
        var link = await AskForLinkAsync(phone);
        await phone.Account.ResetPasswordAsync(link.UserId, link.Token, NewPassword);
        await phone.Account.SignInAsync(Email, NewPassword, register: false);
        var me = await phone.Account.GetAccountInfoAsync();
        Assert.True(me.HasPassword && me.HasGoogle);
    }

    private async Task WithUserAsync<T>(Func<UserManager<OnCueUser>, OnCueUser, Task<T>> action)
    {
        using var scope = _server.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<OnCueUser>>();
        await action(users, (await users.FindByEmailAsync(Email))!);
    }

    // ---------------------------------------------------------------- Confirming the address

    [Fact]
    public async Task A_new_account_is_asked_to_confirm_but_works_without()
    {
        var (phone, mail) = await SignUpAsync();
        using var _1 = phone;
        Assert.Equal(Email, mail.To);
        Assert.False((await phone.Account.GetAccountInfoAsync()).EmailConfirmed);
        Assert.True(await CanSignInAsync(_server, Password));

        // Confirmed in a browser that isn't signed in; opening the link again does no harm.
        using var browser = new TestDevice(_server, cookies: true);
        var link = LinkIn(mail, "/account/confirm");
        await browser.Account.ConfirmEmailAsync(link.UserId, link.Token);
        await browser.Account.ConfirmEmailAsync(link.UserId, link.Token);
        Assert.True((await phone.Account.GetAccountInfoAsync()).EmailConfirmed);
        Assert.Null(phone.Account.LastError); // confirming signs nobody out

        // Nothing left to confirm: asking again sends nothing.
        await phone.Account.SendConfirmationAsync("en");
        await phone.Account.ForgotPasswordAsync(Email, "en");
        LinkIn(await _mail.NextAsync(), "/account/reset");
    }

    [Fact]
    public async Task The_confirmation_can_be_sent_again_a_few_times_and_made_up_links_confirm_nothing()
    {
        var (phone, _) = await SignUpAsync();
        using var _1 = phone;
        await phone.Account.SendConfirmationAsync("nl");
        var dutch = await _mail.NextAsync();
        Assert.Equal("Bevestig je e-mailadres voor OnCue", dutch.Subject);
        Assert.Contains("lang=\"nl\"", dutch.Html);
        await phone.Account.SendConfirmationAsync("en");
        Assert.Equal("Confirm your email for OnCue", (await _mail.NextAsync()).Subject);
        Assert.Equal("MailLimit", (await RefusedAsync(() => phone.Account.SendConfirmationAsync("en"))).Code); // 3 with the first one

        var reset = await AskForLinkAsync(phone);
        var refused = await RefusedAsync(() => phone.Account.ConfirmEmailAsync(reset.UserId, reset.Token));
        Assert.Equal(AccountErrorKind.LinkExpired, refused.Kind);
        Assert.False((await phone.Account.GetAccountInfoAsync()).EmailConfirmed);
    }

    [Fact]
    public async Task Sign_ups_cannot_use_up_the_mails_people_need_to_reset_a_password()
    {
        using var server = MailServer(new() { ["OnCue:Mail:ConfirmationsPerDay"] = "1" });
        using var first = (await SignUpAsync(server: server)).Device;
        using var second = new TestDevice(server, cookies: false);
        await second.Account.StartAsync();
        await second.Account.SignInAsync(Other, Password, register: true); // no confirmation mail, and no error
        Assert.Equal(AccountPhase.Linked, second.Account.Phase);
        await AskForLinkAsync(second, Other);
    }

    // ---------------------------------------------------------------- Mail off, logs

    [Theory]
    [InlineData(null, null, null, false)]
    [InlineData("re_test", null, "https://oncue.test", false)]
    [InlineData("re_test", "OnCue <noreply@oncue.test>", "", false)]
    [InlineData("re_test", "OnCue <noreply@oncue.test>", "http://oncue.test", false)] // reset links go over https only
    [InlineData("re_test", "OnCue <noreply@oncue.test>", "https://oncue.test", true)]
    public async Task Mail_is_offered_only_when_it_is_completely_set_up(string? key, string? from, string? publicUrl, bool available)
    {
        var settings = new Dictionary<string, string>();
        void Set(string name, string? value)
        {
            if (value is not null)
            {
                settings[name] = value;
            }
        }

        Set("OnCue:Mail:ResendApiKey", key);
        Set("OnCue:Mail:From", from);
        Set("OnCue:PublicUrl", publicUrl);
        using var server = new ServerFixture(settings: settings);
        using var phone = new TestDevice(server, cookies: false);
        await phone.Account.StartAsync();
        Assert.Equal(available, (await phone.Account.GetProvidersAsync()).Mail);
        if (!available)
        {
            Assert.Equal("MailUnavailable", (await RefusedAsync(() => phone.Account.ForgotPasswordAsync(Email, "en"))).Code);
            await phone.Account.SignInAsync(Email, Password, register: true); // accounts work as before
            Assert.Equal("MailUnavailable", (await RefusedAsync(() => phone.Account.SendConfirmationAsync("en"))).Code);
        }
    }

    [Fact]
    public async Task The_development_folder_is_ignored_in_production()
    {
        using var server = new ServerFixture(settings: new()
        {
            ["environment"] = "Production",
            ["OnCue:Mail:Folder"] = "App_Data/mail",
            ["OnCue:PublicUrl"] = PublicUrl,
        });
        using var phone = new TestDevice(server, cookies: false);
        await phone.Account.StartAsync();
        Assert.False((await phone.Account.GetProvidersAsync()).Mail);
    }

    [Fact]
    public async Task Addresses_tokens_and_links_stay_out_of_the_logs()
    {
        var (phone, confirmation) = await SignUpAsync();
        using var _1 = phone;
        _mail.Fail = m => new InvalidOperationException($"could not deliver to {m.To}: {m.Text}");
        await phone.Account.ForgotPasswordAsync(Email, "en");
        for (var i = 0; i < 200 && _mail.Attempts.Count < 2; i++)
        {
            await Task.Delay(50);
        }

        _mail.Fail = null;
        var link = await AskForLinkAsync(phone); // one failed mail doesn't stop the next
        await phone.Account.ResetPasswordAsync(link.UserId, link.Token, NewPassword);
        await AssertLinkExpiredAsync(phone, link);
        await phone.Account.ForgotPasswordAsync("nobody@example.test", "en");
        await AskForLinkAsync(phone);

        var log = string.Join('\n', _logs.Lines);
        Assert.Contains("Account mail sent: ResetPassword", log);
        Assert.Contains("Account mail failed: ResetPassword: InvalidOperationException", log);
        foreach (var secret in new[] { "example.test", link.UserId, link.Token, LinkIn(confirmation, "/account/confirm").Token, "/account/reset", NewPassword })
        {
            Assert.DoesNotContain(secret, log, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public async Task A_mail_the_provider_could_not_take_is_tried_again_as_the_same_mail()
    {
        var failures = 2;
        _mail.Fail = _ => failures-- > 0 ? new MailException("busy", transient: true) : null;
        using var server = MailServer(services: s => s.AddSingleton<TimeProvider>(new ImpatientTime()));
        var (phone, mail) = await SignUpAsync(server: server);
        phone.Dispose();
        Assert.Equal(3, _mail.Attempts.Count);
        Assert.All(_mail.Attempts, m => Assert.Equal(mail.Id, m.Id));
    }

    /// <summary>The real time, but waiting takes none.</summary>
    private sealed class ImpatientTime : TimeProvider
    {
        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period) =>
            base.CreateTimer(callback, state, dueTime > TimeSpan.Zero && period == Timeout.InfiniteTimeSpan ? TimeSpan.Zero : dueTime, period);
    }

    private sealed class LogCapture : ILoggerProvider, ILogger
    {
        public ConcurrentQueue<string> Lines { get; } = new();

        public ILogger CreateLogger(string categoryName) => this;

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Lines.Enqueue($"{logLevel} {formatter(state, exception)} {exception}");

        public void Dispose()
        {
        }
    }
}

/// <summary>What goes to Resend, and how its answers are read.</summary>
public sealed class ResendMailSenderTests
{
    private static readonly MailMessage Mail = new("user@example.test", "Subject", "<p>Hi</p>", "Hi");

    private sealed class Answer(HttpStatusCode status, string body) : HttpMessageHandler
    {
        public HttpRequestMessage? Request { get; private set; }

        public string? Sent { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Request = request;
            Sent = await request.Content!.ReadAsStringAsync(cancellationToken);
            return new HttpResponseMessage(status) { Content = new StringContent(body) };
        }
    }

    private static ResendMailSender Sender(HttpMessageHandler handler) =>
        new(Options.Create(new MailOptions { ResendApiKey = "re_test", From = "OnCue <noreply@oncue.test>" }), handler);

    [Fact]
    public async Task Sends_what_the_api_asks_for()
    {
        var answer = new Answer(HttpStatusCode.OK, """{"id":"1"}""");
        using var sender = Sender(answer);
        await sender.SendAsync(Mail, CancellationToken.None);

        Assert.Equal("https://api.resend.com/emails", answer.Request!.RequestUri!.AbsoluteUri);
        Assert.Equal("Bearer re_test", answer.Request.Headers.Authorization!.ToString());
        Assert.NotEmpty(answer.Request.Headers.UserAgent); // refused with a 403 without one
        Assert.Equal(Mail.Id.ToString("N"), answer.Request.Headers.GetValues("Idempotency-Key").Single());
        using var json = JsonDocument.Parse(answer.Sent!);
        Assert.Equal("OnCue <noreply@oncue.test>", json.RootElement.GetProperty("from").GetString());
        Assert.Equal("user@example.test", json.RootElement.GetProperty("to")[0].GetString());
        Assert.Equal("Subject", json.RootElement.GetProperty("subject").GetString());
        Assert.Equal("<p>Hi</p>", json.RootElement.GetProperty("html").GetString());
        Assert.Equal("Hi", json.RootElement.GetProperty("text").GetString());
    }

    [Theory]
    [InlineData(HttpStatusCode.UnprocessableEntity, """{"name":"validation_error","message":"Invalid `to`: user@example.test"}""", "422 validation_error", false)]
    [InlineData(HttpStatusCode.TooManyRequests, """{"name":"rate_limit_exceeded","message":"slow down"}""", "429 rate_limit_exceeded", true)]
    [InlineData(HttpStatusCode.TooManyRequests, """{"name":"daily_quota_exceeded","message":"tomorrow"}""", "429 daily_quota_exceeded", false)]
    [InlineData(HttpStatusCode.BadGateway, "<html>user@example.test</html>", "502 (no code)", true)]
    [InlineData(HttpStatusCode.Forbidden, """{"name":"user@example.test"}""", "403 (no code)", false)]
    public async Task A_refusal_gives_a_reason_without_the_address(HttpStatusCode status, string body, string reason, bool transient)
    {
        using var sender = Sender(new Answer(status, body));
        var error = await Assert.ThrowsAsync<MailException>(() => sender.SendAsync(Mail, CancellationToken.None));
        Assert.Equal($"Resend answered {reason}", error.Reason);
        Assert.Equal(transient, error.Transient);
    }
}

public sealed class MailTemplateTests
{
    [Fact]
    public void Its_colours_are_those_of_brand_css()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(dir!.FullName, "OnCue.slnx")))
        {
            dir = dir.Parent;
        }

        var css = File.ReadAllText(Path.Combine(dir.FullName, "src/OnCue.UI/wwwroot/brand/brand.css"));
        string Css(string name) => Regex.Match(css, $@"--oc-{name}:\s*(#[0-9A-F]{{6}});").Groups[1].Value;
        Assert.Equal(Css("cue"), MailTemplate.Cue);
        Assert.Equal(Css("midnight"), MailTemplate.Midnight);
        Assert.Equal(Css("paper"), MailTemplate.Paper);
        Assert.Equal(Css("surface"), MailTemplate.Surface);
        Assert.Equal(Css("n-600"), MailTemplate.Muted);
    }

    [Theory]
    [InlineData("https://oncue.test/account/reset#u=abc&t=x_y-z", "abc", "x_y-z")]
    [InlineData("https://oncue.test/account/reset#t=x&u=abc", "abc", "x")]
    [InlineData("https://oncue.test/account/reset#u=abc", null, null)]
    [InlineData("https://oncue.test/account/reset#u=&t=", null, null)]
    [InlineData("https://oncue.test/account/reset?u=abc&t=x", null, null)]
    public void The_page_reads_only_a_complete_link(string url, string? user, string? token) =>
        Assert.Equal(user is null ? null : new MailLink(user, token!), MailLink.Parse(url));
}
