# CheckSync for Windows

## Project overview

CheckSync is a Windows desktop companion for Viraj’s personal check-in system. It lets the user record what they were doing during the current scheduled time window, record whether that matched their intention, and exchange the answer with the existing Linux and Android clients through Syncthing.

The goal is to make check-ins quick and reliable while preserving the existing single-writer workflow. Linux owns the schedule and is the only client that writes check-in records into the Obsidian journal. Windows saves locally first, then exports immutable answer files into the shared exchange folder. Android also acts as an offline client and exports answers through the same folder.

The project is personal tooling. It does not need a server, custom domain, AI credentials, or Nothing SDK.

## Original request and constraints

The Windows handoff requested a compact desktop widget that:

- Stays visible with the desktop wallpaper, gets covered by normal windows, and does not reserve screen space.
- Starts at user sign-in, prevents duplicate instances, supports opening the form and quitting from the tray, and notifies once when an eligible check-in opens.
- Offers only the current India-time window. It must recompute at launch, clock changes, wake, and immediately before saving so an old draft can never attach to a newer slot.
- Saves durably on this Windows device before saying Saved, even when offline. Double-clicking Save must not create duplicate submissions.
- Exports each answer atomically as a UUID-named UTF-8 JSON file. Retries retain the same UUID and payload. Saved answers remain pending through restarts and are not discarded when synchronization is delayed.
- Reads Linux-published state, caches the last valid state, tolerates missing or partially synchronized files, and clears a prompt when another device’s answer arrives.
- Preserves the existing Linux journal workflow and all existing journal text. Windows must not write journal entries.
- Keeps the project, executable, settings, local database, and receipts outside the Syncthing vault.
- Is tested with a disposable exchange folder before being connected to the real exchange folder.

The user later asked for inline notification replies, a more minimal “Nothing”-inspired UI, delivery counts, and a custom app icon.

## Paths and current installation

- Windows project and source: `D:\VIRAJ\CheckSync`
- Runnable Windows executable: `D:\VIRAJ\CheckSync\app\CheckSync.exe`
- Per-user local data and receipts: `%LOCALAPPDATA%\CheckSync`
- Current selected exchange folder: `D:\VIRAJ\Obsidian\Viraj\Check-In Sync`
- Syncthing shared folder root: `D:\VIRAJ\Obsidian`
- Startup registration: `HKCU\Software\Microsoft\Windows\CurrentVersion\Run\CheckSync`

The executable was built as a .NET 8 Windows Forms application. Its tray and executable use the generated dot-matrix checkmark icon in `CheckSync.ico`.

Launch the executable to open or focus the app. It starts with the user’s Windows sign-in. Clicking the desktop card opens the form. The tray menu provides Open check-in and Quit. Closing the form hides it while leaving the widget and tray process active. A second launch signals the existing process to open the current form.

## System architecture and ownership

### Linux scheduler and journal writer

The reference Linux app in the handoff archive contains `app/journal.py` and `app/main.cpp`. The scheduler publishes `state.json` to the shared exchange folder. Its state has version 1, ordered schedule history, and completed scheduled slot identifiers. Linux imports valid immutable answer files and appends them to the dated Markdown note under `JORNAL/YYYY`.

Linux is the only journal writer. The importer deduplicates by answer UUID receipt marker and preserves existing note text. Its current compatibility behavior labels a second answer for a slot “Additional phone answer” regardless of which client submitted it. Windows keeps this protocol compatible and does not attempt to add its own journal writer.

### Windows client

The Windows client reads `state.json`, uses the valid schedule history to calculate the current and next slots, and saves answers locally. It exports those same JSON payloads atomically to the configured exchange folder. It watches the exchange directory for incoming changes and performs a one-minute fallback refresh in case a filesystem event is missed.

The Windows app has these source files:

