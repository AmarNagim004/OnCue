using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.BearerToken;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using OnCue.Core.Accounts;

namespace OnCue.Web.Accounts;

/// <summary>
/// Sign-in (DECISIONS §23): email + password, and "Continue with Google". Native apps get bearer + refresh
/// tokens; the web app (served by this server) gets an HttpOnly cookie. Google always finishes on this server:
/// the web is signed in with the cookie, a native app gets a one-time code on <c>oncue://auth</c> that only the
/// app which started the sign-in can trade for tokens (it proves it with a PKCE-style verifier).
/// </summary>
public static class AuthEndpoints
{
    public const string RateLimitPolicy = "auth";
    public const string GoogleScheme = "Google";
    public const string AppCallback = "oncue://auth";
    private static readonly TimeSpan CodeLifetime = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan TicketLifetime = TimeSpan.FromMinutes(5);

    private sealed record PendingCode(string UserId, string Challenge);

    private sealed record LinkTicket(string UserId);

    public static void MapAuthApi(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api/auth").AddEndpointFilter(ApiHeaderFilter.Instance);
        api.MapGet("/providers", Providers);
        api.MapPost("/register", RegisterAsync).RequireRateLimiting(RateLimitPolicy);
        api.MapPost("/login", LoginAsync).RequireRateLimiting(RateLimitPolicy);
        api.MapPost("/refresh", RefreshAsync).RequireRateLimiting(RateLimitPolicy);
        api.MapPost("/exchange", ExchangeAsync).RequireRateLimiting(RateLimitPolicy);
        api.MapPost("/password/forgot", ForgotPassword).RequireRateLimiting(RateLimitPolicy);
        api.MapPost("/password/reset", ResetPasswordAsync).RequireRateLimiting(RateLimitPolicy);
        api.MapPost("/email/confirm", ConfirmEmailAsync).RequireRateLimiting(RateLimitPolicy);
        api.MapPost("/email/send", SendConfirmationAsync).RequireAuthorization().RequireRateLimiting(RateLimitPolicy);
        api.MapPost("/logout", LogoutAsync).RequireAuthorization();
        api.MapGet("/me", MeAsync).RequireAuthorization();
        api.MapGet("/session", SessionAsync);
        api.MapPost("/google/ticket", TicketAsync).RequireAuthorization();

        // Browser navigations (no custom header possible): Google's own state + correlation cookie protect these.
        app.MapGet("/api/auth/google", GoogleStartAsync).RequireRateLimiting(RateLimitPolicy);
        app.MapGet("/api/auth/google/done", GoogleDoneAsync);

        app.MapDelete("/api/account", DeleteAccountAsync).RequireAuthorization().AddEndpointFilter(ApiHeaderFilter.Instance);
    }

    // ---------------------------------------------------------------- Email + password

    private static IResult Providers(IAuthenticationSchemeProvider schemes, IOptions<AccountOptions> options, AccountMails mails) =>
        Results.Ok(new ProvidersInfo
        {
            Google = schemes.GetSchemeAsync(GoogleScheme).GetAwaiter().GetResult() is not null,
            OpenRegistration = options.Value.AllowedEmailList.Count == 0,
            Mail = mails.Available,
        });

