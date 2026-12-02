# Agent instructions: icon pack v2 + motion

Source: `branding/icon-pack-v2/` (read `README.md` there first; open `preview.html` to see everything).
Work as one milestone and follow CLAUDE.md's working rules: build Android, iOS and web, `dotnet test`, CHANGELOG entry, device checklist, DECISIONS entry.
Copy the `integration/` files byte for byte (`cp` / `Copy-Item`, **not** a `Get-Content | Set-Content` round trip: `MarkIcons.cs` holds emoji and must stay BOM-less UTF-8, see CLAUDE.md gotchas).
**There are no new user-facing strings.** Mark buttons use the emoji as their `aria-label`, so nothing goes into `Strings.resx` / `Strings.nl.resx`.

---

## 1. Sprite and icon list (every icon becomes OnCue's own)

1. Copy `branding/icon-pack-v2/oncue-icons.svg` over `src/OnCue.UI/wwwroot/brand/icons/oncue-icons.svg`. It's still the embedded resource `oncue-icons.svg` that `IconSprite` inlines, so no csproj change.
2. Replace `src/OnCue.UI/Components/Icons/IconData.cs` with `integration/IconData.cs`. It only has `Sprite` (148 names); **`Fallback` is gone**.
3. In `OcIcon.razor`, delete the `else if (IconData.Fallback…)` branch and update the header comment ("148 icons; marks are `mark-*`").
4. `THIRD-PARTY-NOTICES.md`: remove the Lucide section; the icon set is entirely OnCue's own now.
5. Check: every `Icon="…"` / `Name="…"` used in the UI exists in `IconData.Sprite`. All 39 former fallbacks kept their names, so nothing should be missing. Add a unit test that reads the embedded sprite and checks every name in `IconData.Sprite` has a `<symbol id="oc-{name}">`, so the list and the sprite can't drift apart.

## 2. Motion stylesheet + animated icon component

1. Copy `motion/oncue-motion.css` to `src/OnCue.UI/wwwroot/brand/motion/oncue-motion.css`.
2. Link it right after `brand.css` in **both** hosts:
   - `src/OnCue.App/wwwroot/index.html`: `<link rel="stylesheet" href="_content/OnCue.UI/brand/motion/oncue-motion.css" />`
   - `src/OnCue.Web/Components/App.razor`: `<link rel="stylesheet" href="@Assets["_content/OnCue.UI/brand/motion/oncue-motion.css"]" />`
3. In `css/tokens.css`, point the motion easings at the existing tokens (so reduced-motion and the `linear()` springs apply):
   ```css
   :root { --oca-out: var(--ease-out); --oca-bounce: var(--ease-spring-bouncy); --oca-inout: var(--ease-in-out); }
   ```
4. Add `integration/AnimatedIconData.cs` and `integration/OcAnimatedIcon.razor` to `src/OnCue.UI/Components/Icons/` (the namespace is already in `_Imports.razor`).
5. Usage:
   ```razor
   <OcAnimatedIcon Name="alarm-ring" Size="34" Loop="true" />          @* loops while Loop is true *@
   <OcAnimatedIcon Name="check-draw" Size="18" PlayKey="@toast.Id" />  @* plays once per PlayKey value; loop icons play one cycle *@
   <OcAnimatedIcon Name="tab-plan" Size="24" />                         @* tab icons play when their NavLink is .active *@
   ```
   The component renders `class="oc-anim oc-icon …"`, so existing `.oc-icon` rules (tab bar colour/scale, tones) still apply.
   **Gotcha:** `PlayKey` restarts the animation through `@key`. Pass a value that changes per event (a counter, a toast id), not a bool that flips back.

## 3. Tab bar and sidebar

1. `Layout/NavItems.cs`: add an `AnimatedIcon` to the record and switch Plan to the new `plan` icon:
   ```csharp
   internal sealed record NavItem(string Href, string Icon, string AnimatedIcon, string LabelKey, NavLinkMatch Match = NavLinkMatch.Prefix);
   new("", "today", "tab-today", "Nav_Today", NavLinkMatch.All),
   new("calendar", "calendar", "tab-calendar", "Nav_Calendar"),
   new("plan", "plan", "tab-plan", "Nav_Plan"),
   new("alarms", "alarm", "tab-alarms", "Nav_Alarms"),
   new("settings", "settings", "tab-settings", "Nav_Settings"),
   ```
2. `Layout/TabBar.razor`: `<OcAnimatedIcon Name="@item.AnimatedIcon" Size="24" />` instead of `OcIcon`. `Layout/SideNav.razor`: the same at `Size="20"`.
   There's nothing else to wire: `NavLink` adds `.active`, and `oncue-motion.css` plays `.active .oc-anim[data-play=active]`. Check that the scoped `:active` press scale on `.oc-icon` still works.
3. `PlanFormat.LaneIcon` and other `list-checks` uses stay as they are. Only the tab changes to `plan`.

## 4. Plan: emoji → marks

