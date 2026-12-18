// ============================================================
//  Synthos Batch Uploader - clone an outfit
//
//  Duplicates an outfit's GameObject under a new name on every
//  platform avatar (PC, Android, iOS) and copies its settings
//  (platforms, batch flag, blendshape and material overrides).
//  The copy has no Blueprint ID, so it uploads as a new avatar.
// ============================================================

using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace Synthos.BatchUploader
{
    public partial class OutfitBatchUploader
    {
        private string FolderNameFor(OutfitEntry entry) =>
            string.IsNullOrEmpty(entry.ListFolder) ? _outfitsParentName : entry.ListFolder;

        private static Transform FindDirectChild(Transform parent, string name)
        {
            if (parent == null) return null;
            foreach (Transform child in parent)
                if (child.name == name) return child;
            return null;
        }

        /// <summary>Why a clone name can't be used, or null if it can.</summary>
        internal string CloneNameError(OutfitEntry source, string name)
        {
            name = (name ?? "").Trim();
            if (name.Length == 0) return "Type a name.";
            if (name.Contains("/")) return "The name can't contain \"/\".";
            if (name.Contains("|")) return "The name can't contain \"|\".";

            string folder = FolderNameFor(source);
            foreach (var av in GetActivePlatformAvatars())
            {
                if (FindDirectChild(FindDeepChild(av.transform, folder), name) != null)
                    return $"\"{av.name}\" already has an outfit with that name.";
            }
            return null;
        }

        internal string SuggestCloneName(OutfitEntry source)
        {
            string baseName = source.Name + " Copy";
            if (CloneNameError(source, baseName) == null) return baseName;
            for (int i = 2; i < 100; i++)
            {
                string candidate = $"{baseName} {i}";
                if (CloneNameError(source, candidate) == null) return candidate;
            }
            return baseName;
        }

        internal void CloneOutfit(OutfitEntry source, string newName)
        {
            newName = (newName ?? "").Trim();
            string error = CloneNameError(source, newName);
            if (error != null)
            {
                SetStatus($"Could not clone \"{source.Name}\": {error}", MessageType.Error);
                return;
            }

            var avatars = GetActivePlatformAvatars();
            if (avatars.Count == 0) return;
            string folder = FolderNameFor(source);

            Undo.SetCurrentGroupName($"Clone Outfit: {source.Name}");
            int group = Undo.GetCurrentGroup();
            var previousSelection = Selection.objects;

            var folderPaths = new HashSet<string>();
            var missing = new List<string>();
            int made = 0;

            try
            {
                foreach (var av in avatars)
                {
                    var folderT = FindDeepChild(av.transform, folder);
                    var src = FindDirectChild(folderT, source.Name);
                    if (src == null)
                    {
                        missing.Add(av.name);
                        continue;
                    }
                    folderPaths.Add(AnimationUtility.CalculateTransformPath(folderT, av.transform));

                    var copy = DuplicateInScene(src.gameObject);
                    Undo.RecordObject(copy, "Clone outfit");
                    copy.name = newName;
                    // Not the active outfit: hidden and left out of builds until it's selected
                    copy.tag = "EditorOnly";
                    copy.SetActive(false);
                    EditorUtility.SetDirty(copy);

                    if (copy.transform.parent == src.parent)
                        Undo.SetSiblingIndex(copy.transform, src.GetSiblingIndex() + 1, "Clone outfit");
                    made++;
                }
            }
            finally
            {
                Selection.objects = previousSelection;
            }

            Undo.CollapseUndoOperations(group);
            if (made == 0)
            {
                SetStatus($"Could not clone \"{source.Name}\": it wasn't found under \"{folder}\" on any avatar.", MessageType.Error);
                return;
            }
            EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());

            // Settings: everything but the Blueprint ID, so the clone uploads as a new avatar
            var list = (_lists ?? new List<OutfitList>()).FirstOrDefault(l => l.Id == source.ListId) ?? _activeList;
            string avatarKey = avatars[0].name;
            var clone = new OutfitEntry
            {
                Name           = newName,
                PrefsKey       = OutfitPrefsKey(avatarKey, list, newName),
                ListId         = list?.Id ?? "",
                ListFolder     = list?.Folder ?? folder,
                BlueprintId    = "",
                IncludeInBatch = source.IncludeInBatch,
                BuildWindows   = source.BuildWindows,
                BuildAndroid   = source.BuildAndroid,
                BuildIOS       = source.BuildIOS,
                BlendShapes    = new Dictionary<string, float>(source.BlendShapes)
            };
            foreach (var mo in source.MaterialOverrides)
            {
                if (mo == null) continue;
                var c = JsonUtility.FromJson<MaterialOverride>(JsonUtility.ToJson(mo));
                c.RendererPath        = RetargetClonedPath(c.RendererPath, folderPaths, source.Name, newName);
                c.AndroidRendererPath = RetargetClonedPath(c.AndroidRendererPath, folderPaths, source.Name, newName);
                clone.MaterialOverrides.Add(c);
            }
            SaveOutfitSettings(clone);

            RebuildOutfitList();
            var created = _outfits.FirstOrDefault(o => o != null && o.Name == newName);
            if (created != null) SelectOutfitInList(created);

            string where = made == 1 ? "1 avatar" : $"{made} avatars";
            if (missing.Count > 0)
                SetStatus($"Cloned \"{source.Name}\" as \"{newName}\" on {where}. Not found on: {string.Join(", ", missing)}. " +
                          "It has no Blueprint ID yet, so use Express setup or Advanced setup to create it.", MessageType.Warning);
            else
                SetStatus($"Cloned \"{source.Name}\" as \"{newName}\" on {where}. " +
                          "It has no Blueprint ID yet, so use Express setup or Advanced setup to create it.", MessageType.Info);
            Repaint();
        }

        /// <summary>Points an override at the clone when its renderer sits inside the cloned outfit.</summary>
        private static string RetargetClonedPath(string path, HashSet<string> folderPaths, string oldName, string newName)
        {
            if (string.IsNullOrEmpty(path)) return path;
            foreach (var folderPath in folderPaths)
            {
                string prefix = string.IsNullOrEmpty(folderPath) ? "" : folderPath + "/";
                string oldRoot = prefix + oldName;
                if (path == oldRoot) return prefix + newName;
                if (path.StartsWith(oldRoot + "/", StringComparison.Ordinal))
                    return prefix + newName + path.Substring(oldRoot.Length);
            }
            return path;
        }

        /// <summary>Duplicates like Ctrl+D (keeps prefab links and undo); falls back to Instantiate.</summary>
        private static GameObject DuplicateInScene(GameObject src)
        {
            GameObject copy = null;
            try
            {
                Selection.objects = new Object[] { src };
                Unsupported.DuplicateGameObjectsUsingPasteboard();
                copy = Selection.activeGameObject;
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[OutfitBatchUploader] Duplicate failed, copying instead: {ex.Message}");
            }

            if (copy == null || copy == src)
            {
                copy = Object.Instantiate(src, src.transform.parent);
                Undo.RegisterCreatedObjectUndo(copy, "Clone outfit");
            }
            return copy;
        }

        /// <summary>Asks for the clone's name.</summary>
        internal class CloneOutfitWindow : EditorWindow
        {
            private OutfitBatchUploader _owner;
            private OutfitEntry _source;
            private string _name = "";
            private bool _focused;

            internal static void Open(OutfitBatchUploader owner, OutfitEntry source)
            {
                var w = GetWindow<CloneOutfitWindow>(true, "Clone outfit");
                w._owner = owner;
                w._source = source;
                w._name = owner.SuggestCloneName(source);
                w._focused = false;
                w.minSize = w.maxSize = new Vector2(400, 130);
                w.ShowUtility();
            }

            private void OnGUI()
            {
                if (_owner == null || _source == null || _source.Go == null) { Close(); return; }

                EditorGUILayout.Space(6);
                GUI.SetNextControlName("CloneName");
                _name = EditorGUILayout.TextField("New outfit name", _name);
                if (!_focused)
                {
                    EditorGUI.FocusTextInControl("CloneName");
                    _focused = true;
                }

                int avatars = _owner.GetActivePlatformAvatars().Count;
                EditorGUILayout.LabelField(
                    $"Copies \"{_source.Name}\" and its settings on {(avatars == 1 ? "the avatar" : $"all {avatars} platform avatars")}. " +
                    "The copy has no Blueprint ID, so it uploads as a new avatar.",
                    EditorStyles.wordWrappedMiniLabel);

                string error = _owner.CloneNameError(_source, _name);
                bool submit = error == null && Event.current.type == EventType.KeyDown &&
                              (Event.current.keyCode == KeyCode.Return || Event.current.keyCode == KeyCode.KeypadEnter);

                GUILayout.FlexibleSpace();
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (error != null) EditorGUILayout.LabelField(error, EditorStyles.miniLabel);
                    GUILayout.FlexibleSpace();
                    using (new EditorGUI.DisabledScope(error != null))
                    {
                        if (GUILayout.Button("Clone", GUILayout.Width(80))) submit = true;
                    }
                    if (GUILayout.Button("Cancel", GUILayout.Width(70))) { Close(); return; }
                }
                EditorGUILayout.Space(6);

                if (submit)
                {
                    var owner = _owner;
                    var source = _source;
                    string name = _name;
                    Close();
                    owner.CloneOutfit(source, name);
                    GUIUtility.ExitGUI();
                }
            }
        }
    }
}