    private static async Task<IResult> RegisterAsync(CredentialsRequest request, bool? useCookies, UserManager<OnCueUser> users,
        SignInManager<OnCueUser> signIn, IOptions<AccountOptions> options, AccountMails mails)
    {
        var email = request.Email.Trim();
        if (!IsEmail(email))
        {
            return Error("InvalidEmail");
        }

        if (!options.Value.MayRegister(email))
        {
            return Error("NotAllowed", StatusCodes.Status403Forbidden);
        }

        var user = new OnCueUser { UserName = email, Email = email };
        var result = await users.CreateAsync(user, request.Password);
        if (!result.Succeeded)
        {
            var codes = result.Errors.Select(e => e.Code).ToList();
            return Error(codes.Any(c => c is "DuplicateUserName" or "DuplicateEmail") ? "EmailTaken"
                : codes.Any(c => c.StartsWith("Password", StringComparison.Ordinal)) ? "WeakPassword"
                : codes.Any(c => c is "InvalidEmail" or "InvalidUserName") ? "InvalidEmail"
                : "Failed");
        }

        mails.RequestConfirmation(user.Id, request.Language); // asked, never required (DECISIONS §41)
        signIn.AuthenticationScheme = useCookies == true ? IdentityConstants.ApplicationScheme : IdentityConstants.BearerScheme;
        await signIn.SignInAsync(user, isPersistent: true);
        return Results.Empty; // the bearer handler wrote the tokens; the cookie handler set the cookie
    }

    private static async Task<IResult> LoginAsync(CredentialsRequest request, bool? useCookies, SignInManager<OnCueUser> signIn)
    {
        signIn.AuthenticationScheme = useCookies == true ? IdentityConstants.ApplicationScheme : IdentityConstants.BearerScheme;
        var result = await signIn.PasswordSignInAsync(request.Email.Trim(), request.Password, isPersistent: true, lockoutOnFailure: true);
        if (result.IsLockedOut)
        {
            return Error("LockedOut", StatusCodes.Status429TooManyRequests);
        }

        return result.Succeeded ? Results.Empty : Error("InvalidCredentials", StatusCodes.Status401Unauthorized);
    }

    // ---------------------------------------------------------------- Forgot password, email confirmation (DECISIONS §41)

    private static bool IsEmail(string email) => new EmailAddressAttribute().IsValid(email) && email.Length <= 254;

    /// <summary>The same answer, just as fast, whether or not the address has an account: the rest happens in the mail queue.</summary>
    private static IResult ForgotPassword(ForgotPasswordRequest request, AccountMails mails)
    {
        if (!mails.Available)
        {
            return Error("MailUnavailable", StatusCodes.Status501NotImplemented);
        }

        var email = request.Email.Trim();
        if (!IsEmail(email))
        {
            return Error("InvalidEmail");
        }

        mails.RequestReset(email, request.Language);
        return Results.NoContent();
    }

    /// <summary>
    /// Sets the new password from a reset link. That changes the account's security stamp, so the link is used up and
    /// every session ends (<see cref="CurrentSessions"/>). An expired, used or made-up link and an unknown account all
    /// get the same answer.
    /// </summary>
    private static async Task<IResult> ResetPasswordAsync(ResetPasswordRequest request, UserManager<OnCueUser> users, OnCueDb db, CancellationToken ct)
    {
        if (AccountMails.DecodeToken(request.Token) is not { } token || await users.FindByIdAsync(request.UserId) is not { } user)
        {
            return Error("LinkExpired");
        }

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var result = await users.ResetPasswordAsync(user, token, request.Password);
        if (!result.Succeeded)
        {
            return Error(result.Errors.Any(e => e.Code.StartsWith("Password", StringComparison.Ordinal)) ? "WeakPassword" : "LinkExpired");
        }

        if (!user.EmailConfirmed)
        {
            // Nobody had shown that this address is theirs until now, so the account may have been made by someone
            // else. Whoever that was must not keep a way in: a Google account they connected goes too.
            foreach (var login in await users.GetLoginsAsync(user))
            {
                await users.RemoveLoginAsync(user, login.LoginProvider, login.ProviderKey);
            }

            user.EmailConfirmed = true; // the link came from that inbox
        }

        // Five wrong guesses usually come before "Forgot password": the new password must work straight away.
        await users.ResetAccessFailedCountAsync(user);
        var saved = await users.SetLockoutEndDateAsync(user, null);
        if (!saved.Succeeded)
        {
            return Error("Failed", StatusCodes.Status500InternalServerError);
        }

        await transaction.CommitAsync(ct);
        return Results.NoContent();
    }

