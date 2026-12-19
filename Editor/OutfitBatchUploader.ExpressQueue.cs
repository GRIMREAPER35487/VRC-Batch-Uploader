// ============================================================
//  Synthos Batch Uploader - set up every new outfit in a list
//
//  Runs Express setup (the first upload, which creates the
//  avatar on VRChat and saves its Blueprint ID) for each outfit
//  of the active list that has no Blueprint ID yet, one after
//  another, after a single confirmation. The queue lives in
//  SessionState so it carries on after a domain reload.
// ============================================================

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using UnityEditor;
using UnityEngine;
using VRC.Core;
using VRC.SDK3A.Editor;
using VRC.SDKBase.Editor;

namespace Synthos.BatchUploader
{
    public partial class OutfitBatchUploader
    {
        private const string SESSION_XQ_ACTIVE  = "Synthos_ExpressQueue_Active";
        private const string SESSION_XQ_LEFT    = "Synthos_ExpressQueue_Left";      // outfit names still to do, \n separated
        private const string SESSION_XQ_CURRENT = "Synthos_ExpressQueue_Current";   // the one being set up
        private const string SESSION_XQ_LIST    = "Synthos_ExpressQueue_List";      // list id it was started on
        private const string SESSION_XQ_TOTAL   = "Synthos_ExpressQueue_Total";
        private const string SESSION_XQ_OK      = "Synthos_ExpressQueue_Ok";
        private const string SESSION_XQ_FAILED  = "Synthos_ExpressQueue_Failed";
        private const string SESSION_XQ_SKIPPED = "Synthos_ExpressQueue_Skipped";
        private const string SESSION_XQ_STOP    = "Synthos_ExpressQueue_Stop";

        // Test seams: let a rig run the queue without the SDK. Never set outside tests
        internal static Func<OutfitBatchUploader, OutfitEntry, Task> ExpressQueueStepOverride;
        internal static Func<OutfitBatchUploader, string> ExpressQueuePrecheckOverride;

        [NonSerialized] private bool _expressQueueRunning;

        internal bool IsExpressQueueActive => SessionState.GetBool(SESSION_XQ_ACTIVE, false);

        /// <summary>Outfits of the active list that still need their first upload and are in the batch.</summary>
        private List<OutfitEntry> NewOutfitsToSetUp() =>
            _outfits.Where(o => o != null && o.Go != null && IsNew(o) && o.IncludeInBatch).ToList();

        /// <summary>Why the queue can't run right now, or null when it can.</summary>
        private string ExpressQueuePrecheck()
        {
            if (ExpressQueuePrecheckOverride != null) return ExpressQueuePrecheckOverride(this);
            if (ExpressRoot == null) return "No PC avatar root selected.";
            if (_outfitsParent == null) return "No outfits folder found.";
            if (GetCurrentPlatform() != VRCPlatform.Windows) return EXPRESS_PC_ONLY_MSG;
            if (!VRCSdkControlPanel.TryGetBuilder<IVRCSdkAvatarBuilderApi>(out _))
                return "VRC SDK builder not available - open the VRChat SDK window first.";
            if (!APIUser.IsLoggedIn) return "Not logged in. Open the VRChat SDK Control Panel and log in first.";
            return null;
        }

        internal void StartExpressQueue(bool skipConfirm = false)
        {
            if (_isBatchUploading || _isExpressBusy || IsExpressQueueActive) return;

            var targets = NewOutfitsToSetUp();
            if (targets.Count == 0)
            {
                SetStatus("Every outfit in this list already has a Blueprint ID.", MessageType.Info);
                return;
            }
            string problem = ExpressQueuePrecheck();
            if (problem != null) { SetStatus(problem, MessageType.Warning); return; }

            LoadNewSetupDefaults();
            if (!skipConfirm)
            {
                const int shownMax = 12;
                string names = string.Join("\n", targets.Take(shownMax).Select(t => "  • " + t.Name));
                if (targets.Count > shownMax) names += $"\n  … and {targets.Count - shownMax} more";
                int skipped = _outfits.Count(o => o != null && o.Go != null && IsNew(o) && !o.IncludeInBatch);
                string listName = HasMultipleLists && _activeList != null ? $" in \"{_activeList.Name}\"" : "";

                bool ok = EditorUtility.DisplayDialog(
                    "Set up new outfits",
                    $"This creates {targets.Count} BRAND-NEW VRChat avatar(s){listName}, one after another, " +
                    "using Express setup and the New Avatar Defaults:\n\n" + names + "\n\n" +
                    $"Release: {DefaultRelease}. Content warnings and thumbnails are worked out per outfit.\n" +
                    (skipped > 0 ? $"{skipped} new outfit(s) with Include in batch unticked are skipped.\n" : "") +
                    "\nOnly the PC version is uploaded. Use Batch Upload afterwards for Android and iOS.\n\n" +
                    "Do you confirm that all of this content belongs to you and you have the rights to upload it?",
                    "Yes, create them", "Cancel");
                if (!ok) { SetStatus("Setting up new outfits was cancelled.", MessageType.Warning); return; }
            }

            SessionState.SetBool(SESSION_XQ_ACTIVE, true);
            SessionState.SetString(SESSION_XQ_LEFT, string.Join("\n", targets.Select(t => t.Name)));
            SessionState.SetString(SESSION_XQ_LIST, _activeList?.Id ?? "");
            SessionState.SetInt(SESSION_XQ_TOTAL, targets.Count);
            SessionState.EraseString(SESSION_XQ_CURRENT);
            SessionState.EraseString(SESSION_XQ_OK);
            SessionState.EraseString(SESSION_XQ_FAILED);
            SessionState.EraseString(SESSION_XQ_SKIPPED);
            SessionState.EraseBool(SESSION_XQ_STOP);

            _ = RunExpressQueueAsync();
        }

