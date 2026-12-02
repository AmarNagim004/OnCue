# OnCue icon pack v2 + motion

Extends the brand kit's icon pack (`branding/BRAND-GUIDE.md` §5). Same drawing rules: **24 px grid, 2 px round stroke, `currentColor`**, big corners rx 3–4, small dots r 1.15, and the logo's 2.5 px rounded "day cells" wherever a grid or a list shows up.

Open **`preview.html`** in a browser to see every icon and every animation live (light/dark, 16/28 px, accent on/off).

| | Count | What |
|---|---|---|
| Brand kit v1 | 55 | unchanged |
| Redrawn | 39 | the Lucide fallbacks in `IconData.Fallback`, now in OnCue style under **the same names** |
| New | 15 | `plan` `project` `sprint` `burndown` `priority` `points` `routine` `carry-over` `deadline` `copy` `history` `cloud-off` `globe` `celebrate` `pause` |
| Marks | 39 | duotone `mark-*` icons that replace the emoji on projects and routines |
| Motion | 18 | animated icons, CSS only |

After this, every icon in the app is OnCue's own, so the Lucide notice can go.

## Files

| Path | What |
|---|---|
| `oncue-icons.svg` | the sprite, all 148 icons (`oc-{name}`), drop-in for `src/OnCue.UI/wwwroot/brand/icons/oncue-icons.svg` |
| `svg/ui/*.svg`, `svg/marks/*.svg` | one file per icon |
| `icons.json` | groups, emoji → mark map, animation list |
| `motion/oncue-motion.css` | all animation CSS |
| `motion/svg/`, `motion/svg-on-dark/` | standalone animated SVGs (work in `<img>`, docs, store pages) |
| `motion/gif/` | GIF of every animation, plus `_showcase.gif` and `_tabbar.gif` |
| `boards/` | `icon-pack-v2.png`, `marks.png`, `plan-before-after.png` |
| `integration/` | ready-made code for the app (see `AGENT-INSTRUCTIONS.md`) |
| `source/` | Python that generates all of the above (`build.py`, `render_motion.py`, `boards.py`, `preview_gen.py`, QA script) |

## Marks (projects & routines)

- **Duotone.** The body is a 20 % tint of `currentColor`, the outline is the normal 2 px stroke, and **one detail** is painted with `--oc-icon-accent`.
- **Accent = the logo's cue layer.** Inside a mark tile, set `--oc-icon-accent: var(--oc-cue)`. The body takes the project colour and the detail goes Cue Orange, like the logo: calendar layer in colour, cue layer in orange. When `--oc-icon-accent` isn't set, it falls back to `currentColor`, so marks also work in one colour.
- **No data change.** Plan keeps storing the emoji. The app looks it up in `MarkIcons` (emoji → `mark-*`) and draws the mark. Emoji the map doesn't know, and the first-letter fallback, still show as text. Older app versions keep showing the emoji.
- Use them at 16 px and up. They're tuned for the 36–76 px mark tiles.

## Motion

Rules every animation follows:
- **The rest state is the static icon.** At rest, each animated icon matches its sprite twin pixel for pixel, and when an animation finishes it lands back on that exact frame. Both are checked by `source/qa_endstate.py`.
- **Nothing moves unless it's triggered.** `.is-playing` plays once, `.is-looping` loops, and tab icons play by themselves when their `NavLink` becomes `.active`.
- **`prefers-reduced-motion: reduce` turns all of it off.**
- Uses the brand easings: ease-out `cubic-bezier(.22,1,.36,1)`, bouncy `cubic-bezier(.34,1.45,.64,1)`, in-out `cubic-bezier(.65,0,.35,1)`. Override them with `--oca-out`, `--oca-bounce` and `--oca-inout`.
- Moving parts that carry meaning (waves, the hand, ticks) use `--oc-icon-accent`, so they can go Cue Orange.

| Animation | Kind | Use for |
|---|---|---|
| `logo-intro` | once, 1.7 s | boot splash, welcome; `Loop` keeps the bells ringing |
| `logo-loader` | loop | long waits (first sync, import) at ≥ 40 px |
| `alarm-ring` | loop | ringing screen, an alarm that's ringing now |
| `bell-ring` | loop | reminder switched on (one cycle), reminder cards |
| `snooze` | loop | snoozed alarm |
| `sunrise` | loop | wake-up rules, "Tomorrow · first class" |
| `countdown` | loop | "Next up · in 12 min", quick alarms |
| `mission-shake` | loop | shake mission |
| `sync` | loop | syncing, pull-to-refresh |
| `sparkles` | loop | "day free", "all done" |
| `check-draw` | once | success toasts, ringing "done" |
| `celebrate` | once | project finished, sprint closed, last task of the day |
| `trash` | once | delete / swipe-to-delete |
| `tab-today` `tab-calendar` `tab-plan` `tab-alarms` `tab-settings` | once | tab bar + sidebar, play on select |

## Don'ts (in addition to the brand guide)
- Don't add Lucide or other icon sets again: draw new icons on the grid and add them to `source/icons_ui.py`.
- Don't put marks on Cue Orange tiles with the Cue accent: the detail disappears. Use `--oc-icon-accent: currentColor` there.
- Don't loop animations on screens that are only read (lists, settings rows). Loops are for live states: ringing, syncing, counting down.
- Don't animate the full logo below 40 px. The small cut has no day grid to animate.
