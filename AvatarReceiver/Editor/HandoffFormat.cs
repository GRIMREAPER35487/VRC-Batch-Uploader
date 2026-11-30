// The two files a handoff passes around:
//
//   .synrequest  (client -> maker)  plain JSON: the avatar ID to build for, who it belongs to,
//                                   the platforms wanted, and the public key to lock the result with.
//   .synavatar   (maker -> client)  a zip of manifest.json, one built avatar file per platform and an
//                                   optional thumbnail, locked with HandoffCrypto for that request.
//
// The Batch Uploader writes handoff files through HandoffPackage.Write, and this package reads them.

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using Synthos.AvatarReceiver.Crypto;
using UnityEngine;

namespace Synthos.AvatarReceiver
{
    public static class HandoffPlatforms
    {
        public const string Windows = "standalonewindows";
        public const string Android = "android";
        public const string IOS = "ios";

        public static readonly string[] All = { Windows, Android, IOS };

        public static string Label(string platform)
        {
            switch (platform)
            {
                case Windows: return "PC";
                case Android: return "Android";
                case IOS: return "iOS";
                default: return platform;
            }
        }

        public static string FileName(string platform) => platform + ".vrca";
    }

    [Serializable]
    public class HandoffRequest
    {
        public const string FormatId = "synthos-avatar-request";
        public const string Extension = "synrequest";

        public string format = FormatId;
        public int version = 1;
        public string avatarId = "";
        public string avatarName = "";
        public string ownerUserId = "";
        public string ownerDisplayName = "";
        public List<string> platforms = new List<string>();
        public string unityVersion = "";
        public string publicKey = "";   // hex
        public string salt = "";        // hex
        public int kdfIterations = HandoffCrypto.DefaultIterations;
        public string createdUtc = "";

        public byte[] PublicKeyBytes => HandoffCrypto.FromHex(publicKey);

        public static HandoffRequest Load(string path)
        {
            var r = JsonUtility.FromJson<HandoffRequest>(File.ReadAllText(path));
            if (r == null || r.format != FormatId)
                throw new InvalidDataException("This isn't a Synthos avatar request file.");
            if (r.version > 1)
                throw new InvalidDataException("This request was made with a newer version of the Avatar Receiver. Update the Synthos packages.");
            if (string.IsNullOrWhiteSpace(r.avatarId) || !r.avatarId.StartsWith("avtr_"))
                throw new InvalidDataException("The request has no avatar ID.");
            if (string.IsNullOrEmpty(r.publicKey) || r.publicKey.Length != 64)
                throw new InvalidDataException("The request has no valid key.");
            return r;
        }

        public void Save(string path) => File.WriteAllText(path, JsonUtility.ToJson(this, true));
    }

    [Serializable]
    public class HandoffFileEntry
    {
        public string platform = "";
        public string file = "";
        public long size;
        public string sha256 = "";
    }

    [Serializable]
    public class HandoffManifest
    {
        public const string FormatId = "synthos-avatar-handoff";
        public const string Extension = "synavatar";
        public const string ManifestName = "manifest.json";
        public const string ThumbnailName = "thumbnail.png";

        public string format = FormatId;
        public int version = 1;
        public string avatarId = "";
        public string name = "";
        public string description = "";
        public bool hasThumbnail;
        public string unityVersion = "";
        public string builtUtc = "";
        public string makerDisplayName = "";
        public string note = "";
        public List<HandoffFileEntry> files = new List<HandoffFileEntry>();

        public HandoffFileEntry For(string platform) => files.FirstOrDefault(f => f.platform == platform);
    }

    /// <summary>Writing and reading locked handoff files.</summary>
    public static class HandoffPackage
    {
        /// <summary>
        /// Packs the built files and locks them for <paramref name="request"/>.
        /// <paramref name="platformFiles"/> maps a platform (HandoffPlatforms) to a built avatar file.
        /// </summary>
        public static HandoffManifest Write(
            HandoffRequest request,
            IDictionary<string, string> platformFiles,
            string thumbnailPath,
            string name,
            string description,
            string makerDisplayName,
            string note,
            string lockedPath)
        {
            var manifest = new HandoffManifest
            {
                avatarId = request.avatarId,
                name = name ?? "",
                description = description ?? "",
                hasThumbnail = !string.IsNullOrEmpty(thumbnailPath) && File.Exists(thumbnailPath),
                unityVersion = Application.unityVersion,
                builtUtc = DateTime.UtcNow.ToString("o"),
                makerDisplayName = makerDisplayName ?? "",
                note = note ?? "",
            };

            foreach (var kv in platformFiles)
            {
                if (!File.Exists(kv.Value)) throw new FileNotFoundException($"Built file for {HandoffPlatforms.Label(kv.Key)} is missing.", kv.Value);
                manifest.files.Add(new HandoffFileEntry
                {
                    platform = kv.Key,
                    file = HandoffPlatforms.FileName(kv.Key),
                    size = new FileInfo(kv.Value).Length,
                    sha256 = HandoffCrypto.Sha256File(kv.Value),
                });
            }
            if (manifest.files.Count == 0) throw new InvalidOperationException("No built files to hand off.");

            string zipPath = lockedPath + ".tmpzip";
            try
            {
                using (var zipStream = new FileStream(zipPath, FileMode.Create, FileAccess.ReadWrite))
                using (var zip = new ZipArchive(zipStream, ZipArchiveMode.Create))
                {
                    var manifestEntry = zip.CreateEntry(HandoffManifest.ManifestName, System.IO.Compression.CompressionLevel.Optimal);
                    using (var w = new StreamWriter(manifestEntry.Open()))
                        w.Write(JsonUtility.ToJson(manifest, true));

                    foreach (var f in manifest.files)
                        AddFile(zip, platformFiles[f.platform], f.file);

                    if (manifest.hasThumbnail)
                        AddFile(zip, thumbnailPath, HandoffManifest.ThumbnailName);
                }
                HandoffCrypto.Lock(zipPath, lockedPath, request.PublicKeyBytes, HandoffCrypto.FromHex(request.salt), request.kdfIterations);
            }
            finally
            {
                if (File.Exists(zipPath)) File.Delete(zipPath);
            }
            return manifest;
        }

