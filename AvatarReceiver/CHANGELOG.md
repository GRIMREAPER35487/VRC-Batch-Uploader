# Changelog

All notable changes to this project will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [1.3.0-beta.5] - 2026-11-30

### Added

- A step-by-step guide for clients at https://grimreaper35487.github.io/Synthos-VRC-Packages/receiver/, starting from installing the Creator Companion. The **Help** button in the window opens it.

### Changed

- The window text, status messages and README are reworded to be shorter and plainer.

### Fixed

- **The build target stayed on Android or iOS after an upload** - Uploading each platform switches Unity's build target, and the receiver only logged a note at the end instead of switching back. When an upload finishes, stops or is cancelled, it now switches back to the platform you started on, after anything still being sent has ended. The result message stays in the window through the reload that switch causes.

## [1.3.0-beta.4] - 2026-11-30

### Fixed

- **Larger avatars never uploaded** - The cause of "Failed to upload file" every time. The SDK sends files that VRChat asks for in parts (anything but small ones) and reports their progress from a background thread. The receiver's progress update redrew its window right there, which Unity only allows on the main thread, so the error broke the SDK's send and the upload failed. Progress from a background thread is now only stored and shown on the next editor update, and a progress report can never break an upload.
- **Trying again stopped at the thumbnail** - When an earlier try had already set the thumbnail, uploading the same image again stopped with "This file was already uploaded" before the avatar file was even checked. The same thumbnail counts as done now, and a thumbnail, name or description that can't be updated only warns in the console: the avatar itself is always uploaded.

## [1.3.0-beta.3] - 2026-11-30

### Fixed

- **The window could break and stop drawing** - Its buttons opened file pickers, progress bars and dialogs, and changed what the window shows, in the middle of drawing it. Unity's layout broke and the window stopped drawing until it was reopened. Button actions now run right after the window is drawn.
- **The avatar file could reach VRChat without going on the avatar** - The SDK reported "Failed to upload file" while sending the avatar file, but the file had in fact reached VRChat. The name, description and thumbnail were updated and the avatar kept the placeholder. Trying again then stopped at "This file was already uploaded", because the SDK refuses to send the same file twice and so never put it on the avatar. After each platform, the receiver now checks that the avatar really uses this exact file, by its checksum and with VRChat having finished storing it. When the file is stored but the avatar doesn't use it yet, it puts it on the avatar with the same request the SDK's upload ends with. A copy that never finished is removed, so the next try sends it fresh. The SDK can also give up without an error, and that no longer counts as uploaded.
- **A failed upload could no longer be tried again** - The build target switch between platforms reloads scripts, which reset the window, so the unlocked file was gone and had to be opened and unlocked again. The window now keeps the opened file, the tab and the request settings across reloads, checks the unlocked files against their checksums again, and **Upload to my avatar** is ready to try again.

## [1.3.0-beta.2] - 2026-11-30

No changes to the receiver. Released with the Batch Uploader's fix for VRCFury's PC/mobile parameter sync in handoff builds.

## [1.3.0-beta.1] - 2026-11-29

First release. Released with the Synthos Batch Uploader and kept at the same version as it (both come from the same repo), so the handoff formats always match.

### Added

- **Avatar Receiver window** (Tools > Synthos > Avatar Receiver): get a commissioned avatar without sharing your VRChat login.
- **Request:** pick an avatar on your account, or upload a small private placeholder through the SDK's normal upload, then pick the platforms and a password. It saves a `.synrequest` file for the maker with the avatar ID, your display name, the platforms and a public key made from the password. The password itself is never saved or sent.
- **Upload:** open the `.synavatar` file the maker sends back and type the password. It checks every file's checksum, that the avatar is on the logged-in account, that the Unity versions match, and that build support is installed. Then it sets the name, description and thumbnail and uploads each platform's file through the SDK's own upload calls. It switches the build target per platform and carries on after the script reload.
- **Locking:** X25519 key pairs made from the password with PBKDF2-SHA256 (310,000 rounds), AES-256-CBC with HKDF-SHA256 keys, and an HMAC-SHA256 over the whole file. A wrong password, a damaged file or another request's file is refused before anything is unlocked. Tested against the RFC 7748 and RFC 5869 test vectors.
- **For makers:** the request and handoff formats (`HandoffRequest`, `HandoffPackage`) the Synthos Batch Uploader uses to build handoff files.
