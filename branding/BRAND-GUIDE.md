# OnCue — Brand kit & usage guide

## 1. The logo

**Idea:** a calendar page that rings. It has three parts:
- **Bells** on top: the alarm.
- **A grid of days** in the face: the calendar.
- **A clock hand** that starts on *today* and leaves through the open corner: being on time.

The whole shape is also a **Q**, the "Cue" in OnCue.

**Colour logic:** the *calendar layer* (page + day grid) is Midnight or Paper. The *cue layer* (bells + hand) is always Cue Orange.

| Version | File | Use for |
|---|---|---|
| Horizontal lockup (primary) | `logo/lockups/oncue-horizontal-*.svg` | headers, website, store listings, documents |
| Stacked lockup | `logo/lockups/oncue-stacked-*.svg` | square spaces, splash/onboarding, social avatars |
| Symbol | `logo/symbol/oncue-symbol-*.svg` | app UI, anything ≥ 40 px |
| Symbol – small | `logo/symbol/oncue-symbol-small-*.svg` | 16–40 px: favicons, tab bars, notification icon (drops the day grid) |
| Wordmark | `logo/lockups/oncue-wordmark-*.svg` | only where the symbol already appears nearby |

Each version comes in six colourways:

| Colourway | Use on |
|---|---|
| `color` | light backgrounds |
| `color-reversed` | dark backgrounds |
| `midnight` | single colour, Midnight |
| `cue` | single colour, Cue Orange |
| `black` | single colour, black |
| `white` | single colour, white |

## 2. Clear space & minimum size

**Clear space:** keep a free zone around the logo equal to the **height of the page's header band**, which is about 1/5 of the symbol's height. The zone scales with the logo.

| Version | Screen min | Print min |
|---|---|---|
| Horizontal lockup | 140 px wide | 35 mm wide |
| Symbol (with day grid) | 40 px | 10 mm |
| Symbol – small | 16 px | 5 mm |

## 3. Colour

| Name | HEX | RGB | CMYK (approx.) | Pantone (starting point) | Role |
|---|---|---|---|---|---|
| **Cue Orange** | `#FF4F1A` | 255 79 26 | 0 69 90 0 | Orange 021 C | bells + hand, alarms, "now", primary buttons |
| **Midnight** | `#16142E` | 22 20 46 | 52 57 0 82 | 5255 C | calendar layer, text, app-icon tile |
| **Paper** | `#F7F5F0` | 247 245 240 | 0 1 3 3 | — | light backgrounds |
| Cue Strong | `#C2370F` | 194 55 15 | 0 72 92 24 | — | orange *text* on light backgrounds |
| Dawn | `#FFB38A` | 255 179 138 | 0 30 46 0 | — | soft accent, illustrations |

CMYK and Pantone values are conversions. Confirm them with your printer and a physical Pantone guide before printing.

**Approved logo/background pairs:**
- `color` on Paper or white
- `color-reversed` on Midnight or other dark surfaces
- `white` on Cue Orange
- `black` or `white` single colour when you only have one ink

**Accessibility (checked):**
| Pair | Contrast |
|---|---|
| Midnight on Paper | 16.4:1 |
| Muted text `#5A5868` on Paper | 6.4:1 |
| Cue Strong on Paper | 5.0:1 |
| Cue Orange on Midnight | 5.4:1 |
| Midnight text on a Cue Orange button | 5.4:1 |

Don't put white text on Cue Orange: it only reaches 3.3:1.

All app colours, including a neutral scale, status colours and 8 calendar colours, live in `blazor/wwwroot/brand/brand.css`.

## 4. Typography

| Font | Use |
|---|---|
| **Outfit** SemiBold | wordmark, headings, big clock numbers |
| **Inter** | all UI text; use `font-variant-numeric: tabular-nums` (class `.oc-time`) for times so they don't jump |

Both are SIL Open Font License, free for apps and logos. The font files and licences are in `fonts/` and `blazor/wwwroot/brand/fonts/`. The wordmark in the logo files is already converted to outlines, so it never needs the font installed.

## 5. Icon pack

There are 148 icons (55 from the first kit, 39 redrawn, 15 new and 39 marks) on a 24 px grid with 2 px rounded strokes, matching the round ends of the logo's hand. Sources and single files: `branding/icon-pack-v2/`.
- `icons/svg/`: one file per icon.
- `icons/oncue-icons.svg`: sprite for the app.
- Icons use `currentColor`, so they take the text colour. Add `class="is-accent"` for Cue Orange.
- The calendar icons reuse the logo's day-cell squares.
- **Marks** (`mark-*`) stand for projects and routines. They are duotone: a 20 % tint of `currentColor`, the normal outline, and one detail in `--oc-icon-accent`. In a mark tile the body takes the project colour and the detail is Cue Orange; on an orange tile set `--oc-icon-accent: currentColor`.

```razor
<OcIcon Name="alarm" />
<OcIcon Name="floor" Size="20" Title="Floor" />
<OcIcon Name="mission-shake" Class="is-accent" />
```

### 5b. Motion

