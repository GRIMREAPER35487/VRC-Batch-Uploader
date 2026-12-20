// ============================================================
//  Synthos Batch Uploader - upload several lists in one batch
//
//  "Lists…" next to Batch Upload opens a small window with a
//  checkbox per list, its ready count, and a warning when two
//  ticked lists share a Blueprint ID. The ticked lists go into
//  one batch, so each platform switch happens once.
// ============================================================

using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Synthos.BatchUploader
{
    public partial class OutfitBatchUploader
    {
        // Ticked lists, remembered for this editor session
        private const string SESSION_UPLOAD_LISTS_OFF = "Synthos_UploadLists_Unticked";

        /// <summary>Each list with its outfits that a batch would upload (ID, Include in batch, side choice).</summary>
        private List<(OutfitList list, List<OutfitEntry> outfits)> ReadyOutfitsPerList() =>
            (_lists ?? new List<OutfitList>())
                .Select(l => (list: l, outfits: GetListOutfits(l)
                    .Where(o => o != null && o.Go != null && o.IncludeInBatch &&
                                !string.IsNullOrWhiteSpace(o.BlueprintId) && OutfitInBatchScope(o))
                    .ToList()))
                .ToList();

        /// <summary>The outfits of the given lists, in list order.</summary>
        private List<OutfitEntry> BatchForLists(ICollection<string> listIds) =>
            ReadyOutfitsPerList().Where(p => listIds.Contains(p.list.Id)).SelectMany(p => p.outfits).ToList();

        /// <summary>"List / Outfit and List / Outfit" for each Blueprint ID used in more than one of the given lists.</summary>
        private List<string> SharedIdsAcross(ICollection<string> listIds) =>
            ReadyOutfitsPerList()
                .Where(p => listIds.Contains(p.list.Id))
                .SelectMany(p => p.outfits.Select(o => (p.list, o)))
                .GroupBy(x => x.o.BlueprintId)
                .Where(g => g.Select(x => x.list.Id).Distinct().Count() > 1)
                .Select(g => string.Join(" and ", g.Select(x => $"{x.list.Name} / {x.o.Name}")))
                .ToList();

        private static HashSet<string> UntickedLists() =>
            new HashSet<string>(SessionState.GetString(SESSION_UPLOAD_LISTS_OFF, "").Split('\n').Where(s => s.Length > 0));

        internal class UploadListsWindow : EditorWindow
        {
            [NonSerialized] private OutfitBatchUploader _owner;
            [NonSerialized] private List<(OutfitList list, List<OutfitEntry> outfits)> _perList;
            [NonSerialized] private HashSet<string> _off;
            [NonSerialized] private Vector2 _scroll;

            internal static void Open(OutfitBatchUploader owner)
            {
                var w = GetWindow<UploadListsWindow>(true, "Upload lists");
                w._owner = owner;
                w._perList = owner.ReadyOutfitsPerList();
                w._off = UntickedLists();
                w.minSize = new Vector2(380, 220);
                w.maxSize = new Vector2(700, 600);
                w.ShowUtility();
            }

            private void OnGUI()
            {
                if (_owner == null || _perList == null) { Close(); return; }
                bool busy = _owner._isBatchUploading || _owner._isExpressBusy || _owner._isUpdatingDescriptions;

                EditorGUILayout.Space(4);
                EditorGUILayout.LabelField("Tick the lists to upload in one batch.", EditorStyles.boldLabel);
                if (_owner.BatchPlatformScope != BatchPlatforms.All)
                    EditorGUILayout.LabelField($"Side: {BatchPlatformsLabel(_owner.BatchPlatformScope)} (▾ next to Batch Upload)",
                        EditorStyles.miniLabel);

                _scroll = EditorGUILayout.BeginScrollView(_scroll, GUILayout.ExpandHeight(true));
                foreach (var (list, outfits) in _perList)
                {
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        bool on = !_off.Contains(list.Id) && outfits.Count > 0;
                        using (new EditorGUI.DisabledScope(outfits.Count == 0))
                        {
                            bool now = EditorGUILayout.ToggleLeft(new GUIContent(list.Name, $"Folder: \"{list.Folder}\""), on,
                                GUILayout.MinWidth(120));
                            if (now != on && outfits.Count > 0)
                            {
                                if (now) _off.Remove(list.Id); else _off.Add(list.Id);
                                SessionState.SetString(SESSION_UPLOAD_LISTS_OFF, string.Join("\n", _off));
                            }
                        }
                        GUILayout.FlexibleSpace();
                        GUILayout.Label(outfits.Count == 0 ? "nothing ready" : $"{outfits.Count} ready", EditorStyles.miniLabel);
                    }
                }
                EditorGUILayout.EndScrollView();

                var ticked = TickedIds();
                var shared = _owner.SharedIdsAcross(ticked);
                if (shared.Count > 0)
                    EditorGUILayout.HelpBox(
                        "These share a Blueprint ID across the ticked lists, so the later upload replaces the earlier one:\n• " +
                        string.Join("\n• ", shared), MessageType.Warning);

                int count = _perList.Where(p => ticked.Contains(p.list.Id)).Sum(p => p.outfits.Count);
                using (new EditorGUILayout.HorizontalScope())
                {
                    GUILayout.FlexibleSpace();
                    if (GUILayout.Button("Cancel", GUILayout.Width(80))) { Close(); GUIUtility.ExitGUI(); }
                    using (new EditorGUI.DisabledScope(busy || count == 0))
                    {
                        string label = ticked.Count == 1 ? $"Upload ({count})" : $"Upload {ticked.Count} lists ({count})";
                        if (GUILayout.Button(label, GUILayout.MinWidth(140)))
                        {
                            var batch = _owner.BatchForLists(ticked);
                            var owner = _owner;
                            Close();
                            _ = owner.StartBatchAsync(batch, isDirectUpload: false);
                            GUIUtility.ExitGUI();
                        }
                    }
                }
                EditorGUILayout.Space(4);
            }

            private HashSet<string> TickedIds() =>
                new HashSet<string>(_perList.Where(p => p.outfits.Count > 0 && !_off.Contains(p.list.Id)).Select(p => p.list.Id));
        }
    }
}
