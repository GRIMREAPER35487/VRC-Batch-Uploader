# Synthos Avatar Receiver

This lets you get a commissioned avatar without giving your maker your VRChat login.

Your maker builds the avatar on their computer and sends you one locked file. You open it with a password only you know and upload it to your own account with a couple of clicks.

## >>> [Read the step-by-step guide](https://grimreaper35487.github.io/Synthos-VRC-Packages/receiver/)

The guide starts from nothing: installing the VRChat Creator Companion, making a project, adding this package, and then the request and upload, with fixes for every message you might see. In Unity, the **Help** button in the Receiver window opens it too.

## In short

1. In Unity, open **Tools > Synthos > Avatar Receiver** and log in with the VRChat SDK panel.
2. On the **Request** tab, choose the avatar it goes on (or upload a placeholder), tick your platforms, set a password, and send the `.synrequest` file to your maker.
3. When your maker sends back a `.synavatar` file, go to the **Upload** tab, choose it, type your password, click **Unlock**, then **Upload to my avatar**.

Forgot the password? Make a new request for the same avatar and send it to your maker. They can lock it again without rebuilding.

## For makers

Handoff files are built with the **Commission** tab in the [Synthos Batch Uploader](https://github.com/GRIMREAPER35487/VRC-Batch-Uploader). It has a **Copy guide link** button so you can send the guide to new clients.

## How it's locked

Your password and a random salt go through PBKDF2-SHA256 (310,000 rounds) to make an X25519 key pair, and only the public half goes in the request. The handoff file is encrypted with AES-256 using a key from X25519 + HKDF-SHA256, with an HMAC-SHA256 check over the whole file. A wrong password or a damaged file is rejected before anything is unlocked. The upload uses only the VRChat SDK's normal public functions.
