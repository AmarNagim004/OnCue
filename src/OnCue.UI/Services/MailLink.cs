namespace OnCue.UI.Services;

/// <summary>
/// The account and token in a link from a mail: <c>/account/reset#u=…&amp;t=…</c>. They're behind the # because a
/// browser never sends that part to a server (DECISIONS §41).
/// </summary>
public sealed record MailLink(string UserId, string Token)
{
    /// <summary>Null when the address holds no complete link.</summary>
    public static MailLink? Parse(string uri)
    {
        var hash = uri.IndexOf('#');
        if (hash < 0)
        {
            return null;
        }

        string? user = null, token = null;
        foreach (var part in uri[(hash + 1)..].Split('&'))
        {
            if (part.StartsWith("u=", StringComparison.Ordinal))
            {
                user = Uri.UnescapeDataString(part[2..]);
            }
            else if (part.StartsWith("t=", StringComparison.Ordinal))
            {
                token = Uri.UnescapeDataString(part[2..]);
            }
        }

        return string.IsNullOrEmpty(user) || string.IsNullOrEmpty(token) ? null : new MailLink(user, token);
    }
}
