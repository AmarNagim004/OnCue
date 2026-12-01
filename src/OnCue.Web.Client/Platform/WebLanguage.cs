using Microsoft.JSInterop;
using OnCue.Core.Abstractions;
using OnCue.Core.Localization;

namespace OnCue.Web.Client.Platform;

/// <summary>The language choice in localStorage (<c>window.ocLang</c> in boot.js), read synchronously at start-up.</summary>
internal sealed class WebLanguageStore(IJSRuntime js) : ILanguageStore
{
    private IJSInProcessRuntime Js => (IJSInProcessRuntime)js;

    public string? Saved => Js.Invoke<string?>("ocLang.get");

    public void Save(string? code) => Js.InvokeVoid("ocLang.set", code);

    public void RefreshNativeTexts()
    {
    }

    /// <summary>The browser's first preferred language.</summary>
    public System.Globalization.CultureInfo? Device => LanguageChoice.FromTag(Js.Invoke<string?>("ocLang.device"));
}
