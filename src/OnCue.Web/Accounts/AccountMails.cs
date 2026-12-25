using System.Globalization;
using System.Threading.Channels;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Options;
using OnCue.Core.Localization;
using OnCue.UI.Resources;
using OnCue.Web.Mail;

namespace OnCue.Web.Accounts;

public enum AccountMailKind
{
    ResetPassword,
    ConfirmEmail,
}

/// <summary>
/// The mails about an account (DECISIONS §41). Requests only join a queue; looking the account up, making the link and
/// sending happen in <see cref="AccountMailWorker"/>. So the answer to "Forgot password" can't tell anyone, in its text
/// or in its timing, whether an address has an account.
/// </summary>
public sealed class AccountMails : IDisposable
{
    public static readonly TimeSpan ResetLifetime = TimeSpan.FromHours(1);
    public static readonly TimeSpan ConfirmLifetime = TimeSpan.FromDays(3);

    /// <summary>Mails of one kind to one account per hour: nobody's inbox can be flooded from here.</summary>
    public const int PerAccountPerHour = 3;

    internal sealed record Request(AccountMailKind Kind, string Account, string Language);

    private readonly Channel<Request> _queue = Channel.CreateBounded<Request>(new BoundedChannelOptions(500) { SingleReader = true });
    private readonly PartitionedRateLimiter<string> _perAccount = PartitionedRateLimiter.Create<string, string>(key =>
        RateLimitPartition.GetFixedWindowLimiter(key,
            _ => new FixedWindowRateLimiterOptions { PermitLimit = PerAccountPerHour, Window = TimeSpan.FromHours(1), QueueLimit = 0 }));
    private readonly FixedWindowRateLimiter _confirmations;

    public AccountMails(IOptions<AccountOptions> account, IOptions<MailOptions> mail, IMailSender? sender = null)
    {
        PublicUrl = Uri.TryCreate(account.Value.PublicUrl?.Trim(), UriKind.Absolute, out var url) &&
            (url.Scheme == Uri.UriSchemeHttps || (url.Scheme == Uri.UriSchemeHttp && url.IsLoopback))
                ? url
                : null;
        Available = sender is not null && PublicUrl is not null;
        _confirmations = new FixedWindowRateLimiter(new FixedWindowRateLimiterOptions
        {
            PermitLimit = Math.Max(1, mail.Value.ConfirmationsPerDay), Window = TimeSpan.FromDays(1), QueueLimit = 0,
        });
    }

    /// <summary>
    /// The address in the links, from the settings. Never from the request: whoever asks for a reset picks the
    /// request's Host header, and the link would lead the account's owner to them.
    /// </summary>
    public Uri? PublicUrl { get; }

    /// <summary>A mail provider and the public address are set up. Otherwise the apps hide what needs mail.</summary>
    public bool Available { get; }

    internal ChannelReader<Request> Requests => _queue.Reader;

    /// <summary>"Forgot password" for whatever address was typed. Says nothing about whether it has an account.</summary>
    public void RequestReset(string email, string? language)
    {
        if (Available)
        {
            _queue.Writer.TryWrite(new Request(AccountMailKind.ResetPassword, email, LanguageOf(language)));
        }
    }

    /// <summary>Returns false when this account, or the whole server today, has had its share of confirmation mails.</summary>
    public bool RequestConfirmation(string userId, string? language) =>
        Available && MaySend(AccountMailKind.ConfirmEmail, userId) &&
        _queue.Writer.TryWrite(new Request(AccountMailKind.ConfirmEmail, userId, LanguageOf(language)));

    internal bool MaySend(AccountMailKind kind, string userId) =>
        _perAccount.AttemptAcquire($"{kind}:{userId}").IsAcquired &&
        (kind != AccountMailKind.ConfirmEmail || _confirmations.AttemptAcquire().IsAcquired);

    /// <summary>
    /// The account and token travel behind the #: browsers never send that part to a server, so it can't end up in an
    /// access log or a Referer header.
    /// </summary>
    internal MailMessage Compose(AccountMailKind kind, OnCueUser user, string token, string language)
    {
        var culture = CultureInfo.GetCultureInfo(language);
        string T(string key) => Strings.Get(key, culture);
        var (page, prefix, lifetime) = kind == AccountMailKind.ResetPassword
            ? ("account/reset", "Mail_Reset", (int)ResetLifetime.TotalMinutes)
            : ("account/confirm", "Mail_Confirm", (int)ConfirmLifetime.TotalDays);
        var link = new Uri(PublicUrl!, $"/{page}#u={Uri.EscapeDataString(user.Id)}&t={EncodeToken(token)}");
        return MailTemplate.Compose(user.Email!, language, T(prefix + "Subject"), T(prefix + "Title"), T(prefix + "Body"), T(prefix + "Button"),
            link, T("Mail_LinkHint"), [string.Format(culture, T(prefix + "Expiry"), lifetime), T(prefix + "Ignore")]);
    }

