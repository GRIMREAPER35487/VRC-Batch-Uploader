// Uploads an unlocked handoff to the client's avatar, one platform at a time, through the SDK's own
// public upload calls (the same ones the SDK panel uses to re-upload an existing avatar).
//
// The SDK uploads for the active build target, so each platform needs a build target switch, and a
// switch reloads every script. The job is kept in SessionState and picks up again after the reload.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using UnityEditor;
using UnityEngine;
using VRC.Core;
using VRC.SDKBase;
using VRC.SDKBase.Editor.Api;

namespace Synthos.AvatarReceiver
{
    [InitializeOnLoad]
    public static class HandoffUploader
    {
        [Serializable]
        private class Job
        {
            public string avatarId = "";
            public string folder = "";
            public string name = "";
            public string description = "";
            public bool hasThumbnail;
            public bool infoDone;
            public List<string> remaining = new List<string>();
            public List<string> done = new List<string>();
            public string initialPlatform = "";
        }

        private const string JobKey = "SynthosAvatarReceiver.Job";
        private const string LastStatusKey = "SynthosAvatarReceiver.LastStatus";

        public static string Status { get; private set; } = "";
        public static MessageType StatusType { get; private set; } = MessageType.None;
        public static float Progress { get; private set; }
        public static bool IsRunning => !string.IsNullOrEmpty(SessionState.GetString(JobKey, ""));
        public static event Action Changed;

        private static double _resumeNotBefore;
        private static bool _stepRunning;
        private static double _loginWaitStart = -1;

        private static readonly int MainThreadId = System.Threading.Thread.CurrentThread.ManagedThreadId;
        private static volatile bool _changedPending;

        static HandoffUploader()
        {
            // Switching back to the starting platform reloads scripts: keep the last result showing
            string last = SessionState.GetString(LastStatusKey, "");
            int sep = last.IndexOf('|');
            if (sep > 0 && int.TryParse(last.Substring(0, sep), out int lastType))
            {
                Status = last.Substring(sep + 1);
                StatusType = (MessageType)lastType;
                Progress = StatusType == MessageType.Info ? 1f : 0f;
            }
            // The SDK reports progress of large (multipart) uploads from a background thread. Anything
            // touching Unity there (a window Repaint) throws inside the SDK's send and fails the upload,
            // so those updates are only stored and announced from the main thread here
            EditorApplication.update += () =>
            {
                if (!_changedPending) return;
                _changedPending = false;
                Changed?.Invoke();
            };
            if (IsRunning)
            {
                _resumeNotBefore = EditorApplication.timeSinceStartup + 2.0;
                EditorApplication.update += Resume;
            }
        }

        public static void Start(HandoffManifest manifest, string folder)
        {
            if (IsRunning) throw new InvalidOperationException("An upload is already running.");
            var job = new Job
            {
                avatarId = manifest.avatarId,
                folder = folder,
                name = manifest.name,
                description = manifest.description,
                hasThumbnail = manifest.hasThumbnail,
                initialPlatform = CurrentPlatform(),
            };

            // Current platform first, so a single-platform handoff never switches
            var order = manifest.files.Select(f => f.platform).ToList();
            string current = CurrentPlatform();
            if (order.Remove(current)) order.Insert(0, current);
            job.remaining = order;

            Save(job);
            SessionState.EraseString(LastStatusKey);
            SetStatus("Starting upload...", MessageType.Info, 0f);
            _resumeNotBefore = 0;
            EditorApplication.update -= Resume;
            EditorApplication.update += Resume;
        }

        public static void Cancel()
        {
            var job = Load();
            SessionState.EraseString(JobKey);
            EditorApplication.update -= Resume;
            EndWith("Upload cancelled. Any platforms that already finished are still uploaded.", MessageType.Warning, 0f, job);
        }

        private static void Resume()
        {
            if (_stepRunning) return;
            if (EditorApplication.isCompiling || EditorApplication.isUpdating) return;
            if (EditorApplication.timeSinceStartup < _resumeNotBefore) return;

            var job = Load();
            if (job == null)
            {
                EditorApplication.update -= Resume;
                return;
            }

            if (!APIUser.IsLoggedIn)
            {
                if (_loginWaitStart < 0)
                {
                    _loginWaitStart = EditorApplication.timeSinceStartup;
                    // The SDK restores its login when its panel is open
                    EditorApplication.ExecuteMenuItem("VRChat SDK/Show Control Panel");
                }
                SetStatus("Waiting for the SDK to log in. Keep the SDK panel open...", MessageType.Info, Progress);
                return;
            }
            _loginWaitStart = -1;

            if (job.remaining.Count == 0)
            {
                Finish(job);
                return;
            }

            string platform = job.remaining[0];
            if (platform != CurrentPlatform())
            {
                SetStatus($"Switching to {HandoffPlatforms.Label(platform)}...", MessageType.Info, Progress);
                if (!SwitchTo(platform, out string error))
                {
                    Fail(job, error);
                    return;
                }
                // The switch reloads scripts; this domain may keep going if it doesn't
                _resumeNotBefore = EditorApplication.timeSinceStartup + 3.0;
                return;
            }

            _stepRunning = true;
            _ = RunStep(job, platform);
        }