    private static async Task<IResult> ConfirmEmailAsync(ConfirmEmailRequest request, UserManager<OnCueUser> users) =>
        AccountMails.DecodeToken(request.Token) is { } token && await users.FindByIdAsync(request.UserId) is { } user &&
        (await users.ConfirmEmailAsync(user, token)).Succeeded
            ? Results.NoContent()
            : Error("LinkExpired");

    /// <summary>Sends the confirmation mail again (Settings → Account).</summary>
    private static async Task<IResult> SendConfirmationAsync(ConfirmationMailRequest request, ClaimsPrincipal principal, UserManager<OnCueUser> users,
        AccountMails mails)
    {
        if (await users.GetUserAsync(principal) is not { } user)
        {
            return Results.Unauthorized();
        }

        if (!mails.Available)
        {
            return Error("MailUnavailable", StatusCodes.Status501NotImplemented);
        }

        return user.EmailConfirmed || mails.RequestConfirmation(user.Id, request.Language)
            ? Results.NoContent()
            : Error("MailLimit", StatusCodes.Status429TooManyRequests);
    }

    private static async Task<IResult> RefreshAsync(RefreshRequest request, SignInManager<OnCueUser> signIn,
        IOptionsMonitor<BearerTokenOptions> bearer, TimeProvider clock)
    {
        var ticket = bearer.Get(IdentityConstants.BearerScheme).RefreshTokenProtector.Unprotect(request.RefreshToken);
        if (ticket?.Properties.ExpiresUtc is not { } expires || clock.GetUtcNow() >= expires ||
            await signIn.ValidateSecurityStampAsync(ticket.Principal) is not { } user)
        {
            return Results.Unauthorized();
        }

        var principal = await signIn.CreateUserPrincipalAsync(user);
        return Results.SignIn(principal, authenticationScheme: IdentityConstants.BearerScheme);
    }

    private static async Task<IResult> LogoutAsync(SignInManager<OnCueUser> signIn)
    {
        // Cookie sessions end here. Bearer tokens simply get forgotten by the app (they expire within the hour).
        await signIn.SignOutAsync();
        return Results.NoContent();
    }

    private static async Task<IResult> MeAsync(ClaimsPrincipal principal, UserManager<OnCueUser> users)
    {
        if (await users.GetUserAsync(principal) is not { } user)
        {
            return Results.Unauthorized();
        }

        var logins = await users.GetLoginsAsync(user);
        return Results.Ok(new AccountInfo
        {
            UserId = user.Id,
            Email = user.Email ?? user.UserName ?? "",
            EmailConfirmed = user.EmailConfirmed,
            HasPassword = await users.HasPasswordAsync(user),
            HasGoogle = logins.Any(l => l.LoginProvider == GoogleScheme),
        });
    }

    /// <summary>The web's start-up check: the account when the cookie is valid, else 204 (not a 401 in the console).</summary>
    private static async Task<IResult> SessionAsync(ClaimsPrincipal principal, UserManager<OnCueUser> users) =>
        await users.GetUserAsync(principal) is not null ? await MeAsync(principal, users) : Results.NoContent();

    private static async Task<IResult> DeleteAccountAsync(HttpContext context, ClaimsPrincipal principal, UserManager<OnCueUser> users, OnCueDb db)
    {
        if (await users.GetUserAsync(principal) is not { } user)
        {
            return Results.Unauthorized();
        }

        await SyncEndpoints.WriteGate.WaitAsync(context.RequestAborted);
        try
        {
            await db.Documents.Where(d => d.UserId == user.Id).ExecuteDeleteAsync(context.RequestAborted);
            var result = await users.DeleteAsync(user);
            if (!result.Succeeded)
            {
                return Error("Failed", StatusCodes.Status500InternalServerError);
            }
        }
        finally
        {
            SyncEndpoints.WriteGate.Release();
        }

        await context.SignOutAsync(IdentityConstants.ApplicationScheme);
        return Results.NoContent();
    }

