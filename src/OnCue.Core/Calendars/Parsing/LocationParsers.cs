using System.Text.RegularExpressions;

namespace OnCue.Core.Calendars.Parsing;

/// <summary>Turns an event's LOCATION (and, where useful, DESCRIPTION) into structured rooms. One per source preset.</summary>
public interface ILocationParser
{
    LocationInfo Parse(string? location);
}

public static class LocationParsers
{
    public static ILocationParser For(SourcePreset preset) => preset switch
    {
        SourcePreset.HogeschoolRotterdam => HrLocationParser.Instance,
        _ => GenericLocationParser.Instance,
    };

    /// <summary>
    /// Guesses the preset from an iCalendar body (used for imported files, which have no URL to go by):
    /// HR when most LOCATION values are HR room codes, ONLINE or n.v.t.
    /// </summary>
    public static SourcePreset DetectPreset(string icsText)
    {
        var locations = icsText.Split('\n')
            .Where(l => l.StartsWith("LOCATION", StringComparison.OrdinalIgnoreCase))
            .Select(l => l[(l.IndexOf(':') + 1)..].Trim().Replace("\\,", ",", StringComparison.Ordinal))
            .Where(l => l.Length > 0)
            .ToList();
        if (locations.Count < 3)
        {
            return SourcePreset.None;
        }

        var hrLike = locations.Count(l => HrLocationParser.Instance.Parse(l).Kind is LocationKind.Rooms or LocationKind.Online or LocationKind.None);
        return hrLike >= 0.6 * locations.Count ? SourcePreset.HogeschoolRotterdam : SourcePreset.None;
    }
}

/// <summary>Fallback: shows the raw text, recognising only empty and obviously-online locations.</summary>
public sealed class GenericLocationParser : ILocationParser
{
    public static GenericLocationParser Instance { get; } = new();

    private static readonly string[] OnlineMarkers = ["online", "teams.microsoft.com", "zoom.us", "meet.google.com", "webex.com"];

    public LocationInfo Parse(string? location)
    {
        var text = location?.Trim();
        if (string.IsNullOrEmpty(text))
        {
            return LocationInfo.None;
        }

        if (text.Equals("online", StringComparison.OrdinalIgnoreCase) ||
            (text.StartsWith("http", StringComparison.OrdinalIgnoreCase) && OnlineMarkers.Any(m => text.Contains(m, StringComparison.OrdinalIgnoreCase))))
        {
            return LocationInfo.Online with { Raw = text };
        }

        return LocationInfo.FromText(text);
    }
}

/// <summary>
/// Hogeschool Rotterdam room codes:
/// <c>H.3.312</c>, <c>WD.04.002 (Wijnhaven 103)</c>, <c>LZ.04.320</c>, <c>H.5.314-T60</c> (variant suffix),
/// comma-separated lists, <c>ONLINE</c>, and <c>n.v.t.</c> (not applicable → no location).
/// Unrecognised parts are kept as text, so nothing is ever lost.
/// </summary>
public sealed partial class HrLocationParser : ILocationParser
{
    public static HrLocationParser Instance { get; } = new();

    [GeneratedRegex(@"^(?<building>[A-Za-z]{1,4})\.(?<floor>\d{1,2})\.(?<number>\d{1,4})(?:-(?<variant>[A-Za-z0-9]+))?(?:\s*\((?<address>[^()]+)\))?$")]
    private static partial Regex RoomPattern();

    public LocationInfo Parse(string? location)
    {
        var text = location?.Trim();
        if (string.IsNullOrEmpty(text) || IsNotApplicable(text))
        {
            return LocationInfo.None;
        }

        if (text.Equals("ONLINE", StringComparison.OrdinalIgnoreCase))
        {
            return LocationInfo.Online with { Raw = text };
        }

        var rooms = new List<Room>();
        var leftovers = new List<string>();
        var sawOnline = false;
        foreach (var part in SplitParts(text))
        {
            if (part.Equals("ONLINE", StringComparison.OrdinalIgnoreCase))
            {
                sawOnline = true;
            }
            else if (IsNotApplicable(part))
            {
                // ignore
            }
            else if (TryParseRoom(part, out var room))
            {
                rooms.Add(room);
            }
            else
            {
                leftovers.Add(part);
            }
        }

        if (rooms.Count > 0)
        {
            return new LocationInfo { Kind = LocationKind.Rooms, Rooms = rooms, Raw = text };
        }

        if (sawOnline && leftovers.Count == 0)
        {
            return LocationInfo.Online with { Raw = text };
        }

        return leftovers.Count == 0 ? LocationInfo.None : LocationInfo.FromText(text);
    }

    public static bool TryParseRoom(string text, out Room room)
    {
        var match = RoomPattern().Match(text.Trim());
        if (!match.Success)
        {
            room = null!;
            return false;
        }

        var building = match.Groups["building"].Value.ToUpperInvariant();
        var floor = int.Parse(match.Groups["floor"].Value, System.Globalization.CultureInfo.InvariantCulture);
        var number = match.Groups["number"].Value;
        var variant = match.Groups["variant"].Success ? match.Groups["variant"].Value : null;
        var address = match.Groups["address"].Success ? match.Groups["address"].Value.Trim() : null;
        var code = $"{building}.{match.Groups["floor"].Value}.{number}" + (variant is null ? "" : $"-{variant}");

        room = new Room
        {
            Code = code,
            Building = building,
            Floor = floor,
            Number = number,
            Variant = variant,
            Address = address,
        };
        return true;
    }

    /// <summary>"n.v.t." / "nvt" (Dutch for "not applicable"): HR's way of saying there is no room.</summary>
    public static bool IsNotApplicable(string text) =>
        text.Trim().TrimEnd('.').Equals("n.v.t", StringComparison.OrdinalIgnoreCase) ||
        text.Trim().Equals("nvt", StringComparison.OrdinalIgnoreCase);

    /// <summary>Splits on commas (and the escaped "\," some feeds leave in), but not inside parentheses.</summary>
    private static IEnumerable<string> SplitParts(string text)
    {
        var normalized = text.Replace("\\,", ",", StringComparison.Ordinal);
        var depth = 0;
        var start = 0;
        for (var i = 0; i < normalized.Length; i++)
        {
            switch (normalized[i])
            {
                case '(':
                    depth++;
                    break;
                case ')':
                    depth = Math.Max(0, depth - 1);
                    break;
                case ',' or ';' when depth == 0:
                    var part = normalized[start..i].Trim();
                    if (part.Length > 0)
                    {
                        yield return part;
                    }

                    start = i + 1;
                    break;
            }
        }

        var last = normalized[start..].Trim();
        if (last.Length > 0)
        {
            yield return last;
        }
    }
}
