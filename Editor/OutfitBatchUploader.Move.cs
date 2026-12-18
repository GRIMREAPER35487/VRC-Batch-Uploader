// ============================================================
//  Synthos Batch Uploader - move outfits to another list
//
//  Reparents each outfit's GameObject into the other list's
//  folder on every platform avatar (creating the folder next to
//  the old list's folder when it's missing) and moves its
//  settings, Blueprint ID included, so it stays the same
//  VRChat avatar. Used by Move ▾ and the list organizer.
// ============================================================

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Synthos.BatchUploader
{
    public partial class OutfitBatchUploader
    {
        // The last move's result, for the organizer window to show
        [NonSerialized] internal string LastMoveText;
        [NonSerialized] internal MessageType LastMoveType;

        internal bool IsListBusy => _isBatchUploading || _isExpressBusy || _isUpdatingDescriptions;

        /// <summary>Adds "Move to list" items for this outfit to a menu.</summary>
        private void AddMoveToListItems(GenericMenu menu, OutfitEntry entry, string prefix)
        {
            var others = (_lists ?? new List<OutfitList>()).Where(l => l.Id != entry.ListId).ToList();
            if (others.Count == 0)
            {
                menu.AddDisabledItem(new GUIContent(prefix + "No other lists (make one with + first)"));
            }
            else
            {
                foreach (var list in others)
                {
                    var target = list;
                    var label = new GUIContent($"{prefix}{target.Name}  (\"{target.Folder}\")");
                    if (IsListBusy) menu.AddDisabledItem(label);
                    else menu.AddItem(label, false, () => MoveOutfitsToList(new List<OutfitEntry> { entry }, target));
                }
            }
            menu.AddSeparator(prefix);
            menu.AddItem(new GUIContent(prefix + "Organize lists…"), false, () => OutfitOrganizerWindow.Open(this));
        }

        /// <summary>Moves outfits to a list as one undo step, then reports what moved.</summary>
        internal void MoveOutfitsToList(IList<OutfitEntry> outfits, OutfitList target)
        {
            if (outfits == null || target == null || outfits.Count == 0 || IsListBusy) return;
            var avatars = GetActivePlatformAvatars();
            if (avatars.Count == 0) return;

            Undo.SetCurrentGroupName(outfits.Count == 1
                ? $"Move Outfit: {outfits[0].Name} → {target.Name}"
                : $"Move {outfits.Count} Outfits → {target.Name}");
            int group = Undo.GetCurrentGroup();

            var movedNames = new List<string>();
            var errors = new List<string>();
            var missing = new HashSet<string>();
            foreach (var o in outfits)
            {
                string error = MoveOneOutfit(o, target, avatars, missing);
                if (error == null) movedNames.Add(o.Name);
                else if (error.Length > 0) errors.Add(error);
            }

            Undo.CollapseUndoOperations(group);
            if (movedNames.Count > 0) EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());

            _outfits.Clear();
            RebuildOutfitList();

            string what = movedNames.Count == 1 ? $"\"{movedNames[0]}\"" : $"{movedNames.Count} outfits";
            string text = movedNames.Count == 0
                ? "Nothing was moved."
                : $"Moved {what} to \"{target.Name}\" with their Blueprint IDs and settings. " +
                  "To bring one back, move it again (undo puts the objects back but not the settings).";
            if (missing.Count > 0) text += $" Not found on: {string.Join(", ", missing)}.";
            if (errors.Count > 0) text += " " + string.Join(" ", errors);
            LastMoveText = text;
            LastMoveType = errors.Count > 0 || missing.Count > 0 || movedNames.Count == 0 ? MessageType.Warning : MessageType.Info;
            SetStatus(text, LastMoveType);
            Repaint();
        }

        /// <summary>Moves one outfit. Returns null when it moved, "" when there was nothing to do, else why not.</summary>
        private string MoveOneOutfit(OutfitEntry source, OutfitList target, List<GameObject> avatars, HashSet<string> missing)
        {
            if (source == null || source.Go == null) return "";
            var fromList = (_lists ?? new List<OutfitList>()).FirstOrDefault(l => l.Id == source.ListId) ?? _activeList;
            if (fromList == null || fromList.Id == target.Id) return "";
            if (fromList.Folder == target.Folder)
                return $"\"{fromList.Name}\" and \"{target.Name}\" use the same folder, so \"{source.Name}\" stayed.";

            string fromFolder = FolderNameFor(source);

            // Check every avatar first so an outfit never moves halfway
            var moves = new List<(GameObject av, Transform outfit, Transform fromT, Transform toT)>();
            var notFound = new List<string>();
            foreach (var av in avatars)
            {
                var fromT = FindDeepChild(av.transform, fromFolder);
                var outfit = FindDirectChild(fromT, source.Name);
                if (outfit == null) { notFound.Add(av.name); continue; }
                var toT = FindDeepChild(av.transform, target.Folder);
                if (toT != null && (toT == outfit || toT.IsChildOf(outfit)))
                    return $"\"{source.Name}\" stayed: the \"{target.Folder}\" folder is inside it on \"{av.name}\".";
                if (FindDirectChild(toT, source.Name) != null)
                    return $"\"{source.Name}\" stayed: \"{av.name}\" already has an outfit with that name in \"{target.Folder}\".";
                moves.Add((av, outfit, fromT, toT));
            }
            if (moves.Count == 0)
                return $"\"{source.Name}\" wasn't found under \"{fromFolder}\" on any avatar.";
            foreach (var n in notFound) missing.Add($"{source.Name} on {n}");

            var pathMoves = new Dictionary<string, string>();   // old path of the outfit → new path, per avatar
            foreach (var m in moves)
            {
                // The active outfit's blendshapes and materials come off the avatar before it leaves
                if (m.outfit.CompareTag("Untagged")) RevertActiveOverridesFor(m.av, true);

                var toT = m.toT;
                if (toT == null)
                {
                    // Make the list folder next to the old list's folder, hidden like any list that isn't showing
                    var folderGo = new GameObject(target.Folder);
                    Undo.RegisterCreatedObjectUndo(folderGo, "Create outfit list folder");
                    Undo.SetTransformParent(folderGo.transform, m.fromT.parent, "Create outfit list folder");
                    folderGo.transform.localPosition = Vector3.zero;
                    folderGo.transform.localRotation = Quaternion.identity;
                    folderGo.transform.localScale = Vector3.one;
                    Undo.SetSiblingIndex(folderGo.transform, m.fromT.GetSiblingIndex() + 1, "Create outfit list folder");
                    if (_activeList == null || _activeList.Id != target.Id)
                    {
                        folderGo.tag = "EditorOnly";
                        folderGo.SetActive(false);
                    }
                    toT = folderGo.transform;
                }

                string oldPath = AnimationUtility.CalculateTransformPath(m.outfit, m.av.transform);
                Undo.SetTransformParent(m.outfit, toT, "Move outfit");
                pathMoves[oldPath] = AnimationUtility.CalculateTransformPath(m.outfit, m.av.transform);

                Undo.RecordObject(m.outfit.gameObject, "Move outfit");
                // Not the active outfit of its new list until it's selected there
                m.outfit.gameObject.tag = "EditorOnly";
                m.outfit.gameObject.SetActive(false);
                EditorUtility.SetDirty(m.outfit.gameObject);
            }

            // Settings follow the outfit: same Blueprint ID, so it's still the same VRChat avatar
            var moved = new OutfitEntry
            {
                Go             = source.Go,
                Name           = source.Name,
                PrefsKey       = OutfitPrefsKey(avatars[0].name, target, source.Name),
                ListId         = target.Id,
                ListFolder     = target.Folder,
                BlueprintId    = source.BlueprintId,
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
                c.RendererPath        = MovedPath(c.RendererPath, pathMoves);
                c.AndroidRendererPath = MovedPath(c.AndroidRendererPath, pathMoves);
                moved.MaterialOverrides.Add(c);
            }

            string oldSettings = GetSettingsFilePath(source);
            SaveOutfitSettings(moved);
            try
            {
                // Left behind, it would hand this Blueprint ID to a new outfit with the same name in the old list
                if (File.Exists(oldSettings) && Path.GetFullPath(oldSettings) != Path.GetFullPath(GetSettingsFilePath(moved)))
                    File.Delete(oldSettings);
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[OutfitBatchUploader] Could not remove the old settings for '{source.Name}': {ex.Message}");
            }
            return null;
        }

        /// <summary>Points an override inside the moved outfit at its new place.</summary>
        private static string MovedPath(string path, Dictionary<string, string> pathMoves)
        {
            if (string.IsNullOrEmpty(path)) return path;
            foreach (var kv in pathMoves)
            {
                if (path == kv.Key) return kv.Value;
                if (path.StartsWith(kv.Key + "/", StringComparison.Ordinal))
                    return kv.Value + path.Substring(kv.Key.Length);
            }
            return path;
        }
    }
}
