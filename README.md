<div align="center">
  <img src="https://raw.githubusercontent.com/GRIMREAPER35487/VRC-Batch-Uploader/main/.github/banner.png" alt="Synthos Batch Uploader" width="100%" />
</div>

<br/>

# Synthos Batch Uploader

[![License: MIT](https://img.shields.io/badge/License-MIT-yellow.svg)](LICENSE)
[![GitHub release](https://img.shields.io/github/v/release/GRIMREAPER35487/VRC-Batch-Uploader?include_prereleases)](https://github.com/GRIMREAPER35487/VRC-Batch-Uploader/releases)
[![GitHub Downloads (latest)](https://img.shields.io/github/downloads-pre/GRIMREAPER35487/VRC-Batch-Uploader/latest/total?label=downloads%40latest)](https://github.com/GRIMREAPER35487/VRC-Batch-Uploader/releases)
[![GitHub Downloads (total)](https://img.shields.io/github/downloads/GRIMREAPER35487/VRC-Batch-Uploader/total?label=downloads%40total)](https://github.com/GRIMREAPER35487/VRC-Batch-Uploader/releases)

> [!TIP]
> **Someone is making you an avatar, and sent you here?** You don't need this tool. You need the free **Synthos Avatar Receiver**, and this guide walks you through everything from scratch:
>
> ### >>> [Client guide: getting a commissioned avatar](https://grimreaper35487.github.io/Synthos-VRC-Packages/receiver/)
>
> **Making avatars for clients?** See [Commissions](#6-commissions-building-for-someone-else).

> [!WARNING]
> **Safety & Backup Advisory:** While the batch uploader is built to be non-destructive by staging material and blendshape overrides in memory and reverting them post-upload, batch operations involve automated platform switching, scene tag updates, and VRChat SDK build calls. Always ensure your avatar project and scene are **backed up or committed to version control (Git)** before running large batch uploads.

A comprehensive Unity Editor workflow automation suite for VRChat avatar creators managing multiple outfits across multiple platforms (PC Windows, Android Quest, and iOS). 

Automates tag switching, blueprint ID assignment, per-outfit blendshape offsets, per-slot material overrides, and seamless cross-platform batch uploads without manual intervention. It can also build an avatar for a client's own account without their login, through the [Commission tab](#6-commissions-building-for-someone-else).

> [!TIP]
> **Beyond outfits: each entry is really an avatar setup**
>
> The tool is named around outfits, but an entry is just a child GameObject under your outfits container. Each one gets its own:
> - **Objects:** everything under that entry is turned on for its build, and every other entry is turned off and tagged `EditorOnly`, so nothing from the others ends up in the upload.
> - **Blueprint ID** for each platform, so it uploads as its own avatar.
> - **Blendshape values** on the body, captured from the scene.
> - **Material swaps** per mesh slot, with separate PC and Android/iOS materials.
>
> That means you can use entries for a lot more than clothes:
> - **Hair and accessory sets:** different hairstyles, hats, glasses, wings, tails, weapons or armor on the same body.
> - **Body variants:** chibi, tall, petite or muscular versions, made with captured blendshapes instead of separate models.
> - **Colorways and styles:** dark and light versions, seasonal palettes, or toon and realistic shading, all by swapping materials.
> - **Public and private editions:** a public version with a few things stripped out and a private one with everything.
> - **Quest-friendly versions:** an entry with heavy extras removed and mobile materials swapped in, uploaded only to Android and iOS.
> - **Base-only uploads:** an empty entry for a version with no outfit at all.
> - **Commissions:** build any entry for a client's own avatar (see below).
>
> **Commissions without sharing logins**
>
> You can build an avatar for a client and send them one locked file, which they upload to their own account with their own password. No more asking clients for their VRChat login. See [Commissions](#6-commissions-building-for-someone-else).
>
> **One base avatar for everything**
>
> Without this, keeping several versions of an avatar usually means duplicating it in the scene or keeping separate projects, and fixing the same armature, PhysBone or animation change in every copy. Here you keep one base avatar. Anything you change on the base mesh, armature or animations is in every entry automatically. When you build, the tool goes through each entry, applies its objects, blendshapes, materials and Blueprint ID, and builds it for every platform you ticked.

## Built for Speed: Smart Platform Grouping

Switching Unity's active build target (Windows ↔ Android ↔ iOS) forces heavy asset re-imports and shader recompilations that can take several minutes each time. If you upload manually, you are forced to switch platforms back and forth between outfits, wasting hours babysitting progress bars and clicking through SDK popups.

Synthos Batch Uploader eliminates this by organizing the upload queue by platform:
- **All Windows Avatars First:** Builds and uploads every PC avatar back-to-back with zero platform interruptions.
- **Single Platform Switch:** Automatically switches the build target to Android *only once*.
- **All Android / Quest Avatars:** Builds and uploads every Android avatar in sequence.
- **All iOS Avatars:** Automatically switches to iOS and uploads all iOS avatars to finish the queue.

Once started, the entire queue runs completely unattended—automatically handling platform switches, domain reloads, and sequential uploads so you can simply walk away until everything is finished.

## Features

- **Multi-Platform Batch Synchronization:** Supports both **Single Avatar** mode (for single-model workflows) and **Same Project** mode (synchronizing separate PC, Android, and iOS avatar roots within the same scene). Automatically links and synchronizes Android & iOS target configurations to avoid redundant setup.
- **Smart Material Override Engine:** Configures granular per-slot material overrides for PC, Android, and iOS. Allows creators to easily swap mobile-optimized shaders or quest fallback materials on clothing slots. The materials an outfit replaces are backed up to disk, restored when another outfit is selected or a batch is cancelled, and can be restored any time with **Restore Base**.
- **Per-Outfit Blendshape Offsets:** Captures custom blendshape weights per outfit on the avatar's body/skin `SkinnedMeshRenderer` (e.g., high-heel foot angles, clothing shrink shapes, body adjustments). Automatically applies blendshapes when an outfit is selected and restores the base values when switching to another outfit, so one outfit's offsets never carry over into the next.
- **Automated Tag & Build Leak Isolation:** Automatically switches active outfit GameObjects to `Untagged` while setting all inactive outfits to `EditorOnly`. This guarantees that inactive outfits and their textures/meshes are never bundled into the uploaded avatar file, preventing download size and VRAM bloat.
- **Platform-Grouped Queue Batching:** Instead of switching back and forth between platforms for every individual outfit, the queue intelligently processes all Windows builds first, then all Android builds, and finally all iOS builds. This drastically reduces slow platform switches and saves hours of re-import time.
- **Domain Reload & Crash Recovery:** Uses persistent editor session storage to seamlessly survive Unity domain reloads, script recompilations, and platform switches mid-queue, resuming upload execution automatically once the VRChat SDK re-initializes.
- **Seamless Blueprint ID Management:** Stores and applies unique VRChat Blueprint IDs (`avtr_...`) for every outfit and platform, automatically updating the avatar's `PipelineManager` component before each build.
- **Interactive Outfit Selector & Inspector:** Features an in-editor **Select** button for every outfit, allowing creators to preview, pose, and inspect outfit blendshapes and materials directly in the Unity scene view with full Undo support.
- **Audible Chimes & Error Alerts:** Features an optional completion chime when the entire batch finishes, plus immediate audio alert tones if an avatar encounters a build or upload error.
- **Proceed & Warn on Error:** Optional "click and walk away" mode to log warnings and continue uploading the remainder of the queue if an outfit fails, preventing a single failure from halting an entire batch.
- **New Outfit Setup (Express & Advanced Modes):** Streamlines setting up and uploading brand-new outfits that don't have a Blueprint ID yet. Includes one-click **Express Setup** (clears PipelineManager ID, auto-generates thumbnails, auto-detects SPS/DPS content warnings, builds and uploads as a new avatar, and writes back the newly generated ID; new avatars are created from the PC (Windows) build target) and **Advanced Setup** for per-outfit review and customization.
- **Outfit Lists (e.g. Personal and Public):** Give one avatar several outfit lists, each with its own outfits folder and its own blueprint IDs, platforms, blendshapes and material swaps. Switch lists from a dropdown instead of re-entering configs. Only the active list's folder goes into a build: the other lists' folders are tagged `EditorOnly` while it uploads. See [Outfit lists](#outfit-lists-personal-and-public).
- **Commission Handoff:** Build an avatar for a client without their VRChat login. They request it with the free Synthos Avatar Receiver, you build it in the **Commission** tab, and they upload the locked file to their own account with their password. See [Commissions](#6-commissions-building-for-someone-else) and the [client guide](https://grimreaper35487.github.io/Synthos-VRC-Packages/receiver/).
- **Automated Legacy Migration:** Seamlessly detects and imports existing outfit data, blendshapes, material overrides, and blueprint IDs from previous tool configurations (`ProjectSettings/VRC_Batch_Uploader/` and `ProjectSettings/ShiroTools/`) without losing project data.

## How It Works

- **Scene Hierarchy Detection:** Locates your avatar root and identifies the outfits container (`Outfits` by default). Each direct child GameObject represents an individual outfit.
- **Non-Destructive State Staging:** When an outfit is activated or uploaded, base material assignments and original blendshape snapshots are safely cached in memory. The active outfit is tagged `Untagged` and enabled, while all other outfits are tagged `EditorOnly` and disabled.
- **SDK Builder API Hooking:** Interfaces directly with the official VRChat SDK builder (`VRCSdkControlPanel.TryGetBuilder<IVRCSdkAvatarBuilderApi>()`) to trigger automated avatar builds and uploads asynchronously.
- **Platform Grouping & Queue Recovery:** The batch queue organizes uploads by target platform to prevent unnecessary platform switches. When a platform switch occurs (triggering a Unity domain reload), session data persists across reloads and resumes the queue once the SDK builder is ready.
- **Automatic Post-Upload Reversion:** Once uploads finish or if a build is canceled, base materials and original blendshape snapshots are cleanly restored, and the avatar can optionally reset to its default outfit.

## How to Use

### 1. Scene Setup
1. Under your avatar root, ensure all outfit or configuration GameObjects are placed as direct children under a single container GameObject (named **`Outfits`** by default). Each child can represent an outfit, hairstyle variant, accessory loadout, or full avatar configuration.
2. If using **Same Project** mode for cross-platform uploads, have your PC, Android, and/or iOS avatar roots in the same scene.

### 2. Opening the Tool
- In the Unity menu bar, navigate to **Window** → **Synthos** → **Batch Uploader** or **Tools** → **Synthos** → **Batch Uploader**.

### 3. Tool Configuration
The window has a header with your setup, then the **Outfits**, **New Avatar Defaults** and **Commission** tabs. On the Outfits tab the outfit list is on the left and the selected outfit on the right, with the batch buttons at the bottom. Click the setup summary in the header to open the setup panel (it opens on its own until an avatar is set).

1. **Upload Mode:**
   - **Single Avatar:** For uploading an avatar to the active build target.
   - **Same Project:** Synchronizes separate PC, Android, and iOS avatar root hierarchies within one scene.
2. **Avatar Roots:** Assign your avatar root GameObject(s). If only one avatar is present in the scene, it will be auto-detected.
3. **Avatar Skin:** Assign the `SkinnedMeshRenderer` containing body or outfit blendshapes (auto-detected).
4. **Outfits Folder:** At the top of the outfit list, enter the name of your outfits parent container (default: `Outfits`).

#### Outfit lists (Personal and Public)
Use lists when the same avatar has two sets of uploads, for example private outfits for yourself and public versions for everyone.
1. Put each set in its own folder under the avatar, for example `Outfits Personal` and `Outfits Public`.
2. Click **+** next to the list buttons at the top of the outfit list and give the new list a name and its folder. Your existing setup stays as the first list (rename it from the **⋯** menu).
3. Each list keeps its own blueprint IDs and settings, even for outfits with the same name, so Personal and Public upload to separate avatars on VRChat.
4. **New avatars** sets the release status (private or public) for avatars created from that list with Express or Advanced setup.
- The window shows one list at a time. Switching lists, selecting an outfit or uploading shows that list's folder and tags the other lists' folders `EditorOnly` (and disables them), so a Public upload never contains Personal outfits.
- **Batch Upload** uploads the active list only. **Lists…** next to it opens a window with a checkbox per list and how many outfits in each are ready. Tick the lists you want and click **Upload** to do them in one batch, so each platform switch happens once. It warns if two ticked lists share a Blueprint ID, and it remembers your ticks for the session. When it finishes, the window's list is shown again.

### 4. Configuring Outfits
Click an outfit in the list to show its settings on the right. Use the search box and the **Show** filter (All, Ready, New outfits, Not in batch) to find outfits in a long list.

1. **Blueprint ID:** For each detected outfit, paste its unique VRChat Blueprint ID (`avtr_...`).
2. **Target Platforms:** Check **Win**, **And**, and/or **iOS** to define which platforms each outfit should build for.
3. **Blendshape Overrides:**
   - Expand the outfit's **BlendShapes** foldout.
   - Adjust your avatar's blendshapes in the scene (e.g., high-heel foot angle, clothing shrink shapes).
   - Click **"Capture current skin values"** to lock in those offsets for that specific outfit.
4. **Material Overrides:**
   - Expand **Material Overrides** to specify custom materials per mesh slot.
   - Assign separate PC and Android/iOS override materials.
   - The tool swaps them in before building and reverts to your original base materials after the upload finishes.

### 5. Inspecting & Uploading
- **Upload only some outfits:** In the outfit list, Shift+click picks a range and Ctrl+click (Cmd on Mac) adds or removes one. With two or more picked, the button becomes **Batch Upload Picked (n)** and uploads only those. Picked outfits upload even with **Include in batch** unticked, but they still need a Blueprint ID, and the ▾ side choice still applies. A plain click, **Clear** or Esc goes back to the whole list.
- **Which side (▾ next to Batch Upload):** **All platforms**, **Just PC (Windows)** or **Just Mobile (Android and iOS)**. The button and the ready count show the choice, for example "Batch Upload Public · PC (4)". It narrows the batch only: each outfit still uploads just to the platforms ticked on it, and an outfit's own **Upload** button always does every ticked platform. **Lists…** uses the same choice.
- **Upload while the next outfit builds** (in Batch Upload's options): each outfit is built, then uploaded in the background while the next one builds, so uploads stop adding to the batch's time. The bundle is built uncompressed and compressed on a worker thread before its upload, so that doesn't hold up the editor either, and the size limits are checked on the compressed file. The batch waits for the uploads before it switches platform and at the end, and a line under the button shows what is uploading.
- **Set up new (n):** Next to **Batch Upload** when the list has outfits without a Blueprint ID. It does the first upload for all of them: Express setup runs on each one in turn, with the **New Avatar Defaults**, after one confirmation. Each becomes a new avatar on VRChat from the PC build, and its new Blueprint ID is saved. Outfits with **Include in batch** unticked are skipped. **Stop** finishes the outfit that's uploading and leaves the rest. When it's done, use **Batch Upload** for the Android and iOS versions.
- **Select Button:** Activates a single outfit in the scene (sets tags to `Untagged` / `EditorOnly`, updates the PipelineManager ID, and applies blendshapes and material overrides) for inspection without building.
  Each row in the outfit list has its own **Select** button, so you can switch outfits without opening them first. Double-clicking a row does the same.
- **Clone…:** Copies an outfit under a new name on every platform avatar (PC, Android and iOS), with its platforms, blendshapes and material overrides. Overrides that point inside the outfit are moved to the copy. The copy has no Blueprint ID, so it uploads as a new avatar. Find it next to **Select** and **Ping**, or right-click a row in the list.
- **Organize lists (⇄):** The ⇄ button next to the list picker (also in the ⋯ menu) opens a window with every list side by side. Click outfits to pick them (Ctrl or Shift for more), then drag them onto another list or use **Move to ▾**. **New list…** there makes a list such as Archive. Each outfit moves on every platform avatar and keeps its Blueprint ID and settings, so it stays the same VRChat avatar. If a list's folder doesn't exist on an avatar yet, it's made next to the old list's folder. Undo puts the objects back but not the settings, so move outfits back instead.
- **Move ▾:** Moves the selected outfit to another list from its header. Also in the right-click menu of a row, under **Move to list**.
- **Base Version:** Sits above **Batch Upload**. It's written into the description of each outfit you upload, and **Update Descriptions** writes it without uploading.
- **Upload Button:** Directly builds and uploads that specific outfit to the active platform.
- **Batch Upload All:** At the bottom of the window. **Options** next to it holds reset to 1st outfit, proceed on error, the sounds and the learning pass. Sequentially builds and uploads every outfit marked with **"Include in batch"**. Prompts for SDK confirmation once at the start and runs the full multi-platform queue unattended, playing a completion chime when finished.

### 6. Commissions: Building for Someone Else
The **Commission** tab lets you build an avatar for a client without needing their VRChat login. You build it in your own project with all your usual tools, the client uploads it to their own account, and neither of you shares a password.

> [!TIP]
> **Send your client this link first:** [https://grimreaper35487.github.io/Synthos-VRC-Packages/receiver/](https://grimreaper35487.github.io/Synthos-VRC-Packages/receiver/)
>
> It's a step-by-step guide for people who have never opened Unity. It covers installing the VCC, the Receiver and Android/iOS support, making the request, uploading, and what to do about each error. You can copy it any time with **Copy guide link** in the Commission tab.

#### How a commission goes

1. **Your client sends you a request.** They install the free Synthos Avatar Receiver, choose an avatar on their account (or upload a placeholder cube), tick the platforms they want, set a password, and send you a `.synrequest` file. You get the Receiver automatically with the Batch Uploader.
2. **You load it.** In the Commission tab, click **Load request...**. You'll see who it's for, the avatar it goes on, the platforms they asked for and their Unity version.
3. **You pick what to build.**
   - **Outfit:** any entry from your outfit list. Its objects, blendshapes and material swaps are applied like a normal build.
   - **Platforms:** only the ones they asked for can be ticked.
   - **Avatar name and description:** set on their avatar when they upload. Leave the name empty to keep theirs.
   - **Thumbnail** (optional): resized to 800x600, like the SDK does.
   - **Note to them** (optional): shown in their Receiver when they open the file, for things like "the menu toggles are under Extras".
4. **You click Build for handoff.** It runs the normal SDK build with their avatar ID in place of yours, for each platform, PC first. Nothing is uploaded, and your outfit keeps its own Blueprint ID afterwards.
5. **You send the file.** It's saved as `Handoff/<avatar name>/<date and time>/<avatar name>.synavatar` in your project folder. **Show in Explorer** opens it. Send that one file to your client.
6. **They upload it.** They unlock it with their password and click **Upload to my avatar**. The Receiver uploads each platform to their avatar using the VRChat SDK's normal upload.

#### What's in the file

- The built avatar for each platform, the thumbnail, and the name, description and note.
- It's locked with your client's key from the request, so only their password opens it. You can't open it again yourself, and neither can anyone it gets forwarded to.
- No login details, yours or theirs.

#### Good to know

- **Unity version:** you both need to be on the same Unity version, because VRChat only loads avatars built with the version they're uploaded from. The request shows their version, and the tab warns you if it doesn't match yours.
- **Build support:** you need Android or iOS build support installed for those platforms, the same as a normal upload.
- **VRCFury:** if the avatar uses VRCFury, its parameter sync between PC and mobile is set up for the client's avatar ID during the PC build, so PC and Quest users see the same toggles.
- **Forgotten password:** your client makes a new request for the same avatar and sends it to you. Click **Lock again for a new request...** and pick it. It locks the same built files for the new request in a few seconds, without rebuilding. It only works for the same avatar ID.
- **Cancelling:** if you cancel partway, the file still has the platforms that finished, so you can send that or build again.
- **Changes later:** for an update, build again from the same request. The client uploads the new file over their avatar the same way.
- **Licenses:** whoever uploads is the one telling VRChat they have the rights to everything in the avatar. If you use per-person licensed bases or assets, like many Booth bases, the client may need their own copy.

### 7. Preferences & Settings
- **Reset to First Outfit:** Automatically resets the avatar in your scene to the first outfit after a batch upload finishes.
- **Sound Notification:** Toggles the audio chime played when a batch upload completes.
- **Link Android & iOS:** Keeps Android and iOS platform toggles synchronized so mobile configurations mirror each other.

## Requirements

- **Unity 2022.3** (VRChat avatar development environment)
- **VRChat Avatars SDK (VRCSDK3-AVATAR >= 3.5.0)**
- **Android / iOS Build Support:** Required in your Unity installation if compiling mobile avatar variants.

## Installation via VPM (VRChat Creator Companion / ALCOM)

Add the Synthos package repository:
```
https://grimreaper35487.github.io/Synthos-VRC-Packages/index.json
```
Then search for **Synthos Batch Uploader** in the package list and click **Install**. You can also use the **Add to VCC** button on the [package listing page](https://grimreaper35487.github.io/Synthos-VRC-Packages/).

Clients getting a commission only need **Synthos Avatar Receiver** from the same list. The [client guide](https://grimreaper35487.github.io/Synthos-VRC-Packages/receiver/) covers installing it.

## What's Next

- ~~**Sound on Error:** An audible alert tone that plays immediately if an avatar encounters a build or upload error.~~ *(Added in v1.0.3)*
- ~~**Proceed & Warn on Error:** An option to log a warning and continue uploading the rest of the queue if an avatar fails, preventing a single failure from halting an entire unattended batch.~~ *(Added in v1.0.3)*
- ~~**New Outfit Setup (Express & Advanced Modes):** *(Port from [TheSilentD3ath/VRChat-outfit-batch-uploader](https://github.com/TheSilentD3ath/VRChat-outfit-batch-uploader))* Streamlines setting up and uploading brand-new outfits that don't have a Blueprint ID yet, removing the need to manually unbind blueprints, copy IDs, or set tags.~~ *(Added in v1.1.0)*
  - ~~**Express Setup:** A one-click automated path that clears the `PipelineManager` Blueprint ID (so the VRChat SDK registers a fresh avatar), applies template defaults (name, description, release status, content warnings), auto-captures a thumbnail, optionally accepts SDK auto-fixes, builds and uploads the new avatar, and writes the newly assigned Blueprint ID directly back into the tool.~~
  - ~~**Advanced Setup:** Follows the same automated pipeline, but allows reviewing and overriding the name, description, content warning tags, release status, and thumbnail per outfit before building.~~
  - ~~**Global Defaults Configuration:** Configured once and saved across sessions:~~
    - ~~**Name & Description Templates:** Dynamic string templates supporting `{outfit}` and `{avatar}` tokens.~~
    - ~~**Release Status:** Default to Public or Private.~~
    - ~~**Content Warning Tags:** Automatically configures VRChat's five content tags (*Sexually Suggestive*, *Adult Language and Themes*, *Graphic Violence*, *Excessive Gore*, *Extreme Horror*).~~
    - ~~**Auto-Detect SPS/DPS:** Automatically flags the *Sexually Suggestive* tag if SPS (VRCFury Haptic Plug/Socket) or DPS components are detected on the avatar.~~
    - ~~**Thumbnail Automation:** Uses a fixed default image or automatically renders a capture from a scene camera against a solid background color.~~
    - ~~**Auto-Accept SDK Fixes:** Automatically applies the VRChat SDK's proposed build fixes, surviving script recompilations / domain reloads when the editor settles.~~

## Credits & Acknowledgments

- **Upstream Project:** Forked from and based on the original v1.0 release of [TheSilentD3ath/VRChat-outfit-batch-uploader](https://github.com/TheSilentD3ath/VRChat-outfit-batch-uploader) (commit [`3d463c9`](https://github.com/TheSilentD3ath/VRChat-outfit-batch-uploader/commit/3d463c9c24281ba0bc42f8873a7f587698da2ad3), MIT License).
- **Special Thanks & Appreciation:** A huge thank you and appreciation to [TheSilentD3ath](https://github.com/TheSilentD3ath) for creating the original v1.0 base codebase and inspiring the vision to expand and evolve this tool into what it can do today.
  <br><small>*(Personal note: It took so long to push my take here because I wanted to thoroughly test and ensure it didn't cause any issues before releasing it. It's also been really interesting to see how we both ended up taking completely different routes on the features we wanted!)*</small>
- **Enhancements:** Extended and maintained by Synthos.

## License

MIT License - Copyright (c) 2026 Synthos / TheSilentD3ath.
