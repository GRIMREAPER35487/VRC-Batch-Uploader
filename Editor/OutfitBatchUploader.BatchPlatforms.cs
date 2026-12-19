// ============================================================
//  Synthos Batch Uploader - which side a batch uploads
//
//  The ▾ next to Batch Upload picks All platforms, PC only or
//  Mobile only (Android and iOS). It only narrows the batch:
//  each outfit still uploads to the platforms ticked on it.
//  Single-outfit Upload and Express setup are not affected.
// ============================================================

using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Synthos.BatchUploader
{
    public partial class OutfitBatchUploader
    {
        internal enum BatchPlatforms { All = 0, PC = 1, Mobile = 2 }

        private const string PREFS_BATCH_PLATFORMS = "ShiroOutfitUploader_BatchPlatforms";

        private BatchPlatforms BatchPlatformScope
        {
            get => (BatchPlatforms)Mathf.Clamp(EditorPrefs.GetInt(PREFS_BATCH_PLATFORMS, 0), 0, 2);
            set => EditorPrefs.SetInt(PREFS_BATCH_PLATFORMS, (int)value);
        }

        private bool PlatformInBatchScope(VRCPlatform p)
        {
            switch (BatchPlatformScope)
            {
                case BatchPlatforms.PC:     return p == VRCPlatform.Windows;
                case BatchPlatforms.Mobile: return p == VRCPlatform.Android || p == VRCPlatform.iOS;
                default:                    return true;
            }
        }

        /// <summary>True when a batch with the current choice would upload this outfit to at least one platform.</summary>
        private bool OutfitInBatchScope(OutfitEntry o)
        {
            bool hasAny = o.BuildWindows || o.BuildAndroid || o.BuildIOS;
            if (!hasAny) return PlatformInBatchScope(GetCurrentPlatform());   // the batch's "current platform" fallback
            return (o.BuildWindows && PlatformInBatchScope(VRCPlatform.Windows)) ||
                   (o.BuildAndroid && PlatformInBatchScope(VRCPlatform.Android)) ||
                   (o.BuildIOS && PlatformInBatchScope(VRCPlatform.iOS));
        }

        private static string BatchPlatformsLabel(BatchPlatforms s) =>
            s == BatchPlatforms.PC ? "PC only" : s == BatchPlatforms.Mobile ? "Mobile only" : "All platforms";

        /// <summary>" · PC" / " · Mobile" for the Batch Upload button, nothing for all platforms.</summary>
        private string BatchPlatformsTag =>
            BatchPlatformScope == BatchPlatforms.PC ? " · PC" : BatchPlatformScope == BatchPlatforms.Mobile ? " · Mobile" : "";

        /// <summary>The ▾ next to Batch Upload.</summary>
        private void DrawBatchPlatformsButton()
        {
            var content = new GUIContent("▾", $"Which side to upload: {BatchPlatformsLabel(BatchPlatformScope)}. " +
                                              "Each outfit still only uploads to the platforms ticked on it.");
            if (!GUILayout.Button(content, GUILayout.Width(22), GUILayout.Height(28))) return;

            var menu = new GenericMenu();
            void Item(BatchPlatforms s, string label) =>
                menu.AddItem(new GUIContent(label), BatchPlatformScope == s, () => { BatchPlatformScope = s; Repaint(); });
            Item(BatchPlatforms.All, "All platforms");
            Item(BatchPlatforms.PC, "Just PC (Windows)");
            Item(BatchPlatforms.Mobile, "Just Mobile (Android and iOS)");
            menu.ShowAsContext();
        }
    }
}