        private static void AddFile(ZipArchive zip, string source, string entryName)
        {
            // Built avatar files are already LZMA/LZ4 compressed
            var entry = zip.CreateEntry(entryName, System.IO.Compression.CompressionLevel.NoCompression);
            using (var to = entry.Open())
            using (var from = File.OpenRead(source))
                from.CopyTo(to, 1 << 20);
        }

        /// <summary>
        /// Unlocks a handoff file into <paramref name="folder"/> and checks every file against its
        /// manifest. Throws <see cref="HandoffUnlockException"/> for a wrong password.
        /// </summary>
        public static HandoffManifest Unlock(string lockedPath, string password, string folder)
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
            Directory.CreateDirectory(folder);
            string zipPath = Path.Combine(folder, "payload.zip");
            try
            {
                HandoffCrypto.Unlock(lockedPath, zipPath, password);

                using (var zipStream = File.OpenRead(zipPath))
                using (var zip = new ZipArchive(zipStream, ZipArchiveMode.Read))
                {
                    foreach (var entry in zip.Entries)
                    {
                        // Only flat, known names: nothing can be written outside the folder
                        string entryName = entry.FullName;
                        if (entryName.Contains("/") || entryName.Contains("\\") || entryName.Contains(".."))
                            throw new InvalidDataException($"Unexpected file in handoff: {entryName}");
                        bool known = entryName == HandoffManifest.ManifestName
                                     || entryName == HandoffManifest.ThumbnailName
                                     || HandoffPlatforms.All.Any(p => HandoffPlatforms.FileName(p) == entryName);
                        if (!known) continue;
                        using (var from = entry.Open())
                        using (var to = File.Create(Path.Combine(folder, entryName)))
                            from.CopyTo(to, 1 << 20);
                    }
                }
            }
            finally
            {
                if (File.Exists(zipPath)) File.Delete(zipPath);
            }

            return LoadUnlocked(folder);
        }

        /// <summary>
        /// Reads an already unlocked handoff folder and checks every file against its manifest again.
        /// </summary>
        public static HandoffManifest LoadUnlocked(string folder)
        {
            string manifestPath = Path.Combine(folder, HandoffManifest.ManifestName);
            if (!File.Exists(manifestPath)) throw new InvalidDataException("The handoff file has no manifest.");
            var manifest = JsonUtility.FromJson<HandoffManifest>(File.ReadAllText(manifestPath));
            if (manifest == null || manifest.format != HandoffManifest.FormatId)
                throw new InvalidDataException("The handoff file's manifest isn't readable.");
            if (manifest.version > 1)
                throw new InvalidDataException("This handoff file was made with a newer version. Update the Synthos packages.");

            foreach (var f in manifest.files)
            {
                string path = Path.Combine(folder, f.file);
                if (!File.Exists(path)) throw new InvalidDataException($"The {HandoffPlatforms.Label(f.platform)} file is missing from the handoff.");
                if (!string.Equals(HandoffCrypto.Sha256File(path), f.sha256, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException($"The {HandoffPlatforms.Label(f.platform)} file is damaged (its checksum doesn't match).");
            }
            if (manifest.hasThumbnail && !File.Exists(Path.Combine(folder, HandoffManifest.ThumbnailName)))
                manifest.hasThumbnail = false;
            return manifest;
        }

        /// <summary>"6000.0" from "6000.0.67f1": versions that must match for a built file to upload.</summary>
        public static string UnityMajorMinor(string version)
        {
            if (string.IsNullOrEmpty(version)) return "";
            var parts = version.Split('.');
            return parts.Length >= 2 ? parts[0] + "." + parts[1] : version;
        }
    }
}
