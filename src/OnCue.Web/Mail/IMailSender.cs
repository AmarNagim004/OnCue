namespace OnCue.Web.Mail;

/// <summary>One mail to one person. <see cref="Id"/> stays the same when sending is tried again, so it arrives once.</summary>
public sealed record MailMessage(string To, string Subject, string Html, string Text)
{
    public Guid Id { get; init; } = Guid.NewGuid();
}

/// <summary>
/// Sends the server's own mails (password reset, email confirmation; DECISIONS §41). Registered only when a provider
/// is set up: without one the apps hide everything that needs mail.
/// </summary>
public interface IMailSender
{
    /// <exception cref="MailException">The provider didn't take the mail.</exception>
    Task SendAsync(MailMessage message, CancellationToken cancellationToken);
}

/// <param name="reason">Safe to log: never an address, a link or the provider's own message (which can quote them).</param>
/// <param name="transient">Trying again in a moment can help.</param>
public sealed class MailException(string reason, bool transient) : Exception($"Mail not sent: {reason}")
{
    public string Reason { get; } = reason;

    public bool Transient { get; } = transient;
}

/// <summary>Section <c>OnCue:Mail</c>. Environment: <c>OnCue__Mail__ResendApiKey</c>, <c>OnCue__Mail__From</c>.</summary>
public sealed class MailOptions
{
    /// <summary>A Resend API key (a secret: set it on the host, never in a file in the repository).</summary>
    public string? ResendApiKey { get; set; }

    /// <summary>The sender, on a domain verified at Resend: <c>OnCue &lt;noreply@example.com&gt;</c>.</summary>
    public string? From { get; set; }

    /// <summary>Development only: write mails to this folder instead of sending them.</summary>
    public string? Folder { get; set; }

    /// <summary>
    /// Confirmation mails per day for the whole server. Below the provider's daily limit (Resend's free plan: 100),
    /// so a run of sign-ups can't use up the mails that people need to reset a password.
    /// </summary>
    public int ConfirmationsPerDay { get; set; } = 50;
}
