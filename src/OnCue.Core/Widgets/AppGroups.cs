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
    /// The candidates, best first: the groups in both signed profiles (the app's and the widget extension's, M26:
    /// with more than one group each side would otherwise take its own first one), the rest of the app's profile,
    /// AltStore's <c>ALTAppGroups</c>, <c>group.{bundle id}</c>, then <see cref="Default"/>. Duplicates, blanks and
    /// wildcards are dropped. The widget extension uses the same order with the profiles swapped (SharedStore.swift).
    /// </summary>
    public static IReadOnlyList<string> Candidates(IEnumerable<string> profileGroups, IEnumerable<string> altStoreGroups, string? bundleId,
        IEnumerable<string>? otherProfileGroups = null)
    {
        var own = profileGroups.Select(g => g.Trim()).ToList();
        var other = (otherProfileGroups ?? []).Select(g => g.Trim()).ToHashSet(StringComparer.Ordinal);
        var all = own.Where(other.Contains).Concat(own).Concat(altStoreGroups);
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
    /// What Settings shows behind the Widgets row's i (M26): the groups each side's profile grants, the group OnCue
    /// writes to, and whether the widgets have that group too. <paramref name="extensionGroups"/> null: there is no
    /// widget extension, or no profile in it (an unsigned build).
    /// </summary>
    public static WidgetGroups Describe(IReadOnlyList<string> appGroups, IReadOnlyList<string>? extensionGroups, string? used) =>
        new(appGroups, extensionGroups, used, used is not null && extensionGroups?.Contains(used, StringComparer.Ordinal) == true);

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

/// <summary>The App Groups of the app and its widget extension, as signed (see <see cref="AppGroups.Describe"/>).</summary>
/// <param name="Shared">The group OnCue writes to is in the widget extension's profile too.</param>
public sealed record WidgetGroups(IReadOnlyList<string> App, IReadOnlyList<string>? Extension, string? Used, bool Shared);
