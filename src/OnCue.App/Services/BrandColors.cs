using System.Reflection;

namespace OnCue.Services;

/// <summary>Native window colours, derived at build time from brand.css (see OnCue.App.csproj).</summary>
internal static class BrandColors
{
    public static Color SurfaceLight { get; } = Read("OnCue.BrandSurfaceLight", "#F4F4F8");

    public static Color SurfaceDark { get; } = Read("OnCue.BrandSurfaceDark", "#0B0B0E");

    private static Color Read(string key, string fallback) =>
        Color.FromArgb(typeof(BrandColors).Assembly
            .GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(a => a.Key == key)?.Value ?? fallback);
}
