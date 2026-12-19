# Changelog

All notable changes to this project will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [1.4.0-beta.12] - 2026-12-19

No changes. Released with Synthos Batch Uploader 1.4.0-beta.12 to keep both at the same version.

## [1.4.0-beta.11] - 2026-12-18

No changes. Released with Synthos Batch Uploader 1.4.0-beta.11 to keep both at the same version.

## [1.4.0-beta.10] - 2026-12-18

No changes. Released with Synthos Batch Uploader 1.4.0-beta.10 to keep both at the same version.

## [1.4.0-beta.9] - 2026-12-18

No changes. Released with Synthos Batch Uploader 1.4.0-beta.9 to keep both at the same version.

## [1.4.0-beta.8] - 2026-12-18

No changes. Released with Synthos Batch Uploader 1.4.0-beta.8 to keep both at the same version.

## [1.4.0-beta.7] - 2026-12-18

No changes. Released with Synthos Batch Uploader 1.4.0-beta.7 to keep both at the same version.

## [1.4.0-beta.6] - 2026-12-18

No changes. Released with Synthos Batch Uploader 1.4.0-beta.6 to keep both at the same version.

## [1.4.0-beta.5] - 2026-12-18

No changes. Released with Synthos Batch Uploader 1.4.0-beta.5 to keep both at the same version.

## [1.4.0-beta.4] - 2026-12-18

No changes. Released with Synthos Batch Uploader 1.4.0-beta.4 to keep both at the same version.

## [1.4.0-beta.3] - 2026-12-18

No changes. Released with Synthos Batch Uploader 1.4.0-beta.3 to keep both at the same version.

## [1.4.0-beta.2] - 2026-12-17

No changes. Released with Synthos Batch Uploader 1.4.0-beta.2 to keep both at the same version.

## [1.4.0-beta.1] - 2026-12-16

No changes. Released with Synthos Batch Uploader 1.4.0-beta.1 to keep both at the same version.

## [1.3.0] - 2026-11-30

First release. Released with the Synthos Batch Uploader and kept at the same version (both come from the same repo), so the request and handoff formats always match.

### Added

- **Avatar Receiver window** (Tools > Synthos > Avatar Receiver): get a commissioned avatar without giving your maker your VRChat login.
- **Request tab:** choose an avatar on your account, or upload a small private placeholder through the SDK's normal upload. Tick the platforms and set a password, then save a `.synrequest` file for your maker. It has the avatar ID, your display name, the platforms and a public key made from the password. The password itself is never saved or sent.
- **Upload tab:** open the `.synavatar` file your maker sends back and type the password. It checks every file's checksum, that the avatar is on the account you're logged in with, that the Unity versions match, and that build support is installed. Then it sets the name, description and thumbnail and uploads each platform through the SDK's own upload calls, switching the build target between platforms and carrying on after each reload. When it's done, it switches back to the platform you started on.
- After each platform it checks that the avatar really uses the uploaded file, and if VRChat stored the file but didn't put it on the avatar, it finishes that step. A failed upload can be tried again with one click, and anything already done is skipped.
- **Help** button that opens the step-by-step guide at https://grimreaper35487.github.io/Synthos-VRC-Packages/receiver/, written for people who have never used Unity.
- **Locking:** X25519 key pairs made from the password with PBKDF2-SHA256 (310,000 rounds), AES-256-CBC with HKDF-SHA256 keys, and an HMAC-SHA256 over the whole file. A wrong password, a damaged file or another request's file is refused before anything is unlocked. Tested against the RFC 7748 and RFC 5869 test vectors.
- **For makers:** the request and handoff formats (`HandoffRequest`, `HandoffPackage`) the Synthos Batch Uploader uses to build handoff files.
