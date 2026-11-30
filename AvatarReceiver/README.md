# Synthos Avatar Receiver

This lets you get a commissioned avatar without giving your maker your VRChat login.

Normally, if someone makes an avatar for you, they either need your VRChat login to upload it, or you have to set up their whole project yourself. With this, your maker does all the building on their computer and sends you one locked file. You open it with a password only you know and upload it to your account with a couple of clicks.

You don't need to know Unity to do this. This guide walks through everything from scratch.

## How it works, in short

1. You make a **request file** and send it to your maker. It tells them which avatar on your account to build for.
2. Your maker builds the avatar and sends you back a **handoff file**.
3. You open the handoff file with your password and click upload. Done.

You'll do steps 1 and 3 in a free program called Unity, which is what VRChat uses for avatars. The setup below only has to be done once.

## Before you start

You'll need:

- A Windows PC.
- A VRChat account that's allowed to upload avatars. VRChat only lets accounts upload once they've reached the **New User** trust rank. If you've played for a while you probably have it. If you're not sure, try the placeholder upload in Part 2. The SDK will tell you if your account can't upload yet.
- To know which **Unity version** your maker is using. Ask them. You have to use the same one, or the avatar won't work.
- To know which **platforms** you want: PC, Quest/Android, iOS, or a mix. If you're not sure, ask your maker what they're building.

## Part 1: One-time setup

### 1. Install the VRChat Creator Companion (VCC)

The VCC is VRChat's official program for making projects. It also installs Unity for you.

