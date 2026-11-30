using System.Text;

namespace OnCue.Core.Notes;

public sealed record NoteSpan(string Text, bool Bold);

public enum NoteBlockKind
{
    Paragraph,
    Bullet,
    Check,
}

/// <summary>One line of a note. <see cref="Line"/> is the index into the raw text's lines.</summary>
public sealed record NoteBlock(NoteBlockKind Kind, IReadOnlyList<NoteSpan> Spans, int Line, bool Checked = false)
{
    public bool IsEmpty => Spans.All(s => string.IsNullOrWhiteSpace(s.Text));
}

/// <summary>
/// Notes are stored as plain text with a tiny Markdown subset: <c>**bold**</c>, <c>- bullet</c>,
/// <c>- [ ] todo</c> / <c>- [x] done</c>. Plain text stays readable everywhere (search, exports,
/// notifications), and rendering goes through this parser, never through raw HTML.
/// </summary>
public static class NoteDocument
{
    private const string Unchecked = "- [ ] ";
    private const string CheckedPrefix = "- [x] ";
    private const string BulletPrefix = "- ";

    public static IReadOnlyList<NoteBlock> Parse(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return [];
        }

        var blocks = new List<NoteBlock>();
        var lines = SplitLines(text);
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            var trimmed = line.TrimStart();
            if (trimmed.StartsWith(Unchecked, StringComparison.Ordinal) || trimmed == "- [ ]")
            {
                blocks.Add(new NoteBlock(NoteBlockKind.Check, ParseInline(trimmed.Length > 6 ? trimmed[6..] : ""), i, false));
            }
            else if (trimmed.StartsWith(CheckedPrefix, StringComparison.OrdinalIgnoreCase) || trimmed.Equals("- [x]", StringComparison.OrdinalIgnoreCase))
            {
                blocks.Add(new NoteBlock(NoteBlockKind.Check, ParseInline(trimmed.Length > 6 ? trimmed[6..] : ""), i, true));
            }
            else if (trimmed.StartsWith(BulletPrefix, StringComparison.Ordinal) || trimmed.StartsWith("* ", StringComparison.Ordinal))
            {
                blocks.Add(new NoteBlock(NoteBlockKind.Bullet, ParseInline(trimmed[2..]), i));
            }
            else
            {
                blocks.Add(new NoteBlock(NoteBlockKind.Paragraph, ParseInline(line), i));
            }
        }

        // Drop trailing empty paragraphs.
        while (blocks.Count > 0 && blocks[^1].Kind == NoteBlockKind.Paragraph && blocks[^1].IsEmpty)
        {
            blocks.RemoveAt(blocks.Count - 1);
        }

        return blocks;
    }

    /// <summary>Flips the checkbox on <paramref name="line"/>; returns the text unchanged if that line isn't a checkbox.</summary>
    public static string ToggleCheck(string text, int line)
    {
        var lines = SplitLines(text);
        if (line < 0 || line >= lines.Length)
        {
            return text;
        }

        var current = lines[line];
        var indent = current[..(current.Length - current.TrimStart().Length)];
        var trimmed = current.TrimStart();
        if (trimmed.StartsWith("- [ ]", StringComparison.Ordinal))
        {
            lines[line] = indent + "- [x]" + trimmed[5..];
        }
        else if (trimmed.StartsWith("- [x]", StringComparison.OrdinalIgnoreCase))
        {
            lines[line] = indent + "- [ ]" + trimmed[5..];
        }
        else
        {
            return text;
        }

        return string.Join('\n', lines);
    }

    /// <summary>The note without markup, for search and notification bodies.</summary>
    public static string PlainText(string? text) =>
        string.Join('\n', Parse(text).Select(b => string.Concat(b.Spans.Select(s => s.Text))).Where(s => s.Length > 0));

    public static (int Done, int Total) CheckProgress(string? text)
    {
        var checks = Parse(text).Where(b => b.Kind == NoteBlockKind.Check).ToList();
        return (checks.Count(c => c.Checked), checks.Count);
    }

    public static bool HasContent(string? text) => !string.IsNullOrWhiteSpace(PlainText(text));

    private static string[] SplitLines(string text) =>
        text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Split('\n');

    /// <summary>Splits on <c>**</c>; an unmatched marker is kept as literal text.</summary>
    internal static IReadOnlyList<NoteSpan> ParseInline(string text)
    {
        var spans = new List<NoteSpan>();
        var parts = text.Split("**");
        if (parts.Length % 2 == 0)
        {
            // Odd number of markers: treat the last one as literal.
            var joined = string.Join("**", parts[^2..]);
            parts = [.. parts[..^2], joined];
        }
        for (var i = 0; i < parts.Length; i++)
        {
            if (parts[i].Length == 0)
            {
                continue;
            }

            spans.Add(new NoteSpan(parts[i], Bold: i % 2 == 1));
        }

        return spans;
    }
}
