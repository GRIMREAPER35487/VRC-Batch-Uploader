# Changelog

All notable changes to this project will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

## [1.4.0-beta.15] - 2026-12-20

### Added

- **Uploads at once (1–3, default 2)**, under "Upload while the next outfit builds". With warm caches a PC build now finishes faster than its upload, so with one upload at a time they fell further and further behind, and the switch to Android waited over a minute for the queue. Now up to that many finished outfits upload side by side, each compressing its own file first. Two uploads of the same avatar never run at once. Use 1 if your internet upload is slow.
- **Minimal layout during batches** (on by default). A batch closes every window except the Batch Uploader and the Console, and loads your layout back when it ends (or from "Restore window layout" if Unity closed mid-batch). Every platform switch reloads scripts, and each open window has to wake up again: in a big project that cost about 18 s per switch. With "Upload while the next outfit builds", the VRChat SDK panel is closed too and a hidden one stands in for the SDK's builder: it keeps your login, other tools (VRCFury, Quest Tools, Avatar Compressor) still hook into it, and it skips the visible panel's checks of the selected avatar, which ran again on every outfit.
- The log now says how long the batch waited for uploads before each platform switch and at the end, and how fast each upload sent its file (MB/s).

### Changed

- **Background uploads finish ~7 s sooner each.** They copied the SDK's fixed pauses (1 s after the file, 1 s after the signature, then a flat 5 s before reading the file back), about 8 s of waiting per upload whatever its size: a 5 MB mobile upload took 10.4 s. Now the batch reads the file back right away and then every second until VRChat says it's complete, so the avatar is still never pointed at a file that's being processed (it gives up after a minute, as before). Shortens the wait for the last uploads before each platform switch and at the end.

## [1.4.0-beta.14] - 2026-12-20

### Changed

- **No fixed 1.5 s wait after switching outfits; the switch is checked instead.** The batch waits a few editor updates, so anything reacting to the switch has run, then checks the switch took effect on the avatar it's about to build: only this outfit active (others EditorOnly), its list folder shown and the others hidden, and its blueprint ID, blendshapes and material overrides set. If something doesn't match within about 1.5 s, the batch stops and says what, instead of building the wrong outfit. About 1.3 minutes less over a 51-upload batch.
- **The scene is no longer saved and the asset database refreshed before every build.** The SDK builds from the scene as it is in memory, so a batch now saves the scene before a platform switch and once at the end instead (about 0.7 s less per build, about 35 s over 51 uploads).

## [1.4.0-beta.13] - 2026-12-19

### Added

