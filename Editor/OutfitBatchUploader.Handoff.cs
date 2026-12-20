// ============================================================
//  Commission handoff (maker side)
//
//  Builds an outfit for an avatar ID on the client's account (from their .synrequest file)
//  through the normal SDK build, keeps the built files in Handoff/<avatar>/<date>, and locks
//  them into a .synavatar file only the client's password opens. The client uploads it with the
//  Synthos Avatar Receiver, so nobody shares a VRChat login.
// ============================================================

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Synthos.AvatarReceiver;
using UnityEditor;
using UnityEngine;
using VRC.Core;
using VRC.SDKBase;
using VRC.SDK3A.Editor;
using VRC.SDKBase.Editor;

namespace Synthos.BatchUploader
{
    public partial class OutfitBatchUploader
    {
        private const string HANDOFF_STEP = "handoff";
        private const string SESSION_HANDOFF_JOB = "Synthos_HandoffJob";
        private const string PREFS_LAST_HANDOFF = "Synthos_LastHandoffFolder";
        private const string HANDOFF_JOB_FILE = "handoff.json";

        [Serializable]
        private class HandoffJob
        {
            public string requestJson = "";
            public string outfitName = "";
            public string name = "";
            public string description = "";
            public string note = "";
            public string thumbnailPath = "";
            public string folder = "";
            public string lockedPath = "";
            public List<string> wanted = new List<string>();
            public List<string> built = new List<string>();

            public HandoffRequest Request => JsonUtility.FromJson<HandoffRequest>(requestJson);
        }

        // UI state
        private HandoffRequest _handoffRequest;
        private string _handoffRequestPath = "";
        private int _handoffOutfitIndex;
        private bool _handoffPC = true, _handoffAndroid = true, _handoffIOS = true;
        private string _handoffName = "";
        private string _handoffDescription = "";
        private string _handoffNote = "";
        private Texture2D _handoffThumbnail;
        private string _handoffMessage = "";
        private MessageType _handoffMessageType = MessageType.None;
        private Vector2 _handoffScroll;

        // ---------------------------------------------------------------- page

        private void DrawHandoffPage()
        {
            _handoffScroll = EditorGUILayout.BeginScrollView(_handoffScroll, GUILayout.ExpandHeight(true));

            EditorGUILayout.HelpBox(
                "Build an avatar for someone else without their login. They make a request file with the Synthos Avatar Receiver " +
                "(for an avatar on their account), you build an outfit for it here, and send back the locked .synavatar file. " +
                "Only their password opens it, and they upload it themselves.",
                MessageType.None);

            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField("New client? Send them the setup guide.", EditorStyles.wordWrappedMiniLabel);
                if (GUILayout.Button(new GUIContent("Copy guide link", ReceiverPaths.GuideUrl), GUILayout.Width(110)))
                {
                    EditorGUIUtility.systemCopyBuffer = ReceiverPaths.GuideUrl;
                    ShowNotification(new GUIContent("Guide link copied"));
                }
                if (GUILayout.Button("Open", GUILayout.Width(50)))
                    DeferHandoffAction(() => Application.OpenURL(ReceiverPaths.GuideUrl));
            }