Eighteen animated icons, CSS only (`brand/motion/oncue-motion.css`, `OcAnimatedIcon`). The rest state is the static icon, nothing moves unless it is triggered, and reduced motion turns it all off. Rules, names and where to use them: `branding/icon-pack-v2/README.md`.

### 5c. Stopping an alarm

Full-screen moments for the second an alarm is stopped: **Greeting** (sunrise, sun or moon for the time of day, then the orb swallows the screen), **Hush** (the logo's bells ring out and we fly into today's cell), **Tear-off** (the ringing screen flips away like a calendar page) and **Press** (the Stop button pulls into a check). CSS and inline SVG on the brand tokens, the same easings as the icon motion, off with reduced motion. Live preview, markup, timings and GIFs: `branding/stop-animations/`.

## 6. Putting it in the solution

### Shared Razor Class Library (all platforms)
| Kit file(s) | Destination |
|---|---|
| `blazor/wwwroot/brand/` (brand.css, fonts, logo SVGs, icon sprite) | RCL `wwwroot/brand/` |
| `blazor/Components/OcIcon.razor`, `OcLogo.razor` | RCL `Components/` |

Link the stylesheet once in the host page: `<link rel="stylesheet" href="_content/{YourRcl}/brand/brand.css" />`

Set `OcIcon`'s `SpriteUrl` default to `_content/{YourRcl}/brand/icons/oncue-icons.svg`.

Usage:
```razor
<OcLogo Variant="OcLogo.Kind.Horizontal" Height="28" />   @* header *@
<OcLogo Variant="OcLogo.Kind.Small" Height="20" />        @* tab bar / tiny *@
```
`OcLogo` is inline SVG on the theme tokens, so it switches between light and dark automatically.

### .NET MAUI app
Copy `maui/Resources/` and `maui/Platforms/` into the MAUI project. In the `.csproj`, replace the template's `MauiIcon` and `MauiSplashScreen` items with:

```xml
<ItemGroup>
  <!-- Android / Windows / Mac: foreground kept inside Android's adaptive-icon safe zone -->
  <MauiIcon Include="Resources\AppIcon\appicon.svg" ForegroundFile="Resources\AppIcon\appiconfg.svg" Color="#16142E"
            Condition="$([MSBuild]::GetTargetPlatformIdentifier('$(TargetFramework)')) != 'ios'" />
  <!-- iOS: rounded-square mask, so the mark can be larger -->
  <MauiIcon Include="Resources\AppIcon\appicon.svg" ForegroundFile="Resources\AppIcon\appiconfg-ios.svg" Color="#16142E"
            Condition="$([MSBuild]::GetTargetPlatformIdentifier('$(TargetFramework)')) == 'ios'" />
  <MauiSplashScreen Include="Resources\Splash\splash.svg" Color="#16142E" BaseSize="128,128" />
</ItemGroup>
```
If the icon looks too big or small on a device, tune it with `ForegroundScale` on the matching `MauiIcon`.

**Colours.** Merge `Resources/Styles/OnCueColors.xaml` into `App.xaml` for native bits such as the status bar.

**Android notification icon.** Use `Platforms/Android/Resources/drawable/ic_stat_oncue.xml`, a white vector that Android tints itself, with Cue Orange as the notification accent colour. With Plugin.LocalNotification, that's the small-icon name `ic_stat_oncue` plus the colour `#FF4F1A` in the Android options of the request. Check the property names for your plugin version.

### Web (Blazor Web App)
- Copy `web/*` into the web host's `wwwroot/`.
- Paste `web/head-snippet.html` into the `<head>`.
- The PWA manifest is `site.webmanifest`.

### Store & extras
| File | Purpose |
|---|---|
| `app-icons/ios/AppIcon-1024.png` | App Store icon (opaque, no alpha) |
| `app-icons/android/play-store-512.png` | Google Play listing icon |
| `app-icons/android/themed-icon/` | single-colour layer for Android 13+ themed icons |
| `app-icons/ios/AppIcon-dark-1024.png`, `AppIcon-tinted-1024.png` | sources for iOS 18 dark and tinted icons |

`MauiIcon` doesn't generate the extras in the table: the Android themed-icon layer and the iOS dark/tinted variants. Add them by hand (Android: a `<monochrome>` entry in the adaptive icon XML; iOS: the asset catalog) if you want them. Check the current platform docs when you do.

## 7. Don'ts

Don't do any of the following:
- stretch, squash or rotate the logo
- recolour the bells or hand in anything other than Cue Orange (single-colour versions excepted)
- move the hand, remove the bells, or rearrange the parts of a lockup
- add shadows, outlines, gradients or glows
- put the full-colour logo on busy photos (use white or black, or place it on a Midnight tile)
- retype the wordmark in a font: always use the files
- use the full symbol (with day grid) below 40 px: switch to the small version

## 8. Notes

- **Swapping the brand later:** change the palette in `brand.css` and `OnCueColors.xaml`, then replace the SVGs under the same names. Components and app code only use the `--oc-*` tokens and these file names.
- **Trademark:** run a trademark and reverse-image search on the name and mark before launch. A clean design can still collide with an existing mark.
- **White-on-dark versions** look slightly heavier than the dark-on-light ones, an optical effect. That's fine on screens. For large signage, a designer can thin the white artwork a touch.
