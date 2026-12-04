# Installing OnCue on an iPhone (sideloading)

There is no Mac in this project's setup, so iPhone builds come from GitHub Actions: the **iOS sideload build**
workflow (`.github/workflows/ios-sideload.yml`) builds an **unsigned** `.ipa` on a macOS runner. A sideloading tool
signs it with your own Apple ID when it installs it on your phone.

## Get the .ipa
1. Open the repository on GitHub → **Actions** → **iOS sideload build**.
2. Open the latest green run for your branch (it runs on every push to `main` that changes `src/`; for another branch use **Run workflow** and pick it).
3. Download the artifact `OnCue-<version>-<commit>-unsigned.ipa` (GitHub delivers it zipped; unzip it once).
   Tags named `v*` also attach the `.ipa` to a GitHub release.

## Install it
Use one of these on a Windows PC or Mac, with the iPhone connected by cable:
- **Sideloadly** (sideloadly.io): drag the `.ipa` in, enter your Apple ID, Start.
- **AltStore** (altstore.io): install AltServer + AltStore, then open the `.ipa` from AltStore on the phone.

Then on the iPhone: **Settings → General → VPN & Device Management** → trust your Apple ID's developer profile,
and on iOS 16+ turn on **Settings → Privacy & Security → Developer Mode** (the phone restarts once).

## Limits of a free Apple ID
- The app stops opening after **7 days**; re-install (AltStore can refresh it automatically over Wi-Fi).
- At most **3** sideloaded apps at a time.
- The bundle id may be changed by the tool (e.g. a suffix); that's fine for OnCue.
- **Time-sensitive notifications** need an entitlement that free accounts don't get, so alarm notifications are
  delivered as normal ("active") notifications: they don't break through Focus. See DECISIONS §10.

## Widgets
The widgets get OnCue's data through a shared **App Group**. The sideloading tool has to grant it to both the app
and its widget extension (they count as two App IDs on a free account). It may rename the group; OnCue reads the
real name from the installed app. To check: **Settings → About → Widgets** in OnCue.
- "Updated …": the widgets have data. If one still says "Open OnCue once", remove it and add it again.
- "Not connected": the installer didn't grant the App Group. Reinstall, and with Sideloadly check that it doesn't
  remove app extensions or entitlements (advanced options). AltStore registers the group itself.
- "Couldn't update": the reason is shown under it.
- The **i** on the Widgets row lists the App Groups in OnCue's signed profile and in the widgets' profile, the one
  OnCue writes to, and whether the widgets have it too. The widget itself says "Widgets have no App Group" when the
  installer signed the widgets without one, or "Not the same App Group as OnCue".

**Which installer keeps the widgets working (M26, DECISIONS §34).** iOS gives a widget no way to read the app's data
except a shared App Group, so if the installer signs the widgets without one, nothing in OnCue can fix that.
- **AltStore / SideStore** register the App Groups an app asks for, for the app and its extensions (OnCue also reads
  the `ALTAppGroups` names AltStore writes). Use one of these if you want the widgets.
- **Sideloadly** doesn't mention App Groups anywhere in its changelog, home page or FAQ (read 2026-12-04); custom
  entitlements are a paid-account feature there. Most likely the widgets run without a group ("Widgets have no App
  Group"). Alarms and everything else work the same.
- A free Apple ID allows 10 App IDs per 7 days; OnCue with its widgets uses 2 per install.

## Alarms: Stop opens OnCue (M26)
When the build has the App Intents metadata (the workflow log says "OpenOnCueIntent registered"), **Stop** on any
system alarm stops the alert and opens OnCue on the ringing screen (after Face ID when locked). The second button is
**Snooze** on alarms with snooze, otherwise **Open OnCue**. Settings → About → Last alarm says "Stop opened OnCue"
when iOS ran it. Without the metadata, the follow-up alarms enforce the mission as before.

## What to test
Follow `docs/test-checklists/m4-reminders.md` and `docs/test-checklists/m5-alarms.md` (iPhone sections).