    // ---------------------------------------------------------------- Google

    private static IResult TicketAsync(ClaimsPrincipal principal, IMemoryCache cache)
    {
        var ticket = NewToken();
        cache.Set("ticket:" + ticket, new LinkTicket(SyncEndpoints.UserId(principal)), TicketLifetime);
        return Results.Ok(new TicketResponse { Ticket = ticket });
    }

    /// <summary>
    /// <c>client=web</c> (optionally <c>link=1</c> to connect Google to the signed-in account) or
    /// <c>client=app&amp;challenge=…</c> (optionally <c>ticket=…</c> to connect).
    /// </summary>
    private static async Task<IResult> GoogleStartAsync(HttpContext context, SignInManager<OnCueUser> signIn, IAuthenticationSchemeProvider schemes,
        IMemoryCache cache, string? client, string? challenge, string? ticket, string? link)
    {
        var app = client == "app";
        if (await schemes.GetSchemeAsync(GoogleScheme) is null)
        {
            return Finish(app, link is not null || ticket is not null, "GoogleUnavailable");
        }

        string? linkUser = null;
        if (app)
        {
            if (string.IsNullOrEmpty(challenge) || challenge.Length > 128)
            {
                return Results.BadRequest();
            }

            if (ticket is not null)
            {
                if (!cache.TryGetValue("ticket:" + ticket, out LinkTicket? pending) || pending is null)
                {
                    return Finish(app, linking: true, "Expired");
                }

                cache.Remove("ticket:" + ticket);
                linkUser = pending.UserId;
            }
        }
        else if (link == "1")
        {
            linkUser = context.User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (linkUser is null)
            {
                return Finish(app, linking: true, "Expired");
            }
        }

        var properties = signIn.ConfigureExternalAuthenticationProperties(GoogleScheme, "/api/auth/google/done");
        properties.Items["client"] = app ? "app" : "web";
        if (app)
        {
            properties.Items["challenge"] = challenge;
        }

        if (linkUser is not null)
        {
            properties.Items["linkUser"] = linkUser;
        }

        return Results.Challenge(properties, [GoogleScheme]);
    }

    private static async Task<IResult> GoogleDoneAsync(HttpContext context, SignInManager<OnCueUser> signIn, UserManager<OnCueUser> users,
        IMemoryCache cache, IOptions<AccountOptions> options, ILoggerFactory loggers)
    {
        var info = await signIn.GetExternalLoginInfoAsync();
        await context.SignOutAsync(IdentityConstants.ExternalScheme);
        if (info is null)
        {
            return Finish(app: false, linking: false, "Google");
        }

        var items = info.AuthenticationProperties?.Items ?? new Dictionary<string, string?>();
        string? Item(string key) => items.TryGetValue(key, out var value) ? value : null;
        var app = Item("client") == "app";
        var linkUser = Item("linkUser");
        var linking = linkUser is not null;
        var existing = await users.FindByLoginAsync(info.LoginProvider, info.ProviderKey);

        OnCueUser user;
        if (linking)
        {
            if (existing is not null && existing.Id != linkUser)
            {
                return Finish(app, linking, "GoogleInUse");
            }

            if (await users.FindByIdAsync(linkUser!) is not { } target)
            {
                return Finish(app, linking, "Expired");
            }

            if (existing is null && !(await users.AddLoginAsync(target, info)).Succeeded)
            {
                return Finish(app, linking, "Google");
            }

            return Finish(app, linking, null);
        }

        if (existing is not null)
        {
            user = existing;
        }
        else
        {
            var email = info.Principal.FindFirstValue(ClaimTypes.Email);
            if (string.IsNullOrEmpty(email))
            {
                return Finish(app, linking, "Google");
            }

            // Not linked automatically: without email verification here, anyone could have registered that address.
            if (await users.FindByEmailAsync(email) is not null)
            {
                return Finish(app, linking, "GoogleEmailInUse");
            }

            if (!options.Value.MayRegister(email))
            {
                return Finish(app, linking, "NotAllowed");
            }

            user = new OnCueUser { UserName = email, Email = email, EmailConfirmed = true };
            var created = await users.CreateAsync(user);
            if (!created.Succeeded || !(await users.AddLoginAsync(user, info)).Succeeded)
            {
                loggers.CreateLogger("OnCue.Auth").LogWarning("Creating an account from a Google sign-in failed");
                return Finish(app, linking, "Google");
            }
        }

        if (await users.IsLockedOutAsync(user))
        {
            return Finish(app, linking, "LockedOut");
        }

        if (!app)
        {
            signIn.AuthenticationScheme = IdentityConstants.ApplicationScheme;
            await signIn.SignInAsync(user, isPersistent: true);
            return Finish(app, linking, null);
        }

        var code = NewToken();
        cache.Set("code:" + code, new PendingCode(user.Id, Item("challenge") ?? ""), CodeLifetime);
        return Results.Redirect($"{AppCallback}?code={Uri.EscapeDataString(code)}");
    }