        internal void StopExpressQueue()
        {
            if (!IsExpressQueueActive) return;
            SessionState.SetBool(SESSION_XQ_STOP, true);
            SetStatus("Stopping after the current outfit…", MessageType.Info);
            Repaint();
        }

        /// <summary>Works through the queue until it's empty, stopped or blocked.</summary>
        internal async Task RunExpressQueueAsync()
        {
            if (_expressQueueRunning) return;
            _expressQueueRunning = true;
            try
            {
                EnsureListsLoaded();
                while (IsExpressQueueActive)
                {
                    // One that a domain reload interrupted: its result is in by now
                    string current = SessionState.GetString(SESSION_XQ_CURRENT, "");
                    if (current.Length > 0) RecordExpressQueueResult(current);

                    if (SessionState.GetBool(SESSION_XQ_STOP, false)) { FinishExpressQueue("Stopped."); return; }

                    var left = SplitNames(SessionState.GetString(SESSION_XQ_LEFT, ""));
                    if (left.Count == 0) { FinishExpressQueue(null); return; }

                    if ((_activeList?.Id ?? "") != SessionState.GetString(SESSION_XQ_LIST, ""))
                    {
                        FinishExpressQueue("The outfit list changed, so the rest were left.");
                        return;
                    }
                    string problem = ExpressQueuePrecheck();
                    if (problem != null) { FinishExpressQueue(problem); return; }

                    string name = left[0];
                    SessionState.SetString(SESSION_XQ_LEFT, string.Join("\n", left.Skip(1)));

                    var entry = _outfits.FirstOrDefault(o => o != null && o.Go != null && o.Name == name);
                    if (entry == null || !IsNew(entry))
                    {
                        AppendName(SESSION_XQ_SKIPPED, name);
                        continue;
                    }

                    int total = SessionState.GetInt(SESSION_XQ_TOTAL, left.Count);
                    int number = total - left.Count + 1;
                    SetStatus($"Setting up new outfits: {number} of {total} - '{name}'…", MessageType.Info);
                    Repaint();

                    SessionState.SetString(SESSION_XQ_CURRENT, name);
                    if (ExpressQueueStepOverride != null) await ExpressQueueStepOverride(this, entry);
                    else await ExpressSetupAsync(entry, null, skipConfirm: true);
                    RecordExpressQueueResult(name, entry);

                    _isExpressBusy = true;   // keep the window locked between outfits
                    await Task.Delay(ExpressQueueStepOverride != null ? 0 : 750);
                }
            }
            catch (Exception ex)
            {
                Debug.LogError("[OutfitBatchUploader] Setting up new outfits failed: " + ex);
                FinishExpressQueue("It stopped on an error: " + Truncate(ex.Message, 120));
            }
            finally
            {
                _expressQueueRunning = false;
            }
        }

        private void RecordExpressQueueResult(string name, OutfitEntry entry = null)
        {
            bool ok = (entry != null && !IsNew(entry)) ||
                      _outfits.Any(o => o != null && o.Name == name && !IsNew(o));
            AppendName(ok ? SESSION_XQ_OK : SESSION_XQ_FAILED, name);
            SessionState.EraseString(SESSION_XQ_CURRENT);
        }

