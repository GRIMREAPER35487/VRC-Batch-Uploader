// ============================================================
//  Synthos Batch Uploader - list organizer window
//
//  Shows every outfit list side by side. Pick outfits (Ctrl /
//  Shift for more) and drag them onto another list, or use
//  "Move to ▾". Moves go through MoveOutfitsToList, so each
//  outfit moves on every platform avatar with its Blueprint ID
//  and settings.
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
        internal class OutfitOrganizerWindow : EditorWindow
        {
            private const string DragKey = "SynthosOutfitOrganizer";
            private const float RowHeight = 20f;
            private const float MinColumnWidth = 200f;

            private static readonly Color SelectedRow = new Color(0.17f, 0.36f, 0.53f);
            private static readonly Color DropHighlight = new Color(0.20f, 0.62f, 0.30f, 0.25f);

            [NonSerialized] private OutfitBatchUploader _owner;

            // Outfits of each list, read when something changes, not every repaint
            [NonSerialized] private List<OutfitList> _cachedLists = new List<OutfitList>();
            [NonSerialized] private Dictionary<string, List<OutfitEntry>> _cache = new Dictionary<string, List<OutfitEntry>>();
            [NonSerialized] private string _cacheSignature;
            [NonSerialized] private bool _dirty = true;

            // Selection lives in one list at a time
            [NonSerialized] private string _selListId;
            [NonSerialized] private HashSet<string> _selected = new HashSet<string>();
            [NonSerialized] private string _anchor;
            [NonSerialized] private string _pendingSingle;   // clicked an already selected row: narrow on mouse up if no drag
            [NonSerialized] private bool _dragArmed;

            [NonSerialized] private string _dropListId;
            [NonSerialized] private string _search = "";
            [NonSerialized] private Vector2 _hScroll;
            [NonSerialized] private Dictionary<string, Vector2> _vScroll = new Dictionary<string, Vector2>();

            internal static void Open(OutfitBatchUploader owner)
            {
                var w = GetWindow<OutfitOrganizerWindow>(false, "Organize outfit lists");
                w._owner = owner;
                w._dirty = true;
                w.minSize = new Vector2(440, 320);
                w.Show();
                w.Focus();
            }

            private void OnFocus() { _dirty = true; }
            private void OnHierarchyChange() { _dirty = true; Repaint(); }

            private OutfitBatchUploader Owner
            {
                get
                {
                    if (_owner == null)
                    {
                        var all = Resources.FindObjectsOfTypeAll<OutfitBatchUploader>();
                        if (all.Length > 0) _owner = all[0];
                    }
                    return _owner;
                }
            }

            private void RefreshIfNeeded(OutfitBatchUploader owner)
            {
                var lists = owner._lists ?? new List<OutfitList>();
                string sig = string.Join("|", lists.Select(l => l.Id + ":" + l.Folder + ":" + l.Name)) +
                             "#" + (owner._activeList?.Id ?? "") + "#" + owner._outfits.Count;
                if (!_dirty && sig == _cacheSignature) return;

                _cacheSignature = sig;
                _dirty = false;
                _cachedLists = lists.ToList();
                _cache.Clear();
                foreach (var l in _cachedLists)
                    _cache[l.Id] = owner.GetListOutfits(l).Where(o => o.Go != null).ToList();

                // Drop selected names that are no longer in their list
                if (_selListId != null && _cache.TryGetValue(_selListId, out var sel))
                    _selected.IntersectWith(sel.Select(o => o.Name));
                else
                    ClearSelection();
            }

            private void ClearSelection()
            {
                _selListId = null;
                _selected.Clear();
                _anchor = null;
                _pendingSingle = null;
            }

            private void OnGUI()
            {
                var owner = Owner;
                if (owner == null)
                {
                    EditorGUILayout.HelpBox("Open Synthos Batch Uploader first.", MessageType.Info);
                    return;
                }
                if (owner.GetActivePlatformAvatars().Count == 0)
                {
                    EditorGUILayout.HelpBox("Pick your avatar in Synthos Batch Uploader first.", MessageType.Info);
                    return;
                }

                if (Event.current.type == EventType.Layout) RefreshIfNeeded(owner);
                bool busy = owner.IsListBusy;

                DrawToolbar(owner, busy);

                if (_cachedLists.Count < 2)
                    EditorGUILayout.HelpBox(
                        "There's only one list. Make another one, for example \"Archive\", with New list, then drag outfits into it.",
                        MessageType.Info);

                DrawColumns(busy);
                DrawFooter(owner, busy);

                if (Event.current.type == EventType.DragExited) { _dropListId = null; Repaint(); }
            }

            private void DrawToolbar(OutfitBatchUploader owner, bool busy)
            {
                using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
                {
                    using (new EditorGUI.DisabledScope(busy))
                    {
                        if (GUILayout.Button(new GUIContent("New list…", "Make a list with its own folder, e.g. Archive"),
                                EditorStyles.toolbarButton, GUILayout.Width(70)))
                            OutfitListWindow.OpenNew(owner);
                    }
                    if (GUILayout.Button(new GUIContent("Refresh", "Read the lists from the scene again"),
                            EditorStyles.toolbarButton, GUILayout.Width(56)))
                        _dirty = true;
                    GUILayout.FlexibleSpace();
                    _search = GUILayout.TextField(_search ?? "", EditorStyles.toolbarSearchField, GUILayout.Width(180));
                }
            }

            private void DrawColumns(bool busy)
            {
                var e = Event.current;
                float avail = position.width - 8f;
                int n = Mathf.Max(1, _cachedLists.Count);
                float colW = Mathf.Max(MinColumnWidth, (avail - 4f * (n - 1)) / n);

                _hScroll = EditorGUILayout.BeginScrollView(_hScroll, GUILayout.ExpandHeight(true));
                using (new EditorGUILayout.HorizontalScope())
                {
                    foreach (var list in _cachedLists)
                    {
                        EditorGUILayout.BeginVertical(EditorStyles.helpBox, GUILayout.Width(colW), GUILayout.ExpandHeight(true));
                        DrawColumn(list, colW, busy);
                        EditorGUILayout.EndVertical();

                        if (e.type == EventType.Layout) continue;
                        var colRect = GUILayoutUtility.GetLastRect();

                        if (_dropListId == list.Id && e.type == EventType.Repaint)
                            EditorGUI.DrawRect(colRect, DropHighlight);

                        if (DragAndDrop.GetGenericData(DragKey) is string fromId &&
                            (e.type == EventType.DragUpdated || e.type == EventType.DragPerform) &&
                            colRect.Contains(e.mousePosition))
                        {
                            bool canDrop = !busy && fromId != list.Id;
                            DragAndDrop.visualMode = canDrop ? DragAndDropVisualMode.Move : DragAndDropVisualMode.Rejected;
                            if (_dropListId != (canDrop ? list.Id : null)) { _dropListId = canDrop ? list.Id : null; Repaint(); }

                            if (canDrop && e.type == EventType.DragPerform)
                            {
                                DragAndDrop.AcceptDrag();
                                _dropListId = null;
                                var target = list;
                                EditorApplication.delayCall += () => MoveSelectionTo(target);
                            }
                            e.Use();
                        }
                    }
                }
                EditorGUILayout.EndScrollView();
            }

            private void DrawColumn(OutfitList list, float colW, bool busy)
            {
                var owner = Owner;
                var outfits = _cache.TryGetValue(list.Id, out var l) ? l : new List<OutfitEntry>();
                bool isActiveList = owner._activeList != null && owner._activeList.Id == list.Id;

                using (new EditorGUILayout.HorizontalScope())
                {
                    GUILayout.Label(new GUIContent(list.Name, $"Folder: \"{list.Folder}\""), EditorStyles.boldLabel);
                    GUILayout.FlexibleSpace();
                    if (isActiveList)
                        GUILayout.Label(new GUIContent("showing", "The list the uploader is showing now"), EditorStyles.miniLabel);
                    GUILayout.Label(outfits.Count.ToString(), EditorStyles.miniLabel);
                }
                GUILayout.Label($"\"{list.Folder}\"", EditorStyles.centeredGreyMiniLabel);

                var shown = string.IsNullOrEmpty(_search)
                    ? outfits
                    : outfits.Where(o => o.Name.IndexOf(_search, StringComparison.OrdinalIgnoreCase) >= 0).ToList();

                _vScroll.TryGetValue(list.Id, out var scroll);
                scroll = EditorGUILayout.BeginScrollView(scroll, GUILayout.ExpandHeight(true));
                if (shown.Count == 0)
                    GUILayout.Label(outfits.Count == 0 ? "Empty. Drop outfits here." : "No matches.", EditorStyles.centeredGreyMiniLabel);
                for (int i = 0; i < shown.Count; i++)
                    DrawRow(list, shown, i, colW - 24f, busy);
                GUILayout.Space(RowHeight);   // room to drop below the last row
                EditorGUILayout.EndScrollView();
                _vScroll[list.Id] = scroll;
            }

            private void DrawRow(OutfitList list, List<OutfitEntry> shown, int index, float width, bool busy)
            {
                var e = Event.current;
                var o = shown[index];
                var r = GUILayoutUtility.GetRect(width, RowHeight, GUILayout.ExpandWidth(true));
                bool selected = _selListId == list.Id && _selected.Contains(o.Name);
                bool active = o.Go != null && o.Go.CompareTag("Untagged") && o.Go.activeSelf;

                if (e.type == EventType.Repaint)
                {
                    if (selected) EditorGUI.DrawRect(r, SelectedRow);
                    else if (index % 2 == 1) EditorGUI.DrawRect(r, new Color(0f, 0f, 0f, 0.06f));
                }

                var old = GUI.contentColor;
                GUI.contentColor = active ? ActiveGreen : new Color(0.55f, 0.55f, 0.55f);
                GUI.Label(new Rect(r.x + 4f, r.y + 1f, 14f, RowHeight), new GUIContent(active ? "●" : "○",
                    active ? "Active outfit in the scene" : "Not active"));
                GUI.contentColor = old;

                string plats = (o.BuildWindows ? "Win " : "") + (o.BuildAndroid ? "And " : "") + (o.BuildIOS ? "iOS" : "");
                float platW = 70f;
                GUI.Label(new Rect(r.x + 20f, r.y + 1f, r.width - 24f - platW, RowHeight),
                    new GUIContent(o.Name, string.IsNullOrEmpty(o.BlueprintId) ? "Not uploaded yet" : "Blueprint ID: " + o.BlueprintId),
                    selected ? EditorStyles.whiteLabel : EditorStyles.label);
                GUI.Label(new Rect(r.xMax - platW, r.y + 2f, platW - 2f, RowHeight), plats.Trim(), EditorStyles.miniLabel);

                if (!r.Contains(e.mousePosition)) return;

                if (e.type == EventType.MouseDown && e.button == 0)
                {
                    bool ctrl = e.control || e.command;
                    if (_selListId != list.Id) { ClearSelection(); _selListId = list.Id; }

                    if (e.shift && _anchor != null)
                    {
                        int a = shown.FindIndex(x => x.Name == _anchor);
                        if (a < 0) a = index;
                        if (!ctrl) _selected.Clear();
                        for (int i = Mathf.Min(a, index); i <= Mathf.Max(a, index); i++) _selected.Add(shown[i].Name);
                    }
                    else if (ctrl)
                    {
                        if (!_selected.Remove(o.Name)) _selected.Add(o.Name);
                        _anchor = o.Name;
                    }
                    else if (selected)
                    {
                        _pendingSingle = o.Name;   // keep the group so it can be dragged
                    }
                    else
                    {
                        _selected.Clear();
                        _selected.Add(o.Name);
                        _anchor = o.Name;
                    }
                    _dragArmed = !busy && _selected.Contains(o.Name);
                    GUI.FocusControl(null);
                    e.Use();
                    Repaint();
                }
                else if (e.type == EventType.MouseDrag && _dragArmed && _selListId == list.Id && _selected.Count > 0)
                {
                    _dragArmed = false;
                    _pendingSingle = null;
                    DragAndDrop.PrepareStartDrag();
                    DragAndDrop.objectReferences = new UnityEngine.Object[0];
                    DragAndDrop.SetGenericData(DragKey, list.Id);
                    DragAndDrop.StartDrag(_selected.Count == 1 ? _selected.First() : $"{_selected.Count} outfits");
                    e.Use();
                }
                else if (e.type == EventType.MouseUp && e.button == 0)
                {
                    if (_pendingSingle == o.Name)
                    {
                        _selected.Clear();
                        _selected.Add(o.Name);
                        _anchor = o.Name;
                    }
                    _pendingSingle = null;
                    _dragArmed = false;
                    e.Use();
                    Repaint();
                }
                else if (e.type == EventType.ContextClick)
                {
                    if (!(_selListId == list.Id && _selected.Contains(o.Name)))
                    {
                        ClearSelection();
                        _selListId = list.Id;
                        _selected.Add(o.Name);
                        _anchor = o.Name;
                    }
                    var menu = new GenericMenu();
                    AddMoveItems(menu, "Move to/", busy);
                    menu.AddSeparator("");
                    menu.AddItem(new GUIContent("Ping in Hierarchy"), false, () => EditorGUIUtility.PingObject(o.Go));
                    menu.ShowAsContext();
                    e.Use();
                }
            }

            private void DrawFooter(OutfitBatchUploader owner, bool busy)
            {
                var fromList = _cachedLists.FirstOrDefault(l => l.Id == _selListId);
                using (new EditorGUILayout.HorizontalScope())
                {
                    string label = fromList == null || _selected.Count == 0
                        ? "Click outfits to pick them (Ctrl or Shift for more), then drag them onto another list."
                        : $"{_selected.Count} picked in \"{fromList.Name}\"";
                    GUILayout.Label(label, EditorStyles.wordWrappedMiniLabel);
                    GUILayout.FlexibleSpace();
                    using (new EditorGUI.DisabledScope(busy || fromList == null || _selected.Count == 0 || _cachedLists.Count < 2))
                    {
                        if (GUILayout.Button("Move to ▾", GUILayout.Width(80)))
                        {
                            var menu = new GenericMenu();
                            AddMoveItems(menu, "", busy);
                            menu.ShowAsContext();
                        }
                    }
                }
                if (busy)
                    EditorGUILayout.HelpBox("Moving is off while an upload is running.", MessageType.None);
                else if (!string.IsNullOrEmpty(owner.LastMoveText))
                    EditorGUILayout.HelpBox(owner.LastMoveText, owner.LastMoveType);
                else
                    EditorGUILayout.HelpBox(
                        "Each outfit moves on every platform avatar and keeps its Blueprint ID and settings. " +
                        "Undo puts the objects back but not the settings, so move outfits back instead.",
                        MessageType.None);
            }

            private void AddMoveItems(GenericMenu menu, string prefix, bool busy)
            {
                foreach (var list in _cachedLists.Where(l => l.Id != _selListId))
                {
                    var target = list;
                    var label = new GUIContent($"{prefix}{target.Name}  (\"{target.Folder}\")");
                    if (busy) menu.AddDisabledItem(label);
                    else menu.AddItem(label, false, () => MoveSelectionTo(target));
                }
            }

            private void MoveSelectionTo(OutfitList target)
            {
                var owner = Owner;
                if (owner == null || target == null || _selListId == null || _selected.Count == 0) return;
                if (!_cache.TryGetValue(_selListId, out var outfits)) return;

                var picked = outfits.Where(o => _selected.Contains(o.Name)).ToList();
                if (picked.Count == 0) return;
                owner.MoveOutfitsToList(picked, target);

                // Follow the outfits to their new list
                _dirty = true;
                RefreshIfNeeded(owner);
                var landed = _cache.TryGetValue(target.Id, out var t) ? t : new List<OutfitEntry>();
                var names = new HashSet<string>(picked.Select(p => p.Name));
                _selListId = target.Id;
                _selected = new HashSet<string>(landed.Where(o => names.Contains(o.Name)).Select(o => o.Name));
                _anchor = _selected.FirstOrDefault();
                Repaint();
            }
        }
    }
}
