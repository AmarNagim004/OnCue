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
    public static string Get(string key) => Resources.GetString(key, CultureInfo.CurrentUICulture) ?? key;
}
