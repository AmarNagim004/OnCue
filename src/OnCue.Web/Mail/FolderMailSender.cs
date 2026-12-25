using Microsoft.Extensions.Options;

namespace OnCue.Web.Mail;

/// <summary>
/// Development only: writes each mail to a folder, to read it and follow its link without a provider. Not the log,
/// where links never belong.
/// </summary>
public sealed class FolderMailSender(IOptions<MailOptions> options, IHostEnvironment environment, TimeProvider clock) : IMailSender
{
    public async Task SendAsync(MailMessage message, CancellationToken cancellationToken)
    {
        var folder = Path.Combine(environment.ContentRootPath, options.Value.Folder!);
        Directory.CreateDirectory(folder);
        var file = Path.Combine(folder, $"{clock.GetUtcNow():yyyyMMdd-HHmmss}-{message.Id:N}");
        await File.WriteAllTextAsync(file + ".html", message.Html, cancellationToken);
        await File.WriteAllTextAsync(file + ".txt", $"To: {message.To}\nSubject: {message.Subject}\n\n{message.Text}", cancellationToken);
    }
}