            using (new EditorGUI.DisabledScope(_isBatchUploading))
            {
                // ---- Request ----
                EditorGUILayout.LabelField("Request", EditorStyles.boldLabel);
                using (new EditorGUILayout.HorizontalScope())
                {
                    EditorGUILayout.TextField(_handoffRequestPath);
                    if (GUILayout.Button("Load request...", GUILayout.Width(110)))
                        DeferHandoffAction(LoadHandoffRequest);
                }

                if (_handoffRequest != null)
                {
                    var r = _handoffRequest;
                    string who = string.IsNullOrEmpty(r.ownerDisplayName) ? "the client" : r.ownerDisplayName;
                    EditorGUILayout.HelpBox(
                        $"For {who}: their avatar \"{r.avatarName}\"\n{r.avatarId}\n" +
                        $"Platforms wanted: {string.Join(", ", r.platforms.Select(HandoffPlatforms.Label))}" +
                        (string.IsNullOrEmpty(r.unityVersion) ? "" : $"\nTheir Unity: {r.unityVersion}"),
                        MessageType.Info);

                    string mine = HandoffPackage.UnityMajorMinor(Application.unityVersion);
                    string theirs = HandoffPackage.UnityMajorMinor(r.unityVersion);
                    if (!string.IsNullOrEmpty(theirs) && mine != theirs)
                        EditorGUILayout.HelpBox(
                            $"They're on Unity {r.unityVersion} and you're on {Application.unityVersion}. They can only upload a file built " +
                            $"with the same Unity version ({theirs}), so build it in a Unity {theirs} project or ask them to switch.",
                            MessageType.Warning);
                }

                if (_handoffRequest != null)
                {
                    EditorGUILayout.Space(6);
                    EditorGUILayout.LabelField("What to build", EditorStyles.boldLabel);

                    var outfits = _outfits.Where(o => o != null && o.Go != null).ToList();
                    if (outfits.Count == 0)
                    {
                        EditorGUILayout.HelpBox("No outfits found under the outfits parent.", MessageType.Warning);
                    }
                    else
                    {
                        _handoffOutfitIndex = Mathf.Clamp(_handoffOutfitIndex, 0, outfits.Count - 1);
                        int picked = EditorGUILayout.Popup("Outfit", _handoffOutfitIndex, outfits.Select(o => o.Name).ToArray());
                        if (picked != _handoffOutfitIndex)
                        {
                            _handoffOutfitIndex = picked;
                            _handoffName = outfits[picked].Name;
                        }
                        if (string.IsNullOrEmpty(_handoffName)) _handoffName = outfits[_handoffOutfitIndex].Name;
                    }

                    using (new EditorGUILayout.HorizontalScope())
                    {
                        EditorGUILayout.PrefixLabel("Platforms");
                        _handoffPC = HandoffPlatformToggle("PC", HandoffPlatforms.Windows, _handoffPC);
                        _handoffAndroid = HandoffPlatformToggle("Android", HandoffPlatforms.Android, _handoffAndroid);
                        _handoffIOS = HandoffPlatformToggle("iOS", HandoffPlatforms.IOS, _handoffIOS);
                    }

                    _handoffName = EditorGUILayout.TextField(new GUIContent("Avatar name", "Set on their avatar when they upload. Leave empty to keep theirs."), _handoffName);
                    EditorGUILayout.LabelField("Description");
                    _handoffDescription = EditorGUILayout.TextArea(_handoffDescription, GUILayout.MinHeight(36));
                    _handoffThumbnail = (Texture2D)EditorGUILayout.ObjectField(
                        new GUIContent("Thumbnail", "Optional. Resized to 800x600 like the SDK does."), _handoffThumbnail, typeof(Texture2D), false);
                    _handoffNote = EditorGUILayout.TextField(new GUIContent("Note to them", "Shown in their Avatar Receiver when they open the file."), _handoffNote);

                    var plats = SelectedHandoffPlatforms();
                    string problem = outfits.Count == 0 ? "No outfit to build."
                        : plats.Count == 0 ? "Pick at least one platform they asked for."
                        : null;
                    if (problem != null) EditorGUILayout.HelpBox(problem, MessageType.None);

                    EditorGUILayout.Space(4);
                    using (new EditorGUI.DisabledScope(problem != null))
                    {
                        if (GUILayout.Button($"Build for handoff ({plats.Count} platform{(plats.Count == 1 ? "" : "s")})", GUILayout.Height(30)))
                        {
                            var outfit = outfits[_handoffOutfitIndex];
                            DeferHandoffAction(() => _ = StartHandoffAsync(outfit, plats));
                        }
                    }
                }

                // ---- Last result ----
                string last = EditorPrefs.GetString(PREFS_LAST_HANDOFF, "");
                if (!string.IsNullOrEmpty(last) && Directory.Exists(last))
                {
                    EditorGUILayout.Space(8);
                    EditorGUILayout.LabelField("Last handoff", EditorStyles.boldLabel);
                    EditorGUILayout.LabelField(last, EditorStyles.wordWrappedMiniLabel);
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        if (GUILayout.Button("Show in Explorer")) DeferHandoffAction(() => EditorUtility.RevealInFinder(last));
                        if (GUILayout.Button(new GUIContent("Lock again for a new request...",
                                "For a forgotten password: locks the same built files for their new request, no rebuild.")))
                            DeferHandoffAction(() => RelockHandoff(last));
                    }
                }
            }

