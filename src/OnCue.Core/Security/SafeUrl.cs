namespace OnCue.Core.Security;

/// <summary>
/// The only sanctioned way to show or log a calendar subscription URL.
/// Subscription links carry secret tokens (path segments or query strings), so we never expose more than the host.
/// </summary>
public static class SafeUrl
{
    public const string Mask = "••••";

    /// <summary>Returns <c>host ••••</c> for a URL, or just the mask when the input isn't a usable absolute URL.</summary>
    public static string Masked(string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return Mask;
        }

        var candidate = url.Trim();
        if (candidate.StartsWith("webcal://", StringComparison.OrdinalIgnoreCase))
        {
            candidate = "https://" + candidate["webcal://".Length..];
        }

        if (!Uri.TryCreate(candidate, UriKind.Absolute, out var uri) || string.IsNullOrEmpty(uri.Host))
        {
            return Mask;
        }

        return $"{uri.IdnHost} {Mask}";
    }
}
