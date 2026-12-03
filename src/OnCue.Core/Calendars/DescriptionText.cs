using System.Text.RegularExpressions;

namespace OnCue.Core.Calendars;

public enum DescriptionPartKind
{
    Text,
    Link,
    Divider,
}

/// <summary>A piece of an event description: text, a link (shown as its domain) or a divider line.</summary>
/// <param name="Text">The text; for a link, its domain without "www.".</param>
/// <param name="Url">The full address of a link (http or https only).</param>
public sealed record DescriptionPart(DescriptionPartKind Kind, string Text, string? Url = null)
{
    public static DescriptionPart Divider { get; } = new(DescriptionPartKind.Divider, "");
}

/// <summary>
/// Splits a feed's plain-text description (Outlook, Teams invitations) into text, links and divider lines, so
/// long addresses show as a short clickable domain and "______" lines don't run out of the box.
/// </summary>
public static partial class DescriptionText
{
    /// <summary>
    /// Outlook writes a link as label&lt;https://…&gt;; elsewhere they stand on their own. Only http(s): never
    /// javascript:, file: or the like.
    /// </summary>
    [GeneratedRegex(@"<(?<url>https?://[^\s<>]+)>|(?<url>https?://[^\s<>]+)", RegexOptions.IgnoreCase)]
    private static partial Regex LinkPattern();

    /// <summary>A line of only ____, ---- or ==== (five or more, spaces allowed).</summary>
    [GeneratedRegex(@"^\s*([_\-=])(\s*\1){4,}\s*$")]
    private static partial Regex DividerPattern();

    private static readonly char[] TrailingPunctuation = ['.', ',', ';', ':', ')', ']', '!', '?', '\'', '"'];

    public static IReadOnlyList<DescriptionPart> Parse(string? description)
    {
        var parts = new List<DescriptionPart>();
        if (string.IsNullOrWhiteSpace(description))
        {
            return parts;
        }

        var lines = description.Replace("\r\n", "\n").Replace('\r', '\n').Trim('\n').Split('\n');
        var text = new System.Text.StringBuilder();
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            if (DividerPattern().IsMatch(line))
            {
                Flush(text, parts, trimEnd: true);
                if (parts.Count > 0 && parts[^1].Kind != DescriptionPartKind.Divider)
                {
                    parts.Add(DescriptionPart.Divider);
                }

                continue;
            }

            if (text.Length > 0 || (parts.Count > 0 && parts[^1].Kind != DescriptionPartKind.Divider))
            {
                // A line break inside a text run (none right after a divider: the divider is the break).
                text.Append('\n');
            }

            var at = 0;
            foreach (Match m in LinkPattern().Matches(line))
            {
                var url = m.Groups["url"].Value;
                var bracketed = m.Value.StartsWith('<');
                var trimmed = bracketed ? url : url.TrimEnd(TrailingPunctuation);
                if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https") || uri.Host.Length == 0)
                {
                    continue;
                }

                text.Append(line, at, m.Index - at);
                if (bracketed && text.Length > 0 && !char.IsWhiteSpace(text[^1]))
                {
                    text.Append(' '); // "Systeemreferentie<https://…>" → "Systeemreferentie teams.microsoft.com"
                }

                Flush(text, parts, trimEnd: false);
                parts.Add(new DescriptionPart(DescriptionPartKind.Link, HostOf(uri), trimmed));
                at = m.Index + (bracketed ? m.Length : trimmed.Length);
            }

            text.Append(line, at, line.Length - at);
        }

        Flush(text, parts, trimEnd: true);
        if (parts.Count > 0 && parts[^1].Kind == DescriptionPartKind.Divider)
        {
            parts.RemoveAt(parts.Count - 1);
        }

        return parts;
    }

    /// <summary>The domain to show: "teams.microsoft.com" (no "www.").</summary>
    public static string HostOf(Uri uri) =>
        uri.Host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? uri.Host[4..] : uri.Host;

    private static void Flush(System.Text.StringBuilder text, List<DescriptionPart> parts, bool trimEnd)
    {
        var value = text.ToString();
        text.Clear();
        if (trimEnd)
        {
            value = value.TrimEnd();
        }

        if (value.Length == 0 || (trimEnd && string.IsNullOrWhiteSpace(value)))
        {
            return;
        }

        parts.Add(new DescriptionPart(DescriptionPartKind.Text, value));
    }
}
