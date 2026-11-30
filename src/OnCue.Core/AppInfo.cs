using System.Reflection;

namespace OnCue.Core;

/// <summary>
/// App-wide constants. The display name comes from <c>OnCueAppName</c> in Directory.Build.props,
/// so renaming the app is a one-line change.
/// </summary>
public static class AppInfo
{
    public static string Name { get; } =
        typeof(AppInfo).Assembly
            .GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(a => a.Key == "OnCue.AppName")?.Value
        ?? "OnCue";
}
