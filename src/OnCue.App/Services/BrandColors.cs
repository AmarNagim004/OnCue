using System.Reflection;

namespace OnCue.Services;

/// <summary>Native colours, derived at build time from brand.css (see Directory.Build.props and OnCue.App.csproj).</summary>
internal static class BrandColors
{
    public static Color SurfaceLight { get; } = Read("OnCue.BrandSurfaceLight", "#F4F4F8");

    public static Color SurfaceDark { get; } = Read("OnCue.BrandSurfaceDark", "#0B0B0E");

    /// <summary>Cue Orange as <c>#RRGGBB</c> (iOS system alarms).</summary>
    public static string AccentHex { get; } = ReadHex("OnCue.BrandAccent", "#FF4F1A");

    /// <summary>Midnight as <c>#RRGGBB</c>: text on Cue Orange (iOS system alarm buttons).</summary>
    public static string InkHex { get; } = ReadHex("OnCue.BrandInk", "#16142E");

    private static Color Read(string key, string fallback) => Color.FromArgb(ReadHex(key, fallback));

    private static string ReadHex(string key, string fallback) =>
        typeof(BrandColors).Assembly
            .GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(a => a.Key == key)?.Value is { Length: 7 } hex ? hex : fallback;
}
