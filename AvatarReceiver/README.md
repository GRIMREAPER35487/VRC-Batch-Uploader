# Synthos Avatar Receiver

Lets you get a commissioned avatar without giving your maker your VRChat login.

You send your maker a request file, they build the avatar for you and send back a locked file, and you upload it from your own Unity project with a password only you know. Makers use the Commission tab in the [Synthos Batch Uploader](https://github.com/GRIMREAPER35487/VRC-Batch-Uploader). If you're the client, this is the only package you need.

## Before you start

- Make a VRChat avatar project in VCC. An empty one is fine.
- Use the same Unity version as your maker. The window will tell you if they don't match.
- If you want Quest/Android or iOS, add Android or iOS build support to that Unity version in Unity Hub. PC doesn't need anything extra.
- Add this package in VCC and open it from **Tools > Synthos > Avatar Receiver**.

## Making a request

1. Open the VRChat SDK panel and log in.
2. Choose which avatar it'll go on. The easiest way is **Upload placeholder avatar**, which uploads a small private cube. You can also pick one of your existing avatars, but it gets replaced.
3. Tick the platforms you want.
4. Set a password (8 characters or more). It isn't saved anywhere, so don't forget it.
5. Click **Save request file...** and send the `.synrequest` file to your maker. It only has the avatar ID, your display name, the platforms and a public key in it. No password or login.

## Uploading the avatar

1. Your maker sends you a `.synavatar` file.
2. Go to the **Upload** tab, choose the file, type your password and click **Unlock**. You'll see what's in it and whether the avatar is on your account.
3. Click **Upload to my avatar** and leave the SDK panel open. If there's more than one platform, Unity switches between them and reloads a few times. That's normal, and it carries on by itself. When it's done it switches back to the platform you started on.

## Forgot your password?

Make a new request with a new password, pick the same avatar from your list, and send it to your maker. They can lock the same build again without rebuilding it.

## How the locking works

Your password is turned into a key pair (PBKDF2-SHA256 with 310,000 rounds, then X25519), and only the public half goes in the request. The maker's file is encrypted with AES-256 using a key from X25519 + HKDF-SHA256, with an HMAC-SHA256 check over the whole file, so a wrong password or a damaged file is rejected before anything is unlocked. Someone with both files still can't open them without the password.

Once uploaded, the avatar is stored by VRChat like any other upload.

## Good to know

- Whoever uploads an avatar is the one telling VRChat they have the rights to everything in it (section 8.4 of VRChat's Terms of Service). If a base or asset is licensed per person, like a lot of Booth bases, you might need your own copy.
- Nothing in the VRChat SDK is modified. The package only uses the SDK's normal public functions.
