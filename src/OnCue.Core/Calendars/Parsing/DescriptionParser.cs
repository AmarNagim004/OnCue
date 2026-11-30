using System.Text.RegularExpressions;

namespace OnCue.Core.Calendars.Parsing;

public sealed record DescriptionInfo(string? CourseName, string? CourseCode, IReadOnlyList<string> Teachers, string? Remainder);

/// <summary>
/// HR descriptions follow: <c>Course name (COURSECODE)</c>, blank line, teacher(s) one per line, blank line,
/// room(s), blank line. We extract the course code (shown as a chip) and the teachers; everything else is
/// kept as-is. Other sources only get the course-code extraction when the first line matches the pattern.
/// </summary>
public static partial class DescriptionParser
{
    [GeneratedRegex(@"^(?<name>.*?)\s*\((?<code>[A-Z][A-Z0-9]*(?:-[A-Z0-9]+)*)\)\s*$")]
    private static partial Regex CourseLine();

    public static DescriptionInfo Parse(string? description, SourcePreset preset)
    {
        if (string.IsNullOrWhiteSpace(description))
        {
            return new DescriptionInfo(null, null, [], null);
        }

        var normalized = description.Replace("\r\n", "\n", StringComparison.Ordinal).Replace("\\n", "\n", StringComparison.Ordinal).Trim();
        var blocks = normalized.Split("\n\n", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (blocks.Length == 0)
        {
            return new DescriptionInfo(null, null, [], null);
        }

        var firstLine = blocks[0].Split('\n')[0].Trim();
        var match = CourseLine().Match(firstLine);
        if (!match.Success || match.Groups["code"].Value.Length < 4)
        {
            return new DescriptionInfo(null, null, [], normalized);
        }

        var name = match.Groups["name"].Value.Trim();
        var code = match.Groups["code"].Value;
        IReadOnlyList<string> teachers = [];
        string? remainder = null;

        if (preset == SourcePreset.HogeschoolRotterdam && blocks.Length >= 2)
        {
            teachers = blocks[1].Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            // Block 3 repeats the rooms (already parsed from LOCATION); anything after it is extra info.
            remainder = blocks.Length > 3 ? string.Join("\n\n", blocks[3..]) : null;
        }
        else if (blocks.Length > 1)
        {
            remainder = string.Join("\n\n", blocks[1..]);
        }

        return new DescriptionInfo(name.Length == 0 ? null : name, code, teachers, remainder);
    }
}