        private static async Task RunStep(Job job, string platform)
        {
            try
            {
                int total = job.done.Count + job.remaining.Count;
                float baseProgress = total > 0 ? job.done.Count / (float)total : 0f;
                string label = HandoffPlatforms.Label(platform);
                string bundle = Path.Combine(job.folder, HandoffPlatforms.FileName(platform));
                if (!File.Exists(bundle)) throw new FileNotFoundException($"The unlocked {label} file is missing. Unlock the handoff file again.");

                SetStatus($"Checking your avatar ({label})...", MessageType.Info, baseProgress);
                var avatar = await VRCApi.GetAvatar(job.avatarId, true);
                if (avatar.AuthorId != APIUser.CurrentUser?.id)
                    throw new InvalidOperationException("This avatar isn't on the account you're logged in with.");

                await CheckCopyrightAgreement(job.avatarId, avatar);

                if (!job.infoDone)
                {
                    bool changed = false;
                    if (!string.IsNullOrWhiteSpace(job.name) && job.name != avatar.Name) { avatar.Name = job.name; changed = true; }
                    if (!string.IsNullOrWhiteSpace(job.description) && job.description != avatar.Description) { avatar.Description = job.description; changed = true; }
                    // Name, description and thumbnail never stop the avatar itself from uploading
                    if (changed)
                    {
                        SetStatus("Updating the name and description...", MessageType.Info, baseProgress);
                        try { avatar = await VRCApi.UpdateAvatarInfo(job.avatarId, avatar); }
                        catch (Exception ex)
                        {
                            Debug.LogWarning($"[Synthos Avatar Receiver] Couldn't update the name and description ({ex.Message}); uploading the avatar anyway.");
                        }
                    }
                    string thumb = Path.Combine(job.folder, HandoffManifest.ThumbnailName);
                    if (job.hasThumbnail && File.Exists(thumb))
                    {
                        SetStatus("Uploading the thumbnail...", MessageType.Info, baseProgress);
                        try { avatar = await VRCApi.UpdateAvatarImage(job.avatarId, avatar, thumb); }
                        catch (Exception ex) when (ex.Message.Contains("already uploaded"))
                        {
                            // A retry after an earlier try that got this far: the same image is already set
                            Debug.Log("[Synthos Avatar Receiver] The thumbnail is already on the avatar.");
                        }
                        catch (Exception ex)
                        {
                            Debug.LogWarning($"[Synthos Avatar Receiver] Couldn't upload the thumbnail ({ex.Message}); uploading the avatar anyway.");
                        }
                        // The failed call may have changed nothing or something: read the avatar again
                        avatar = await VRCApi.GetAvatar(job.avatarId, true);
                    }
                    job.infoDone = true;
                    Save(job);
                }

                string md5 = Md5Base64(bundle);
                if (await IsAttached(job.avatarId, platform, md5))
                {
                    Debug.Log($"[Synthos Avatar Receiver] The {label} avatar is already on {job.avatarId}.");
                }
                else
                {
                    SetStatus($"Uploading the {label} avatar...", MessageType.Info, baseProgress);
                    Exception uploadError = null;
                    try
                    {
                        float share = total > 0 ? 1f / total : 1f;
                        await VRCApi.UpdateAvatarBundle(job.avatarId, avatar, bundle, (s, p) =>
                        {
                            // Never let a progress report break the upload itself
                            try { SetStatus($"Uploading the {label} avatar: {s}", MessageType.Info, baseProgress + p * share); }
                            catch (Exception) { }
                        });
                    }
                    catch (Exception ex)
                    {
                        // The file can reach VRChat even when the SDK reports a failure, and a retry then
                        // stops at "already uploaded" before attaching it: checked below either way
                        uploadError = ex;
                        Debug.LogWarning($"[Synthos Avatar Receiver] The SDK reported a problem uploading the {label} avatar ({ex.Message}). Checking what reached VRChat...");
                    }

                    // The SDK can also give up without an error, so never take the upload's word for it
                    if (!await IsAttached(job.avatarId, platform, md5))
                    {
                        SetStatus($"Finishing the {label} upload...", MessageType.Info, baseProgress);
                        if (!await AttachUploadedFile(job.avatarId, platform, md5))
                            throw new InvalidOperationException(
                                $"The {label} version didn't make it onto your avatar" +
                                (uploadError != null ? $" ({uploadError.Message})" : "") +
                                ". Click Upload to my avatar to try again.");
                    }
                }

                Debug.Log($"[Synthos Avatar Receiver] Uploaded the {label} avatar to {job.avatarId}.");
                job.remaining.RemoveAt(0);
                job.done.Add(platform);
                Save(job);
            }
            catch (Exception ex)
            {
                Fail(job, ex.Message);
            }
            finally
            {
                _stepRunning = false;
            }
        }