    private static async Task<IResult> ExchangeAsync(ExchangeRequest request, IMemoryCache cache, SignInManager<OnCueUser> signIn,
        UserManager<OnCueUser> users)
    {
        var key = "code:" + request.Code;
        if (!cache.TryGetValue(key, out PendingCode? pending) || pending is null)
        {
            return Results.Unauthorized();
        }

        cache.Remove(key); // one use only, right or wrong
        var expected = AccountService.Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(request.Verifier)));
        if (!CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(expected), Encoding.ASCII.GetBytes(pending.Challenge)) ||
            await users.FindByIdAsync(pending.UserId) is not { } user)
        {
            return Results.Unauthorized();
        }

        signIn.AuthenticationScheme = IdentityConstants.BearerScheme;
        await signIn.SignInAsync(user, isPersistent: false);
        return Results.Empty;
    }

    /// <summary>Where a Google flow ends: the app's callback, or the web's account page with the outcome.</summary>
    private static IResult Finish(bool app, bool linking, string? error)
    {
        if (app)
        {
            return Results.Redirect(error is null ? $"{AppCallback}?{(linking ? "linked=1" : "ok=1")}" : $"{AppCallback}?error={error}");
        }

        return Results.Redirect(error is null ? $"/settings/account?google={(linking ? "linked" : "ok")}" : $"/settings/account?google={error}");
    }

    private static string NewToken() => AccountService.Base64Url(RandomNumberGenerator.GetBytes(32));

    private static IResult Error(string code, int status = StatusCodes.Status400BadRequest) =>
        Results.Json(new ApiError { Error = code }, statusCode: status);
}

/// <summary>Server settings (section <c>OnCue</c>). Environment: <c>OnCue__DataDirectory</c>, <c>OnCue__AllowedEmails</c>, <c>OnCue__PublicUrl</c>.</summary>
public sealed class AccountOptions
{
    /// <summary>Where the database and the Data Protection keys live (a Docker volume in production).</summary>
    public string? DataDirectory { get; set; }

    /// <summary>Comma-separated emails that may create an account. Empty = anyone can.</summary>
    public string? AllowedEmails { get; set; }

    /// <summary>The address people use (<c>https://oncueapp.nl</c>): the links in mails start with it. Without it no mail is sent.</summary>
    public string? PublicUrl { get; set; }

    public IReadOnlyList<string> AllowedEmailList =>
        (AllowedEmails ?? "").Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    public bool MayRegister(string email) =>
        AllowedEmailList.Count == 0 || AllowedEmailList.Contains(email.Trim(), StringComparer.OrdinalIgnoreCase);
}
