// ============================================================
//  Synthos Batch Uploader - outfit lists
//  (partial class - lives alongside OutfitBatchUploader.cs)
//
//  An avatar can have several outfit lists (e.g. Personal and Public). Each list
//  points at its own outfits folder under the avatar and keeps its own per-outfit
//  settings (blueprint IDs, platforms, blendshapes, materials). The window shows
//  one list at a time. Activating an outfit shows its list's folder and tags the
//  other lists' folders EditorOnly, so an upload never contains another list.
//
//  Lists are saved per avatar in ProjectSettings/VRC_Batch_Uploader/<avatar>_Lists.json.
//  The first list keeps the settings files from before lists existed.
// ============================================================

using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Synthos.BatchUploader
{
    public partial class OutfitBatchUploader
    {
        private const string DEFAULT_LIST_NAME = "Main";
        private const string SESSION_MULTI_LIST = "Shiro_BatchMultiList";

        [Serializable]
        internal class OutfitList
        {
            public string Id = "";       // "" = the first list, which keeps the settings files from before lists existed
            public string Name = DEFAULT_LIST_NAME;
            public string Folder = DEFAULT_PARENT_NAME;
            public string Release = "";  // default release for new avatars: "" = Defaults page, else "private" / "public"
        }

        [Serializable]
        private class OutfitListFile
        {
            public List<OutfitList> Lists = new List<OutfitList>();
            public string ActiveId = "";
        }

        // Not kept across domain reloads (Unity would restore some of these but not others): after a
        // reload everything is read again from the lists file, so the lists and the active list always match
        [NonSerialized] private List<OutfitList> _lists = new List<OutfitList>();
        [NonSerialized] private OutfitList _activeList;
        [NonSerialized] private string _listsAvatarKey;   // avatar the lists were loaded for
        [NonSerialized] private bool _listsFromFile;      // false: one list, its folder is still the shared "Outfits parent" setting

        private bool HasMultipleLists => _lists != null && _lists.Count > 1;

        /// <summary>Loads the lists of the current avatar if they aren't loaded (e.g. a queue resuming after a reload).</summary>
        private void EnsureListsLoaded()
        {
            var avatars = GetActivePlatformAvatars();
            if (avatars.Count == 0) return;
            if (_lists == null || _lists.Count == 0 || _activeList == null || _listsAvatarKey != avatars[0].name)
                RebuildOutfitList();
        }

        // ---- Persistence ----

        private static string GetListsFilePath(string avatarKey)
        {
            string dir = "ProjectSettings/VRC_Batch_Uploader";
            string safeKey = string.Join("_", (PREFS_PREFIX + avatarKey).Split(Path.GetInvalidFileNameChars()));
            return Path.Combine(dir, $"{safeKey}_Lists.json");
        }

        private void LoadLists(string avatarKey)
        {
            if (_lists == null) _lists = new List<OutfitList>();
            _listsAvatarKey = avatarKey;
            _lists.Clear();
            _listsFromFile = false;
            string activeId = "";

            string path = GetListsFilePath(avatarKey);
            if (File.Exists(path))
            {
                try
                {
                    var file = JsonUtility.FromJson<OutfitListFile>(File.ReadAllText(path));
                    if (file?.Lists != null)
                    {
                        var seen = new HashSet<string>();
                        foreach (var l in file.Lists)
                        {
                            if (l == null || !seen.Add(l.Id ?? "")) continue;
                            l.Id = l.Id ?? "";
                            l.Name = string.IsNullOrWhiteSpace(l.Name) ? (l.Id == "" ? DEFAULT_LIST_NAME : "List") : l.Name;
                            l.Folder = string.IsNullOrWhiteSpace(l.Folder) ? DEFAULT_PARENT_NAME : l.Folder;
                            l.Release = l.Release ?? "";
                            _lists.Add(l);
                        }
                        activeId = file.ActiveId ?? "";
                        _listsFromFile = true;
                    }
                }
                catch (Exception ex)
                {
                    Debug.LogError($"[OutfitBatchUploader] Could not read the outfit lists in {path}: {ex.Message}");
                }
            }

            // The first list always exists and always comes first
            var primary = _lists.FirstOrDefault(l => l.Id == "");
            if (primary == null)
            {
                primary = new OutfitList { Folder = EditorPrefs.GetString(PREFS_PARENT_NAME, DEFAULT_PARENT_NAME) };
                _lists.Insert(0, primary);
            }
            else if (_lists[0] != primary)
            {
                _lists.Remove(primary);
                _lists.Insert(0, primary);
            }

            _activeList = _lists.FirstOrDefault(l => l.Id == activeId) ?? primary;
            _outfitsParentName = _activeList.Folder;
        }

        private void SaveLists()
        {
            if (string.IsNullOrEmpty(_listsAvatarKey)) return;
            try
            {
                string path = GetListsFilePath(_listsAvatarKey);
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                var file = new OutfitListFile { Lists = _lists.ToList(), ActiveId = _activeList?.Id ?? "" };
                File.WriteAllText(path, JsonUtility.ToJson(file, true));
                _listsFromFile = true;
            }
            catch (Exception ex)
            {
                Debug.LogError($"[OutfitBatchUploader] Failed to save the outfit lists: {ex.Message}");
            }
        }

        private static string OutfitPrefsKey(string avatarKey, OutfitList list, string outfitName)
        {
            // The first list keeps the keys (and so the settings files) from before lists existed
            return list == null || list.Id == ""
                ? PREFS_PREFIX + avatarKey + "_" + outfitName
                : PREFS_PREFIX + avatarKey + "_list-" + list.Id + "_" + outfitName;
        }

        // ---- List edits ----

        private void SwitchList(OutfitList list)
        {
            if (list == null || list == _activeList) return;

            // The outfit that was active belongs to the old list: put the avatar's base back first
            RevertActiveOverrides(true);

            _activeList = list;
            _outfitsParentName = list.Folder;
            SaveLists();
            _outfits.Clear();
            ResetNewSetupUiState();
            RebuildOutfitList();
            ShowActiveListFolder();

            // The overrides that came off belonged to the old list. Put this list's active outfit back
            // together: its material swaps, blendshapes and Blueprint ID
            var current = _outfits.FirstOrDefault(o => o != null && o.Go != null && o.Go.CompareTag("Untagged"));
            if (current != null) ActivateOutfit(current);

            SetStatus(current != null
                ? $"Switched to the \"{list.Name}\" list. Active outfit: {current.Name}."
                : $"Switched to the \"{list.Name}\" list.", MessageType.Info);
            Repaint();
        }

        private void SetActiveListFolder(string folder)
        {
            if (_activeList == null) return;
            _activeList.Folder = folder;
            _outfitsParentName = folder;

            // A single list that was never saved keeps using the shared setting, like before lists existed
            if (!_listsFromFile && _lists.Count == 1)
                EditorPrefs.SetString(PREFS_PARENT_NAME, folder);
            else
                SaveLists();

            _outfits.Clear();
            RebuildOutfitList();
        }

        private bool IsListNameTaken(string name, OutfitList except)
        {
            return _lists.Any(l => l != except && string.Equals(l.Name.Trim(), name.Trim(), StringComparison.OrdinalIgnoreCase));
        }

        private void AddList(string name, string folder)
        {
            var list = new OutfitList
            {
                Id = Guid.NewGuid().ToString("N").Substring(0, 8),
                Name = name.Trim(),
                Folder = folder.Trim()
            };
            _lists.Add(list);
            SaveLists();
            SwitchList(list);
        }

        private void RenameList(OutfitList list, string name)
        {
            list.Name = name.Trim();
            SaveLists();
            Repaint();
        }

        private void DeleteList(OutfitList list)
        {
            if (list == null || list.Id == "") return;

            bool ok = EditorUtility.DisplayDialog(
                "Delete outfit list",
                $"Delete the \"{list.Name}\" list?\n\n" +
                "Its saved outfit settings (blueprint IDs, platforms, blendshapes and material swaps) are deleted. " +
                $"The \"{list.Folder}\" folder in your scene and the avatars on VRChat are not touched.",
                "Delete", "Cancel");
            if (!ok) return;

            // Remove this list's per-outfit settings files
            try
            {
                string dir = "ProjectSettings/VRC_Batch_Uploader";
                string prefix = string.Join("_", OutfitPrefsKey(_listsAvatarKey, list, "").Split(Path.GetInvalidFileNameChars()));
                if (Directory.Exists(dir))
                {
                    foreach (string f in Directory.GetFiles(dir, "*_Settings.json"))
                    {
                        if (Path.GetFileName(f).StartsWith(prefix, StringComparison.Ordinal))
                            File.Delete(f);
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[OutfitBatchUploader] Could not delete every settings file of list '{list.Name}': {ex.Message}");
            }

            bool wasActive = list == _activeList;
            _lists.Remove(list);
            if (wasActive)
            {
                _activeList = null;
                SwitchList(_lists[0]);
            }
            SaveLists();
            Repaint();
        }

        private void SetActiveListRelease(string release)
        {
            if (_activeList == null) return;
            _activeList.Release = release ?? "";
            SaveLists();
        }

        /// <summary>Release status new avatars start with: the active list's, else the Defaults page's.</summary>
        private string DefaultRelease =>
            _activeList != null && !string.IsNullOrEmpty(_activeList.Release) ? _activeList.Release : _nsRelease;

        // ---- Outfits of any list ----

        /// <summary>The outfits of a list, with their saved settings. The active list's are the window's own entries.</summary>
        private List<OutfitEntry> GetListOutfits(OutfitList list)
        {
            if (list == null || (_activeList != null && list.Id == _activeList.Id)) return _outfits;

            var result = new List<OutfitEntry>();
            var avatars = GetActivePlatformAvatars();
            if (avatars.Count == 0) return result;

            string avatarKey = avatars[0].name;
            var processed = new HashSet<string>();
            foreach (var av in avatars)
            {
                var folder = FindDeepChild(av.transform, list.Folder);
                if (folder == null) continue;
                foreach (Transform child in folder)
                {
                    string outfitName = child.gameObject.name;
                    if (!processed.Add(outfitName)) continue;
                    var entry = new OutfitEntry
                    {
                        Go = child.gameObject,
                        Name = outfitName,
                        PrefsKey = OutfitPrefsKey(avatarKey, list, outfitName),
                        ListId = list.Id,
                        ListFolder = list.Folder
                    };
                    LoadOutfitSettings(entry);
                    result.Add(entry);
                }
            }
            return result;
        }

        /// <summary>Finds a queued outfit. A queue entry without a list belongs to the active list.</summary>
        private OutfitEntry FindQueuedOutfit(string listId, string outfitName)
        {
            EnsureListsLoaded();
            var list = listId == null ? _activeList : _lists?.FirstOrDefault(l => l.Id == listId);
            if (list == null)
            {
                Debug.LogWarning($"[OutfitBatchUploader] Queued outfit '{outfitName}' belongs to a list that no longer exists (id '{listId}').");
                return null;
            }
            return GetListOutfits(list).FirstOrDefault(o => o != null && o.Name == outfitName);
        }

        /// <summary>"List / Outfit" while a batch covers several lists, else just the outfit.</summary>
        private string QueueLabel(string listId, string outfitName)
        {
            if (!SessionState.GetBool(SESSION_MULTI_LIST, false) || listId == null) return outfitName;
            var list = _lists.FirstOrDefault(l => l.Id == listId);
            return list != null ? $"{list.Name} / {outfitName}" : outfitName;
        }

        private static string QueueListId(string[] parts) => parts.Length > 4 ? parts[4] : null;

        // ---- Folder visibility ----

        /// <summary>
        /// With several lists: shows the given list folder under this avatar (Untagged, active) and hides
        /// every other list's folder (EditorOnly, inactive), so the SDK builds only that list.
        /// Folders that contain one another are left alone. With one list nothing changes.
        /// </summary>
        private void ShowOnlyListFolder(GameObject avRoot, string folderName)
        {
            if (!HasMultipleLists || avRoot == null || string.IsNullOrEmpty(folderName)) return;

            var shown = FindDeepChild(avRoot.transform, folderName);
            foreach (var list in _lists)
            {
                if (list.Folder == folderName) continue;
                var other = FindDeepChild(avRoot.transform, list.Folder);
                if (other == null || other == shown) continue;
                if (shown != null && (shown.IsChildOf(other) || other.IsChildOf(shown))) continue;
                SetFolderShown(other.gameObject, false);
            }
            if (shown != null) SetFolderShown(shown.gameObject, true);
        }

        private static void SetFolderShown(GameObject go, bool show)
        {
            // Showing only undoes what hiding did, so a folder with its own tag keeps it
            string wantTag = show ? (go.CompareTag("EditorOnly") ? "Untagged" : go.tag) : "EditorOnly";
            bool tagChange = go.tag != wantTag;
            bool activeChange = go.activeSelf != show;
            if (!tagChange && !activeChange) return;

            Undo.RecordObject(go, show ? "Show outfit list folder" : "Hide outfit list folder");
            if (tagChange) go.tag = wantTag;
            if (activeChange) go.SetActive(show);
            EditorUtility.SetDirty(go);
        }

        /// <summary>Shows the active list's folder and hides the others on every active avatar.</summary>
        private void ShowActiveListFolder()
        {
            if (!HasMultipleLists || _activeList == null) return;
            foreach (var av in GetActivePlatformAvatars())
                ShowOnlyListFolder(av, _activeList.Folder);
            EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());
        }

        // ---- GUI ----

        /// <summary>No avatar yet: the shared folder name, like before lists existed.</summary>
        private void DrawSharedFolderField()
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField("Outfits folder:", GUILayout.Width(82));
                EditorGUI.BeginChangeCheck();
                _outfitsParentName = EditorGUILayout.TextField(_outfitsParentName);
                if (EditorGUI.EndChangeCheck())
                {
                    EditorPrefs.SetString(PREFS_PARENT_NAME, _outfitsParentName);
                    RebuildOutfitList();
                }
            }
        }

        /// <summary>Top of the outfit list panel: list picker, new / rename / delete, its folder and release.</summary>
        private void DrawListPaneHeader()
        {
            if (_activeList == null) return;
            bool busy = _isBatchUploading || _isExpressBusy || _isUpdatingDescriptions;
            const string listTip = "Each list has its own outfits folder and its own blueprint IDs and settings, e.g. Personal and Public.";

            using (new EditorGUILayout.HorizontalScope())
            using (new EditorGUI.DisabledScope(busy))
            {
                int idx = Mathf.Max(0, _lists.IndexOf(_activeList));
                EditorGUI.BeginChangeCheck();
                int picked = _lists.Count <= 3
                    ? GUILayout.Toolbar(idx, _lists.Select(l => new GUIContent(l.Name, listTip)).ToArray(), GUILayout.Height(20))
                    : EditorGUILayout.Popup(idx, _lists.Select(l => l.Name).ToArray());
                if (EditorGUI.EndChangeCheck() && picked != idx)
                    SwitchList(_lists[picked]);

                if (GUILayout.Button(new GUIContent("+", "New outfit list"), GUILayout.Width(24), GUILayout.Height(20)))
                    OutfitListWindow.OpenNew(this);

                if (GUILayout.Button(new GUIContent("⇄", "Organize lists: move outfits between lists"), GUILayout.Width(24), GUILayout.Height(20)))
                    OutfitOrganizerWindow.Open(this);

                if (GUILayout.Button(new GUIContent("⋯", "Rename or delete this list, or organize lists"), GUILayout.Width(24), GUILayout.Height(20)))
                {
                    var menu = new GenericMenu();
                    var list = _activeList;
                    menu.AddItem(new GUIContent("Organize lists…"), false, () => OutfitOrganizerWindow.Open(this));
                    menu.AddSeparator("");
                    menu.AddItem(new GUIContent($"Rename \"{list.Name}\"…"), false, () => OutfitListWindow.OpenRename(this, list));
                    if (list.Id == "")
                        menu.AddDisabledItem(new GUIContent("Delete (the first list can't be deleted)"));
                    else
                        menu.AddItem(new GUIContent($"Delete \"{list.Name}\"…"), false, () => DeleteList(list));
                    menu.ShowAsContext();
                }
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField(new GUIContent("Outfits folder",
                    "Name of the object under the avatar that holds this list's outfits."), GUILayout.Width(84));
                using (new EditorGUI.DisabledScope(busy))
                {
                    EditorGUI.BeginChangeCheck();
                    string folder = EditorGUILayout.TextField(_activeList.Folder);
                    if (EditorGUI.EndChangeCheck())
                        SetActiveListFolder(folder);
                }
            }

            if (HasMultipleLists)
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    EditorGUILayout.LabelField(new GUIContent("New avatars",
                        "Release status for avatars created from this list (Express / Advanced setup)."), GUILayout.Width(84));
                    var options = new[] { $"Defaults tab ({_nsRelease})", "private", "public" };
                    int idx = _activeList.Release == "private" ? 1 : _activeList.Release == "public" ? 2 : 0;
                    using (new EditorGUI.DisabledScope(busy))
                    {
                        EditorGUI.BeginChangeCheck();
                        idx = EditorGUILayout.Popup(idx, options);
                        if (EditorGUI.EndChangeCheck())
                            SetActiveListRelease(idx == 1 ? "private" : idx == 2 ? "public" : "");
                    }
                }
            }
        }

        /// <summary>The opt-in button next to Batch Upload All: uploads every list, one after another.</summary>
        private void DrawUploadAllListsButton()
        {
            if (!HasMultipleLists) return;

            var content = new GUIContent("All lists…",
                "Upload the included outfits of every list in one batch. While a list uploads, the other lists' folders are hidden.");
            if (!GUILayout.Button(content, GUILayout.Width(80), GUILayout.Height(28))) return;

            var perList = _lists
                .Select(l => (list: l, outfits: GetListOutfits(l)
                    .Where(o => o != null && o.Go != null && o.IncludeInBatch && !string.IsNullOrWhiteSpace(o.BlueprintId) &&
                                OutfitInBatchScope(o))
                    .ToList()))
                .ToList();
            var batch = perList.SelectMany(p => p.outfits).ToList();
            if (batch.Count == 0)
            {
                SetStatus("No list has an outfit ready to upload.", MessageType.Warning);
                return;
            }

            string lines = string.Join("\n", perList.Select(p => $"• {p.list.Name} (\"{p.list.Folder}\"): {p.outfits.Count} outfit(s)"));

            // The same avatar in two lists would be uploaded twice, the second overwriting the first
            var shared = perList
                .SelectMany(p => p.outfits.Select(o => (p.list, o)))
                .GroupBy(x => x.o.BlueprintId)
                .Where(g => g.Select(x => x.list).Distinct().Count() > 1)
                .Select(g => string.Join(" and ", g.Select(x => $"{x.list.Name} / {x.o.Name}")))
                .ToList();
            string warning = shared.Count == 0 ? "" :
                "\n\nThese outfits share a blueprint ID across lists, so the later upload replaces the earlier one:\n• " +
                string.Join("\n• ", shared);

            bool ok = EditorUtility.DisplayDialog(
                "Upload all lists",
                $"Upload every list in one batch?\n\n{lines}{warning}" +
                (BatchPlatformScope == BatchPlatforms.All ? "" : $"\n\nSide: {BatchPlatformsLabel(BatchPlatformScope)}."),
                "Upload all", "Cancel");
            if (!ok) return;

            _ = StartBatchAsync(batch, isDirectUpload: false);
        }

        /// <summary>Small dialog for naming a new list (and its folder) or renaming one.</summary>
        internal class OutfitListWindow : EditorWindow
        {
            private OutfitBatchUploader _owner;
            private OutfitList _renaming;
            private string _name = "";
            private string _folder = "";
            private bool _folderEdited;

            internal static void OpenNew(OutfitBatchUploader owner)
            {
                var w = GetWindow<OutfitListWindow>(true, "New outfit list");
                w._owner = owner;
                w._renaming = null;
                w._name = "";
                w._folder = "";
                w._folderEdited = false;
                w.minSize = w.maxSize = new Vector2(380, 150);
                w.ShowUtility();
            }

            internal static void OpenRename(OutfitBatchUploader owner, OutfitList list)
            {
                var w = GetWindow<OutfitListWindow>(true, "Rename outfit list");
                w._owner = owner;
                w._renaming = list;
                w._name = list.Name;
                w.minSize = w.maxSize = new Vector2(380, 90);
                w.ShowUtility();
            }

            private void OnGUI()
            {
                if (_owner == null) { Close(); return; }
                bool isNew = _renaming == null;

                EditorGUILayout.Space(6);
                EditorGUI.BeginChangeCheck();
                _name = EditorGUILayout.TextField("List name", _name);
                if (EditorGUI.EndChangeCheck() && isNew && !_folderEdited)
                    _folder = string.IsNullOrWhiteSpace(_name) ? "" : $"Outfits {_name.Trim()}";

                if (isNew)
                {
                    EditorGUI.BeginChangeCheck();
                    _folder = EditorGUILayout.TextField("Outfits folder", _folder);
                    if (EditorGUI.EndChangeCheck()) _folderEdited = true;
                    EditorGUILayout.LabelField(
                        "The object under the avatar that holds this list's outfits. Each list should have its own folder.",
                        EditorStyles.wordWrappedMiniLabel);
                }

                string error = null;
                if (string.IsNullOrWhiteSpace(_name)) error = "Type a name.";
                else if (_owner.IsListNameTaken(_name, _renaming)) error = "Another list already has that name.";
                else if (isNew && string.IsNullOrWhiteSpace(_folder)) error = "Type the outfits folder name.";
                else if (isNew && _owner._lists.Any(l => l.Folder == _folder.Trim()))
                    error = "Another list already uses that folder.";

                GUILayout.FlexibleSpace();
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (error != null) EditorGUILayout.LabelField(error, EditorStyles.miniLabel);
                    GUILayout.FlexibleSpace();
                    using (new EditorGUI.DisabledScope(error != null))
                    {
                        if (GUILayout.Button(isNew ? "Create" : "Rename", GUILayout.Width(80)))
                        {
                            if (isNew) _owner.AddList(_name, _folder);
                            else _owner.RenameList(_renaming, _name);
                            Close();
                            return;
                        }
                    }
                    if (GUILayout.Button("Cancel", GUILayout.Width(70))) Close();
                }
                EditorGUILayout.Space(6);
            }
        }
    }
}
