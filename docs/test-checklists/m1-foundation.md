# Milestone 1: device test checklist

Run on **real phones**: one mid-range Android (Android 13+ ideally, plus Android 15/16 for edge-to-edge) and one iPhone
(iOS 17+). Use a **Release** build for the performance items. Tick each box or note what you saw.

Build and install:

```powershell
dotnet build src/OnCue.App -t:Run -f net10.0-android -c Release
```

On iOS: build from a paired Mac (Visual Studio "Pair to Mac", or `dotnet build -f net10.0-ios` on the Mac).

## Launch and shell
- [ ] App icon on the home screen shows the placeholder logo, not clipped by the launcher mask (round, squircle, teardrop).
- [ ] App name under the icon reads "OnCue".
- [ ] Splash screen shows the logo on the brand colour, then the app. No white flash in **light** or **dark** mode.
- [ ] Cold start to Today: note the time ______ s (Release build). Target for later milestones: < 2 s on a mid-range phone.
- [ ] Today shows the date, a greeting and the "Your day starts here" card.
- [ ] Tab bar: all four tabs navigate. The active tab has the tinted pill. Tapping gives a light haptic tick.
- [ ] Page change animates smoothly (cross-fade and slide) with no flicker.

## Safe areas and system bars
- [ ] Nothing sits under the status bar, notch or Dynamic Island. Large titles start below them.
- [ ] Tab bar sits above the home indicator / gesture bar, and its background extends behind it.
- [ ] Status bar icons are dark in light mode and light in dark mode, including while the app is still loading.
- [ ] Rotate to landscape: content stays inside the safe area (left/right notch).
- [ ] Android with 3-button navigation (Settings → System → Navigation): tab bar is still above the buttons.

## Theme
- [ ] Settings → Theme → Dark / Light / System switches instantly. The status bar follows.
- [ ] With "System", switching the phone's dark mode updates the app while it's open.
- [ ] Theme choice survives closing and reopening the app.

## Bottom sheet (tap + on Today, and the gallery's "Bottom sheets" section)
- [ ] Sheet slides up with a spring. The scrim dims the page.
- [ ] Drag the grabber: follows the finger 1:1, snaps to the nearest point, haptic bump on snap.
- [ ] Quick flick down dismisses. A slow drag that's released above halfway springs back.
- [ ] At full height the content scrolls. At lower snaps, dragging the content moves the sheet.
- [ ] **Android back closes the sheet** (and doesn't leave the app). A second back from Today leaves the app.
- [ ] Gallery → "Not dismissible" can't be dragged away or closed with back.
- [ ] Tap the title field in quick add: the keyboard opens and **the field stays visible** (if not, note it; keyboard handling is planned for milestone 3).

## Controls and haptics (Settings → Developer → Component gallery)
- [ ] Toggles animate with a springy thumb. Haptic on change.
- [ ] Segmented control thumb slides. Haptic on change.
- [ ] Chips toggle with a pop-in check. Haptic.
- [ ] Time wheel: momentum scrolling, snaps to values, a haptic tick per detent, the value under the wheel updates.
- [ ] "Wrong answer" button: shake animation and an error haptic. "Success haptic" plays a success pattern.
- [ ] Haptics respect the phone's system setting (turn haptics off → none).

## Accessibility
- [ ] Phone font size at maximum: text scales (iOS Dynamic Type, Android font size) and nothing is cut off on Today or Settings.
- [ ] VoiceOver / TalkBack: tabs, buttons, toggles (as switches), segmented control (as radio group), sheet (as dialog) are announced sensibly.
- [ ] Reduce motion on (iOS: Accessibility → Motion; Android: Remove animations): no sliding or springing, just instant changes and fades.

## Web (any desktop browser + phone browser)
- [ ] `https://localhost:7075` (or the deployed URL) loads the boot splash, then Today.
- [ ] ≥ 900 px wide: sidebar navigation and centred content. Sheets show as a centred card.
- [ ] Alarms page shows "Alarms ring on your phone".
- [ ] Favicon shows in the browser tab. "Install app" / "Add to Home Screen" uses the logo.