The emoji stays the stored value. **No model, sync or migration change.**

1. Add `integration/MarkIcons.cs` to `src/OnCue.UI/Components/Icons/` and `integration/OcMark.razor` to `src/OnCue.UI/Components/Plan/`.
2. Replace the text mark with `<OcMark Emoji="…" Name="…" />` **inside the existing span** (the span keeps its size, radius and tint) in:
   - `Components/Plan/OcProjectTile.razor`, `OcPlanDay.razor`, `OcEventTasks.razor`, `OcRoutineCard.razor`, `OcTaskCapture.razor` (3×: `oc-capture-proj-mark`, `task-project-mark`, `oc-capture-chip-mark`), `ProjectEditorSheet.razor` (hero `oc-project-mark--xl`)
   - `Layout/RoutineSheet.razor`, `Layout/TaskDetailSheet.razor`
   - `Pages/Plan/PlanPage.razor` (`plan-view-mark`, `plan-view-head-mark`, routine marks), `ProjectPage.razor` (`project-hero-mark`), `RoutinePage.razor`
   - e.g. `<span class="oc-project-mark" aria-hidden="true"><OcMark Emoji="@p.Emoji" Name="@p.Name" /></span>`
   - **Keep text in `NotePage.razor`'s `<option>`.** Native options can't hold SVG, so leave `PlanFormat.Mark(p)` there.
3. Pickers (`ProjectEditorSheet.razor` and `RoutinePage.razor`): render each choice as `<OcMark Emoji="@emoji" Name="" />` inside the `project-emoji-item` button and add `aria-label="@emoji"`. Keep the letter choice and the "own emoji" input as they are: an emoji the map doesn't know renders as text.
4. `Services/PlanFormat.cs`: offer the extra marks too (same order the boards use):
   ```csharp
   ProjectEmoji = ["📚","💼","🧪","💻","📊","✍️","🎓","🧠","🎨","🏗️","📈","🗂️","🚀","🔬","📝","🌱","🎵","🌍","📷","🎮","💰","❤️"];
   RoutineEmoji = ["☀️","🎒","💼","🏃","🍳","🌙","🧹","💊","📦","🚲","☕","✅","🏋️","💧","🐾","🛍️","🏠","✈️"];
   ```
   Fix the comment on `Mark()` ("emoji or letter; the UI draws known emoji as OnCue marks via OcMark").
5. `Pages/Plan/PlanPage.razor` starters: replace 📚 📝 🎒 with `<OcIcon Name="mark-books" Size="28" Class="oc-mark-icon" />`, `mark-note` and `mark-backpack`.
6. `wwwroot/css/plan.css`, under "Marks":
   ```css
   .oc-mark-icon { width: 1.15em; height: 1.15em; --oc-icon-accent: var(--oc-cue); }   /* sizes from the mark's font-size, like the emoji did */
   .plan-starter-icon { color: color-mix(in srgb, var(--pc) 70%, var(--color-text)); }
   .plan-starter-icon .oc-mark-icon { width: 28px; height: 28px; }
   .project-emoji-item .oc-mark-icon { width: 24px; height: 24px; }
   .project-emoji-item { color: color-mix(in srgb, var(--pc) 70%, var(--color-text)); }
   ```
   Tune `1.15em` by eye on the 36 px tile, the 76 px editor hero and the small capture chips; the marks should fill about 60 % of their tile. If a project uses the orange calendar colour (`cal-1`), set `--oc-icon-accent: currentColor` on that tile so the detail stays visible.
7. Tests (Core stays untouched): a UI-side unit test for `MarkIcons.For` covering emoji with and without U+FE0F, an unknown emoji (null) and whitespace.

## 5. Where the animations go

Do these in order of value. Each change is small.

