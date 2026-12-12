# OnCue stop-alarm motion

What plays in the second after an alarm is stopped. The idea comes from apps that greet you once the alarm is off. Here it's done in OnCue's own language: Midnight and Cue Orange, the logo's bells, hand and day cells, and the calendar page.

Open **`preview.html`** in a browser. You get a phone with the ringing screen: press Stop, pick an animation, switch the time of day and the app theme, slow it to ¼×, or scrub through it.

![All four](gif/_showcase.gif)

| | Animation | Length | What happens | Use for |
|---|---|---|---|---|
| ![](gif/greeting-morning.gif) | **Greeting** `.ocs-greeting` + `.is-morning` / `.is-afternoon` / `.is-evening` | 3.45 s | The bell's orange disc becomes the orb. Morning and afternoon: it sinks into hills that rise up, the dawn spreads from the horizon, the hills light up, the sun comes up with rays, birds and clouds. Evening: it cools into a crescent moon, with stars and a shooting star. "Good morning" appears on the hill. Then the orb swells over everything and becomes the app's background. | Wake-up alarms, and the app opened by Stop on the lock screen (`.is-cold`). |
| ![](gif/hush.gif) | **Hush** `.ocs-hush` | 2.7 s | The disc gives way to the OnCue symbol, still ringing. The bells ring out and fall silent, and the sound waves fold back in. The hand sweeps an hour, the day cells tick in order, and today's cell (where the hand starts) pops in. We fly into that cell. | Any alarm when a greeting would be too much: quick alarms, naps, timers, test alarms. |
| ![](gif/tear.gif) | **Tear-off** `.ocs-tear` | 2.7 s | The ringing screen is the top page of a tear-off day calendar. A Cue Orange binding strip drops in, the perforation draws, the page gets a tug and flips away in 3D, alarm and all. Underneath is today's page: the weekday on the strip, a big day number, the month and the first event. | Stopping into Today, especially when the day has events. |
| | **Press** `.ocs-press` | 0.45 s | The Stop button presses in, pulls from a pill into a circle and draws a check. | The Stop button itself. It plays first in every flow and works on its own. |

`gif/greeting-afternoon.gif` and `gif/greeting-evening.gif` (into dark mode) show the other two times of day.

## How they're built

- **CSS only**, on inline SVG and plain elements, like the icon pack's motion. No JS animation, no Lottie, no images.
- **Brand tokens only.** Colours come from `brand.css` (`--oc-cue`, `--oc-dawn`, `--oc-cue-soft`, `--oc-midnight`, `--oc-paper`, `--oc-n-*`), with the same values as fallbacks. Text on orange is Midnight. Fonts are Outfit and Inter.
- **Brand easings**, the same `--oca-out`, `--oca-bounce` and `--oca-inout` as the icon motion, plus `--oca-in` for exits.
- **They land on the app.** Every overlay ends on `--ocs-exit`, which defaults to `--oc-bg`, so the hand-off to the next screen is invisible in light and dark mode.
- **They start from the ringing screen.** The night sky, glow and stars match `RingingPage`, and the orb begins exactly where the bell's disc is (centre x, 285 of an 844 phone canvas).
- **Wide screens:** scenes are drawn on a 390 × 844 canvas, centred (`xMidYMid meet`). Hills and sky run past its edges, so a desktop window stays filled.
- **Reduced motion:** the overlays don't show (`display: none`) and the Stop button doesn't morph. Go straight to the next screen.

## In the app

OnCue uses them (DECISIONS §38): Settings → Appearance → **When an alarm stops** (Auto / Greeting / Hush / Tear-off / Off). `src/OnCue.UI/wwwroot/brand/motion/oncue-stop.css` is a copy of this folder's CSS, and `Layout/StopOverlay.razor` holds the markup from `preview.html` with the texts filled in. After changing either one here, copy the CSS over and update the overlay. The app measures the ringing screen's bell and sets `--ocs-bell-dx/-dy` (scene units) and `--ocs-bell-x/-y` (px), so the orb starts exactly on it; the `.ocs-bell-at` wrappers in the markup take those.

## Using one

1. Link `oncue-stop.css` after `brand.css`.
2. Copy the overlay's markup from `preview.html`. Each one is commented: `greeting`, `hush`, `tear-off`, plus the Stop button (`press`). The overlay is `position: fixed; inset: 0`. Render it at the layout level (`AppShell`), not inside the ringing page, because it has to survive the navigation to Today.
3. On Stop:
   - add `.is-playing` to the Stop button;
   - add `.ocs-stopping` to the ringing screen's root (its content marked `.ocs-quiet-fade` steps back, and `.ocs-quiet-collapse` folds into the bell);
   - add `.is-playing` to the overlay.
4. Listen for `animationend` on the overlay (`e.target === overlay`):
   - **`ocs-covered`**: the screen is fully covered. Navigate now (stop the ring, go to Today).
   - **`ocs-done`**: the overlay has faded out. Remove it.
5. Fill in the texts: greeting and date (Greeting), the time and alarm name (Hush), and weekday, day, month and first event (Tear-off; leave `.ocs-t-note` out if there's none). All of them go through `L["..."]` in the app. The greeting can reuse `Greeting_Morning` / `Greeting_Afternoon` / `Greeting_Evening`.

| Overlay | `ocs-covered` | `ocs-done` |
|---|---|---|
| Greeting | 3.20 s | 3.45 s |
| Hush | 2.45 s | 2.70 s |
| Tear-off | 1.80 s | 2.70 s |

Notes for the app:
- **Cold start:** when Stop on the lock screen opens OnCue (iOS `OpenOnCueIntent`), there's no ringing screen to fade from. Add `.is-cold` to the overlay: it shows at once, and Greeting's orb pops in.
- **Tap to skip:** the overlay takes the taps (`pointer-events: auto`). A tap can jump straight to the navigation and remove the overlay.
- **With a mission:** play it after the mission is solved, in place of today's Done stage (check and confetti), or after it.
- **`container-type`:** none is used, so sheets keep positioning against the viewport.

## Files

| Path | What |
|---|---|
| `oncue-stop.css` | All the animation CSS, with each timeline written out above its section |
| `preview.html` | Live preview, and the markup to copy |
| `gif/` | One GIF per animation (300 px wide, 20 fps), plus `_showcase.gif` |
| `source/render.mjs` | Steps the real CSS frame by frame in headless Edge or Chrome over the DevTools protocol (no npm packages) |
| `source/gifs.py` | Turns those frames into GIFs, or into contact sheets for review (Pillow) |

Re-render after changing the CSS:

```powershell
node branding/stop-animations/source/render.mjs            # all GIFs
node branding/stop-animations/source/render.mjs hush       # only some
node branding/stop-animations/source/render.mjs --sheet    # contact sheets in the temp folder, for review
```

## Don'ts

- Don't loop them. They play once, at the moment the alarm stops.
- Don't put white text on the orange strip or the orange sun: use Midnight.
- Don't play them when an alarm is snoozed. Snooze keeps its own `snooze` icon motion.
- Don't drop the reduced-motion rule.
