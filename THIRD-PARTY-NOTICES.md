# Third-party notices

## Fonts: Inter and Outfit

- Inter: https://github.com/rsms/inter · Outfit: https://github.com/Outfitio/Outfit-Fonts
- Shipped in the OnCue brand kit. Served as woff2 latin / latin-ext subsets (from `@fontsource-variable`).
- Files: `src/OnCue.UI/wwwroot/brand/fonts/`
- Licence: SIL Open Font License 1.1. Full texts in `OFL-Inter.txt` and `OFL-Outfit.txt` next to the fonts.

## Icons

- The app's icon set is entirely OnCue's own (brand kit and icon pack v2, `src/OnCue.UI/wwwroot/brand/icons/oncue-icons.svg`).

## Libraries (NuGet)

- **Ical.Net** (MIT) and its dependency **NodaTime** (Apache 2.0): iCalendar parsing.
- **sqlite-net-pcl** (MIT) with **SQLitePCLRaw** (Apache 2.0): local storage on mobile.
- .NET, ASP.NET Core and .NET MAUI (MIT).

## Sound conversion in the apps: lamejs (M27)

- lamejs 1.2.1, a JavaScript port of the LAME MP3 encoder: https://github.com/zhuker/lamejs (LAME: https://lame.sourceforge.io).
- Licence: GNU Lesser General Public License v3.0 (LGPL-3.0). Full text in `src/OnCue.UI/wwwroot/js/vendor/LICENSE-lamejs.txt`.
- Used **unmodified** as a separate file (`src/OnCue.UI/wwwroot/js/vendor/lame.min.js`), loaded by `js/sounds.js` only when a
  picked video or non-MP3 file is converted. It can be replaced by another build of lamejs with the same API by swapping that file.

## Sounds from a link, on the server only (M27)

Installed into the server's Docker image when it is built (`Dockerfile`), not part of the apps:
- **yt-dlp** (The Unlicense), with its default extras: https://github.com/yt-dlp/yt-dlp
- **FFmpeg** (LGPL-2.1 or later; the Debian/Ubuntu package is built with GPL parts, so GPL-2.0 or later), from the base image's package manager: https://ffmpeg.org
- **Deno** (MIT), from Deno's own image: https://github.com/denoland/deno