        private static readonly System.Text.RegularExpressions.Regex FileUrl =
            new System.Text.RegularExpressions.Regex(@"file/(file_[^/]+)/(\d+)");

        /// <summary>
        /// True when the avatar's current file for <paramref name="platform"/> is this exact file
        /// (same MD5) and VRChat has finished storing it.
        /// </summary>
        private static async Task<bool> IsAttached(string avatarId, string platform, string md5)
        {
            var avatar = await VRCApi.GetAvatar(avatarId, true);
            var m = FileUrl.Match(avatar.GetLatestAssetUrlForPlatform(platform) ?? "");
            if (!m.Success) return false;
            var file = await VRCApi.Get<VRCFile>("file/" + m.Groups[1].Value, forceRefresh: true);
            int version = int.Parse(m.Groups[2].Value);
            if (file.Versions == null || version <= 0 || version >= file.Versions.Count) return false;
            var v = file.Versions[version];
            return v != null && !v.Deleted && v.File?.MD5 == md5 && v.File?.Status == "complete";
        }

        /// <summary>
        /// When VRChat has stored this file (same MD5, file and signature complete) but the avatar
        /// doesn't point to it yet, points the avatar at it with the same request the SDK's
        /// UpdateAvatarBundle ends with. A stored copy that never finished is removed, so the next
        /// try uploads it fresh.
        /// </summary>
        private static async Task<bool> AttachUploadedFile(string avatarId, string platform, string md5)
        {
            var avatar = await VRCApi.GetAvatar(avatarId, true);
            var m = FileUrl.Match(avatar.GetLatestAssetUrlForPlatform(platform) ?? "");
            if (!m.Success) return false; // a new platform makes a new file each time: nothing to reuse
            string fileId = m.Groups[1].Value;
            var file = await VRCApi.Get<VRCFile>("file/" + fileId, forceRefresh: true);
            int latest = file.GetLatestVersion();
            if (latest <= 0) return false;
            var v = file.Versions[latest];
            if (v == null || v.Deleted || v.File?.MD5 != md5) return false;

            if (v.File?.Status != "complete" || v.Signature?.Status != "complete")
            {
                Debug.LogWarning($"[Synthos Avatar Receiver] VRChat has an unfinished copy of this file (version {latest}); removing it so the next try uploads it again.");
                await VRCApi.Delete($"file/{fileId}/{latest}");
                return false;
            }

            var request = new Dictionary<string, object>
            {
                { "assetUrl", v.File.URL },
                { "platform", platform },
                { "unityVersion", VRC.Tools.UnityVersion.ToString() },
                { "assetVersion", 1 },
            };
            await VRCApi.Put<Dictionary<string, object>, VRCAvatar>($"avatars/{avatarId}", request);
            Debug.Log($"[Synthos Avatar Receiver] Attached the uploaded {HandoffPlatforms.Label(platform)} file (version {latest}) to {avatarId}.");
            return await IsAttached(avatarId, platform, md5);
        }

        private static string Md5Base64(string path)
        {
            using (var md5 = System.Security.Cryptography.MD5.Create())
            using (var s = File.OpenRead(path))
                return Convert.ToBase64String(md5.ComputeHash(s));
        }

        private static async Task CheckCopyrightAgreement(string avatarId, VRCAvatar avatar)
        {
            var temp = new GameObject("Synthos Avatar Receiver") { hideFlags = HideFlags.HideAndDontSave };
            try
            {
                var pm = temp.AddComponent<PipelineManager>();
                pm.blueprintId = avatarId;
                await VRCCopyrightAgreement.CheckCopyrightAgreement(pm, avatar);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(temp);
            }
        }

