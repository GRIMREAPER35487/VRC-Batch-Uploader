// "Minimal layout during batches": every script reload (each platform switch) wakes every open window
// back up, and with a big avatar some of them take seconds (the SDK panel re-validates the avatar and
// works out its performance stats, an Animator window redraws its controller). The panel also re-checks
// the selected avatar every second, and rebuilds itself whenever the blueprint ID changes, which a batch
// does on every outfit. So for the batch the editor keeps only this window and the Console:
//  - the layout is saved to Library/SynthosBatchUploader and loaded back when the batch ends
//  - with background uploads, the SDK panel is closed too and a hidden one stands in: the SDK's builder
//    needs a panel object, not a visible one, and a hidden panel never builds its UI (nor its checks).
//    It restores the login the same way the visible panel does after a reload.
//    Uploads through the SDK (background uploads off) read things only the visible panel fills in,
//    so those batches keep the panel open.

using System;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;

namespace Synthos.BatchUploader
{
    public partial class OutfitBatchUploader
    {
        private const string PREFS_MINIMAL_LAYOUT   = "ShiroOutfitUploader_MinimalLayout";
        private const string SESSION_LAYOUT_ACTIVE  = "Synthos_BatchLayout_Active";
        private const string SESSION_HIDDEN_SDK     = "Synthos_BatchLayout_HiddenSdk";
        private const string HIDDEN_SDK_PANEL_NAME  = "Synthos Batch Uploader (hidden SDK panel)";

        private static bool MinimalLayoutEnabled
        {
            get => EditorPrefs.GetBool(PREFS_MINIMAL_LAYOUT, true);
            set => EditorPrefs.SetBool(PREFS_MINIMAL_LAYOUT, value);
        }

        private static string SavedLayoutPath =>
            Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Library", "SynthosBatchUploader", "LayoutBeforeBatch.wlt"));

        private static readonly FieldInfo WindowParentField =
            typeof(EditorWindow).GetField("m_Parent", BindingFlags.Instance | BindingFlags.NonPublic);

        /// <summary>A window that's on screen (docked or floating), not one only held in memory.</summary>
        private static bool IsShown(EditorWindow w)
        {
            try { return WindowParentField?.GetValue(w) != null; } catch (Exception) { return true; }
        }

        // ------------------------------------------------------------------ batch start

        /// <summary>Called once a batch has started (its options are in SessionState): trims the layout.</summary>
        private void EnterBatchLayout()
        {
            if (!MinimalLayoutEnabled || SessionState.GetBool(SESSION_LAYOUT_ACTIVE, false)) return;
            if (!SessionState.GetBool(SESSION_BATCH_ACTIVE, false)) return;   // cancelled before this ran
            if (!SaveCurrentLayout(SavedLayoutPath))
            {
                Debug.LogWarning("[OutfitBatchUploader] Couldn't save the window layout, so the batch keeps it as it is.");
                return;
            }

            bool hideSdk = BackgroundUploadActive;
            var consoleType = typeof(EditorWindow).Assembly.GetType("UnityEditor.ConsoleWindow");
            if (consoleType != null && !Resources.FindObjectsOfTypeAll(consoleType).Cast<EditorWindow>().Any(IsShown))
            {
                try { EditorWindow.GetWindow(consoleType, false, null, false); } catch (Exception) { }
            }

            int closed = 0;
            foreach (var w in Resources.FindObjectsOfTypeAll<EditorWindow>())
            {
                if (w == null || !IsShown(w)) continue;
                if (w is OutfitBatchUploader || (consoleType != null && consoleType.IsInstanceOfType(w))) continue;
                if (w is global::VRCSdkControlPanel && !hideSdk) continue;
                try { w.Close(); closed++; }
                catch (Exception ex) { Debug.LogWarning($"[OutfitBatchUploader] Couldn't close {w.GetType().Name}: {ex.Message}"); }
            }
            SessionState.SetBool(SESSION_LAYOUT_ACTIVE, true);
            SessionState.SetBool(SESSION_HIDDEN_SDK, hideSdk);
            if (hideSdk) EnsureHiddenSdkPanel();
            Debug.Log($"[OutfitBatchUploader] Closed {closed} windows for the batch" +
                      (hideSdk ? " (the SDK panel runs hidden)" : "") + "; your layout comes back when it ends.");
        }

        // ------------------------------------------------------------------ hidden SDK panel

        /// <summary>
        /// Makes sure the SDK's builder has a panel: the visible one if it's open, else a hidden one.
        /// Only while a batch uses the minimal layout without the SDK panel.
        /// </summary>
        private static void EnsureHiddenSdkPanel()
        {
            if (!SessionState.GetBool(SESSION_LAYOUT_ACTIVE, false) || !SessionState.GetBool(SESSION_HIDDEN_SDK, false)) return;
            if (global::VRCSdkControlPanel.window != null) return;
            // Its constructor makes it the SDK's panel, and its OnEnable restores the login and lets other
            // tools (VRCFury, Quest Tools, Avatar Compressor) hook into its builder, as the visible one does
            var panel = ScriptableObject.CreateInstance<global::VRCSdkControlPanel>();
            panel.name = HIDDEN_SDK_PANEL_NAME;
            panel.hideFlags = HideFlags.HideAndDontSave;
        }

