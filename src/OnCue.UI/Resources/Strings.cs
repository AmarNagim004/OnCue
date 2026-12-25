using System.Globalization;
using System.Resources;

namespace OnCue.UI.Resources;

/// <summary>
/// Marker type for <c>IStringLocalizer&lt;Strings&gt;</c>. Strings live in Strings.resx (English);
/// add Strings.nl.resx for Dutch. Every user-facing string goes through this.
/// </summary>
public sealed class Strings
{
    private static readonly ResourceManager Resources = new("OnCue.UI.Resources.Strings", typeof(Strings).Assembly);

    /// <summary>
    /// For native code that runs outside DI or before it is built (notification channels and actions).
    /// Components use <c>L["Key"]</c>.
    /// </summary>
    public static string Get(string key) => Get(key, CultureInfo.CurrentUICulture);

    /// <summary>In a given language: the server's mails, which are for someone else than the process.</summary>
    public static string Get(string key, CultureInfo culture) => Resources.GetString(key, culture) ?? key;
}
