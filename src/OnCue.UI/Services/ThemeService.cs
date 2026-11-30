using Microsoft.JSInterop;
using OnCue.Core.Abstractions;

namespace OnCue.UI.Services;

public enum ThemePreference
{
    System,
    Light,
    Dark,
}

/// <summary>
/// Light / dark / follow-system. The preference is applied before first paint by js/boot.js;
/// this service reads it, changes it, and keeps native chrome (status bar icons) in sync.
/// </summary>
public sealed class ThemeService(UiInterop ui, ISystemChrome chrome) : IDisposable
{
    private DotNetObjectReference<ThemeService>? _self;

    public ThemePreference Preference { get; private set; } = ThemePreference.System;

    public bool IsDark { get; private set; }

    public event Action? Changed;

    public async Task InitializeAsync()
    {
        if (_self is not null)
        {
            return;
        }

        _self = DotNetObjectReference.Create(this);
        Preference = Parse(await ui.InvokeAsync<string>("getThemePref"));
        Apply(await ui.InvokeAsync<string>("getResolvedTheme"));
        await ui.InvokeVoidAsync("watchTheme", _self);
    }

    public async Task SetAsync(ThemePreference preference)
    {
        Preference = preference;
        var resolved = await ui.InvokeAsync<string>("setThemePref", preference.ToString().ToLowerInvariant());
        Apply(resolved);
    }

    [JSInvokable]
    public void OnThemeChanged(string resolved) => Apply(resolved);

    private void Apply(string resolved)
    {
        IsDark = resolved == "dark";
        chrome.ApplyTheme(IsDark);
        Changed?.Invoke();
    }

    private static ThemePreference Parse(string? value) => value switch
    {
        "light" => ThemePreference.Light,
        "dark" => ThemePreference.Dark,
        _ => ThemePreference.System,
    };

    public void Dispose() => _self?.Dispose();
}
