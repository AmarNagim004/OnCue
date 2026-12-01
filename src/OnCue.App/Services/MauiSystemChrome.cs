using Microsoft.AspNetCore.Components.WebView;
using OnCue.Core.Abstractions;
#if ANDROID
using AndroidX.Core.View;
#elif IOS
using UIKit;
#endif

namespace OnCue.Services;

/// <summary>
/// Native chrome around the BlazorWebView: window background (no white flash), status/navigation bar
/// icon colours following the UI theme, and on Android the system-bar overlap passed to CSS.
/// </summary>
public sealed class MauiSystemChrome : ISystemChrome
{
    private ContentPage? _page;
#pragma warning disable CS0649, CS0067 // Only Android reports overlay insets; iOS uses env(safe-area-inset-*).
    private SafeInsets _insets;

    public event Action? InsetsChanged;
#pragma warning restore CS0649, CS0067

    private bool _isDark;
    private bool _webControlsTheme;
    private bool _watchingSystemTheme;

    public void Attach(ContentPage page)
    {
        _page = page;
        // Until the web UI reports the user's preference, follow the system theme.
        // (Application.Current doesn't exist yet when the page is constructed; AppInfo does.)
        _isDark = Microsoft.Maui.ApplicationModel.AppInfo.Current.RequestedTheme == AppTheme.Dark;
        page.BackgroundColor = _isDark ? BrandColors.SurfaceDark : BrandColors.SurfaceLight;
    }

    /// <summary>Called by the web UI (ThemeService) with the resolved theme; from then on the web decides.</summary>
    public void ApplyTheme(bool isDark)
    {
        _webControlsTheme = true;
        ApplyCore(isDark);
    }

    private void ApplyCore(bool isDark)
    {
        _isDark = isDark;
        MainThread.BeginInvokeOnMainThread(() =>
        {
            if (_page is not null)
            {
                _page.BackgroundColor = isDark ? BrandColors.SurfaceDark : BrandColors.SurfaceLight;
            }

            ApplyBarStyle(isDark);
        });
    }

    public SafeInsets GetOverlayInsets() => _insets;

    public void ConfigureWebView(BlazorWebViewInitializedEventArgs e)
    {
#if ANDROID
        var webView = e.WebView;
        webView.SetBackgroundColor(Android.Graphics.Color.Transparent);
        webView.OverScrollMode = Android.Views.OverScrollMode.Never;
        webView.Settings.SetSupportZoom(false);
        // Follow the system font size (Android WebView ignores it by default).
        webView.Settings.TextZoom = (int)Math.Round(100 * (webView.Resources?.Configuration?.FontScale ?? 1f));
        webView.LayoutChange += (_, _) => UpdateAndroidInsets(webView);
        // The keyboard shows without resizing the edge-to-edge window; global layout fires when IME insets change.
        if (webView.ViewTreeObserver is { } observer)
        {
            observer.GlobalLayout += (_, _) => UpdateAndroidInsets(webView);
        }
#elif IOS
        var webView = e.WebView;
        webView.Opaque = false;
        webView.BackgroundColor = UIColor.Clear;
        webView.ScrollView.BackgroundColor = UIColor.Clear;
        // Let CSS env(safe-area-inset-*) do the padding instead of WebKit's automatic content insets.
        webView.ScrollView.ContentInsetAdjustmentBehavior = UIScrollViewContentInsetAdjustmentBehavior.Never;
#endif
        ApplyBarStyle(_isDark);

        // While the web UI is still booting, keep the native chrome in step with system theme changes.
        if (!_watchingSystemTheme && Application.Current is { } app)
        {
            _watchingSystemTheme = true;
            app.RequestedThemeChanged += (_, args) =>
            {
                if (!_webControlsTheme)
                {
                    ApplyCore(args.RequestedTheme == AppTheme.Dark);
                }
            };
        }
    }

#if ANDROID
    /// <summary>
    /// Android WebView doesn't report system bars through env(safe-area-inset-*). Compute how much of the
    /// status and navigation bars actually overlap the web view (works whether or not MAUI pads the page).
    /// </summary>
    private void UpdateAndroidInsets(Android.Webkit.WebView webView)
    {
        var rootInsets = ViewCompat.GetRootWindowInsets(webView);
        if (rootInsets is null || webView.Height == 0)
        {
            return;
        }

        var bars = rootInsets.GetInsets(WindowInsetsCompat.Type.SystemBars() | WindowInsetsCompat.Type.DisplayCutout());
        var location = new int[2];
        webView.GetLocationInWindow(location);
        var windowHeight = webView.RootView?.Height ?? webView.Height;
        var windowWidth = webView.RootView?.Width ?? webView.Width;
        var density = webView.Resources?.DisplayMetrics?.Density ?? 1f;

        var top = Math.Max(0, bars!.Top - location[1]);
        var bottom = Math.Max(0, location[1] + webView.Height - (windowHeight - bars.Bottom));
        var left = Math.Max(0, bars.Left - location[0]);
        var right = Math.Max(0, location[0] + webView.Width - (windowWidth - bars.Right));
        var ime = rootInsets.IsVisible(WindowInsetsCompat.Type.Ime())
            ? Math.Max(0, location[1] + webView.Height - (windowHeight - rootInsets.GetInsets(WindowInsetsCompat.Type.Ime())!.Bottom))
            : 0;

        var insets = new SafeInsets(top / density, right / density, bottom / density, left / density, ime / density);
        if (insets != _insets)
        {
            _insets = insets;
            InsetsChanged?.Invoke();
        }
    }

    private static void ApplyBarStyle(bool isDark)
    {
        var window = Microsoft.Maui.ApplicationModel.Platform.CurrentActivity?.Window;
        if (window?.DecorView is null)
        {
            return;
        }

        var controller = WindowCompat.GetInsetsController(window, window.DecorView);
        if (controller is null)
        {
            return;
        }

        controller.AppearanceLightStatusBars = !isDark;
        controller.AppearanceLightNavigationBars = !isDark;
    }
#elif IOS
    private static void ApplyBarStyle(bool isDark)
    {
        // Overriding the window's interface style flips the status bar and system UI to match. During start-up there
        // may be no window yet (Platform.GetCurrentUIViewController() throws then, which crashed the app at launch);
        // the theme is applied again once the web UI has booted.
        foreach (var window in AppWindows())
        {
            window.OverrideUserInterfaceStyle = isDark ? UIUserInterfaceStyle.Dark : UIUserInterfaceStyle.Light;
        }
    }

    /// <summary>The app's windows, found through its connected scenes (scene lifecycle).</summary>
    private static IEnumerable<UIWindow> AppWindows() =>
        UIApplication.SharedApplication.ConnectedScenes.ToArray()
            .OfType<UIWindowScene>()
            .SelectMany(scene => scene.Windows);
#else
    private static void ApplyBarStyle(bool isDark)
    {
    }
#endif
}
