# Third-party notices

## Fonts: Inter and Outfit

- Inter: https://github.com/rsms/inter · Outfit: https://github.com/Outfitio/Outfit-Fonts
- Shipped in the OnCue brand kit. Served as woff2 latin / latin-ext subsets (from `@fontsource-variable`).
- Files: `src/OnCue.UI/wwwroot/brand/fonts/`
- Licence: SIL Open Font License 1.1. Full texts in `OFL-Inter.txt` and `OFL-Outfit.txt` next to the fonts.

## Icons

- The app's icon set is OnCue's own (brand kit, `src/OnCue.UI/wwwroot/brand/icons/oncue-icons.svg`).
- A handful of icons the kit doesn't cover come from **Lucide** (https://lucide.dev, `lucide-static` 1.84.0):
  sparkles, palette, external-link, smartphone, monitor-smartphone, arrow-left, clipboard-paste, briefcase, keyboard,
  user, log-out, cloud, mail, lock, server, folder, star, inbox, thumbtack (Lucide "pin")
  (`src/OnCue.UI/Components/Icons/IconData.cs`). Licence: ISC.

> ISC License
>
> Copyright (c) for portions of Lucide are held by Cole Bemis 2013-2022 as part of Feather (MIT). All other copyright
> (c) for Lucide are held by Lucide Contributors 2022.
>
> Permission to use, copy, modify, and/or distribute this software for any purpose with or without fee is hereby
> granted, provided that the above copyright notice and this permission notice appear in all copies.
>
> THE SOFTWARE IS PROVIDED "AS IS" AND THE AUTHOR DISCLAIMS ALL WARRANTIES WITH REGARD TO THIS SOFTWARE INCLUDING ALL
> IMPLIED WARRANTIES OF MERCHANTABILITY AND FITNESS. IN NO EVENT SHALL THE AUTHOR BE LIABLE FOR ANY SPECIAL, DIRECT,
> INDIRECT, OR CONSEQUENTIAL DAMAGES OR ANY DAMAGES WHATSOEVER RESULTING FROM LOSS OF USE, DATA OR PROFITS, WHETHER IN
> AN ACTION OF CONTRACT, NEGLIGENCE OR OTHER TORTIOUS ACTION, ARISING OUT OF OR IN CONNECTION WITH THE USE OR
> PERFORMANCE OF THIS SOFTWARE.

## Libraries (NuGet)

- **Ical.Net** (MIT) and its dependency **NodaTime** (Apache 2.0): iCalendar parsing.
- **sqlite-net-pcl** (MIT) with **SQLitePCLRaw** (Apache 2.0): local storage on mobile.
- .NET, ASP.NET Core and .NET MAUI (MIT).