1. Go to [vrchat.com/home/download](https://vrchat.com/home/download) and download the **Creator Companion**.
2. Run the installer and open the VCC.
3. If it asks to install Unity Hub and Unity, say yes and let it finish. This can take a while. If your maker uses a different Unity version than the one the VCC installs, ask them how they set theirs up.

### 2. Add Quest/Android or iOS support (skip this if you only want PC)

Unity needs an extra add-on for each non-PC platform.

1. Open **Unity Hub** (the VCC installed it).
2. On the left, click **Installs**.
3. Find the Unity version you're using, click the **gear icon** next to it, then **Add modules**.
4. Tick **Android Build Support** for Quest/Android, and/or **iOS Build Support** for iOS.
5. Click **Install** and wait for it to finish.

### 3. Make a project

1. In the VCC, click **Create New Project**.
2. Pick the **Avatars** template.
3. Give it a name, like "My Commissions", and click **Create Project**.

It can be completely empty. You don't have to put anything in it.

### 4. Add the Synthos packages to the VCC

1. In the VCC, go to **Settings** (bottom left), then the **Packages** tab.
2. Click **Add Repository** and paste this link:
   ```
   https://grimreaper35487.github.io/Synthos-VRC-Packages/index.json
   ```
3. Click **I Understand, Add Repository**.

### 5. Install the Avatar Receiver into your project

1. In the VCC, go to **Projects** and click **Manage Project** on the project you just made.
2. Find **Synthos Avatar Receiver** in the list and click the **+** button next to it.
3. Click **Open Project**. Unity starts. The first time it opens, it can take several minutes.

### 6. Log in to VRChat inside Unity

1. In Unity's top menu bar, click **VRChat SDK > Show Control Panel**. A window opens.
2. Log in with your VRChat account. This is VRChat's own login, the same one every creator uses. You're not giving it to anyone.
3. Keep this window open the whole time you use the Receiver. You can drag it next to other windows or dock it as a tab.

### 7. Open the Receiver

In Unity's top menu bar, click **Tools > Synthos > Avatar Receiver**. It should say "Logged in as" with your name at the top. If it says you're not logged in, go back to step 6.

## Part 2: Make your request

This is on the **Request** tab of the Receiver.

### 1. Choose which avatar it goes on

Your finished avatar has to go on an avatar that already exists on your account. You have two options:

- **New placeholder (easiest).** Type a name if you want, then click **Upload placeholder avatar**. It uploads a small plain cube to your account, set to private so nobody else can see it. Your finished avatar replaces the cube later. Make sure the VRChat SDK window is open on its **Builder** tab while this runs. It takes a minute or so.
- **Use one of your avatars.** Click **Load my avatars** and pick one from the list. Whatever is on that avatar right now will be replaced, so only pick one you don't mind losing.

When it's chosen, you'll see the avatar's name and ID in a box.

### 2. Tick your platforms

Tick **PC**, **Android / Quest** and/or **iOS**, depending on what you're getting.

### 3. Set a password

Type a password of at least 8 characters, then type it again in the **Again** box.

Write it down somewhere safe. You'll need it in Part 3. It isn't saved anywhere and it isn't put in the request file, so nobody can get it back for you. If you do lose it, see [Forgot your password?](#forgot-your-password) below. It's easy to fix.

### 4. Save and send the request

1. Click **Save request file...** and choose where to save it. A file ending in `.synrequest` is made and its folder opens.
2. Send that file to your maker however you normally talk to them (Discord, email, and so on).

The request file only has your avatar's ID, your VRChat display name, the platforms you picked and a public key in it. There's no password or login in it, so it's safe to send.

Now wait for your maker to finish your avatar.

## Part 3: Upload your avatar

Your maker sends you back a file ending in `.synavatar`. Download it somewhere you can find it, like your Desktop.

1. Open your project in Unity again (VCC > Projects > Open Project) if it isn't open.
2. Open the VRChat SDK window (**VRChat SDK > Show Control Panel**) and make sure you're logged in.
3. Open the Receiver (**Tools > Synthos > Avatar Receiver**) and click the **Upload** tab.
4. Click **Choose...** and pick the `.synavatar` file.
5. Type the password you made in Part 2 and click **Unlock**.
6. You'll see what's inside: the name, who made it, and which platforms are in it. Below that it should say which of your avatars it goes on. If it shows a yellow warning instead, see [Problems](#problems) below.
7. Click **Upload to my avatar**.

### What happens while it uploads

- A progress bar shows how it's going. Big avatars can take a few minutes, depending on your internet.
- If you're getting more than one platform, Unity switches between them. It **freezes for a bit and reloads** each time, especially the first time it switches to Android. This is normal. Don't close Unity. The upload carries on by itself.
- When it's finished, it switches back to the platform you started on and says **Done!**

Your avatar can take a few minutes to show up in VRChat after that. You'll find it in your avatar list in-game, and on the VRChat website under **Avatars**.

## Forgot your password?

No problem, nothing is lost.

1. Go to the **Request** tab.
2. Pick **Use one of your avatars**, click **Load my avatars**, and pick the **same avatar** as before (the placeholder or whichever one you used).
3. Tick the same platforms, set a new password, and save a new request file.
4. Send it to your maker. They can lock your avatar again with the new password without rebuilding it.

## Problems

**"Not logged in"**
Open **VRChat SDK > Show Control Panel** and log in. Leave that window open.

**"This avatar was built with Unity …, but this project is on Unity …"**
Your project is on a different Unity version than your maker's. Make a new project with the same Unity version they used, install the Receiver into it (Part 1, steps 3 to 7), and upload from there.

**"You need Android build support…" (or iOS)**
You haven't added that platform to Unity yet. Do Part 1, step 2, then close and reopen Unity.

**"This avatar isn't on the account you're logged in with"**
You're logged in to the SDK with a different VRChat account than the one you made the request on. Log out in the SDK window and log in with the right account.

**"Wrong password"**
Check for typos and caps lock. If you really can't remember it, see [Forgot your password?](#forgot-your-password). If you're sure it's right, ask your maker to check they sent you the file made for your latest request.

**The upload stopped with an error**
Click **Upload to my avatar** again. It skips anything that already finished and carries on. If it keeps failing, send your maker a screenshot of the Unity **Console** window (**Window > General > Console**), which shows the details.

**Unity is frozen**
When it's switching platforms or uploading, give it a few minutes. Switching to Android for the first time is the slowest part and can take a while on bigger avatars.

## Is this safe?

- Your maker never gets your login or your password.
- The handoff file is locked so that only your password opens it. Your password is turned into a key with PBKDF2-SHA256 (310,000 rounds) and X25519, and the file is encrypted with AES-256 and checked with HMAC-SHA256. A wrong password or a damaged file is rejected before anything is opened. Someone who got hold of both your request file and the handoff file still couldn't open it without the password.
- The upload uses the VRChat SDK's own normal upload functions. Nothing in the SDK is changed.

## Good to know

- Whoever uploads an avatar is the one telling VRChat they have the rights to everything in it (section 8.4 of VRChat's Terms of Service). If the base or assets are licensed per person, like a lot of Booth bases, you might need to buy your own copy. Check with your maker.
- Makers build handoff files with the **Commission** tab in the [Synthos Batch Uploader](https://github.com/GRIMREAPER35487/VRC-Batch-Uploader). As the client, you only need this package.