        private static void Finish(Job job)
        {
            SessionState.EraseString(JobKey);
            EditorApplication.update -= Resume;
            string platforms = string.Join(", ", job.done.Select(HandoffPlatforms.Label));
            Debug.Log($"[Synthos Avatar Receiver] Handoff upload finished ({platforms}).");
            EndWith($"Done! Uploaded {platforms} to your avatar ({job.avatarId}). It can take a few minutes to show up in-game.",
                MessageType.Info, 1f, job);
        }

        private static void Fail(Job job, string error)
        {
            SessionState.EraseString(JobKey);
            EditorApplication.update -= Resume;
            string done = job.done.Count > 0 ? $" Already uploaded: {string.Join(", ", job.done.Select(HandoffPlatforms.Label))}." : "";
            Debug.LogError($"[Synthos Avatar Receiver] Upload stopped: {error}");
            EndWith($"Upload stopped: {error}{done}", MessageType.Error, Progress, job);
        }

        /// <summary>
        /// Shows the final result and switches back to the platform the upload started on. The result
        /// is kept in SessionState because the switch reloads scripts.
        /// </summary>
        private static void EndWith(string status, MessageType type, float progress, Job job)
        {
            SessionState.SetString(LastStatusKey, (int)type + "|" + status);
            SetStatus(status, type, progress);
            string back = job?.initialPlatform;
            if (string.IsNullOrEmpty(back) || back == CurrentPlatform()) return;
            // Waits for a step still in flight (a cancel during an upload) so the switch can't cut it off
            EditorApplication.CallbackFunction switchBack = null;
            switchBack = () =>
            {
                if (_stepRunning || EditorApplication.isCompiling || EditorApplication.isUpdating) return;
                EditorApplication.update -= switchBack;
                if (IsRunning || back == CurrentPlatform()) return;
                Debug.Log($"[Synthos Avatar Receiver] Switching back to {HandoffPlatforms.Label(back)}.");
                if (!SwitchTo(back, out string error))
                    Debug.LogWarning($"[Synthos Avatar Receiver] {error} Switch back in Build Settings.");
            };
            EditorApplication.update += switchBack;
        }

        public static string CurrentPlatform()
        {
            switch (EditorUserBuildSettings.activeBuildTarget)
            {
                case BuildTarget.Android: return HandoffPlatforms.Android;
                case BuildTarget.iOS: return HandoffPlatforms.IOS;
                default: return HandoffPlatforms.Windows;
            }
        }

        public static bool CanBuildFor(string platform)
        {
            Targets(platform, out var group, out var target);
            return BuildPipeline.IsBuildTargetSupported(group, target);
        }

        private static void Targets(string platform, out BuildTargetGroup group, out BuildTarget target)
        {
            switch (platform)
            {
                case HandoffPlatforms.Android: group = BuildTargetGroup.Android; target = BuildTarget.Android; break;
                case HandoffPlatforms.IOS: group = BuildTargetGroup.iOS; target = BuildTarget.iOS; break;
                default: group = BuildTargetGroup.Standalone; target = BuildTarget.StandaloneWindows64; break;
            }
        }

        private static bool SwitchTo(string platform, out string error)
        {
            Targets(platform, out var group, out var target);
            if (!BuildPipeline.IsBuildTargetSupported(group, target))
            {
                error = $"{HandoffPlatforms.Label(platform)} build support isn't installed. Add it to this Unity version in Unity Hub (Installs > Add modules).";
                return false;
            }
            if (!EditorUserBuildSettings.SwitchActiveBuildTarget(group, target) || EditorUserBuildSettings.activeBuildTarget != target)
            {
                error = $"Switching the build target to {HandoffPlatforms.Label(platform)} failed.";
                return false;
            }
            error = null;
            return true;
        }

        private static Job Load()
        {
            string json = SessionState.GetString(JobKey, "");
            return string.IsNullOrEmpty(json) ? null : JsonUtility.FromJson<Job>(json);
        }

        private static void Save(Job job) => SessionState.SetString(JobKey, JsonUtility.ToJson(job));

        private static void SetStatus(string status, MessageType type, float progress)
        {
            Status = status;
            StatusType = type;
            Progress = progress < 0f ? 0f : progress > 1f ? 1f : progress;
            if (System.Threading.Thread.CurrentThread.ManagedThreadId == MainThreadId) Changed?.Invoke();
            else _changedPending = true;
        }
    }
}