| Where | File | Change |
|---|---|---|
| **Boot splash** | `OnCue.App/wwwroot/index.html`, `OnCue.Web/Components/App.razor` | Copy `integration/oncue-symbol-animated-color.svg` and `…-reversed.svg` to `wwwroot/brand/logo/` and use them as the two `<img>` sources. In `base.css`, **remove `animation: oc-boot-pulse`** from `.oc-boot img` (the SVG animates itself: intro, then the bells keep ringing). It also works in `<img>`, so there's no JS. |
| **Welcome** | `Pages/WelcomePage.razor` | `OcLogo Height="112"` → `<OcAnimatedIcon Name="logo-intro" Size="112" PlayKey="1" />` on the first step |
| **Ringing screen** | `Pages/RingingPage.razor(.css)` | `ring-bell-icon`: `OcIcon alarm` → `<OcAnimatedIcon Name="alarm-ring" Size="34" Loop="true" />` and **remove `ring-wiggle`** from that span (no double shake). Snooze button: `snooze` loop while a snooze is counting. Done state: `ring-done-check` → `check-draw` with a PlayKey. |
| **Shake mission** | `Components/Missions/OcMotionMission.razor` | `mission-shake` loop while waiting for shakes |
| **Tab bar** | see §3 | |
| **Toasts** | `Components/OcToastHost.razor` | success icon → `<OcAnimatedIcon Name="check-draw" Size="18" PlayKey="@toast.Id" />` |
| **Sync** | `TodayPage` refresh button, `CalendarDetailPage` "Sync now", `AccountPage` sync row, `OcPullToRefresh` disc | `sync` with `Loop="@Sync.IsAnySyncing"` (or per source). Remove `oc-spin` / `.is-spinning` on those icons so they don't spin twice. |
| **First sync / import** | `Pages/Calendars/AddLinkPage`, `AddFilePage`, `AddHrPage` busy states | `logo-loader` at 56–72 px with `Loop="true"` instead of a spinner while the first fetch runs |
| **Next up** | `Components/OcNextUpCard.razor` | `countdown` loop when it starts in ≤ 15 min, static otherwise |
| **Wake-up** | `AlarmsPage` promo, `WakeUpPage` status, Today's "Tomorrow · first class" card | `sunrise` with `PlayKey` on first render (one cycle), not looping |
| **Reminders** | reminder toggles (event editor, `RemindersPage`) | `bell-ring` with a PlayKey counter that goes up when switched **on** |
| **Alarm toggle** | `AlarmsPage` rows | `alarm-ring` one cycle (PlayKey) when an alarm is switched on |
| **Plan** | `OcProjectTasks` "all done", Today "day free", `CalendarPage` "day free" | `sparkles` loop (gentle; it's the "nothing to do" moment) |
| **Celebrate** | project reaches 100 %, `OcSprintPanel` close sprint, last task of the day ticked in `OcPlanDay` | `celebrate` with a PlayKey, plus `Haptics.Play(HapticKind.Success)` |
| **Delete** | `OcSwipeRow` delete action, delete buttons in sheets | `trash` with a PlayKey that goes up when the swipe passes the delete threshold |

## 6. App motion that isn't an icon (CSS only, optional, do last)

Keep these subtle and inside the existing tokens (`--dur-*`, `--ease-*`). Each must respect reduced motion (base.css already zeroes the durations).
- **"Now" pulse:** the orange "NEXT UP · IN 12 MIN" label on `OcNextUpCard` and the now-line dot on the timelines get a soft ring that expands and fades every 2.4 s while the event is ≤ 15 min away.
- **Progress fills:** project tile and sprint progress bars grow from 0 on first render (`transform: scaleX()` + `--ease-spring`). Project tiles already stagger with `--i`; keep the marks' `oc-pop` on mount.
- **Countdown digits:** when the minutes change, the new number slides up 6 px and fades in (`@key` on the number + `oc-rise`).
- **Ringing background:** reuse `ring-breathe` for a slow Cue Orange radial glow behind the clock, like in `branding/oncue-in-use.png`.

## 7. Docs and checks

- `branding/BRAND-GUIDE.md` §5: update the count (148 = 55 + 39 + 15 + 39 marks), describe the marks (duotone, one Cue-Orange detail through `--oc-icon-accent`) and add a §5b "Motion" pointing to `branding/icon-pack-v2/README.md`.
- CLAUDE.md, Branding section: "Icons: `IconData.Sprite` only (no third-party fallbacks); new icons are drawn in `branding/icon-pack-v2/source/icons_ui.py` and rebuilt with `build.py`. Animated icons: `OcAnimatedIcon` + `oncue-motion.css`; the rest state must equal the static icon (run `source/qa_endstate.py`)."
- DECISIONS.md: why marks keep the emoji as stored data (no migration, old clients and sync unaffected) and why motion is pure CSS (works in `<img>`, WebViews and reduced motion, no JS interop).
- Device checklist `docs/test-checklists/`: boot splash on Android and iOS (light + dark); the tab bar plays once per tap and not on every re-render; with reduced motion on (iOS Reduce Motion / Android "Remove animations") nothing moves; marks render in tiles, pickers, the capture chip and the task sheet; the own-emoji fallback still shows text; sync loops stop when syncing ends; the ringing screen doesn't shake twice.
- Android WebView: `transform-box` is supported. If any part rotates around the wrong point on an old WebView, check that the `oc-anim` class is on the `<svg>` (it sets `transform-box: view-box` for all parts).

## Regenerating the pack

Needs Python 3 + `pip install playwright` (+ `playwright install chromium`, or set `OC_CHROME` to a Chrome exe) + ffmpeg. Fonts are read from `src/OnCue.UI/wwwroot/brand/fonts` (override with `OC_FONTS`).
`python3 source/build.py source/kit-v1-sprite.svg <out>`, then `source/render_motion.py <out>` (GIFs, needs Playwright + Chrome + ffmpeg), `source/boards.py <out>`, `source/preview_gen.py <out>`, and `source/qa_endstate.py` to check that every animation ends on its static icon. The kit sprite input is the **v1** sprite (55 icons), and `build.py` asserts that. Keep a copy at `branding/icon-pack-v2/source/kit-v1-sprite.svg`.
