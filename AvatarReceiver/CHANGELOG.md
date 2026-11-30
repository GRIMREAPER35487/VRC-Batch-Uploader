# Changelog

All notable changes to this project will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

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