            EditorGUILayout.EndScrollView();

            DrawSeparator();
            DrawHandoffProgress();
        }

        /// <summary>Runs a Commission tab action after this GUI pass: file pickers, dialogs and state changes
        /// in the middle of OnGUI break Unity's layout and stop the window drawing.</summary>
        private void DeferHandoffAction(Action action)
        {
            EditorApplication.delayCall += () =>
            {
                if (this == null) return;
                action();
                Repaint();
            };
        }

        private bool HandoffPlatformToggle(string label, string platform, bool value)
        {
            bool requested = _handoffRequest != null && _handoffRequest.platforms.Contains(platform);
            using (new EditorGUI.DisabledScope(!requested))
                return EditorGUILayout.ToggleLeft(label, requested && value, GUILayout.Width(80));
        }

        private List<string> SelectedHandoffPlatforms()
        {
            var list = new List<string>();
            if (_handoffRequest == null) return list;
            if (_handoffPC && _handoffRequest.platforms.Contains(HandoffPlatforms.Windows)) list.Add(HandoffPlatforms.Windows);
            if (_handoffAndroid && _handoffRequest.platforms.Contains(HandoffPlatforms.Android)) list.Add(HandoffPlatforms.Android);
            if (_handoffIOS && _handoffRequest.platforms.Contains(HandoffPlatforms.IOS)) list.Add(HandoffPlatforms.IOS);
            return list;
        }

        private void DrawHandoffProgress()
        {
            if (_isBatchUploading)
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    float progress = _batchTotal > 0 ? ((float)_batchIndex + _batchSubProgress) / _batchTotal : 0f;
                    Rect r = EditorGUILayout.GetControlRect(GUILayout.Height(26), GUILayout.ExpandWidth(true));
                    EditorGUI.ProgressBar(r, progress, $"Building {_batchIndex + 1} / {_batchTotal}…");
                    if (GUILayout.Button("Cancel", GUILayout.Width(66), GUILayout.Height(26)))
                        RequestCancelBatch();
                }
            }
            if (!string.IsNullOrEmpty(_statusMessage))
                EditorGUILayout.HelpBox(_statusMessage, _statusType);
            if (!string.IsNullOrEmpty(_handoffMessage))
                EditorGUILayout.HelpBox(_handoffMessage, _handoffMessageType);
        }

        private void LoadHandoffRequest()
        {
            string path = EditorUtility.OpenFilePanel("Load request file", "", HandoffRequest.Extension);
            if (string.IsNullOrEmpty(path)) return;
            try
            {
                _handoffRequest = HandoffRequest.Load(path);
                _handoffRequestPath = path;
                _handoffMessage = "";
            }
            catch (Exception ex)
            {
                _handoffRequest = null;
                _handoffMessage = $"Couldn't read the request: {ex.Message}";
                _handoffMessageType = MessageType.Error;
            }
        }

        // ---------------------------------------------------------------- run

        private async Task StartHandoffAsync(OutfitEntry outfit, List<string> platforms)
        {
            if (!VRCSdkControlPanel.TryGetBuilder<IVRCSdkAvatarBuilderApi>(out _))
            {
                PlayErrorSound();
                SetStatus("VRC SDK builder not available — open the VRChat SDK window first.", MessageType.Error);
                return;
            }

            var request = _handoffRequest;
            string root = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Handoff"));
            string safeName = string.Join("_", (string.IsNullOrWhiteSpace(_handoffName) ? outfit.Name : _handoffName).Split(Path.GetInvalidFileNameChars())).Trim();
            if (safeName.Length == 0) safeName = "Avatar";
            string folder = Path.Combine(root, safeName, DateTime.Now.ToString("yyyy-MM-dd_HHmmss"));
            Directory.CreateDirectory(folder);

            var job = new HandoffJob
            {
                requestJson = JsonUtility.ToJson(request),
                outfitName = outfit.Name,
                name = _handoffName ?? "",
                description = _handoffDescription ?? "",
                note = _handoffNote ?? "",
                folder = folder,
                lockedPath = Path.Combine(folder, $"{safeName}.{HandoffManifest.Extension}"),
                wanted = platforms.ToList(),
            };

            try
            {
                File.Copy(_handoffRequestPath, Path.Combine(folder, "request." + HandoffRequest.Extension), true);
                if (_handoffThumbnail != null)
                {
                    job.thumbnailPath = Path.Combine(folder, HandoffManifest.ThumbnailName);
                    WriteThumbnail(_handoffThumbnail, job.thumbnailPath);
                }
            }
            catch (Exception ex)
            {
                SetStatus($"Couldn't prepare the handoff folder: {ex.Message}", MessageType.Error);
                return;
            }
            SaveHandoffJob(job);
            _handoffMessage = "";

            var queue = new List<string>();
            // PC always first: VRCFury lines up the mobile parameters with the PC build's (see
            // SaveVrcFuryDesktopSync), so mobile has to come after it even if that costs a switch
            var order = new List<VRCPlatform> { VRCPlatform.Windows, VRCPlatform.Android, VRCPlatform.iOS };
            VRCPlatform current = GetCurrentPlatform();
            if (current != VRCPlatform.Windows && !platforms.Contains(HandoffPlatforms.Windows))
            {
                // No PC build at all: start on the current mobile platform to save a switch
                order.Remove(current);
                order.Insert(0, current);
            }
            foreach (var plat in order)
            {
                if (platforms.Contains(ToHandoffPlatform(plat)))
                    queue.Add($"{outfit.Name}|{request.avatarId}|{plat}|{HANDOFF_STEP}");
            }

            SessionState.SetString(SESSION_BATCH_QUEUE, string.Join("\n", queue));
            SessionState.SetInt(SESSION_BATCH_TOTAL, queue.Count);
            SessionState.SetInt(SESSION_BATCH_INDEX, 0);
            SessionState.SetBool(SESSION_BATCH_ACTIVE, true);
            SessionState.SetBool(SESSION_IS_DIRECT_UPLOAD, false);
            BeginBackgroundUploads(isDirectUpload: true);   // handoff builds never upload
            SessionState.SetBool(SESSION_PROCEED_ON_ERROR, _proceedOnError);
            SessionState.SetString(SESSION_SKIPPED, "");
            SessionState.SetString(SESSION_SIZE_ADJUSTED, "");
            SessionState.SetInt(SESSION_LEARNING_BUILDS, 0);
            SessionState.SetBool(COMPRESSOR_REPORT_READER, true);
            SessionState.SetBool(COMPRESSOR_RETRY_READER, false);
            SessionState.SetBool(COMPRESSOR_RETRY_REQUESTED, false);
            SessionState.SetInt(SESSION_RETRIED_INDEX, -1);
            SessionState.SetString(COMPRESSOR_REPORTS, "");
            SessionState.SetString(SESSION_INITIAL_PLATFORM, current.ToString());
            SessionState.SetString(SESSION_BATCH_VERSION, "");

            _isBatchUploading = true;
            _cts = new CancellationTokenSource();
            await Task.Yield();
            _ = ProcessBatchQueueAsync();
        }

        /// <summary>One queue step: build the active outfit with the client's avatar ID and add it to the handoff.</summary>
        private async Task RunHandoffBuildStep(OutfitEntry outfit, GameObject avatarRoot, string avatarId, VRCPlatform platform)
        {
            var job = LoadHandoffJob();
            if (job == null) throw new Exception("The handoff job was lost. Start it again from the Commission tab.");

            var pm = avatarRoot.GetComponentInChildren<PipelineManager>();
            if (pm == null) throw new Exception("The avatar has no Pipeline Manager.");

            // The client's ID goes into the build; the outfit keeps its own afterwards
            string previous = pm.blueprintId;
            pm.blueprintId = avatarId;
            EditorUtility.SetDirty(pm);
            SetActiveBuildType("Publish");
            try
            {
                if (!VRCSdkControlPanel.TryGetBuilder<IVRCSdkAvatarBuilderApi>(out var builder))
                    throw new Exception("SDK Builder not available.");
                string bundle = await builder.Build(avatarRoot);
                if (string.IsNullOrEmpty(bundle) || !File.Exists(bundle))
                    throw new Exception("The SDK build didn't produce a file.");

                // While the client's ID is still on the avatar, so it's saved under their ID
                if (platform == VRCPlatform.Windows)
                    SaveVrcFuryDesktopSync(avatarId);

                string plat = ToHandoffPlatform(platform);
                File.Copy(bundle, Path.Combine(job.folder, HandoffPlatforms.FileName(plat)), true);
                if (!job.built.Contains(plat)) job.built.Add(plat);
                SaveHandoffJob(job);
                PackHandoff(job);
                Debug.Log($"[OutfitBatchUploader] Handoff: built '{outfit.Name}' for {HandoffPlatforms.Label(plat)} with avatar ID {avatarId} " +
                          $"({new FileInfo(bundle).Length / (1024f * 1024f):0.00} MiB).");
            }
            finally
            {
                SetActiveBuildType("None");
                pm.blueprintId = previous;
                EditorUtility.SetDirty(pm);
                CollectSizeReports(outfit.Name, platform);
            }
        }

        private static void PackHandoff(HandoffJob job)
        {
            var files = job.built.ToDictionary(p => p, p => Path.Combine(job.folder, HandoffPlatforms.FileName(p)));
            string thumb = !string.IsNullOrEmpty(job.thumbnailPath) && File.Exists(job.thumbnailPath) ? job.thumbnailPath : null;
            HandoffPackage.Write(job.Request, files, thumb, job.name, job.description,
                APIUser.CurrentUser?.displayName ?? "", job.note, job.lockedPath);
        }

        /// <summary>Called by FinishBatch: the summary for a handoff run, or null when the run wasn't one.</summary>
        private string TakeHandoffSummary()
        {
            var job = LoadHandoffJob();
            if (job == null) return null;
            SessionState.EraseString(SESSION_HANDOFF_JOB);
            EditorPrefs.SetString(PREFS_LAST_HANDOFF, job.folder);

            var request = job.Request;
            string who = string.IsNullOrEmpty(request?.ownerDisplayName) ? "the client" : request.ownerDisplayName;
            if (job.built.Count == 0 || !File.Exists(job.lockedPath))
            {
                _handoffMessage = "Nothing was built, so there's no handoff file.";
                _handoffMessageType = MessageType.Error;
                return "Handoff failed — no platform was built.";
            }
            var missing = job.wanted.Except(job.built).Select(HandoffPlatforms.Label).ToList();
            _handoffMessage = $"Send this file to {who}:\n{job.lockedPath}\n\n" +
                              "The built files stay in that folder, so you can lock them again for a new request without rebuilding.";
            _handoffMessageType = missing.Count > 0 ? MessageType.Warning : MessageType.Info;
            EditorUtility.RevealInFinder(job.lockedPath);
            return $"Handoff ready — built {string.Join(", ", job.built.Select(HandoffPlatforms.Label))}" +
                   (missing.Count > 0 ? $" (not built: {string.Join(", ", missing)})." : ".") +
                   $"\n\nSend this file to {who}:\n{job.lockedPath}";
        }

        /// <summary>Called when a run is cancelled: keeps what was built, ends the job.</summary>
        private void EndHandoffJobOnCancel()
        {
            var job = LoadHandoffJob();
            if (job == null) return;
            SessionState.EraseString(SESSION_HANDOFF_JOB);
            if (job.built.Count > 0)
            {
                EditorPrefs.SetString(PREFS_LAST_HANDOFF, job.folder);
                _handoffMessage = $"Cancelled. The handoff file has what was built so far ({string.Join(", ", job.built.Select(HandoffPlatforms.Label))}):\n{job.lockedPath}";
                _handoffMessageType = MessageType.Warning;
            }
        }

        private void RelockHandoff(string folder)
        {
            try
            {
                string jobPath = Path.Combine(folder, HANDOFF_JOB_FILE);
                if (!File.Exists(jobPath)) throw new FileNotFoundException("That folder has no handoff info.");
                var job = JsonUtility.FromJson<HandoffJob>(File.ReadAllText(jobPath));

                string reqPath = EditorUtility.OpenFilePanel("Their new request file", "", HandoffRequest.Extension);
                if (string.IsNullOrEmpty(reqPath)) return;
                var request = HandoffRequest.Load(reqPath);
                var oldRequest = job.Request;
                if (oldRequest != null && request.avatarId != oldRequest.avatarId)
                    throw new InvalidOperationException(
                        $"The new request is for a different avatar ({request.avatarId}). The built files have {oldRequest.avatarId} inside, " +
                        "so build again for the new request instead.");

                job.requestJson = JsonUtility.ToJson(request);
                string stamp = DateTime.Now.ToString("yyyy-MM-dd_HHmmss");
                job.lockedPath = Path.Combine(folder, $"{Path.GetFileNameWithoutExtension(job.lockedPath)} {stamp}.{HandoffManifest.Extension}");
                job.folder = folder;
                File.Copy(reqPath, Path.Combine(folder, $"request {stamp}.{HandoffRequest.Extension}"), true);
                File.WriteAllText(jobPath, JsonUtility.ToJson(job, true));
                PackHandoff(job);

                _handoffMessage = $"Locked again for the new request. Send this file:\n{job.lockedPath}";
                _handoffMessageType = MessageType.Info;
                EditorUtility.RevealInFinder(job.lockedPath);
            }
            catch (Exception ex)
            {
                _handoffMessage = $"Couldn't lock it again: {ex.Message}";
                _handoffMessageType = MessageType.Error;
            }
        }

        // ---------------------------------------------------------------- helpers

        private static HandoffJob LoadHandoffJob()
        {
            string json = SessionState.GetString(SESSION_HANDOFF_JOB, "");
            return string.IsNullOrEmpty(json) ? null : JsonUtility.FromJson<HandoffJob>(json);
        }

        private static void SaveHandoffJob(HandoffJob job)
        {
            SessionState.SetString(SESSION_HANDOFF_JOB, JsonUtility.ToJson(job));
            try { File.WriteAllText(Path.Combine(job.folder, HANDOFF_JOB_FILE), JsonUtility.ToJson(job, true)); }
            catch (Exception ex) { Debug.LogWarning($"[OutfitBatchUploader] Couldn't save the handoff info: {ex.Message}"); }
        }

        private static string ToHandoffPlatform(VRCPlatform p)
        {
            switch (p)
            {
                case VRCPlatform.Android: return HandoffPlatforms.Android;
                case VRCPlatform.iOS: return HandoffPlatforms.IOS;
                default: return HandoffPlatforms.Windows;
            }
        }

        /// <summary>
        /// VRCFury's Mobile Sync: on a PC build it records the parameter layout and saves it under the
        /// avatar ID once the SDK reports an upload, and Android/iOS builds of that ID line their
        /// parameters up with it so PC and mobile viewers sync. A handoff build never uploads, so its
        /// save never runs: this runs VRCFury's pending save right after the PC build instead. Found by
        /// name, so without VRCFury (or if it changes) it only logs.
        /// </summary>
        private static void SaveVrcFuryDesktopSync(string avatarId, string context = "Handoff")
        {
            var hook = AppDomain.CurrentDomain.GetAssemblies()
                .Select(a => a.GetType("VF.Hooks.WhenBlueprintIdReadyHook", false))
                .FirstOrDefault(t => t != null);
            if (hook == null) return; // no VRCFury

            var field = hook.GetField("callbacks", BindingFlags.NonPublic | BindingFlags.Static);
            if (!(field?.GetValue(null) is List<Action> callbacks))
            {
                Debug.LogWarning($"[OutfitBatchUploader] {context}: couldn't save VRCFury's PC parameter layout (this VRCFury version " +
                                 "works differently). The Android/iOS builds may not sync their parameters with PC.");
                return;
            }

            var pending = callbacks.ToList();
            callbacks.Clear();
            int ran = 0;
            foreach (var c in pending)
            {
                try { c(); ran++; }
                catch (Exception ex) { Debug.LogWarning($"[OutfitBatchUploader] {context}: a VRCFury after-upload step failed: {ex.Message}"); }
            }

            string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string saved = Path.Combine(localAppData, "VRCFury", "DesktopSyncData", avatarId + ".json");
            if (File.Exists(saved))
                Debug.Log($"[OutfitBatchUploader] {context}: saved VRCFury's PC parameter layout for {avatarId}, so the mobile builds sync with PC.");
            else if (ran > 0)
                Debug.LogWarning($"[OutfitBatchUploader] {context}: ran VRCFury's after-upload steps but found no PC parameter layout for {avatarId}.");
        }

        /// <summary>The SDK's build type (Publish while building for handoff, like an upload). Found by
        /// name so an SDK that moves it only loses this, not the build.</summary>
        private static void SetActiveBuildType(string value)
        {
            try
            {
                var type = AppDomain.CurrentDomain.GetAssemblies()
                    .Select(a => a.GetType("VRC.SDKBase.Editor.VRC_SdkBuilder", false))
                    .FirstOrDefault(t => t != null);
                var prop = type?.GetProperty("ActiveBuildType", BindingFlags.Public | BindingFlags.Static);
                var field = prop == null ? type?.GetField("ActiveBuildType", BindingFlags.Public | BindingFlags.Static) : null;
                var enumType = prop?.PropertyType ?? field?.FieldType;
                if (enumType == null) return;
                var v = Enum.Parse(enumType, value);
                if (prop != null) prop.SetValue(null, v);
                else field.SetValue(null, v);
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[OutfitBatchUploader] Couldn't set the SDK build type: {ex.Message}");
            }
        }

        private static void WriteThumbnail(Texture2D source, string path)
        {
            const int w = 800, h = 600;
            var rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var prev = RenderTexture.active;
            try
            {
                // Cover-crop like the SDK: fill 800x600, centred
                float srcAspect = source.width / (float)source.height, dstAspect = w / (float)h;
                Vector2 scale = Vector2.one, offset = Vector2.zero;
                if (srcAspect > dstAspect) { scale.x = dstAspect / srcAspect; offset.x = (1f - scale.x) / 2f; }
                else { scale.y = srcAspect / dstAspect; offset.y = (1f - scale.y) / 2f; }
                Graphics.Blit(source, rt, scale, offset);
                RenderTexture.active = rt;
                var tex = new Texture2D(w, h, TextureFormat.RGB24, false);
                tex.ReadPixels(new Rect(0, 0, w, h), 0, 0);
                tex.Apply();
                File.WriteAllBytes(path, tex.EncodeToPNG());
                DestroyImmediate(tex);
            }
            finally
            {
                RenderTexture.active = prev;
                RenderTexture.ReleaseTemporary(rt);
            }
        }
    }
}
