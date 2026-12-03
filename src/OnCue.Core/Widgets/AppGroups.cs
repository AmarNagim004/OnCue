using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace OnCue.Core.Widgets;

/// <summary>
/// Which App Group the iPhone app and its widget extension share (M25, DECISIONS §33). OnCue asks for
/// <see cref="Default"/>, but a sideloading tool signs it with the person's own Apple ID and may rename the group
/// (a team id appended, or one named after a changed bundle id). What it really granted is in the signed profile
/// each bundle carries (<c>embedded.mobileprovision</c>), so that comes first. The widget extension looks the group up
/// in the same order (SharedStore.swift).
/// </summary>
public static class AppGroups
{
    public const string Default = "group.com.oncue.app";

    private const string GroupsKey = "com.apple.security.application-groups";

    /// <summary>
    /// The candidates, best first: the groups in the signed profile, AltStore's <c>ALTAppGroups</c>,
    /// <c>group.{bundle id}</c>, then <see cref="Default"/>. Duplicates and blanks are dropped.
    /// </summary>
    public static IReadOnlyList<string> Candidates(IEnumerable<string> profileGroups, IEnumerable<string> altStoreGroups, string? bundleId)
    {
        var all = profileGroups.Concat(altStoreGroups);
        if (!string.IsNullOrWhiteSpace(bundleId))
        {
            all = all.Append($"group.{bundleId}");
        }

        return all.Append(Default)
            .Select(g => g.Trim())
            .Where(g => g.Length > 0 && !g.Contains('*', StringComparison.Ordinal))
            .Distinct(StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>
    /// The App Groups a provisioning profile grants (its <c>Entitlements</c>). The file is a signed envelope around
    /// an XML property list; anything unreadable gives none.
    /// </summary>
    public static IReadOnlyList<string> FromProfile(ReadOnlySpan<byte> profile)
    {
        var start = profile.IndexOf("<?xml"u8);
        if (start < 0)
        {
            return [];
        }

        var rest = profile[start..];
        var end = rest.IndexOf("</plist>"u8);
        if (end < 0)
        {
            return [];
        }

        try
        {
            var xml = Encoding.UTF8.GetString(rest[..(end + "</plist>"u8.Length)]);
            var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null };
            using var reader = XmlReader.Create(new StringReader(xml), settings);
            var root = XDocument.Load(reader).Root?.Element("dict");
            var groups = ValueOf(ValueOf(root, "Entitlements"), GroupsKey);
            return groups?.Name.LocalName == "array"
                ? groups.Elements("string").Select(s => s.Value.Trim()).Where(s => s.Length > 0).ToList()
                : [];
        }
        catch (XmlException)
        {
            return [];
        }
    }

    /// <summary>The element after <c>&lt;key&gt;name&lt;/key&gt;</c> in a plist dict.</summary>
    private static XElement? ValueOf(XElement? dict, string key) =>
        dict?.Name.LocalName != "dict"
            ? null
            : dict.Elements("key").FirstOrDefault(k => k.Value == key)?.ElementsAfterSelf().FirstOrDefault();
}
