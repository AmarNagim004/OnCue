# Stop-alarm animations: checklist

Install the builds from `main` (iOS: Actions → iOS sideload build; Android: `dotnet build src/OnCue.App -t:Run -f net10.0-android -c Release`). The server doesn't change.

## 1. Setting
- [ ] Settings → Appearance → **When an alarm stops** shows "Auto". The i explains it.
- [ ] Tapping it opens a sheet with Auto, Greeting, Hush, Tear-off and Off, each with a line of text. Picking one closes nothing and shows the check on it; the row shows the new choice.
- [ ] **Try it** closes the sheet and plays the choice over Settings, which comes back afterwards. Auto plays the greeting. Off can't be tried.
- [ ] Close and reopen OnCue: the choice is kept. In Dutch: "Als een wekker stopt", Groet / Stil / Blaadje / Uit.

## 2. Stopping
Use an alarm 1 minute ahead without a mission.
- [ ] **Greeting** in the morning: Stop presses into a check, the bell's orange disc sinks into hills, the dawn spreads, the sun rises with rays; "Good morning" and the date. The orb then fills the screen and Today is there. Smooth, no flash of the ringing screen or of Today too early.
- [ ] The same in the afternoon (sun high, clouds) and the evening (moon, stars, shooting star; try dark mode).
- [ ] **Hush**: the OnCue symbol's bells ring out, the hand sweeps, the view flies into today's cell, then Today.
- [ ] **Tear-off**: the orange strip drops in, the page flips away in 3D, today's page shows the weekday, day, month and "First up · …" (with an event later today; without one, no line). Then Today.
- [ ] **Auto** with a quick alarm (+ → quick alarm): Hush. With a normal alarm: the greeting.
- [ ] The animation starts exactly on the bell (no jump of the orange disc), on a small and a tall phone.
- [ ] Tap during the animation (after the first second): it skips to Today.
- [ ] **Off**: the old "Alarm stopped" screen with check, confetti and "Go to Today".
- [ ] Phone with reduced motion on (iOS: Accessibility → Motion → Reduce Motion; Android: Remove animations): the "Alarm stopped" screen, no animation.

## 3. With a mission or a check
- [ ] An alarm with a math mission: solve it → the animation plays over the mission screen, then Today.
- [ ] Wake-up check 3 min: Stop → animation → Today, and a toast "Wake-up check at hh:mm. OnCue asks then if you're still up." At that time the "Are you awake?" sheet comes up on Today.
- [ ] Snooze: no animation.
- [ ] iPhone (iOS 26): Stop on the lock-screen alarm → Face ID → OnCue's ringing screen; Stop there plays the animation.
