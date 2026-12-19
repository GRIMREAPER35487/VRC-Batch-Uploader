// ============================================================
//  Synthos Batch Uploader - pick several outfits in the list
//
//  Shift+click picks a range, Ctrl+click (Cmd on Mac) adds or
//  removes one. With two or more picked, Batch Upload uploads
//  only those. A plain click or Esc goes back to one outfit.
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
        [NonSerialized] private HashSet<string> _multiSelect = new HashSet<string>();
        [NonSerialized] private string _multiSelectKey;   // the avatar and list the picks belong to
        [NonSerialized] private string _rangeAnchor;

        /// <summary>The picked outfits, in list order, when two or more are picked; otherwise empty.</summary>
        private List<OutfitEntry> MultiSelectedOutfits()
        {
            if (_multiSelectKey != SelectionPrefsKey()) ClearMultiSelect();
            if (_multiSelect.Count < 2) return new List<OutfitEntry>();
            return _outfits.Where(o => o != null && o.Go != null && _multiSelect.Contains(o.Name)).ToList();
        }

        private bool IsMultiSelected(OutfitEntry o) => _multiSelect.Count >= 2 && _multiSelect.Contains(o.Name);

        private void ClearMultiSelect()
        {
            _multiSelect.Clear();
            _multiSelectKey = SelectionPrefsKey();
        }

        /// <summary>A left click on a row: plain, Shift (range) or Ctrl/Cmd (toggle).</summary>
        private void HandleRowClick(OutfitEntry entry, List<OutfitEntry> visible, Event e)
        {
            if (_multiSelectKey != SelectionPrefsKey()) ClearMultiSelect();
            bool toggle = e.control || e.command;
            var primary = GetSelectedOutfit();

            if (e.shift)
            {
                string anchorName = _rangeAnchor ?? primary?.Name ?? entry.Name;
                int a = visible.FindIndex(o => o.Name == anchorName);
                int b = visible.FindIndex(o => o.Name == entry.Name);
                if (a < 0) a = b;
                if (!toggle) _multiSelect.Clear();
                for (int i = Mathf.Min(a, b); i <= Mathf.Max(a, b); i++) _multiSelect.Add(visible[i].Name);
                _rangeAnchor = anchorName;
                SelectOutfitInList(entry);
            }
            else if (toggle)
            {
                // Start from the outfit that was showing, so Ctrl+click on a second one picks two
                if (_multiSelect.Count == 0 && primary != null) _multiSelect.Add(primary.Name);
                if (_multiSelect.Remove(entry.Name))
                {
                    var next = visible.FirstOrDefault(o => _multiSelect.Contains(o.Name));
                    if (next != null && entry.Name == primary?.Name) SelectOutfitInList(next);
                }
                else
                {
                    _multiSelect.Add(entry.Name);
                    SelectOutfitInList(entry);
                }
                _rangeAnchor = entry.Name;
            }
            else
            {
                _multiSelect.Clear();
                _rangeAnchor = entry.Name;
                SelectOutfitInList(entry);
            }
            _multiSelectKey = SelectionPrefsKey();
        }

        /// <summary>Above the rows while several are picked: how many, and a way out.</summary>
        private void DrawMultiSelectBar()
        {
            var picked = MultiSelectedOutfits();
            if (picked.Count == 0) return;

            if (Event.current.type == EventType.KeyDown && Event.current.keyCode == KeyCode.Escape &&
                GUIUtility.keyboardControl == 0)
            {
                // Keep drawing the bar this pass so the layout matches; it's gone on the next one
                ClearMultiSelect();
                Event.current.Use();
                Repaint();
            }

            using (new EditorGUILayout.HorizontalScope(EditorStyles.helpBox))
            {
                GUILayout.Label($"{picked.Count} picked: Batch Upload uploads only these.", EditorStyles.miniBoldLabel);
                GUILayout.FlexibleSpace();
                if (GUILayout.Button(new GUIContent("Clear", "Go back to the whole list (Esc)"), EditorStyles.miniButton, GUILayout.Width(44)))
                    ClearMultiSelect();
            }
        }

        /// <summary>What Batch Upload sends: the picked outfits, or the list's ready ones.</summary>
        private List<OutfitEntry> BatchTargets(out bool fromSelection)
        {
            var picked = MultiSelectedOutfits();
            fromSelection = picked.Count > 0;
            // Picking is a choice in itself, so "Include in batch" doesn't apply; a Blueprint ID still does
            var source = fromSelection
                ? picked.Where(o => !string.IsNullOrWhiteSpace(o.BlueprintId))
                : _outfits.Where(o => o != null && IsReady(o));
            return source.Where(OutfitInBatchScope).ToList();
        }
    }
}