- `Client.cs`: desktop card, form, tray, notifications, UI updates, and single-instance behavior.
- `Store.cs`: schedule parsing, slot eligibility, local answer storage, atomic writes, state cache, incoming answer processing, export retry, and delivery counts.
- `SyncStatus.cs`: optional read-only queries to the local Syncthing REST API to confirm that a complete matching answer version is available on another device.
- `CheckSync.csproj`: .NET Windows Forms project configuration, icon, and toast package.
- `CheckSync.ico`: multi-size dot-matrix checkmark icon.
- `reference`: extracted source snapshot supplied in the handoff ZIP.
- `tests`: disposable Windows regression tests and the Linux importer compatibility test.

### Android client

The reference Android `Store.java`, `Home.java`, and `Tile.java` demonstrate the second offline client. Android stores an answer locally and exports it to the exchange folder. Windows handles incoming valid immutable answer files from any peer, without requiring Linux to be online at the time the answer arrives.

### Syncthing

Syncthing is the transport, not an application server. The active Windows share was checked as `D:\VIRAJ\Obsidian`, with the Check-In Sync folder inside it. The app’s selected exchange path was verified to be `D:\VIRAJ\Obsidian\Viraj\Check-In Sync`.

## Exchange protocol

### Schedule state

The client expects `state.json` version 1 with:

- `schedule`: ordered history records containing `since`, `start`, `end`, `minutes`, and `nudge`.
- `completed`: scheduled slot identifiers already completed according to Linux.

A slot identifier is India local time in `yyyy-MM-ddTHH:mm` form, using Windows’ India Standard Time zone. The schedule produces slots from start through end inclusive at each rule’s configured interval. Each historical rule applies only between its effective `since` and the next rule’s effective time. A prompt expires at the next scheduled slot or its own interval end, whichever comes first.

The app caches the last valid state in its per-user data folder. Missing or malformed updates do not replace a valid cached schedule.

### Answer files

Each answer file is named:

`answer-<lowercase UUID>.json`

The payload contains:

```json
{
  "slot": "2026-11-27T14:00",
  "activity": "Reading",
  "flag": "As intended",
  "note": "",
  "answered": "2026-11-27T14:03"
}
```

The allowed flags are exactly `As intended`, `Drifted`, `Unsure`, and `Can't recall`. The system uses a nonempty activity, with the “Can’t recall” option available as a one-click answer from a notification. The answer is written locally first with a new immutable UUID, then atomically exported. This makes local Saved status independent of internet or Syncthing availability.

An incoming synced answer is also treated as completion for its slot. Distinct answers remain distinct files so Linux can import and deduplicate each one.

### Delivery counts

The card and form report counts for answers saved by this Windows profile:

- **Offline**: saved locally but not yet exported to the shared folder.
- **Awaiting sync**: exported but no remote device has yet confirmed the matching complete version.
- **Synced**: Syncthing’s local database reports the same valid file version available from another device.

Delivery confirmation is checked through the local Syncthing REST API when its config is available. Confirmation is stored in the Windows local profile, so a peer going offline later does not roll back a prior confirmation. When the local Syncthing API cannot be read, answers remain awaiting confirmation.

These counts describe this Windows installation’s submissions. They are not the total number of check-ins across Linux, Android, or all devices.

## Windows experience

### Desktop card

The desktop card uses a compact near-black visual style, a small red dot-matrix status mark, readable status text, and a minimal layout inspired by the requested Nothing design philosophy. It displays:

- The current status or remaining minutes during an open slot.
- The last completed check-in time and its activity/intention when known.
- The next scheduled check-in time.
- Synced, offline, and awaiting-sync answer counts.
- A local export-pending message when applicable.

The card is positioned on the primary display’s desktop layer. It is a child of Explorer’s desktop view, so ordinary windows cover it and it does not reserve taskbar or work-area space. Clicking it opens the form.

### Form

The Windows form allows activity, intention, and an optional note. It shares the same durable local save path as notification replies. The form is styled to match the dark minimal card. It locks during saving and refreshes to a receipt after local persistence succeeds.

### Inline toast reply

When a current check-in opens, the app sends a Windows toast with an activity text field and four intention buttons. Typing an activity and clicking one of the intention buttons saves immediately without opening the form. Clicking the toast body opens the full form for an optional note.

