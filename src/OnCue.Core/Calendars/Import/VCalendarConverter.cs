using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace OnCue.Core.Calendars.Import;

/// <summary>
/// Converts vCalendar 1.0 (.vcs) to iCalendar 2.0 so the regular importer can read it.
/// Handles QUOTED-PRINTABLE values, CHARSET parameters, v1 recurrence rules (D/W/MD/MP/YM with #count or
/// an end date) and drops v1-only alarm properties.
/// </summary>
public static partial class VCalendarConverter
{
    public static bool LooksLikeVCalendar(string text) =>
        text.Contains("BEGIN:VCALENDAR", StringComparison.OrdinalIgnoreCase) &&
        VersionOne().IsMatch(text);

    [GeneratedRegex(@"^VERSION:1\.0\s*$", RegexOptions.Multiline | RegexOptions.IgnoreCase)]
    private static partial Regex VersionOne();

    public static string ToICalendar(string text)
    {
        var output = new StringBuilder();
        foreach (var line in Unfold(text))
        {
            var colon = FindValueColon(line);
            if (colon < 0)
            {
                continue;
            }

            var head = line[..colon];
            var value = line[(colon + 1)..];
            var parts = head.Split(';');
            var name = parts[0].ToUpperInvariant();
            var parameters = parts.Skip(1).ToList();

            if (name is "AALARM" or "DALARM" or "PALARM" or "MALARM")
            {
                continue;
            }

            if (parameters.Any(p => p.Equals("ENCODING=QUOTED-PRINTABLE", StringComparison.OrdinalIgnoreCase) ||
                                    p.Equals("QUOTED-PRINTABLE", StringComparison.OrdinalIgnoreCase)))
            {
                var charset = parameters.FirstOrDefault(p => p.StartsWith("CHARSET=", StringComparison.OrdinalIgnoreCase))?[8..] ?? "UTF-8";
                value = DecodeQuotedPrintable(value, charset);
                value = EscapeText(value);
            }

            // v1 parameters that iCalendar 2.0 doesn't know.
            parameters.RemoveAll(p =>
                p.StartsWith("ENCODING=", StringComparison.OrdinalIgnoreCase) ||
                p.StartsWith("CHARSET=", StringComparison.OrdinalIgnoreCase) ||
                p.Equals("QUOTED-PRINTABLE", StringComparison.OrdinalIgnoreCase));

            switch (name)
            {
                case "VERSION":
                    value = "2.0";
                    break;
                case "RRULE":
                    var converted = ConvertRule(value);
                    if (converted is null)
                    {
                        continue;
                    }

                    value = converted;
                    break;
                case "EXRULE":
                    continue;
            }

            output.Append(name);
            foreach (var p in parameters)
            {
                output.Append(';').Append(p);
            }

            output.Append(':').Append(value).Append("\r\n");
        }

        return output.ToString();
    }

    /// <summary>Converts a v1 rule such as <c>W1 MO WE #10</c> or <c>MP1 1+ MO 20271231T000000Z</c>.</summary>
    public static string? ConvertRule(string rule)
    {
        var tokens = rule.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (tokens.Length == 0)
        {
            return null;
        }

        var match = Regex.Match(tokens[0], @"^(D|W|MD|MP|YM|YD)(\d*)$", RegexOptions.IgnoreCase);
        if (!match.Success)
        {
            return null;
        }

        var kind = match.Groups[1].Value.ToUpperInvariant();
        var interval = match.Groups[2].Value.Length > 0 ? int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture) : 1;
        var modifiers = new List<string>();
        string? end = null;
        foreach (var token in tokens.Skip(1))
        {
            if (token.StartsWith('#'))
            {
                var count = token[1..];
                if (count != "0")
                {
                    end = $"COUNT={count}";
                }
            }
            else if (Regex.IsMatch(token, @"^\d{8}(T\d{6}Z?)?$"))
            {
                end = $"UNTIL={token}";
            }
            else
            {
                modifiers.Add(token.ToUpperInvariant());
            }
        }

