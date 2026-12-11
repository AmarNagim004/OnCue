# M27 Custom alarm sounds and vibration: checklist

Install the builds of the `m27-custom-sounds` branch (iOS: Actions → iOS sideload build → Run workflow on the branch; Android: `dotnet build src/OnCue.App -t:Run -f net10.0-android -c Release`). For links, **update the server first** (it now needs ffmpeg, yt-dlp and Deno): `docker compose up -d --build` on the VPS, or a Fly deploy of the branch. Then sign in on the phone.

Have ready on each phone: an MP3, a video you filmed (MP4/MOV, with sound, under 10 minutes), a long video (over 10 minutes), a YouTube link, a SoundCloud link.

## 1. A file as the alarm sound

### iPhone
- [ ] Alarm editor → Sound → **Add a sound** → the file tile. iOS offers Photo Library, Take Video and Choose File.
- [ ] **Choose File** → an MP3 from Files: it's added at once with its name and length ("3:07"), selected, and plays.
- [ ] **Photo Library** → a video you filmed: "Converting… %" runs, then it's added with "· from a video". The sound is the video's sound.
- [ ] **Take Video**: iOS asks for the **camera** (and microphone) with OnCue's text, in Dutch when the phone is Dutch. Film a few seconds: it becomes a sound. (Before M27 this would have closed the app.)
- [ ] A video over 10 minutes: "too long to convert on this device" (or similar), nothing added.
- [ ] Cancel during converting: back to the choice, nothing added.
- [ ] **Ring with OnCue open:** a test alarm with the imported sound plays the whole sound (loops), through the speaker, volume held as before.
- [ ] **Ring in the background and locked** (OnCue running): the imported sound.
- [ ] **OnCue closed (swiped away):** the system alarm plays the first **29 seconds** of the imported sound, fading out, and again with each follow-up. (iOS only takes ≤ 30 s for system alarms.)
- [ ] An imported sound on an AlarmKit alarm and on an iOS < 26 notification chain (if you have one): same clip.

### Android
- [ ] Add a sound → the file tile opens Android's file picker showing audio and video (Recent, Downloads, Audio, Videos / Photos).
- [ ] An MP3: added as it is. A video from the camera: converted, "· from a video".
- [ ] A test alarm rings with the imported sound through the speaker, looped, volume held.
- [ ] Phone locked, app swiped away: the alarm still rings with the imported sound.
- [ ] Preview (play button) in the list and in the options sheet plays it; tapping again stops it.

### Both
- [ ] The **…** on an imported sound: rename (saved when you leave the field or close the sheet; the list and the sheet title follow), preview, delete (asks for a second tap: "its alarms will ring with Sunrise").
- [ ] Delete a sound that an alarm uses: that alarm now shows **Not on this device** under Sound and rings **Sunrise**.
- [ ] Sign in on a second device: the alarm syncs, its sound shows "Not on this device" there and rings Sunrise there. Imported sounds themselves don't sync.
- [ ] A wake-up rule (Automatic alarms) with an imported sound: the generated alarms use it.

## 2. A link as the alarm sound (signed in)
- [ ] Signed out: the link part says to sign in under Settings → Account.
- [ ] Paste a **YouTube** link (or share text with a link in it): "Fetching…", then the sound is added with the video's title and "· youtube.com". **Write down if it says YouTube refused the server**: that's YouTube blocking the VPS's address (docs/deploy.md has what helps).
- [ ] A **SoundCloud** track link: added with "· soundcloud.com".
- [ ] A direct link to an .mp3 or .mp4 on a website: added.
- [ ] A playlist link: only the one video/track, or a clear error.
- [ ] A live stream or a video over 20 minutes: "too long".
- [ ] A private or removed video: "not available".
- [ ] A link to a normal web page (not a video): "no video or sound found".
- [ ] Airplane mode: "couldn't reach the server".
- [ ] Cancel while fetching: back to the choice.
- [ ] Server log (`docker compose logs oncue`): lines like `Sound import from youtube.com: ok`, **never the link itself**.

## 3. Vibration patterns
- [ ] Alarm editor → Sound → **Vibration** shows Off, Basic, Heartbeat, Rapid, Ticktock, Waltz, SOS, Long, Rising, each with its rhythm drawn.
- [ ] Picking one plays about 5 seconds of it (Android: exactly; iPhone: the same rhythm in standard buzzes). The row under Sound shows its name.
- [ ] **Android:** a test alarm vibrates in the picked pattern for as long as it rings; Rising starts with soft taps and builds up over ~16 s (stronger/weaker only on phones whose motor can do that).
- [ ] **iPhone:** a test alarm with OnCue open vibrates in the picked rhythm. In the background (OnCue running) too? Write down. A system alarm (OnCue closed) vibrates the iOS way, whatever the pattern.
- [ ] **Off:** no vibration at all while it rings.
- [ ] An alarm made before M27 still vibrates as before (Basic).
- [ ] A wake-up rule's pattern reaches its alarms; changing one generated alarm's pattern keeps that change when the rule is edited.
- [ ] Dutch: all new texts (sounds, errors, patterns) are in Dutch.