- **Upload while the next outfit builds** (in Batch Upload's options). Each outfit is built, then uploaded in the background while the next one builds, so uploads stop adding to the batch's time (about 12–15 s per outfit). The upload runs off the editor's main thread with the same steps as the SDK's (the file, its signature, then the avatar), so Unity freezing during the next build doesn't stall it; if that can't be used it falls back to the SDK's upload. The batch waits for the uploads before switching platform and at the end, and a line under the button shows what is uploading.
- **Lists…** next to Batch Upload (was **All lists…**) opens a window with a checkbox per list and how many outfits in each are ready, so you pick which lists go in one batch. It warns if two ticked lists share a Blueprint ID and remembers your ticks for the session.

### Changed

- With **Upload while the next outfit builds** on, the SDK builds the bundle uncompressed and the uploader compresses it (LZMA, the same bytes the SDK makes) on a worker thread before uploading, so the editor no longer waits for it: the Unity bundle step went from 42.4 s / 18.6 s to 22.6 s / 10.6 s in a two-outfit test. The size limits are checked on the compressed file, and the upload log says how long the compression took.

## [1.4.0-beta.12] - 2026-12-19

### Added

- **Pick outfits for Batch Upload.** Shift+click picks a range in the outfit list and Ctrl+click (Cmd on Mac) adds or removes one. With two or more picked, **Batch Upload Picked (n)** uploads only those, even with Include in batch unticked, as long as they have a Blueprint ID. The ▾ side choice still applies. A plain click, **Clear** or Esc goes back to the whole list, and switching lists clears the picks.

## [1.4.0-beta.11] - 2026-12-18

### Added

- **▾ next to Batch Upload** picks which side to upload: All platforms, Just PC (Windows) or Just Mobile (Android and iOS). The button, the ready count and the options line show the choice, and it's remembered. Each outfit still uploads only to its ticked platforms. **All lists…** uses the same choice. An outfit's own Upload and Set up new ignore it.

## [1.4.0-beta.10] - 2026-12-18

### Added

- **Set up new (n)** next to Batch Upload. It does the first upload for every outfit in the list that has no Blueprint ID yet, running Express setup on each in turn with the New Avatar Defaults after one confirmation. Outfits with Include in batch unticked are skipped. **Stop** finishes the current outfit and leaves the rest. It carries on after a domain reload, and stops if the SDK is closed, you log out or the list changes. When it's done, the status line lists what was set up, what failed and what wasn't started.

## [1.4.0-beta.9] - 2026-12-18

### Fixed

- Switching lists left the new list's active outfit without its material swaps and blendshapes, and the avatar kept the old list's Blueprint ID. Switching now puts that outfit's material swaps, blendshapes and Blueprint ID back on.

## [1.4.0-beta.8] - 2026-12-18

### Added

- **Organize lists** window (⇄ next to the list picker, or **Organize lists…** in the ⋯ menu). It shows every list side by side. Pick outfits (Ctrl or Shift for more) and drag them onto another list, or use **Move to ▾**. It also has **New list…** for making a list such as Archive, and a search box.
- **Move ▾** in the selected outfit's header and **Move to list** in a row's right-click menu move one outfit to another list.
- A moved outfit moves on every platform avatar and keeps its Blueprint ID and settings, so it stays the same VRChat avatar. A missing list folder is made next to the old one. Undo puts the objects back but not the settings, so move outfits back instead.

## [1.4.0-beta.7] - 2026-12-18

### Changed

- The **Blendshapes** and **Material Swaps** sections of the selected outfit open by themselves when they have entries, and stay closed when they're empty. Opening or closing one by hand sticks until the next script reload or rescan.

## [1.4.0-beta.6] - 2026-12-18

### Fixed

- The **Active** label in the outfit list was almost invisible, especially on the selected row. It's now a solid green badge with white text.

## [1.4.0-beta.5] - 2026-12-18

### Added

- **Clone outfit.** **Clone…** next to **Select** and **Ping** (or right-click a row) copies an outfit under a new name on every platform avatar, PC, Android and iOS, with its platforms, batch checkbox, blendshapes and material swaps. Material swaps that point inside the outfit move to the copy. The copy has no Blueprint ID, so it uploads as a new avatar. One undo removes it.
- **Select from the list.** Each outfit row has its own **Select** button (the active outfit shows **Active**), so you no longer have to open an outfit and then click Select. Double-clicking a row does the same.

### Changed

- **Base Version** moved out of the setup panel to just above **Batch Upload**, with **Update Descriptions** beside it.

## [1.4.0-beta.4] - 2026-12-18

### Fixed

- The window no longer fills the console with `NullReferenceException` and "Getting control 2's position" errors and draws nothing after updating from an older version while it was open. Its styles are now rebuilt after every script reload.

## [1.4.0-beta.3] - 2026-12-18

### Changed

- **New window layout: outfit list on the left, the selected outfit on the right.** Every control from the old window is still there, just placed so it doesn't take the whole screen.
  - **Header:** a one-line summary of your setup (mode, avatars, Base Version), with **Restore Base** and **↺** beside it. Click the summary to open the setup panel with the mode, avatar fields, skin, Quick pick, Auto-Detect, Base Version and **Update Descriptions**. It opens on its own when no avatar is set.
  - **Left panel:** the outfit list picker with **+** and **⋯** (rename, delete), the outfits folder, **New avatars**, a search box, a **Show** filter (All, Ready, New outfits, Not in batch), **Include in batch: All / None** and the outfits. Each row has its batch checkbox, the active dot, a **New** badge and its platforms. Drag the line between the panels to resize; the width is remembered.
  - **Right panel:** the selected outfit with **Select**, **Ping** and **Upload** (or **Express setup** for a new outfit), its Blueprint ID, platforms and **Include in batch upload**, **Advanced setup** for a new outfit, and the Blendshapes and Material Swaps sections. The selected outfit is remembered for each list.
  - **Footer:** always at the bottom, with the ready count, **Options** (reset to 1st outfit, proceed on error, sounds, learning pass), **All lists…** and **Batch Upload**, or the progress bar and **Cancel** while uploading, and the status box above it.
  - Windows narrower than 700 px show the list above the selected outfit.
- The **New Outfits** tab is now the **New outfits** choice in the **Show** filter, and the Outfits tab shows how many outfits are new. **Defaults** is renamed **New Avatar Defaults**.

## [1.4.0-beta.2] - 2026-12-17

### Fixed

- Batches that switch platform (for example Windows, then Android and iOS) skipped every outfit after the switch as "no longer in the scene". The reload after a platform switch lost the outfit lists, so the queue couldn't find the outfit. The lists are now read again after every reload. This happened with any setup, even a single list.

## [1.4.0-beta.1] - 2026-12-16

### Added

- **Outfit lists**, for example Personal and Public. An avatar can have several lists, each pointing at its own outfits folder under the avatar (like `Outfits Personal` and `Outfits Public`) and keeping its own blueprint IDs, platforms, blendshapes and material swaps. Pick the list from the new **Outfit list** dropdown, add one with **+**, rename or delete it from **▾**. Your existing setup becomes the first list and keeps its settings files, so nothing needs migrating.
- Only one list's folder is in a build. Switching lists, selecting an outfit or uploading shows that list's folder and tags the other lists' folders `EditorOnly` (and disables them).
- **All lists…** next to Batch Upload uploads every list in one batch after a confirmation that lists what each list will upload and warns about blueprint IDs shared between lists. Status and the summary name outfits as "List / Outfit". When it finishes or is cancelled, the window's list is shown again. The normal Batch Upload button still uploads only the active list.
- **New avatars** (shown with more than one list) sets the release status new avatars from that list start with, instead of the Defaults page's.

### Fixed

- Switching to another avatar with the same outfit names no longer carries the previous avatar's outfit settings over in the window.

## [1.3.0] - 2026-11-30

### Added

- **Commission tab: build an avatar for someone else without their login.** Your client makes a request file with the new Synthos Avatar Receiver (for a placeholder it uploads for them, or one of their avatars) and a password only they know. Load the request, pick the outfit and the platforms they asked for, and optionally a name, description, thumbnail (resized to 800x600) and a note to them. **Build for handoff** runs the normal SDK build with all your tools and their avatar ID, PC first, and uploads nothing. Your outfit keeps its own ID afterwards. You get a `.synavatar` file in `Handoff/<avatar>/<date>` next to `Assets`, locked so only their password opens it, and they upload it to their own account with the Receiver.
- **Lock again for a new request** locks the same build for a new request without rebuilding, for when a client forgets their password. It only works for the same avatar.
- **Copy guide link** and **Open** in the Commission tab, for the step-by-step client guide at https://grimreaper35487.github.io/Synthos-VRC-Packages/receiver/.
- VRCFury's PC/mobile parameter sync is set up for the client's avatar ID during the PC handoff build, so PC and mobile viewers see the same toggles even though the maker never uploads.
- Depends on the new **Synthos Avatar Receiver** package, which lives in this repo's `AvatarReceiver/` folder. Each release builds both at the same version.

### Changed

- The README explains commissions and avatar setups in more detail and points clients to their guide.

## [1.2.0] - 2026-11-29

### Added

- **Learning pass for Avatar Compressor's size limit** (Batch Upload section, on by default, shown only when Avatar Compressor 1.4.2 or newer is installed) - Avatar Compressor's "Keep under the mobile size limit" learns from each build how far its download prediction is off for each avatar. With this on, every Android/iOS outfit it hasn't learned yet (with the size limit on) is built once without uploading before that platform's uploads, so its real upload already fits close to the limit. Outfits it has learned don't get the extra build, so later batches run as before. A failed learning build is logged and the upload goes ahead. The status bar says "Learning upload size ... build only", the learning builds' size reports are left out of the summary, and they don't count as uploads.
  - With Avatar Compressor 1.4.2 or newer, learning happens on the uploads themselves instead: when an outfit is built without its learned correction (its first build, or the compressor sees it changed since: other settings, or new or edited textures) and the correction would change what is made smaller, the compressor stops the build once it has measured and learned, before anything is uploaded, and the uploader builds the same outfit again right away, once. Outfits that fit without shrinking anything aren't built twice, and outfits that changed are caught too.

## [1.1.0] - 2026-10-17

### Added

- **New Outfit Setup** (Express and Advanced) - Outfits that don't have a Blueprint ID yet get an **Express setup** button. It clears the PipelineManager's Blueprint ID so the SDK creates a new avatar, applies your default name, description, release status and content warning tags, captures a thumbnail (from a scene camera against a solid color, or a fixed image), builds and uploads, and writes the new Blueprint ID back into the outfit. **Advanced** opens the same flow with the name, description, tags, release status and thumbnail editable for that outfit first. If SPS or DPS components are found on the avatar, *Sexually Suggestive* is ticked automatically. New avatars are always created from the PC (Windows) build target and the PC avatar root. If an upload fails after the avatar was created, its Blueprint ID is kept so the next try doesn't create a second avatar. The defaults (`{outfit}` and `{avatar}` work in the name and description) are saved across sessions. Ported from [TheSilentD3ath/VRChat-outfit-batch-uploader](https://github.com/TheSilentD3ath/VRChat-outfit-batch-uploader).
- **Tabs** - The window is split into **Outfits**, **New Outfits** (with a count of outfits that still need setup) and **Defaults**.
- **Why each upload was skipped** - The end-of-queue summary shows the reason next to every skipped or failed upload, read from the SDK's own error, including each entry of a validation error list and errors wrapped in other exceptions. Each outfit is listed once: platforms that failed for the same reason share a line, others get a line each, and the header counts both, e.g. "3 uploads, 2 outfits". The Console logs a "Skipped '<outfit>' (<platform>) - reason: ..." line for every skip and puts the reason at the top of the full error, and validation skips show the reason in the status bar.
- **Update Descriptions** (next to Base Version) - Writes the Base Version into the description of every included outfit without building or uploading. Its dropdown has **Replace full description...**, which sets the whole description for all of them (`{version}` is replaced by the Base Version). Failures are logged with their reason and listed in the status bar.
- **Avatar Compressor size adjustments in the summary** - When Avatar Compressor's "Keep under the mobile size limit" makes textures smaller (or the avatar is still over the limit), it hands its report to the uploader instead of showing a popup, so the batch never stops for it. The end-of-queue summary lists them under **Adjusted to fit**, one line per outfit and platform.

### Changed

- **Blendshapes are backed up and restored per avatar root** like materials, so one outfit's offsets no longer carry over into the next, also in Same Project Mode.
- **Cancel waits for the current build to stop**, then restores the base materials and blendshapes. A failed build target switch now stops the batch instead of uploading for the wrong platform.
- **Only the SDK's own validation and build-blocked errors are skipped automatically.** Other errors stop the batch unless "Proceed on error" is on.
- **Base Version only replaces the old version text** in the description, instead of rewriting it.
- The upload mode and the Android/iOS link setting are remembered between sessions.
- The legacy `Assets/VRC_Batch_Uploader` folder is migrated before cleanup is offered, and moved to the trash instead of deleted.
- Outfits that are missing from the scene are reported as skipped.

### Removed

- The option to accept the SDK's build auto-fixes without review.

### Fixed

- **Version updates on descriptions saved by VRChat** - VRChat stores dots as a look-alike character (U+2024), so "v3.19" could become "v3.19.19". Both are now recognized.
- **Materials embedded in FBX files and scene-only materials** are now restored correctly. Original materials are recorded by their global object ID; backups from older versions can still be read.

## [1.0.3] - 2026-10-05

### Added

- **Error sound** - Plays an alert when an upload fails.
- **Proceed on error** - If an outfit fails, logs a warning and continues with the rest of the queue instead of stopping the batch.

## [1.0.2] - 2026-10-05

### Removed

- The legacy **Tools > Batch Uploader** menu shortcut.

## [1.0.1] - 2026-10-05

### Changed

- Menu items and the display name are now **Batch Uploader**.

## [1.0.0] - 2026-10-05 - Synthos Edition

First release as a VPM package, based on [TheSilentD3ath/VRChat-outfit-batch-uploader](https://github.com/TheSilentD3ath/VRChat-outfit-batch-uploader) v1.0.

### Added

- Uploads every outfit for PC, Android and iOS in one run, grouped by platform so the build target only switches once per platform.
- Per-slot material overrides for each platform, and per-outfit blendshape offsets, applied before each build and restored afterwards.
