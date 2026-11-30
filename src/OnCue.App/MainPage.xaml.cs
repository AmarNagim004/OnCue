using Microsoft.AspNetCore.Components.WebView;
using OnCue.Services;
using OnCue.UI.Services;

namespace OnCue;

public partial class MainPage : ContentPage
{
    private readonly BackNavigation _back;
    private readonly MauiSystemChrome _chrome;

    public MainPage(BackNavigation back, MauiSystemChrome chrome)
    {
        InitializeComponent();
        _back = back;
        _chrome = chrome;
        _chrome.Attach(this);
    }

    /// <summary>Back: close the top-most sheet / sub-page first; otherwise let the OS handle it.</summary>
    protected override bool OnBackButtonPressed() => _back.TryHandle() || base.OnBackButtonPressed();

    private void OnBlazorWebViewInitialized(object? sender, BlazorWebViewInitializedEventArgs e)
    {
        _chrome.ConfigureWebView(e);
#if ANDROID
        RegisterAndroidBack();
#endif
    }

#if ANDROID
    /// <summary>
    /// BlazorWebView adds its own back callback (WebView history) that runs before <see cref="OnBackButtonPressed"/>,
    /// so with history, back would leave the page while a sheet stays open. Callbacks run last-added-first:
    /// registering ours after the web view's puts open sheets first again.
    /// </summary>
    private void RegisterAndroidBack()
    {
        if (Microsoft.Maui.ApplicationModel.Platform.CurrentActivity is AndroidX.Activity.ComponentActivity activity)
        {
            activity.OnBackPressedDispatcher.AddCallback(activity, new SheetsFirstBackCallback(_back, activity));
        }
    }

    private sealed class SheetsFirstBackCallback(BackNavigation back, AndroidX.Activity.ComponentActivity activity)
        : AndroidX.Activity.OnBackPressedCallback(true)
    {
        public override void HandleOnBackPressed()
        {
            if (back.TryHandle())
            {
                return;
            }

            // Nothing open in the UI: pass the press on (WebView history, then MAUI / the OS).
            Enabled = false;
            try
            {
                activity.OnBackPressedDispatcher.OnBackPressed();
            }
            finally
            {
                Enabled = true;
            }
        }
    }
#endif
}
