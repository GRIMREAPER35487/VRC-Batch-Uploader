# Synthos Avatar Receiver

Get a commissioned avatar without sharing your VRChat login.

Your maker builds the avatar for an avatar ID on **your** account and sends you a locked file. You open it with a password only you know and upload it yourself, from your own Unity project, through the VRChat SDK's normal upload calls. Nobody ever needs your login.

Makers build handoff files with the **Commission** tab of the [Synthos Batch Uploader](https://github.com/GRIMREAPER35487/VRC-Batch-Uploader). Both packages live in that repo and are released together at the same version. Clients only need this one.

## What you need

- VCC with a VRChat avatar project. It can be a brand-new, empty one.
- The same Unity version as your maker (for example both on Unity 6). The window tells you if they don't match.
- Build support in Unity Hub for every platform you want: Android for Quest and Android, iOS for iOS. PC needs nothing extra.
- This package. Add it in VCC, then open **Tools > Synthos > Avatar Receiver**.

## 1. Request an avatar

1. Log in with the VRChat SDK panel (**VRChat SDK > Show Control Panel**).
2. Pick the avatar it goes on:
   - **Upload placeholder avatar** (recommended): uploads a small private cube avatar with the SDK's normal upload. The finished avatar replaces it.
   - **Or one of your avatars:** the finished avatar replaces whatever is on it now.
3. Tick the platforms you want.
4. Pick a password of at least 8 characters. It isn't saved anywhere and isn't in the request file.
5. **Save request file...** and send the `.synrequest` file to your maker. It holds the avatar ID, your display name, the platforms and a public key, but no password and nothing to log in with.

## 2. Upload what you got

1. Your maker sends back a `.synavatar` file.
2. On the **Upload** tab, choose the file, type your password and click **Unlock**. The window shows what's inside and checks the avatar is on your account.
3. Click **Upload to my avatar**. It uploads each platform in turn and switches the build target between them, which reloads scripts. It carries on by itself, so keep the SDK panel open.

## If you forget the password

Make a new request for the **same avatar** (pick it under "one of your avatars") with a new password and send it to your maker. They can lock the same build again in seconds without rebuilding.

## How it's locked

- **The key:** your password and a random salt go through PBKDF2-SHA256 (310,000 rounds) to make an X25519 key pair. Only the public half is in the request.
- **The file:** the maker's Batch Uploader locks it with AES-256 using a key from X25519 + HKDF-SHA256, and an HMAC-SHA256 over the whole file. A wrong password or a damaged file is refused before anything is unlocked.
- **If files leak:** anyone with both the request and the handoff file still can't open it without the password.

The built avatar files themselves are what VRChat stores and serves, the same as any upload.

## Rules worth knowing

- **Licenses:** whoever uploads guarantees they have the rights to everything in the avatar (VRChat Terms of Service, section 8.4). If the base or assets are licensed per person, for example a Booth base, you may need your own license.
- **No modified SDK:** the package only uses the VRChat SDK's public functions (`VRCApi`, the copyright agreement, and the normal Build & Upload for the placeholder), with no changes to the SDK.
