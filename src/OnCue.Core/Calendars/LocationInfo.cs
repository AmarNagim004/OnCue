namespace OnCue.Core.Calendars;

public enum LocationKind
{
    /// <summary>No location, or explicitly "not applicable" (HR: "n.v.t.").</summary>
    None,
    Online,
    /// <summary>One or more recognised rooms with building / floor.</summary>
    Rooms,
    /// <summary>Free text we couldn't structure; shown as-is.</summary>
    Text,
}

/// <summary>A parsed room, e.g. "WD.04.002 (Wijnhaven 103)" → building WD, floor 4, number 002.</summary>
public sealed record Room
{
    /// <summary>The room code as shown to the user, including any variant suffix (e.g. "H.5.314-T60").</summary>
    public required string Code { get; init; }

    public string? Building { get; init; }

    /// <summary>Floor number; 0 = ground floor. Null when unknown.</summary>
    public int? Floor { get; init; }

    public string? Number { get; init; }

    /// <summary>Suffix after "-" (e.g. "T60"); shown but ignored for the floor.</summary>
    public string? Variant { get; init; }

    /// <summary>Street address when the feed includes one, e.g. "Wijnhaven 103".</summary>
    public string? Address { get; init; }
}

public sealed record LocationInfo
{
    public static LocationInfo None { get; } = new() { Kind = LocationKind.None };

    public static LocationInfo Online { get; } = new() { Kind = LocationKind.Online };

    public required LocationKind Kind { get; init; }

    public IReadOnlyList<Room> Rooms { get; init; } = [];

    /// <summary>The original LOCATION text (for Text kind and for search).</summary>
    public string? Raw { get; init; }

    public static LocationInfo FromText(string text) => new() { Kind = LocationKind.Text, Raw = text };
}
