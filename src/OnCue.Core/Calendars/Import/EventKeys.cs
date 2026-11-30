using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace OnCue.Core.Calendars.Import;

/// <summary>Builds the identity keys that match events between syncs (see <see cref="IdentityStrategy"/>).</summary>
public static class EventKeys
{
    public static string Uid(string uid) => $"u:{uid}";

    public static string UidOccurrence(string uid, DateTimeOffset originalStart) =>
        $"u:{uid}|{originalStart.UtcDateTime.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture)}";

    public static string UidOccurrence(string uid, DateOnly originalDate) =>
        $"u:{uid}|{originalDate.ToString("yyyyMMdd", CultureInfo.InvariantCulture)}";

    public static string Composite(string title, DateTimeOffset start, string? courseCode) =>
        $"c:{NormalizeTitle(title)}|{start.UtcDateTime.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture)}|{courseCode}";

    public static string Composite(string title, DateOnly date, string? courseCode) =>
        $"c:{NormalizeTitle(title)}|{date.ToString("yyyyMMdd", CultureInfo.InvariantCulture)}|{courseCode}";

    public static string SeriesFromUid(string uid) => $"u:{uid}";

    public static string SeriesFromTitle(string title, string? courseCode) => $"c:{NormalizeTitle(title)}|{courseCode}";

    public static string NormalizeTitle(string title) =>
        string.Join(' ', title.Trim().ToLowerInvariant().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    /// <summary>Short, non-reversible tag for logs and warnings.</summary>
    public static string Hash(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return "-";
        }

        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(value));
        return Convert.ToHexString(bytes, 0, 4).ToLowerInvariant();
    }
}
