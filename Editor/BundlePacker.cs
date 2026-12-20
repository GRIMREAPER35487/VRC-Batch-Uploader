using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using HarmonyLib;
using UnityEditor;
using UnityEditor.Build.Content;
using UnityEngine;

namespace Synthos.BatchUploader
{
    /// <summary>
    /// Background LZMA: the SDK's build writes the bundle uncompressed (saving its LZMA time on the
    /// main thread), and the upload job has Unity's own <c>ContentBuildInterface.ArchiveAndCompress</c>
    /// pack it with LZMA on a background thread. The result is the same file the SDK would have
    /// written: the same files inside, packed by the same Unity code.
    /// </summary>
    internal static class BundlePacker
    {
        // ------------------------------------------------------------------ the SDK's build

        /// <summary>While true, Unity's bundle builds write uncompressed bundles.</summary>
        internal static bool BuildUncompressed;

        private static bool _patched, _patchFailed;

        /// <summary>Hooks Unity's bundle build once. False if it couldn't (the build then stays LZMA).</summary>
        internal static bool EnsurePatched()
        {
            if (_patched || _patchFailed) return _patched;
            try
            {
                var harmony = new Harmony("synthos.batchuploader.bundlepacker");
                var prefix = new HarmonyMethod(typeof(BundlePacker).GetMethod(nameof(BuildPrefix), BindingFlags.Static | BindingFlags.NonPublic));
                int n = 0;
                foreach (var m in typeof(BuildPipeline).GetMethods(BindingFlags.Public | BindingFlags.Static).Where(m => m.Name == "BuildAssetBundles"))
                {
                    if (!m.GetParameters().Any(p => p.ParameterType == typeof(BuildAssetBundleOptions) || p.ParameterType.Name == "BuildAssetBundlesParameters"))
                        continue;
                    harmony.Patch(m, prefix: prefix);
                    n++;
                }
                _patched = n > 0;
                if (!_patched) _patchFailed = true;
            }
            catch (Exception ex)
            {
                _patchFailed = true;
                Debug.LogWarning($"[OutfitBatchUploader] Couldn't make builds skip compression ({ex.Message}); bundles are compressed during the build as usual.");
            }
            return _patched;
        }

        private static void BuildPrefix(object[] __args)
        {
            if (!BuildUncompressed || __args == null) return;
            for (int i = 0; i < __args.Length; i++)
            {
                if (__args[i] is BuildAssetBundleOptions o)
                {
                    __args[i] = Uncompressed(o);
                }
                else if (__args[i] != null && __args[i].GetType().Name == "BuildAssetBundlesParameters")
                {
                    object boxed = __args[i];
                    var field = boxed.GetType().GetField("options");
                    if (field != null && field.GetValue(boxed) is BuildAssetBundleOptions po)
                    {
                        field.SetValue(boxed, Uncompressed(po));
                        __args[i] = boxed;
                    }
                }
            }
        }

        private static BuildAssetBundleOptions Uncompressed(BuildAssetBundleOptions o) =>
            (o | BuildAssetBundleOptions.UncompressedAssetBundle) & ~BuildAssetBundleOptions.ChunkBasedCompression;

        // ------------------------------------------------------------------ packing

        /// <summary>True when Unity says ArchiveAndCompress may run off the main thread.</summary>
        internal static bool CanPackOffMainThread
        {
            get
            {
                try
                {
                    // As Unity's Scriptable Build Pipeline checks it (there are several overloads)
                    return typeof(ContentBuildInterface).GetMethods(BindingFlags.Public | BindingFlags.Static)
                        .Where(m => m.Name == "ArchiveAndCompress")
                        .Any(m => m.CustomAttributes.Any(a => a.AttributeType.Name == "ThreadSafeAttribute"));
                }
                catch (Exception) { return false; }
            }
        }

        /// <summary>True if the file is a bundle whose data isn't compressed (needs <see cref="PackLzma"/>).</summary>
        internal static bool IsUncompressed(string path)
        {
            try
            {
                var b = Read(path);
                return b.Blocks.Count > 0 && b.Blocks.All(x => (x & 0x3F) == 0);
            }
            catch (Exception) { return false; }
        }

