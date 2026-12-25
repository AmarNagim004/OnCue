namespace OnCue.Web.Mail;

public static class MailSetup
{
    /// <summary>Resend when its key and a sender are set; in development a folder; otherwise no mail at all.</summary>
    public static WebApplicationBuilder AddOnCueMail(this WebApplicationBuilder builder)
    {
        var section = builder.Configuration.GetSection("OnCue:Mail");
        builder.Services.Configure<MailOptions>(section);
        var options = section.Get<MailOptions>() ?? new MailOptions();
        if (!string.IsNullOrWhiteSpace(options.ResendApiKey) && !string.IsNullOrWhiteSpace(options.From))
        {
            builder.Services.AddSingleton<IMailSender, ResendMailSender>();
        }
        else if (builder.Environment.IsDevelopment() && !string.IsNullOrWhiteSpace(options.Folder))
        {
            builder.Services.AddSingleton<IMailSender, FolderMailSender>();
        }

        return builder;
    }
}
