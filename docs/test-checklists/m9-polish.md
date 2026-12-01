# Milestone 9: device test checklist (polish)

Android phone and iPhone (the `.ipa` from the **iOS sideload build** workflow), plus the web app on a laptop or desktop browser (Chrome/Edge and Safari if you have it).

## Desktop web (window wider than 900 px)
- [ ] **Calendar** shows the week: seven columns, hours on the left, today's column tinted, the orange now-line.
- [ ] All-day events sit in a row above the hours. An event past midnight shows in both days.
- [ ] Click a day's header: it gets the dark circle. The **←/→** buttons and keys move a week, and **T** comes back to this week.
- [ ] The month button still shows the month. **←/→** move a month there.
- [ ] Click an event: details slide in from the right and the week stays clickable. Click another event: the panel switches to it, and the open event has an outline.
- [ ] On a wide window (≥ 1200 px) the week moves aside for the panel; on a narrower one the panel overlays it.
- [ ] **Esc** closes the panel, and Tab continues from the event you opened.
- [ ] **Today** has two columns: the day on the left, "Tomorrow" on the right. With the panel open (narrower page) it becomes one column.
- [ ] Shortcuts: **N** opens New event, **/** opens search with the cursor in the field, **?** lists the shortcuts (also the **Keyboard shortcuts** link at the bottom of the sidebar), and **T** goes to Today from another page.
- [ ] Shortcuts don't fire while typing in a field or while New event is open. In New event, Tab cycles inside the dialog.
- [ ] Make the window narrow and wide again: it switches between the phone layout and the desktop layout without reloading.

## Phone
- [ ] Calendar: swipe the week strip or tap another day: the day slides in from that side.
- [ ] Events still open as the draggable bottom sheet (peek / half / full), and Android back closes it.
- [ ] Search for a single letter: 50 results, then **Show 50 more** at the bottom. Scrolling stays smooth.
- [ ] Today, Calendar and wake-up rules feel at least as quick as before. Note the cold start to Today (Release): ______ s.
- [ ] With "reduce motion" on (Android: Remove animations; iOS: Reduce Motion), nothing slides or bounces.
- [ ] Large text (Android font size, iOS Larger Text): pages still fit and nothing is cut off.
- [ ] TalkBack / VoiceOver: open an event, close it, and focus lands back on the event. Sheet titles are read out.

## Dark mode
- [ ] Orange text in sheets (links such as "Wrong room or floor?") is easy to read in dark mode.

## App icons
- [ ] iPhone (iOS 18+): long-press the home screen → Edit → Customise → **Dark** shows OnCue's dark icon, **Tinted** shows the tinted one, and **Light** shows the normal icon.
- [ ] Android 13+: turn on **Themed icons** (wallpaper & style): OnCue's icon follows the wallpaper colours.

## Report back
- Screenshots of the week view with the side panel (desktop) and the dark and tinted iPhone icons, and anything that behaved differently.
