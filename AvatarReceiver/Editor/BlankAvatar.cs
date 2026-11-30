// The placeholder a client uploads to get an avatar ID for a commission. It goes through the SDK's
// own Build & Upload, so the avatar record is made exactly like any first upload; the maker's
// built file then replaces it.

using System;
using System.IO;
using System.Threading.Tasks;
using UnityEditor;
using UnityEngine;
using VRC.Core;
using VRC.SDK3.Avatars.Components;
using VRC.SDK3A.Editor;
using VRC.SDKBase.Editor;
using VRC.SDKBase.Editor.Api;

namespace Synthos.AvatarReceiver
{
    public static class BlankAvatar
    {
        public const string DefaultName = "Commission placeholder";

        /// <summary>
        /// Builds and uploads a small private placeholder avatar for the current build target and
        /// returns its new avatar ID.
        /// </summary>
        public static async Task<string> UploadAsync(string avatarName, Action<string> status)
        {
            if (!VRCSdkControlPanel.TryGetBuilder<IVRCSdkAvatarBuilderApi>(out var builder))
                throw new InvalidOperationException("Open the SDK panel (VRChat SDK > Show Control Panel) and leave it on the Builder tab.");
            if (!APIUser.IsLoggedIn)
                throw new InvalidOperationException("Log in to the VRChat SDK panel first.");

            GameObject root = null;
            try
            {
                status?.Invoke("Making the placeholder...");
                root = Create(string.IsNullOrWhiteSpace(avatarName) ? DefaultName : avatarName.Trim());
                string thumbnail = MakeThumbnail();

                var avatar = new VRCAvatar
                {
                    Name = string.IsNullOrWhiteSpace(avatarName) ? DefaultName : avatarName.Trim(),
                    Description = "Placeholder for a commission. Gets replaced by the finished avatar.",
                    Tags = new System.Collections.Generic.List<string>(),
                    ReleaseStatus = "private",
                };

                status?.Invoke("Uploading the placeholder...");
                await builder.BuildAndUpload(root, avatar, thumbnail);

                var pm = root.GetComponent<PipelineManager>();
                string id = pm != null ? pm.blueprintId : null;
                if (string.IsNullOrWhiteSpace(id))
                    throw new InvalidOperationException("The upload finished, but VRChat didn't send back an avatar ID.");
                return id;
            }
            finally
            {
                if (root != null) UnityEngine.Object.DestroyImmediate(root);
            }
        }

        private static GameObject Create(string name)
        {
            var root = new GameObject(name);
            root.AddComponent<Animator>();
            var descriptor = root.AddComponent<VRCAvatarDescriptor>();
            descriptor.ViewPosition = new Vector3(0f, 0.6f, 0.15f);
            root.AddComponent<PipelineManager>();

            var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
            cube.name = "Placeholder";
            cube.transform.SetParent(root.transform, false);
            cube.transform.localPosition = new Vector3(0f, 0.3f, 0f);
            cube.transform.localScale = new Vector3(0.4f, 0.6f, 0.4f);
            var collider = cube.GetComponent<Collider>();
            if (collider != null) UnityEngine.Object.DestroyImmediate(collider);

            // Mobile builds only accept the VRChat Mobile shaders
            if (EditorUserBuildSettings.activeBuildTarget != BuildTarget.StandaloneWindows64)
            {
                var shader = Shader.Find("VRChat/Mobile/Toon Lit") ?? Shader.Find("VRChat/Mobile/Standard Lite");
                string matPath = ReceiverPaths.AssetFolder + "/Placeholder.mat";
                Directory.CreateDirectory(ReceiverPaths.AssetFolder);
                var mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
                if (mat == null && shader != null)
                {
                    mat = new Material(shader);
                    AssetDatabase.CreateAsset(mat, matPath);
                }
                if (mat != null) cube.GetComponent<MeshRenderer>().sharedMaterial = mat;
            }
            return root;
        }

        private static string MakeThumbnail()
        {
            const int w = 800, h = 600;
            var tex = new Texture2D(w, h, TextureFormat.RGB24, false);
            var top = new Color(0.18f, 0.16f, 0.28f);
            var bottom = new Color(0.08f, 0.08f, 0.12f);
            var pixels = new Color[w * h];
            for (int y = 0; y < h; y++)
            {
                var c = Color.Lerp(bottom, top, y / (float)h);
                for (int x = 0; x < w; x++) pixels[y * w + x] = c;
            }
            tex.SetPixels(pixels);
            tex.Apply();
            Directory.CreateDirectory(ReceiverPaths.WorkFolder);
            string path = Path.Combine(ReceiverPaths.WorkFolder, "placeholder_thumbnail.png");
            File.WriteAllBytes(path, tex.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(tex);
            return path;
        }
    }

    public static class ReceiverPaths
    {
        /// <summary>Unlocked files and other scratch data, outside Assets so Unity doesn't import them.</summary>
        public static string WorkFolder => Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Library", "SynthosAvatarReceiver"));

        public const string AssetFolder = "Assets/SynthosAvatarReceiver";

        /// <summary>The step-by-step guide for clients, on the Synthos package listing site.</summary>
        public const string GuideUrl = "https://grimreaper35487.github.io/Synthos-VRC-Packages/receiver/";
    }
}
