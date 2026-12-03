# Milestone 11: device test checklist (ringing like Alarmy)

On an iPhone (the `.ipa` from the **iOS sideload build** workflow) and, if you have one, an Android phone.
Use alarms a few minutes ahead, without a mission unless it says so.

## iPhone: OnCue open in the background
Set an alarm 2–3 minutes ahead, go to the home screen (don't swipe OnCue away), then lock the phone.
- [ ] Turn the volume down to about 20 % before it rings. At the alarm's time it rings with OnCue's sound at full volume.
- [ ] Ring/silent switch on silent: it still rings.
- [ ] While it rings, locked: press volume down a few times. The volume pop-up appears, but it goes back to full and **keeps ringing**.
- [ ] The lock screen shows "*alarm name* · Tap to stop". Tapping it (and unlocking) opens the ringing screen; Stop ends it. Your volume is back where it was.
- [ ] Unlocked, in another app (Safari, say) when it rings: a "Tap to stop" banner comes back about every 30 s, and the sound goes on until you stop it in OnCue.
- [ ] No second alarm on top: the system alarm screen (big Stop/Snooze) does **not** appear while OnCue rings, also not after 2 minutes.
- [ ] Music playing in another app while OnCue waits in the background keeps playing normally. When the alarm rings, the music gets quieter.
- [ ] With a mission (e.g. math): leave the ringing screen without finishing. It keeps ringing; the banner leads back to the mission.

## iPhone: OnCue closed
- [ ] Set an alarm, swipe OnCue away in the app switcher: no notification appears (the "OnCue was closed" notice was removed on 2026-12-03).
- [ ] Leave it closed: the alarm rings as the system alarm (as in M10; a volume press stops it).
- [ ] An alarm rings in OnCue (background); swipe OnCue away mid-ring: the sound stops, and the system alarm rings within about 2 minutes.
- [ ] Phone call during the background wait (or while ringing): afterwards OnCue still rings at the alarm's time (or keeps ringing).

## iPhone: battery
- [ ] Leave an alarm set overnight with OnCue in the background. Note the battery use (Settings → Battery) for OnCue next morning.

## Android: back on top
- [ ] Alarms page: "A ringing alarm can't come back on top" → **Fix** opens "Display over other apps"; allow OnCue. The item disappears.
- [ ] While an alarm rings, press Home: the ringing screen comes back within about 2 s. The same from recents or another app.
- [ ] Steps mission: the activity permission dialog over the ringing screen isn't interrupted.
- [ ] After Stop, Home works normally again.
- [ ] Without the permission: leaving the ringing screen leaves it gone, but the alarm keeps ringing and its notification opens it.

## Report back
- Whether the volume went back up while the phone was locked (the most important one), whether the system alarm ever showed on top of OnCue's ring, and the battery figure.