        private static void ReleaseHiddenSdkPanel()
        {
            foreach (var p in Resources.FindObjectsOfTypeAll<global::VRCSdkControlPanel>())
            {
                if (p == null || p.name != HIDDEN_SDK_PANEL_NAME) continue;
                if (global::VRCSdkControlPanel.window == p) global::VRCSdkControlPanel.window = null;
                UnityEngine.Object.DestroyImmediate(p);
            }
        }

        // ------------------------------------------------------------------ batch end

        /// <summary>
        /// The batch is over (and any platform restore has happened): drops the hidden panel and loads the
        /// saved layout back. Returns true when the layout is being loaded: that replaces this window, and
        /// the new one shows the batch's result.
        /// </summary>
        private static bool RestoreBatchLayout()
        {
            if (!SessionState.GetBool(SESSION_LAYOUT_ACTIVE, false)) return false;
            SessionState.EraseBool(SESSION_LAYOUT_ACTIVE);
            SessionState.EraseBool(SESSION_HIDDEN_SDK);
            ReleaseHiddenSdkPanel();
            if (!File.Exists(SavedLayoutPath)) return false;
            // Not from inside this window's own update: loading a layout closes it
            EditorApplication.delayCall += () => LoadSavedLayout(true);
            return true;
        }

        private static void LoadSavedLayout(bool afterBatch)
        {
            string path = SavedLayoutPath;
            bool ok = false;
            try { ok = EditorUtility.LoadWindowLayout(path); }
            catch (Exception ex) { Debug.LogWarning($"[OutfitBatchUploader] Couldn't load the saved layout: {ex.Message}"); }
            if (ok) { try { File.Delete(path); } catch (Exception) { } }
            else
            {
                Debug.LogWarning($"[OutfitBatchUploader] Couldn't load your window layout back. It's saved at {path}: " +
                                 "use \"Restore window layout\" in the Batch Uploader, or Window > Layouts.");
                // The batch's result waits in SessionState for a window to show it
                if (afterBatch) EditorApplication.update += GetWindow<OutfitBatchUploader>().HandleFinishedBatch;
            }
        }

        /// <summary>A layout saved before a batch that wasn't loaded back (Unity closed mid-batch, or loading failed).</summary>
        private static bool HasLeftoverLayout =>
            File.Exists(SavedLayoutPath) && !SessionState.GetBool(SESSION_LAYOUT_ACTIVE, false) &&
            !SessionState.GetBool(SESSION_BATCH_ACTIVE, false);

        private static bool SaveCurrentLayout(string path)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                var layout = typeof(EditorWindow).Assembly.GetType("UnityEditor.WindowLayout");
                var save = layout?.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
                    .Where(m => m.Name == "SaveWindowLayout" && m.GetParameters().Length >= 1 &&
                                m.GetParameters()[0].ParameterType == typeof(string) &&
                                m.GetParameters().Skip(1).All(p => p.ParameterType == typeof(bool)))
                    .OrderBy(m => m.GetParameters().Length).FirstOrDefault();
                if (save == null) return false;
                var args = new object[save.GetParameters().Length];
                args[0] = path;
                for (int i = 1; i < args.Length; i++) args[i] = true;
                File.Delete(path);
                save.Invoke(null, args);
                return File.Exists(path) && new FileInfo(path).Length > 0;
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[OutfitBatchUploader] Saving the window layout failed: {(ex.InnerException ?? ex).Message}");
                return false;
            }
        }

        // ------------------------------------------------------------------ UI

        private void DrawMinimalLayoutOption()
        {
            EditorGUI.BeginChangeCheck();
            bool on = EditorGUILayout.ToggleLeft(new GUIContent("Minimal layout during batches",
                "Closes every window except this one and the Console while a batch runs, and puts your layout back at the end. " +
                "Each platform switch reloads scripts, and every open window has to wake up again; the VRChat SDK panel also " +
                "re-checks the avatar on every outfit. With \"Upload while the next outfit builds\", the SDK panel runs hidden."),
                MinimalLayoutEnabled);
            if (EditorGUI.EndChangeCheck()) MinimalLayoutEnabled = on;

            if (HasLeftoverLayout && GUILayout.Button(new GUIContent("Restore window layout",
                    "Loads the layout saved before the last batch, which wasn't loaded back (Unity closed during the batch?).")))
                EditorApplication.delayCall += () => LoadSavedLayout(false);
        }
    }
}