        var rrule = new StringBuilder();
        switch (kind)
        {
            case "D":
                rrule.Append("FREQ=DAILY");
                break;
            case "W":
                rrule.Append("FREQ=WEEKLY");
                if (modifiers.Count > 0)
                {
                    rrule.Append(";BYDAY=").Append(string.Join(',', modifiers));
                }

                break;
            case "MD":
                rrule.Append("FREQ=MONTHLY");
                if (modifiers.Count > 0)
                {
                    rrule.Append(";BYMONTHDAY=").Append(string.Join(',', modifiers.Select(ConvertMonthDay)));
                }

                break;
            case "MP":
                rrule.Append("FREQ=MONTHLY");
                var byDay = ConvertMonthPositions(modifiers);
                if (byDay.Count > 0)
                {
                    rrule.Append(";BYDAY=").Append(string.Join(',', byDay));
                }

                break;
            case "YM":
                rrule.Append("FREQ=YEARLY");
                if (modifiers.Count > 0)
                {
                    rrule.Append(";BYMONTH=").Append(string.Join(',', modifiers));
                }

                break;
            case "YD":
                rrule.Append("FREQ=YEARLY");
                if (modifiers.Count > 0)
                {
                    rrule.Append(";BYYEARDAY=").Append(string.Join(',', modifiers));
                }

                break;
        }

        if (interval > 1)
        {
            rrule.Append(";INTERVAL=").Append(interval);
        }

        if (end is not null)
        {
            rrule.Append(';').Append(end);
        }

        return rrule.ToString();
    }

    private static string ConvertMonthDay(string token) =>
        token.EndsWith('-') ? "-" + token.TrimEnd('-', '+') : token.TrimEnd('+');

    /// <summary>"1+ MO 2- FR" → ["1MO", "-2FR"].</summary>
    private static List<string> ConvertMonthPositions(List<string> tokens)
    {
        var result = new List<string>();
        string? position = null;
        foreach (var token in tokens)
        {
            if (Regex.IsMatch(token, @"^\d[+-]?$"))
            {
                position = token.EndsWith('-') ? "-" + token[0] : token[0].ToString();
            }
            else if (position is not null)
            {
                result.Add(position + token);
            }
        }

        return result;
    }

    private static IEnumerable<string> Unfold(string text)
    {
        var lines = text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Split('\n');
        var current = new StringBuilder();
        var softBreak = false;
        foreach (var raw in lines)
        {
            if (current.Length > 0 && (softBreak || raw.StartsWith(' ') || raw.StartsWith('\t')))
            {
                current.Append(softBreak ? raw : raw[1..]);
            }
            else
            {
                if (current.Length > 0)
                {
                    yield return current.ToString();
                }

                current.Clear().Append(raw);
            }

            // Quoted-printable soft line break: a line ending in "=" continues on the next line.
            softBreak = current.ToString().Contains("QUOTED-PRINTABLE", StringComparison.OrdinalIgnoreCase) && raw.EndsWith('=');
            if (softBreak)
            {
                current.Length--;
            }
        }

        if (current.Length > 0)
        {
            yield return current.ToString();
        }
    }

    private static int FindValueColon(string line)
    {
        var inQuotes = false;
        for (var i = 0; i < line.Length; i++)
        {
            if (line[i] == '"')
            {
                inQuotes = !inQuotes;
            }
            else if (line[i] == ':' && !inQuotes)
            {
                return i;
            }
        }

        return -1;
    }

    private static string DecodeQuotedPrintable(string value, string charset)
    {
        var bytes = new List<byte>();
        for (var i = 0; i < value.Length; i++)
        {
            if (value[i] == '=' && i + 2 < value.Length + 0 && i + 2 <= value.Length - 1 &&
                byte.TryParse(value.AsSpan(i + 1, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var b))
            {
                bytes.Add(b);
                i += 2;
            }
            else
            {
                bytes.AddRange(Encoding.UTF8.GetBytes(value[i].ToString()));
            }
        }

        Encoding encoding;
        try
        {
            encoding = charset.Equals("UTF-8", StringComparison.OrdinalIgnoreCase) ? Encoding.UTF8 : Encoding.GetEncoding(charset);
        }
        catch (ArgumentException)
        {
            encoding = Encoding.UTF8;
        }

        return encoding.GetString(bytes.ToArray());
    }

    private static string EscapeText(string value) =>
        value.Replace("\\", "\\\\", StringComparison.Ordinal)
             .Replace("\r\n", "\\n", StringComparison.Ordinal)
             .Replace("\n", "\\n", StringComparison.Ordinal)
             .Replace(",", "\\,", StringComparison.Ordinal)
             .Replace(";", "\\;", StringComparison.Ordinal);
}