    /// <summary>Identity's tokens are base64 with + and /, which some mail programs change in a link.</summary>
    internal static string EncodeToken(string token) => WebEncoders.Base64UrlEncode(Convert.FromBase64String(token));

    internal static string? DecodeToken(string encoded)
    {
        try
        {
            return Convert.ToBase64String(WebEncoders.Base64UrlDecode(encoded));
        }
        catch (FormatException)
        {
            return null;
        }
    }

    private static string LanguageOf(string? language) => LanguageChoice.Code(LanguageChoice.Parse(language)) ?? "en";

    public void Dispose()
    {
        _perAccount.Dispose();
        _confirmations.Dispose();
    }
}

/// <summary>Sends the queued account mails one by one. Logs the kind and the outcome only: no addresses, accounts, tokens or links.</summary>
public sealed class AccountMailWorker(AccountMails mails, IServiceScopeFactory scopes, IServiceProvider services, IOptions<MailOptions> options,
    TimeProvider clock, ILogger<AccountMailWorker> logger) : BackgroundService
{
    private static readonly TimeSpan[] RetryAfter = [TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(10)];

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!mails.Available)
        {
            if (!string.IsNullOrWhiteSpace(options.Value.ResendApiKey))
            {
                logger.LogWarning("Mail is off: OnCue:Mail:ResendApiKey is set, but OnCue:Mail:From or OnCue:PublicUrl (https) is missing");
            }

            return;
        }

        var sender = services.GetRequiredService<IMailSender>();
        await foreach (var request in mails.Requests.ReadAllAsync(stoppingToken))
        {
            try
            {
                if (await PrepareAsync(request) is { } message)
                {
                    await SendAsync(sender, message, stoppingToken);
                    logger.LogInformation("Account mail sent: {Kind}", request.Kind);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (MailException e)
            {
                logger.LogError("Account mail failed: {Kind}: {Reason}", request.Kind, e.Reason);
            }
            catch (Exception e)
            {
                logger.LogError("Account mail failed: {Kind}: {Exception}", request.Kind, e.GetType().Name); // its message could hold an address
            }
        }
    }

    /// <summary>Null: nothing to send (no such account, already confirmed, or enough mails for now).</summary>
    private async Task<MailMessage?> PrepareAsync(AccountMails.Request request)
    {
        await using var scope = scopes.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<OnCueUser>>();
        if (request.Kind == AccountMailKind.ConfirmEmail)
        {
            return await users.FindByIdAsync(request.Account) is { Email: not null, EmailConfirmed: false } unconfirmed
                ? mails.Compose(request.Kind, unconfirmed, await users.GenerateEmailConfirmationTokenAsync(unconfirmed), request.Language)
                : null;
        }

        return await users.FindByEmailAsync(request.Account) is { Email: not null } user && mails.MaySend(request.Kind, user.Id)
            ? mails.Compose(request.Kind, user, await users.GeneratePasswordResetTokenAsync(user), request.Language)
            : null;
    }

    private async Task SendAsync(IMailSender sender, MailMessage message, CancellationToken cancellationToken)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                await sender.SendAsync(message, cancellationToken);
                return;
            }
            catch (MailException e) when (e.Transient && attempt < RetryAfter.Length)
            {
                await Task.Delay(RetryAfter[attempt], clock, cancellationToken);
            }
        }
    }
}

/// <summary>Reset links have a lifetime of their own, much shorter than confirmation links.</summary>
public sealed class PasswordResetTokenOptions : DataProtectionTokenProviderOptions
{
    public PasswordResetTokenOptions()
    {
        Name = PasswordResetTokenProvider.ProviderName;
        TokenLifespan = AccountMails.ResetLifetime;
    }
}

/// <summary>
/// Identity's tokens: encrypted, with their time, purpose and the account's security stamp inside. A reset changes that
/// stamp, which is what makes a link work only once.
/// </summary>
public sealed class PasswordResetTokenProvider(IDataProtectionProvider protection, IOptions<PasswordResetTokenOptions> options,
    ILogger<DataProtectorTokenProvider<OnCueUser>> logger) : DataProtectorTokenProvider<OnCueUser>(protection, options, logger)
{
    public const string ProviderName = "OnCuePasswordReset";
}