        /// <summary>
        /// Packs an uncompressed bundle into <paramref name="output"/> with LZMA, the way the SDK's
        /// build would have. Safe off the main thread when <see cref="CanPackOffMainThread"/>.
        /// </summary>
        internal static void PackLzma(string input, string output)
        {
            var b = Read(input);
            if (b.Blocks.Any(x => (x & 0x3F) != 0)) throw new Exception("the bundle is already compressed");
            string dir = output + ".parts";
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
            Directory.CreateDirectory(dir);
            try
            {
                var files = new List<ResourceFile>();
                using (var f = new FileStream(input, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20))
                {
                    var buf = new byte[1 << 20];
                    for (int i = 0; i < b.Nodes.Count; i++)
                    {
                        var n = b.Nodes[i];
                        string part = Path.Combine(dir, i.ToString());
                        f.Position = b.DataStart + n.Offset;
                        using (var o = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20))
                        {
                            long left = n.Size;
                            while (left > 0)
                            {
                                int k = f.Read(buf, 0, (int)Math.Min(buf.Length, left));
                                if (k <= 0) throw new EndOfStreamException("the bundle is shorter than its file list says");
                                o.Write(buf, 0, k);
                                left -= k;
                            }
                        }
                        files.Add(new ResourceFile { fileName = part, fileAlias = n.Path, serializedFile = (n.Flags & 4) != 0 });
                    }
                }
                if (File.Exists(output)) File.Delete(output);
                ContentBuildInterface.ArchiveAndCompress(files.ToArray(), output, UnityEngine.BuildCompression.LZMA);
                if (!File.Exists(output) || new FileInfo(output).Length == 0) throw new Exception("Unity wrote no bundle");
                var packed = Read(output, nodesOnly: true);
                if (packed.Nodes.Count != b.Nodes.Count) throw new Exception("the packed bundle lost files");
            }
            finally
            {
                try { Directory.Delete(dir, true); } catch (Exception) { }
            }
        }

        // ------------------------------------------------------------------ reading UnityFS

        private sealed class Node { public long Offset, Size; public uint Flags; public string Path; }

        private sealed class BundleInfo
        {
            public readonly List<ushort> Blocks = new List<ushort>();
            public readonly List<Node> Nodes = new List<Node>();
            public long DataStart;
        }

        private static BundleInfo Read(string path, bool nodesOnly = false)
        {
            using (var f = new BinaryReader(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read)))
            {
                if (CString(f) != "UnityFS") throw new Exception("not a Unity bundle");
                uint version = U32(f);
                CString(f); CString(f);
                I64(f);
                uint packedInfo = U32(f), infoSize = U32(f), flags = U32(f);
                if (version >= 7) f.BaseStream.Position = (f.BaseStream.Position + 15) / 16 * 16;
                long afterHeader = f.BaseStream.Position;
                bool atEnd = (flags & 0x80) != 0;
                f.BaseStream.Position = atEnd ? f.BaseStream.Length - packedInfo : afterHeader;
                byte[] info = f.ReadBytes((int)packedInfo);
                uint infoCompression = flags & 0x3F;
                if (infoCompression == 2 || infoCompression == 3) info = Lz4(info, (int)infoSize);
                else if (infoCompression != 0)
                {
                    if (nodesOnly) return new BundleInfo();   // LZMA file list: written by Unity, nothing to check here
                    throw new Exception("unsupported file list compression " + infoCompression);
                }

                var b = new BundleInfo();
                using (var r = new BinaryReader(new MemoryStream(info)))
                {
                    r.ReadBytes(16);
                    int blocks = (int)U32(r);
                    for (int i = 0; i < blocks; i++) { U32(r); U32(r); b.Blocks.Add(U16(r)); }
                    int nodes = (int)U32(r);
                    for (int i = 0; i < nodes; i++)
                        b.Nodes.Add(new Node { Offset = I64(r), Size = I64(r), Flags = U32(r), Path = CString(r) });
                }
                b.DataStart = atEnd ? afterHeader : afterHeader + packedInfo;
                if ((flags & 0x200) != 0) b.DataStart = (b.DataStart + 15) / 16 * 16;
                return b;
            }
        }

        private static byte[] Lz4(byte[] src, int size)
        {
            var dst = new byte[size];
            int si = 0, di = 0;
            while (si < src.Length)
            {
                int token = src[si++], lit = token >> 4;
                if (lit == 15) { int x; do { x = src[si++]; lit += x; } while (x == 255); }
                Buffer.BlockCopy(src, si, dst, di, lit);
                si += lit; di += lit;
                if (si >= src.Length) break;
                int off = src[si] | (src[si + 1] << 8);
                si += 2;
                int len = token & 15;
                if (len == 15) { int x; do { x = src[si++]; len += x; } while (x == 255); }
                len += 4;
                if (off <= 0 || off > di) throw new Exception("damaged file list");
                for (int i = 0; i < len; i++, di++) dst[di] = dst[di - off];
            }
            if (di != size) throw new Exception("damaged file list");
            return dst;
        }

        private static uint U32(BinaryReader r) { var b = r.ReadBytes(4); Array.Reverse(b); return BitConverter.ToUInt32(b, 0); }
        private static ushort U16(BinaryReader r) { var b = r.ReadBytes(2); Array.Reverse(b); return BitConverter.ToUInt16(b, 0); }
        private static long I64(BinaryReader r) { var b = r.ReadBytes(8); Array.Reverse(b); return BitConverter.ToInt64(b, 0); }

        private static string CString(BinaryReader r)
        {
            var bytes = new List<byte>();
            byte c;
            while ((c = r.ReadByte()) != 0) bytes.Add(c);
            return Encoding.UTF8.GetString(bytes.ToArray());
        }
    }
}
