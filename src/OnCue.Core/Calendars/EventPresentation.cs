using OnCue.Core.Calendars.Parsing;

namespace OnCue.Core.Calendars;

/// <summary>What an event looks like once the user's overlay is applied (online, room/floor overrides).</summary>
public static class EventPresentation
{
    /// <summary>
    /// Online on the event (true or false) wins, then online on the series; then <see cref="Location(CalendarEvent, EventOverlay?)"/>.
    /// A room override stays underneath, for when it's switched back to in person.
    /// </summary>
    public static LocationInfo Location(CalendarEvent e, EventOverlay? overlay, SeriesOverlay? series)
    {
        if (IsMarkedOnline(overlay, series))
        {
            return LocationInfo.Online with { Raw = e.Location.Raw };
        }

        return Location(e, overlay);
    }

    /// <summary>The user said this event is online, on the event itself or on its series.</summary>
    public static bool IsMarkedOnline(EventOverlay? overlay, SeriesOverlay? series) =>
        overlay?.Online ?? series?.Online ?? false;

    /// <summary>
    /// The location to show and to put in reminders. A room override replaces the feed's rooms (its floor comes
    /// from the floor override, or is parsed from an HR-style code). A floor override alone corrects the floor of
    /// a single-room event.
    /// </summary>
    public static LocationInfo Location(CalendarEvent e, EventOverlay? overlay)
    {
        if (overlay is null || (overlay.RoomOverride is null && overlay.FloorOverride is null))
        {
            return e.Location;
        }

        if (!string.IsNullOrWhiteSpace(overlay.RoomOverride))
        {
            var code = overlay.RoomOverride.Trim();
            if (code.Equals("online", StringComparison.OrdinalIgnoreCase))
            {
                return LocationInfo.Online with { Raw = code };
            }

            var room = HrLocationParser.TryParseRoom(code, out var parsed)
                ? parsed with { Floor = overlay.FloorOverride ?? parsed.Floor }
                : new Room { Code = code, Floor = overlay.FloorOverride };
            return new LocationInfo { Kind = LocationKind.Rooms, Rooms = [room], Raw = code };
        }

        if (e.Location.Kind == LocationKind.Rooms && e.Location.Rooms.Count == 1)
        {
            return e.Location with { Rooms = [e.Location.Rooms[0] with { Floor = overlay.FloorOverride }] };
        }

        return e.Location;
    }
}
