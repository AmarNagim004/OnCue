# Branding

OnCue uses the **OnCue brand kit**. The kit's own usage guide (logo rules, colours, contrast, don'ts) is in
[`branding/BRAND-GUIDE.md`](branding/BRAND-GUIDE.md), and its visual boards are in `branding/*.png`.
This file explains where each kit asset lives in the solution and how to swap the brand later.

Rule of thumb: **components and app code only use semantic tokens (`--color-*`) and the asset file names
below.** To rebrand, change the palette and replace the files under the same names.

## Where things live

| What | File(s) | Used by |
|---|---|---|
| **Palette, fonts, theme base** | `src/OnCue.UI/wwwroot/brand/brand.css` (`--oc-*` tokens, from the kit) | Everything. `css/tokens.css` maps it to the app's semantic `--color-*` tokens. The MAUI build reads `--oc-midnight`, `--oc-paper` and `--oc-n-950` from it for native colours. |
| **Fonts** | `src/OnCue.UI/wwwroot/brand/fonts/` (Inter + Outfit as woff2 latin / latin-ext subsets, plus OFL licences) | `brand.css` `@font-face` |
| **Logo (in app)** | `src/OnCue.UI/Components/OcLogo.razor` (inline SVG on theme tokens: flips for light/dark) | Sidebar, onboarding, gallery |
| **Logo files** | `src/OnCue.UI/wwwroot/brand/logo/*.svg` (symbol, small, horizontal; `color` + `color-reversed`) | Boot splash, anywhere an `<img>` is needed |
| **Icons** | `src/OnCue.UI/wwwroot/brand/icons/oncue-icons.svg` (55-icon sprite) | `OcIcon` via `IconSprite` (inlined once per page) |
| **Icon gaps** | `src/OnCue.UI/Components/Icons/IconData.cs` → `Fallback` (Lucide, same grid and stroke) | Only for icons the kit doesn't have: sparkles, palette, external-link, smartphone, monitor-smartphone, arrow-left, clipboard-paste |
| **App icon** | `src/OnCue.App/Resources/AppIcon/appicon.svg` (tile), `appiconfg.svg` (Android, safe zone), `appiconfg-ios.svg` (iOS) | `MauiIcon` (tile colour = `--oc-midnight`) |
| **Splash** | `src/OnCue.App/Resources/Splash/splash.svg` | `MauiSplashScreen` (background = `--oc-midnight`) |
| **Notification icon** | `src/OnCue.App/Platforms/Android/Resources/drawable/ic_stat_oncue.xml` and `values/colors.xml` (`oncue_notification`) | Reminders and alarms (milestones 4–5) |
| **Web icons + manifest** | `src/OnCue.Web/wwwroot/` (`favicon.ico/.svg`, `favicon-16/32/48.png`, `icon-192/512.png`, `maskable-512.png`, `apple-touch-icon.png`, `site.webmanifest`) | `App.razor` `<head>` |
| **Store assets** | `branding/store/` (iOS 1024 incl. dark/tinted, Play 512) | App Store / Play listings |
| **Android themed icon** | `branding/android-themed-icon/` (monochrome layer) | To be wired into the adaptive icon (milestone 7) |
| **App name** | `Directory.Build.props` → `<OnCueAppName>` | Home-screen label, window title, `<title>`, `AppInfo.Name`. Also in `site.webmanifest` (`name`, `short_name`). |

## Brand rules the code enforces

- **Cue Orange (`--oc-cue`) is the one accent.** Primary buttons, the floating "+" button, the "now" state, alarms and room pills use it.
- **Text on orange is Midnight**, never white (white only reaches 3.3:1). `--color-on-primary` = `--oc-on-accent`.
- **Orange text** on light surfaces uses Cue Strong (`--color-primary-text` = `--oc-accent-text`).
- **Logo:** no shadows, glows or gradients on it. Below 40 px, `OcLogo` automatically switches to the small cut (no day grid).
- **Headings and big numbers** use Outfit (`--font-display`). UI text uses Inter with tabular figures for times.

## Swapping the brand later

1. Replace the palette values in `brand.css`, keeping the `--oc-*` names. Also update `Platforms/Android/Resources/values/colors.xml`.
2. Replace the SVGs and PNGs listed above **under the same names**. In `OcLogo.razor`, swap the three path sets.
3. Replace the sprite `oncue-icons.svg`, keeping the `oc-{name}` ids. The icon gallery at `/dev/components` (Debug builds) shows every icon.
4. If the app name changes: update `Directory.Build.props` and `site.webmanifest`. Before the first store upload, also change `<ApplicationId>` in `src/OnCue.App/OnCue.App.csproj` (currently `com.oncue.app`), because store bundle IDs can't change after publishing.
5. Re-check contrast for text on the new accent (≥ 4.5:1) before shipping.