The reply handler carries the original slot ID and calls the regular save method, which recomputes eligibility immediately before accepting it. A stale toast cannot submit against a newer slot. A successful reply remains local and exportable if offline.

Windows may collapse, suppress, or otherwise present toast actions according to notification settings and system behavior. The app’s reply logic was tested through a real notification on this Windows machine using a disposable profile.

## Testing performed

The project’s disposable regression suite passed checks for:

- India timezone conversion.
- Next-slot selection, inclusive final slot of day, and slot expiration.
- Schedule-history boundary changes.
- Countdown end at the earlier of next slot or interval expiration.
- Rejection of an expired draft.
- Offline save and restart persistence.
- Delayed export after the exchange folder returns.
- Export waiting state and confirmed synced state surviving restart.
- Partial state and partial answer delivery.
- Remote completion from a synced answer and repeated delivery.
- Desktop card attached to Explorer’s desktop view.
- Double-click Save producing one durable answer.
- Immediate receipt rendering after saving.
- Notification activation and reply-save code path.
- Filesystem watcher handling an incoming answer before its fallback refresh.

The synthetic Windows answer was passed to the handoff’s reference Linux importer in WSL. Importing the same file twice produced one journal entry and preserved pre-existing note text.

The one-click reply was also manually entered and submitted from an actual Windows notification using a disposable test profile. The test verified one local answer file, a matching exported file, and an immediate saved receipt while the form remained closed.

The actual Windows destination was checked against the Syncthing configuration and API. A real Windows answer was present in the local profile and exchange folder with identical contents, and Syncthing indexed it under the intended path inside `D:\VIRAJ\Obsidian`.

## Important status distinctions

- **Saved locally** means durable on this Windows device.
- **Exported** means the answer file is in the configured Syncthing exchange folder.
- **Synced** means Syncthing reports the matching file version available from a peer.
- These signals do not by themselves prove that Linux imported the answer into the journal.
- Windows does not create or edit journal notes.

At the last check documented in this work, the app had confirmed synced counts for the existing Windows answers. Linux’s published `state.json` had not marked one real Windows answer’s slot completed, and there was no matching Linux import receipt in the inspected journal. The Mobile peer was connected at that earlier check. Linux-side journal delivery therefore remained unconfirmed, even though Windows export and Syncthing indexing were verified.

The original handoff required testing notification activation and desktop layering on this Windows version. The desktop card was checked with Show Desktop and an Explorer restart. The toast reply was manually exercised through an actual banner.

## Build, update, run, and uninstall

Requirements: .NET 8 Windows Desktop runtime to run the framework-dependent executable, and the .NET 8 SDK to build.

Build/update from PowerShell:

```powershell
Set-Location D:\VIRAJ\CheckSync
dotnet publish CheckSync.csproj -c Release -o app
```

Launch:

```powershell
.\app\CheckSync.exe
```

The app starts at user sign-in through its per-user Run registry entry. Close the app using Quit from the tray menu before replacing the executable.

To uninstall, quit the process and remove the `CheckSync` value from:

`HKCU\Software\Microsoft\Windows\CurrentVersion\Run`

Then remove the project/app folder if desired. Keep `%LOCALAPPDATA%\CheckSync` until all pending answers have been delivered and receipts are no longer needed. Removing the local profile deletes cached state, local receipts, saved pending answers, and delivery confirmations. It does not remove the Obsidian vault.

## Remaining considerations

- Linux importer completion for the previously observed real answer was not confirmed in the recorded checks.
- Syncthing delivery counts depend on access to the local Syncthing API and can remain awaiting confirmation while that API is unavailable.
- The Windows widget uses Explorer desktop integration and has been tested on this particular Windows installation. Other Windows builds, multi-monitor arrangements, DPI scaling, notification settings, or Explorer behavior may need separate verification.
- The entire implementation history and test evidence are summarized here. This file was written from the project handoff and work recorded in the conversation. It is a handoff summary, not a fresh audit of the current source tree or live devices.
