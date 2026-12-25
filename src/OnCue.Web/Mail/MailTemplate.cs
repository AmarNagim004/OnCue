using System.Net;

namespace OnCue.Web.Mail;

/// <summary>The look of OnCue's mails: a title, a sentence, one button, and small print. HTML and plain text.</summary>
public static class MailTemplate
{
    // Mail programs can't read brand.css, so these repeat its values (a test compares them).
    public const string Cue = "#FF4F1A";
    public const string Midnight = "#16142E";
    public const string Paper = "#F7F5F0";
    public const string Surface = "#FFFFFF";
    public const string Muted = "#5A5868";

    public static MailMessage Compose(string to, string language, string subject, string title, string body, string button,
        Uri link, string linkHint, IReadOnlyList<string> smallPrint)
    {
        static string H(string s) => WebUtility.HtmlEncode(s);
        var url = link.AbsoluteUri;
        var html = $"""
            <!DOCTYPE html>
            <html lang="{H(language)}">
            <head>
              <meta charset="utf-8">
              <meta name="viewport" content="width=device-width, initial-scale=1">
              <meta name="color-scheme" content="light">
              <title>{H(subject)}</title>
            </head>
            <body style="margin:0;padding:0;background:{Paper};font-family:Inter,-apple-system,'Segoe UI',Roboto,sans-serif;color:{Midnight}">
              <table role="presentation" width="100%" cellpadding="0" cellspacing="0" style="background:{Paper}">
                <tr><td align="center" style="padding:32px 16px">
                  <table role="presentation" width="100%" cellpadding="0" cellspacing="0" style="max-width:480px;background:{Surface};border-radius:20px">
                    <tr><td style="padding:32px">
                      <p style="margin:0 0 24px;font-weight:700;font-size:18px">OnCue</p>
                      <h1 style="margin:0 0 12px;font-size:22px;line-height:1.3">{H(title)}</h1>
                      <p style="margin:0 0 24px;font-size:16px;line-height:1.5">{H(body)}</p>
                      <table role="presentation" cellpadding="0" cellspacing="0"><tr>
                        <td bgcolor="{Cue}" style="border-radius:14px">
                          <a href="{H(url)}" style="display:inline-block;padding:14px 24px;font-size:16px;font-weight:600;color:{Midnight};text-decoration:none">{H(button)}</a>
                        </td>
                      </tr></table>
                      {string.Concat(smallPrint.Select(p => $"""<p style="margin:16px 0 0;font-size:14px;line-height:1.5;color:{Muted}">{H(p)}</p>"""))}
                      <p style="margin:16px 0 0;font-size:12px;line-height:1.5;color:{Muted}">{H(linkHint)}<br><a href="{H(url)}" style="color:{Muted};word-break:break-all">{H(url)}</a></p>
                    </td></tr>
                  </table>
                </td></tr>
              </table>
            </body>
            </html>
            """;
        var text = string.Join("\n\n", [title, body, url, .. smallPrint, "OnCue"]);
        return new MailMessage(to, subject, html, text);
    }
}