        private void FinishExpressQueue(string reason)
        {
            var ok      = SplitNames(SessionState.GetString(SESSION_XQ_OK, ""));
            var failed  = SplitNames(SessionState.GetString(SESSION_XQ_FAILED, ""));
            var skipped = SplitNames(SessionState.GetString(SESSION_XQ_SKIPPED, ""));
            var left    = SplitNames(SessionState.GetString(SESSION_XQ_LEFT, ""));
            int total   = SessionState.GetInt(SESSION_XQ_TOTAL, ok.Count + failed.Count + skipped.Count + left.Count);

            foreach (var k in new[] { SESSION_XQ_LEFT, SESSION_XQ_CURRENT, SESSION_XQ_LIST, SESSION_XQ_OK, SESSION_XQ_FAILED, SESSION_XQ_SKIPPED })
                SessionState.EraseString(k);
            SessionState.EraseInt(SESSION_XQ_TOTAL);
            SessionState.EraseBool(SESSION_XQ_STOP);
            SessionState.EraseBool(SESSION_XQ_ACTIVE);
            _isExpressBusy = false;

            var parts = new List<string> { $"Set up {ok.Count} of {total} new outfit(s)." };
            if (failed.Count > 0)  parts.Add($"Failed: {string.Join(", ", failed)} (see the Console).");
            if (skipped.Count > 0) parts.Add($"Skipped (gone or already set up): {string.Join(", ", skipped)}.");
            if (left.Count > 0)    parts.Add($"Not started: {string.Join(", ", left)}.");
            if (!string.IsNullOrEmpty(reason)) parts.Add(reason);
            if (ok.Count > 0 && failed.Count == 0 && left.Count == 0)
                parts.Add("Use Batch Upload to add the Android and iOS versions.");

            bool clean = failed.Count == 0 && left.Count == 0 && string.IsNullOrEmpty(reason);
            SetStatus(string.Join(" ", parts), clean ? MessageType.Info : (ok.Count > 0 ? MessageType.Warning : MessageType.Error));
            LogUpload($"Set up new outfits: {ok.Count} ok, {failed.Count} failed, {skipped.Count} skipped, {left.Count} not started");
            if (ExpressQueueStepOverride == null)
            {
                if (clean && _soundEnabled) PlayConfirmSound();
                else if (!clean && _errorSoundEnabled) PlayErrorSound();
            }
            Repaint();
        }

        /// <summary>Called from OnEnable: picks the queue up again after a domain reload.</summary>
        private void TryResumeExpressQueue()
        {
            if (!IsExpressQueueActive) return;
            _isExpressBusy = true;
            EditorApplication.update += HandleResumeExpressQueue;
        }

        private void HandleResumeExpressQueue()
        {
            if (EditorApplication.isCompiling || EditorApplication.isUpdating) return;
            // A single Express upload that was interrupted finishes first, then hands back to the queue
            if (SessionState.GetBool(SESSION_EXPRESS_PENDING, false)) return;
            if (!VRCSdkControlPanel.TryGetBuilder<IVRCSdkAvatarBuilderApi>(out _)) return;
            if (!APIUser.IsLoggedIn) { SetStatus("Waiting for VRChat SDK login...", MessageType.Info); Repaint(); return; }

            EditorApplication.update -= HandleResumeExpressQueue;
            _ = RunExpressQueueAsync();
        }

        private static List<string> SplitNames(string s) =>
            (s ?? "").Split('\n').Where(n => n.Length > 0).ToList();

        private static void AppendName(string key, string name)
        {
            var names = SplitNames(SessionState.GetString(key, ""));
            names.Add(name);
            SessionState.SetString(key, string.Join("\n", names));
        }

        // ---- Footer ----

        /// <summary>"Set up new (n)" next to the batch buttons, or the queue's progress while it runs.</summary>
        private bool DrawExpressQueueFooter()
        {
            if (IsExpressQueueActive)
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    int total = SessionState.GetInt(SESSION_XQ_TOTAL, 0);
                    int done = SplitNames(SessionState.GetString(SESSION_XQ_OK, "")).Count +
                               SplitNames(SessionState.GetString(SESSION_XQ_FAILED, "")).Count +
                               SplitNames(SessionState.GetString(SESSION_XQ_SKIPPED, "")).Count;
                    string current = SessionState.GetString(SESSION_XQ_CURRENT, "");
                    Rect r = EditorGUILayout.GetControlRect(GUILayout.Height(28), GUILayout.ExpandWidth(true));
                    EditorGUI.ProgressBar(r, total > 0 ? (float)done / total : 0f,
                        $"Setting up new outfits: {Mathf.Min(done + 1, total)} of {total}" + (current.Length > 0 ? $" - {current}" : ""));
                    bool stopping = SessionState.GetBool(SESSION_XQ_STOP, false);
                    using (new EditorGUI.DisabledScope(stopping))
                    {
                        if (GUILayout.Button(new GUIContent(stopping ? "Stopping…" : "Stop",
                                "Stop after the outfit that's uploading now"), GUILayout.Width(80), GUILayout.Height(28)))
                            StopExpressQueue();
                    }
                }
                return true;
            }
            return false;
        }

        private void DrawSetUpNewButton()
        {
            int n = NewOutfitsToSetUp().Count;
            if (n == 0) return;
            using (new EditorGUI.DisabledScope(_isExpressBusy || _isUpdatingDescriptions))
            {
                var old = GUI.backgroundColor;
                GUI.backgroundColor = new Color(0.4f, 0.75f, 1f);
                if (GUILayout.Button(new GUIContent($"Set up new ({n})",
                        "First upload for every outfit in this list that has no Blueprint ID yet: runs Express setup on each, " +
                        "one after another, with the New Avatar Defaults. Asks once before starting. " +
                        "Outfits with Include in batch unticked are skipped."),
                        GUILayout.Width(110), GUILayout.Height(28)))
                    StartExpressQueue();
                GUI.backgroundColor = old;
            }
        }
    }
}
