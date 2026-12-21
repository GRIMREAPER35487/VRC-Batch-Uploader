// ============================================================
//  Synthos Batch Uploader - window layout
//
//  Header (setup summary, Restore Base, rescan) with a setup
//  drawer, page tabs, then on the Outfits page a list + detail
//  split: the outfit list on the left, the selected outfit's
//  upload settings and overrides on the right, and the batch
//  footer pinned to the bottom. Narrow windows stack the two.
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
        private const string PREFS_LIST_PANE_WIDTH = "ShiroOutfitUploader_ListPaneWidth";
        private const string PREFS_SETUP_OPEN      = "ShiroOutfitUploader_SetupOpen";
        private const string PREFS_SELECTED_PREFIX = "ShiroOutfitUploader_Selected_";

        private const float NARROW_WIDTH    = 700f;   // below this the list sits above the detail
        private const float MIN_LIST_WIDTH  = 220f;
        private const float MIN_DETAIL_WIDTH = 320f;
        private const float SIDE_BY_SIDE_CARDS = 820f; // detail width that fits blendshapes + materials side by side

        private int     _page;            // 0 = Outfits, 1 = New Avatar Defaults, 2 = Commission
        private int     _listFilter;      // 0 = all, 1 = ready, 2 = new outfits, 3 = not in batch
        private string  _outfitSearch = "";
        private string  _selectedOutfitName;
        private Vector2 _detailScroll;
        private bool    _batchOptionsOpen;
        [NonSerialized] private string _selectionKey;
        [NonSerialized] private float  _listPaneWidth = 300f;
        [NonSerialized] private bool   _setupOpen;
        [NonSerialized] private float  _detailWidth;

        [NonSerialized] private GUIStyle _summaryButtonStyle;
        [NonSerialized] private GUIStyle _detailTitleStyle;
        [NonSerialized] private GUIStyle _rowLabelStyle;
        [NonSerialized] private GUIStyle _rowSelectedLabelStyle;
        [NonSerialized] private GUIStyle _rowActiveBadgeStyle;

        private static readonly Color ActiveGreen = new Color(0.37f, 0.77f, 0.42f);

        private void LoadLayoutPrefs()
        {
            _listPaneWidth = EditorPrefs.GetFloat(PREFS_LIST_PANE_WIDTH, 300f);
            _setupOpen     = EditorPrefs.GetBool(PREFS_SETUP_OPEN, false);
        }

        private void InitLayoutStyles()
        {
            _summaryButtonStyle = new GUIStyle(EditorStyles.miniButton)
            {
                alignment = TextAnchor.MiddleLeft,
                fixedHeight = 20,
                padding = new RectOffset(8, 8, 2, 2)
            };
            _detailTitleStyle = new GUIStyle(EditorStyles.boldLabel) { fontSize = 14 };
            _rowLabelStyle = new GUIStyle(EditorStyles.label) { clipping = TextClipping.Clip };
            _rowSelectedLabelStyle = new GUIStyle(EditorStyles.boldLabel) { clipping = TextClipping.Clip };
            _rowSelectedLabelStyle.normal.textColor = Color.white;
            _rowActiveBadgeStyle = new GUIStyle(EditorStyles.miniBoldLabel)
            {
                alignment = TextAnchor.MiddleCenter,
                padding = new RectOffset(0, 0, 0, 0)
            };
            _rowActiveBadgeStyle.normal.textColor = Color.white;
        }

        // ============================================================
        //  GUI
        // ============================================================
        private void OnGUI()
        {
            InitStyles();

            // Decided before the header, so a click on the summary changes the layout from the next event on
            bool noAvatar = GetActivePlatformAvatars().Count == 0;
            bool showSetup = _setupOpen || noAvatar;

            EditorGUILayout.Space(6);
            DrawHeaderBar();

            if (showSetup)
            {
                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                    DrawSetupDrawer();
            }

            EditorGUILayout.Space(2);
            DrawPageTabs();
            EditorGUILayout.Space(4);

            if (_page == 1)
            {
                DrawNewOutfitSetupSection(true);
                return;
            }

            if (_page == 2)
            {
                if (_outfitsParent == null) DrawNoOutfitsMessage();
                else DrawHandoffPage();
                return;
            }

            if (noAvatar || _activeList == null)
            {
                DrawNoOutfitsMessage();
                return;
            }

            DrawOutfitsPage();
        }

        // ---- Header: title, setup summary, Restore Base, rescan ----
        private void DrawHeaderBar()
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Label("Batch Uploader", _headerStyle, GUILayout.ExpandWidth(false));
                GUILayout.Space(6);

                var summary = new GUIContent((_setupOpen ? "▾  " : "▸  ") + SetupSummary(),
                    "Avatar setup: mode, avatars and skin");
                if (GUILayout.Button(summary, _summaryButtonStyle, GUILayout.ExpandWidth(true), GUILayout.MinWidth(60)))
                {
                    _setupOpen = !_setupOpen;
                    EditorPrefs.SetBool(PREFS_SETUP_OPEN, _setupOpen);
                }

                if (GetActivePlatformAvatars().Count > 0)
                {
                    var restoreContent = new GUIContent("Restore Base",
                        "Restore the base materials and blendshapes that the active outfit's overrides replaced.");
                    if (GUILayout.Button(restoreContent, EditorStyles.miniButton, GUILayout.Width(90), GUILayout.Height(20)))
                    {
                        RevertActiveOverrides(true);
                        SetStatus("Restored base materials and blendshapes.", MessageType.Info);
                        Repaint();
                    }
                }

                if (GUILayout.Button(new GUIContent("↺", "Rescan the scene for avatars and outfits"),
                        EditorStyles.miniButton, GUILayout.Width(24), GUILayout.Height(20)))
                    ScanScene();
            }
        }

        private string SetupSummary()
        {
            string Name(GameObject go) => go != null ? go.name : "none";
            string text;
            if (_uploadMode == UploadMode.SingleAvatar)
            {
                text = "Single: " + Name(_avatarRoot);
                var skin = GetSkinRendererForAvatar(_avatarRoot);
                if (skin != null) text += "  ·  skin: " + skin.name;
            }
            else
            {
                text = "PC: " + Name(_pcAvatarRoot) + "  ·  " + (_linkAndroidAndIOS ? "Mobile: " : "Android: ") + Name(_androidAvatarRoot);
                if (!_linkAndroidAndIOS) text += "  ·  iOS: " + Name(_iosAvatarRoot);
            }
            return text;
        }

        private void DrawPageTabs()
        {
            int newCount = _outfits.Count(o => o != null && o.Go != null && string.IsNullOrWhiteSpace(o.BlueprintId));
            string outfitsLabel = newCount > 0 ? $"Outfits ({newCount} new)" : "Outfits";
            _page = GUILayout.Toolbar(
                Mathf.Clamp(_page, 0, 2),
                new[] { outfitsLabel, "New Avatar Defaults", "Commission" },
                GUILayout.Height(24));
        }

        // ============================================================
        //  Outfits page: list + detail
        // ============================================================
        private void DrawOutfitsPage()
        {
            var visible = GetVisibleOutfits();
            var selected = GetSelectedOutfit();
            bool wide = position.width >= NARROW_WIDTH;

            if (wide)
            {
                float maxList = Mathf.Max(MIN_LIST_WIDTH, position.width - MIN_DETAIL_WIDTH);
                _listPaneWidth = Mathf.Clamp(_listPaneWidth, MIN_LIST_WIDTH, maxList);
                _detailWidth = position.width - _listPaneWidth - 24f;

                using (new EditorGUILayout.HorizontalScope(GUILayout.ExpandHeight(true)))
                {
                    using (new EditorGUILayout.VerticalScope(GUILayout.Width(_listPaneWidth)))
                        DrawListPane(visible, selected);
                    DrawPaneSplitter();
                    using (new EditorGUILayout.VerticalScope())
                        DrawDetailPane(selected);
                }
            }
            else
            {
                _detailWidth = position.width - 20f;
                float listHeight = Mathf.Clamp(position.height * 0.38f, 160f, 320f);
                using (new EditorGUILayout.VerticalScope(GUILayout.Height(listHeight)))
                    DrawListPane(visible, selected);
                DrawSeparator();
                DrawDetailPane(selected);
            }

            DrawBatchFooter();
        }

        /// <summary>The draggable line between the list and the detail panel.</summary>
        private void DrawPaneSplitter()
        {
            Rect r = GUILayoutUtility.GetRect(6f, 6f, GUILayout.Width(6f), GUILayout.ExpandHeight(true));
            var e = Event.current;
            if (e.type == EventType.Repaint)
                EditorGUI.DrawRect(new Rect(r.x + 2f, r.y, 1f, r.height), new Color(0f, 0f, 0f, 0.35f));
            EditorGUIUtility.AddCursorRect(r, MouseCursor.ResizeHorizontal);

            int id = GUIUtility.GetControlID(FocusType.Passive);
            switch (e.GetTypeForControl(id))
            {
                case EventType.MouseDown:
                    if (e.button == 0 && r.Contains(e.mousePosition))
                    {
                        GUIUtility.hotControl = id;
                        e.Use();
                    }
                    break;
                case EventType.MouseDrag:
                    if (GUIUtility.hotControl == id)
                    {
                        float maxList = Mathf.Max(MIN_LIST_WIDTH, position.width - MIN_DETAIL_WIDTH);
                        _listPaneWidth = Mathf.Clamp(_listPaneWidth + e.delta.x, MIN_LIST_WIDTH, maxList);
                        e.Use();
                        Repaint();
                    }
                    break;
                case EventType.MouseUp:
                    if (GUIUtility.hotControl == id)
                    {
                        GUIUtility.hotControl = 0;
                        EditorPrefs.SetFloat(PREFS_LIST_PANE_WIDTH, _listPaneWidth);
                        e.Use();
                    }
                    break;
            }
        }

        // ---- Left: lists, filters, outfit rows ----
        private void DrawListPane(List<OutfitEntry> visible, OutfitEntry selected)
        {
            DrawListPaneHeader();
            EditorGUILayout.Space(2);

            if (_outfitsParent == null)
            {
                GUILayout.FlexibleSpace();
                return;
            }

            var all = _outfits.Where(o => o != null && o.Go != null).ToList();
            int filter = _listFilter; // the rows were picked with this, so keep the hint in step with them
            using (new EditorGUILayout.HorizontalScope())
            {
                _outfitSearch = EditorGUILayout.TextField(_outfitSearch ?? "", EditorStyles.toolbarSearchField);
                var filters = new[]
                {
                    $"All ({all.Count})",
                    $"Ready ({all.Count(IsReady)})",
                    $"New outfits ({all.Count(IsNew)})",
                    $"Not in batch ({all.Count(o => !o.IncludeInBatch)})"
                };
                _listFilter = EditorGUILayout.Popup(Mathf.Clamp(_listFilter, 0, 3), filters, GUILayout.Width(110));
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField("Include in batch:", EditorStyles.miniLabel, GUILayout.Width(90));
                using (new EditorGUI.DisabledScope(_isBatchUploading || _isExpressBusy))
                {
                    if (GUILayout.Button("All", EditorStyles.miniButtonLeft, GUILayout.Width(40)))
                        SetAllOutfitsIncluded(true);
                    if (GUILayout.Button("None", EditorStyles.miniButtonRight, GUILayout.Width(44)))
                        SetAllOutfitsIncluded(false);
                }
                GUILayout.FlexibleSpace();
                GUILayout.Label($"{all.Count} in \"{_outfitsParent.name}\"", EditorStyles.miniLabel);
            }

            if (filter == 2)
                EditorGUILayout.LabelField(
                    all.Any(IsNew)
                        ? "These outfits still need their first upload. Use Express setup for the saved defaults, or Advanced setup for a one-time change."
                        : "All outfits already have a Blueprint ID. New outfits show here until their first upload.",
                    EditorStyles.wordWrappedMiniLabel);

            DrawMultiSelectBar();
            EditorGUILayout.Space(2);
            _scroll = EditorGUILayout.BeginScrollView(_scroll, GUILayout.ExpandHeight(true));
            foreach (var o in visible)
                DrawListRow(o, o == selected || IsMultiSelected(o), visible);
            if (visible.Count == 0)
                EditorGUILayout.LabelField(all.Count == 0 ? "This folder has no outfits." : "No outfits match.",
                    EditorStyles.centeredGreyMiniLabel);
            EditorGUILayout.EndScrollView();
        }

        private static bool IsReady(OutfitEntry o) => o.IncludeInBatch && !string.IsNullOrWhiteSpace(o.BlueprintId);
        private static bool IsNew(OutfitEntry o) => string.IsNullOrWhiteSpace(o.BlueprintId);

        private List<OutfitEntry> GetVisibleOutfits()
        {
            string search = (_outfitSearch ?? "").Trim();
            return _outfits
                .Where(o => o != null && o.Go != null)
                .Where(o => _listFilter == 0 ||
                            (_listFilter == 1 && IsReady(o)) ||
                            (_listFilter == 2 && IsNew(o)) ||
                            (_listFilter == 3 && !o.IncludeInBatch))
                .Where(o => search.Length == 0 || o.Name.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0)
                .ToList();
        }

        /// <summary>One clickable row: batch checkbox, active dot, name, New badge, platforms.
        /// Shift+click picks a range and Ctrl+click adds one, for Batch Upload.</summary>
        private void DrawListRow(OutfitEntry entry, bool selected, List<OutfitEntry> visible)
        {
            Rect row = GUILayoutUtility.GetRect(10f, 22f, GUILayout.ExpandWidth(true));
            var e = Event.current;
            bool isActive = entry.Go.CompareTag("Untagged");

            if (e.type == EventType.Repaint)
            {
                if (selected)
                    EditorGUI.DrawRect(row, EditorGUIUtility.isProSkin
                        ? new Color(0.17f, 0.36f, 0.53f)
                        : new Color(0.24f, 0.48f, 0.90f, 0.55f));
                EditorGUI.DrawRect(new Rect(row.x, row.yMax - 1f, row.width, 1f), new Color(0f, 0f, 0f, 0.12f));
            }

            Rect tog = new Rect(row.x + 4f, row.y + 3f, 16f, 16f);
            EditorGUI.BeginChangeCheck();
            bool include = EditorGUI.Toggle(tog, entry.IncludeInBatch);
            if (EditorGUI.EndChangeCheck())
            {
                entry.IncludeInBatch = include;
                SaveOutfitSettings(entry);
            }
            GUI.Label(tog, new GUIContent("", "Include in batch upload"));

            var oldColor = GUI.contentColor;
            GUI.contentColor = isActive ? ActiveGreen : new Color(0.55f, 0.55f, 0.55f);
            GUI.Label(new Rect(row.x + 23f, row.y + 2f, 14f, 18f),
                new GUIContent(isActive ? "●" : "○", isActive ? "Active outfit in the scene (Untagged)" : "Not active (EditorOnly)"));
            GUI.contentColor = oldColor;

            // Platforms on the right, dimmed when off
            float x = row.xMax - 4f;
            DrawPlatformTag(ref x, row, "iOS", entry.BuildIOS);
            DrawPlatformTag(ref x, row, "And", entry.BuildAndroid);
            DrawPlatformTag(ref x, row, "Win", entry.BuildWindows);

            // Select straight from the list: makes it the active outfit in the scene
            x -= 50f;
            Rect selectRect = new Rect(x, row.y + 3f, 46f, 16f);
            if (isActive)
            {
                // Solid badge so it reads on both normal and selected (blue) rows
                if (e.type == EventType.Repaint)
                    EditorGUI.DrawRect(selectRect, new Color(0.20f, 0.62f, 0.30f));
                GUI.Label(selectRect, new GUIContent("Active", "This is the active outfit in the scene"), _rowActiveBadgeStyle);
            }
            else
            {
                using (new EditorGUI.DisabledScope(_isBatchUploading))
                {
                    if (GUI.Button(selectRect, new GUIContent("Select",
                            "Make this the active outfit in the scene (Untagged) and set the others to EditorOnly"), EditorStyles.miniButton))
                    {
                        SelectOutfitInList(entry);
                        ActivateOutfit(entry);
                        GUI.FocusControl(null);
                    }
                }
            }

            if (IsNew(entry))
            {
                x -= 34f;
                oldColor = GUI.contentColor;
                GUI.contentColor = new Color(1f, 0.75f, 0.35f);
                GUI.Label(new Rect(x, row.y + 3f, 32f, 16f), new GUIContent("New", "No Blueprint ID yet: needs its first upload"),
                    EditorStyles.miniBoldLabel);
                GUI.contentColor = oldColor;
            }

            Rect nameRect = new Rect(row.x + 38f, row.y + 2f, Mathf.Max(10f, x - row.x - 42f), 18f);
            GUI.Label(nameRect, new GUIContent(entry.Name, entry.Name), selected ? _rowSelectedLabelStyle : _rowLabelStyle);

            if (e.type == EventType.MouseDown && e.button == 0 && row.Contains(e.mousePosition) && !tog.Contains(e.mousePosition))
            {
                bool modifier = e.shift || e.control || e.command;
                HandleRowClick(entry, visible, e);
                // Double-click: also make it the active outfit in the scene
                if (!modifier && e.clickCount == 2 && !isActive && !_isBatchUploading) ActivateOutfit(entry);
                GUI.FocusControl(null);
                e.Use();
            }
            else if (e.type == EventType.ContextClick && row.Contains(e.mousePosition))
            {
                if (!IsMultiSelected(entry)) ClearMultiSelect();
                SelectOutfitInList(entry);
                ShowOutfitContextMenu(entry);
                e.Use();
            }
        }

        private void ShowOutfitContextMenu(OutfitEntry entry)
        {
            var menu = new GenericMenu();
            bool isActive = entry.Go.CompareTag("Untagged");
            if (_isBatchUploading || isActive) menu.AddDisabledItem(new GUIContent("Select"));
            else menu.AddItem(new GUIContent("Select"), false, () => ActivateOutfit(entry));
            menu.AddItem(new GUIContent("Ping in Hierarchy"), false, () =>
            {
                EditorGUIUtility.PingObject(entry.Go);
                Selection.activeGameObject = entry.Go;
            });
            menu.AddSeparator("");
            if (_isBatchUploading || _isExpressBusy) menu.AddDisabledItem(new GUIContent("Clone…"));
            else menu.AddItem(new GUIContent("Clone…"), false, () => CloneOutfitWindow.Open(this, entry));
            AddMoveToListItems(menu, entry, "Move to list/");
            menu.ShowAsContext();
        }

        private static void DrawPlatformTag(ref float x, Rect row, string label, bool on)
        {
            x -= 26f;
            var oldColor = GUI.contentColor;
            GUI.contentColor = on ? Color.white : new Color(1f, 1f, 1f, 0.28f);
            GUI.Label(new Rect(x, row.y + 4f, 26f, 16f), label, EditorStyles.miniLabel);
            GUI.contentColor = oldColor;
        }

        // ---- Selection, remembered per avatar and list ----
        private string SelectionPrefsKey() => PREFS_SELECTED_PREFIX + (_listsAvatarKey ?? "") + "_" + (_activeList?.Id ?? "");

        private OutfitEntry GetSelectedOutfit()
        {
            string key = SelectionPrefsKey();
            if (_selectionKey != key)
            {
                _selectionKey = key;
                _selectedOutfitName = EditorPrefs.GetString(key, "");
            }

            var live = _outfits.Where(o => o != null && o.Go != null).ToList();
            return live.FirstOrDefault(o => o.Name == _selectedOutfitName)
                   ?? live.FirstOrDefault(o => o.Go.CompareTag("Untagged"))
                   ?? live.FirstOrDefault();
        }

        private void SelectOutfitInList(OutfitEntry entry)
        {
            if (entry.Name == _selectedOutfitName) return;
            _selectedOutfitName = entry.Name;
            _selectionKey = SelectionPrefsKey();
            EditorPrefs.SetString(_selectionKey, entry.Name);
            _detailScroll = Vector2.zero;
        }

        // ---- Right: the selected outfit ----
        private void DrawDetailPane(OutfitEntry entry)
        {
            _detailScroll = EditorGUILayout.BeginScrollView(_detailScroll, GUILayout.ExpandHeight(true));
            if (_outfitsParent == null)
                DrawNoOutfitsMessage();
            else if (entry == null)
                EditorGUILayout.LabelField("No outfits in this folder yet.", EditorStyles.centeredGreyMiniLabel);
            else
                DrawOutfitDetail(entry);
            EditorGUILayout.EndScrollView();
        }

        private void DrawOutfitDetail(OutfitEntry entry)
        {
            bool isActive = entry.Go.CompareTag("Untagged");
            bool hasId = !IsNew(entry);
            bool buttonsOnOwnRow = _detailWidth < 600f;

            using (new EditorGUILayout.HorizontalScope())
            {
                var oldColor = GUI.contentColor;
                GUI.contentColor = isActive ? ActiveGreen : new Color(0.55f, 0.55f, 0.55f);
                GUILayout.Label(isActive ? "●" : "○", _detailTitleStyle, GUILayout.Width(16));
                GUI.contentColor = oldColor;

                GUILayout.Label(entry.Name, _detailTitleStyle, GUILayout.ExpandWidth(false));

                oldColor = GUI.color;
                GUI.color = isActive ? Color.green : Color.gray;
                GUILayout.Label(entry.Go.tag, GUILayout.ExpandWidth(false));
                GUI.color = oldColor;

                GUILayout.FlexibleSpace();
                if (!buttonsOnOwnRow) DrawDetailButtons(entry, hasId);
            }
            if (buttonsOnOwnRow)
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    GUILayout.FlexibleSpace();
                    DrawDetailButtons(entry, hasId);
                }
            }

            if (HasMultipleLists && _activeList != null)
                EditorGUILayout.LabelField($"{_activeList.Name}  ·  \"{_activeList.Folder}\"", EditorStyles.miniLabel);
            EditorGUILayout.Space(4);

            // ---- Upload card ----
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUILayout.LabelField("Upload", EditorStyles.boldLabel);

                using (new EditorGUILayout.HorizontalScope())
                {
                    EditorGUILayout.LabelField("Blueprint ID", GUILayout.Width(84));
                    EditorGUI.BeginChangeCheck();
                    entry.BlueprintId = EditorGUILayout.TextField(entry.BlueprintId ?? "", GUILayout.ExpandWidth(true));
                    if (EditorGUI.EndChangeCheck())
                        SaveOutfitSettings(entry);
                }
                if (!hasId)
                    EditorGUILayout.LabelField(
                        "No Blueprint ID yet: use Express setup above, or Advanced setup below, to create this avatar.",
                        EditorStyles.wordWrappedMiniLabel);

                using (new EditorGUILayout.HorizontalScope())
                {
                    EditorGUILayout.LabelField("Platforms", GUILayout.Width(84));
                    EditorGUI.BeginChangeCheck();
                    entry.BuildWindows = GUILayout.Toggle(entry.BuildWindows, "Win", EditorStyles.miniButtonLeft, GUILayout.Width(44));
                    entry.BuildAndroid = GUILayout.Toggle(entry.BuildAndroid, "And", EditorStyles.miniButtonMid, GUILayout.Width(44));
                    entry.BuildIOS     = GUILayout.Toggle(entry.BuildIOS, "iOS", EditorStyles.miniButtonRight, GUILayout.Width(44));
                    if (EditorGUI.EndChangeCheck())
                        SaveOutfitSettings(entry);

                    GUILayout.FlexibleSpace();

                    EditorGUI.BeginChangeCheck();
                    entry.IncludeInBatch = EditorGUILayout.ToggleLeft("Include in batch upload", entry.IncludeInBatch, GUILayout.Width(160));
                    if (EditorGUI.EndChangeCheck())
                        SaveOutfitSettings(entry);
                }
            }

            // ---- First upload (no Blueprint ID yet) ----
            if (!hasId)
            {
                EditorGUILayout.Space(2);
                DrawAdvancedSetupCard(entry);
            }

            // ---- Overrides ----
            EditorGUILayout.Space(2);
            float oldLabelWidth = EditorGUIUtility.labelWidth;
            if (_detailWidth >= SIDE_BY_SIDE_CARDS)
            {
                float half = (_detailWidth - 12f) / 2f;
                EditorGUIUtility.labelWidth = 120f;
                using (new EditorGUILayout.HorizontalScope())
                {
                    using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox, GUILayout.Width(half)))
                        DrawBlendShapeFoldout(entry);
                    using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox, GUILayout.Width(half)))
                        DrawMaterialFoldout(entry);
                }
            }
            else
            {
                EditorGUIUtility.labelWidth = Mathf.Min(150f, _detailWidth * 0.35f);
                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                    DrawBlendShapeFoldout(entry);
                EditorGUILayout.Space(2);
                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                    DrawMaterialFoldout(entry);
            }
            EditorGUIUtility.labelWidth = oldLabelWidth;
            EditorGUILayout.Space(4);
        }

        private void DrawDetailButtons(OutfitEntry entry, bool hasId)
        {
            using (new EditorGUI.DisabledScope(_isBatchUploading))
            {
                if (GUILayout.Button(new GUIContent("Select",
                        "Make this the active outfit in the scene (Untagged) and set the others to EditorOnly"), GUILayout.Width(60)))
                    ActivateOutfit(entry);

                if (GUILayout.Button(new GUIContent("Ping", "Show this outfit in the Hierarchy"), GUILayout.Width(44)))
                {
                    EditorGUIUtility.PingObject(entry.Go);
                    Selection.activeGameObject = entry.Go;
                }

                using (new EditorGUI.DisabledScope(_isExpressBusy))
                {
                    if (GUILayout.Button(new GUIContent("Clone…",
                            "Copy this outfit and its settings under a new name, on every platform avatar"), GUILayout.Width(58)))
                        CloneOutfitWindow.Open(this, entry);
                }

                if (GUILayout.Button(new GUIContent("Move ▾", "Move this outfit, with its Blueprint ID and settings, to another outfit list"),
                        GUILayout.Width(58)))
                {
                    var menu = new GenericMenu();
                    AddMoveToListItems(menu, entry, "");
                    menu.ShowAsContext();
                }

                if (hasId)
                {
                    if (GUILayout.Button(new GUIContent("Upload", "Build and upload only this outfit"), GUILayout.Width(64)))
                    {
                        ActivateOutfit(entry);
                        _ = StartBatchAsync(new List<OutfitEntry> { entry }, isDirectUpload: true);
                    }
                }
                else
                {
                    LoadNewSetupDefaults();
                    using (new EditorGUI.DisabledScope(_isExpressBusy))
                    {
                        var old = GUI.backgroundColor;
                        GUI.backgroundColor = new Color(0.4f, 0.75f, 1f);
                        if (GUILayout.Button(new GUIContent("Express setup",
                                "Create this outfit as a new avatar with the New Avatar Defaults and upload it"), GUILayout.Width(100)))
                            _ = ExpressSetupAsync(entry);
                        GUI.backgroundColor = old;
                    }
                }
            }
        }

        // ============================================================
        //  Batch footer (pinned to the bottom of the Outfits page)
        // ============================================================
        private void DrawBatchFooter()
        {
            var batchTargets = BatchTargets(out bool fromPicked);
            int ready = batchTargets.Count;

            DrawSeparator();

            if (!string.IsNullOrEmpty(_statusMessage))
                EditorGUILayout.HelpBox(_statusMessage, _statusType);

            if (_batchOptionsOpen && !_isBatchUploading)
            {
                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                    DrawBatchOptions();
            }

            DrawBaseVersionRow();

            if (!_isBatchUploading && DrawExpressQueueFooter()) { EditorGUILayout.Space(4); return; }

            using (new EditorGUILayout.HorizontalScope())
            {
                if (!_isBatchUploading)
                {
                    using (new EditorGUILayout.VerticalScope(GUILayout.ExpandWidth(true)))
                    {
                        string where = fromPicked ? " of the picked" : HasMultipleLists && _activeList != null ? $" in {_activeList.Name}" : "";
                        string side = BatchPlatformScope == BatchPlatforms.All ? "" : $" ({BatchPlatformsLabel(BatchPlatformScope)})";
                        GUILayout.Label(new GUIContent($"{ready} outfit(s) ready{where}{side}",
                            (fromPicked ? "Picked outfits with a Blueprint ID (Include in batch doesn't apply)"
                                        : "Outfits with a Blueprint ID and \"Include in batch\" checked") +
                            (side.Length > 0 ? ", that upload to this side" : "")), EditorStyles.boldLabel);
                        GUILayout.Label(BatchOptionsSummary(), EditorStyles.miniLabel);
                    }

                    if (GUILayout.Button(_batchOptionsOpen ? "Options ▴" : "Options ▾", GUILayout.Width(80), GUILayout.Height(28)))
                        _batchOptionsOpen = !_batchOptionsOpen;

                    DrawSetUpNewButton();

                    // Opt-in: every list in one batch (never the default button)
                    using (new EditorGUI.DisabledScope(_isExpressBusy || _isUpdatingDescriptions))
                        DrawUploadAllListsButton();

                    using (new EditorGUI.DisabledScope(ready == 0))
                    {
                        Color oldColor = GUI.backgroundColor;
                        bool isSuccess = (_statusMessage.StartsWith("Queue complete") || _statusMessage.StartsWith("Upload complete")) &&
                                         _statusType == MessageType.Info;
                        if (isSuccess) GUI.backgroundColor = new Color(0.2f, 0.8f, 0.2f);

                        string label = fromPicked
                            ? $"Batch Upload Picked{BatchPlatformsTag} ({ready})"
                            : HasMultipleLists && _activeList != null
                            ? $"Batch Upload {_activeList.Name}{BatchPlatformsTag} ({ready})"
                            : $"Batch Upload All{BatchPlatformsTag} ({ready})";
                        if (GUILayout.Button(label, GUILayout.MinWidth(150), GUILayout.Height(28)))
                        {
                            _ = StartBatchAsync(batchTargets, isDirectUpload: false);
                        }

                        GUI.backgroundColor = oldColor;
                    }

                    DrawBatchPlatformsButton();
                }
                else
                {
                    float progress = _batchTotal > 0 ? ((float)_batchIndex + _batchSubProgress) / _batchTotal : 0f;
                    Rect r = EditorGUILayout.GetControlRect(GUILayout.Height(28), GUILayout.ExpandWidth(true));

                    // Tint the bar by the platform being uploaded
                    VRCPlatform currentPlat = GetCurrentPlatform();
                    string queueStr = SessionState.GetString(SESSION_BATCH_QUEUE, "");
                    if (!string.IsNullOrEmpty(queueStr))
                    {
                        string[] parts = queueStr.Split('\n')[0].Split('|');
                        if (parts.Length >= 3 && Enum.TryParse(parts[2], out VRCPlatform parsedPlat))
                            currentPlat = parsedPlat;
                    }

                    Color oldColor = GUI.color;
                    if (currentPlat == VRCPlatform.Android) GUI.color = new Color(0.65f, 1.0f, 0.65f);
                    if (currentPlat == VRCPlatform.iOS)     GUI.color = new Color(0.8f, 0.85f, 0.9f);
                    if (currentPlat == VRCPlatform.Windows) GUI.color = new Color(0.65f, 0.85f, 1.0f);
                    EditorGUI.ProgressBar(r, progress, $"Uploading {_batchIndex + 1} / {_batchTotal} ({currentPlat})…");
                    GUI.color = oldColor;

                    if (GUILayout.Button("Cancel", GUILayout.Width(66), GUILayout.Height(28)))
                        RequestCancelBatch();
                }
                DrawBackgroundUploadStatus();
            }
            EditorGUILayout.Space(4);
        }

        private string BatchOptionsSummary()
        {
            var on = new List<string>();
            if (BatchPlatformScope != BatchPlatforms.All) on.Add(BatchPlatformsLabel(BatchPlatformScope));
            if (_resetToFirstOutfit) on.Add("Reset to 1st");
            if (_proceedOnError) on.Add("Proceed on error");
            if (BackgroundUploadEnabled) on.Add("Upload while building");
            if (_soundEnabled) on.Add("Sound on finish");
            if (_errorSoundEnabled) on.Add("Sound on error");
            if (SizeLearningAvailable && _sizeLearningPass) on.Add("Learning pass");
            return on.Count == 0 ? "No batch options on" : string.Join("  ·  ", on);
        }

        private void DrawBatchOptions()
        {
            EditorGUI.BeginChangeCheck();
            _resetToFirstOutfit = EditorGUILayout.ToggleLeft(new GUIContent("Reset to 1st outfit",
                "Resets avatar to the first outfit in the list when batch uploads complete."), _resetToFirstOutfit);
            if (EditorGUI.EndChangeCheck())
                EditorPrefs.SetBool(PREFS_RESET_TO_FIRST, _resetToFirstOutfit);

            EditorGUI.BeginChangeCheck();
            _proceedOnError = EditorGUILayout.ToggleLeft(new GUIContent("Proceed on error",
                "If an outfit fails, log a warning and continue uploading the rest of the queue instead of halting the batch."), _proceedOnError);
            if (EditorGUI.EndChangeCheck())
                EditorPrefs.SetBool(PREFS_PROCEED_ON_ERROR, _proceedOnError);

            DrawBackgroundUploadOption();
            DrawMinimalLayoutOption();

            EditorGUI.BeginChangeCheck();
            _soundEnabled = EditorGUILayout.ToggleLeft(new GUIContent("Play Sound on Finish",
                "Play completion chime when uploads finish."), _soundEnabled);
            if (EditorGUI.EndChangeCheck())
                EditorPrefs.SetBool(PREFS_SOUND_ENABLED, _soundEnabled);

            EditorGUI.BeginChangeCheck();
            _errorSoundEnabled = EditorGUILayout.ToggleLeft(new GUIContent("Play Sound on Error",
                "Play an audible alert tone immediately if an avatar encounters a build or upload error."), _errorSoundEnabled);
            if (EditorGUI.EndChangeCheck())
                EditorPrefs.SetBool(PREFS_ERROR_SOUND_ENABLED, _errorSoundEnabled);

            if (SizeLearningAvailable)
            {
                EditorGUI.BeginChangeCheck();
                var learningContent = new GUIContent(
                    "Learning pass for Avatar Compressor's size limit",
                    SizeLearningRetryAvailable
                        ? "Avatar Compressor's \"Keep under the mobile size limit\" learns how far its size prediction is off for each " +
                          "outfit. When an Android/iOS outfit is built without that (its first build, or it changed) and it would " +
                          "change what is made smaller, the compressor stops the build once it has learned, and the outfit is built " +
                          "again right away and uploaded with an exact plan. Outfits that fit easily aren't built twice."
                        : "Before uploading an Android/iOS outfit for the first time, build it once without uploading, so Avatar " +
                          "Compressor's \"Keep under the mobile size limit\" learns how far its size prediction is off for that " +
                          "outfit and the upload fits closer to the limit. Only outfits it hasn't learned yet get the extra build.");
                _sizeLearningPass = EditorGUILayout.ToggleLeft(learningContent, _sizeLearningPass);
                if (EditorGUI.EndChangeCheck())
                    EditorPrefs.SetBool(PREFS_SIZE_LEARNING, _sizeLearningPass);
            }
        }
    }
}
