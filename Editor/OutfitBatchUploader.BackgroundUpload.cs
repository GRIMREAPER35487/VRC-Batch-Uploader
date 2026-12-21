// "Upload while the next outfit builds": the batch builds each outfit with the SDK's build alone and
// hands the built file to a background upload, so the upload (mostly waiting on VRChat) overlaps the
// next build. The SDK's Build & Upload also does a few things around the upload; this does them too:
//  - right after the build: the size limits, the fallback status, VRCFury's PC parameter layout
//    (Mobile Sync), Avatar Compressor's size reports, and a copy of the file (the next build reuses
//    the SDK's file name)
//  - in the upload: ownership and the copyright agreement, the version in the description, the
//    fallback tag, then the file itself; afterwards Quest Tools hears that it was uploaded
// Up to "Uploads at once" uploads run side by side (each compresses its own file first), so a quick
// build doesn't leave the uploads further and further behind.
// The batch waits for the uploads before it switches platform or finishes. Uploads waiting when the
// editor reloads its scripts are kept in SessionState and uploaded when the batch resumes.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using UnityEditor;
using UnityEngine;
using VRC.Core;
using VRC.SDK3A.Editor;
using VRC.SDKBase;
using VRC.SDKBase.Editor;
using VRC.SDKBase.Editor.Api;

namespace Synthos.BatchUploader
{
    public partial class OutfitBatchUploader
    {
        private const string PREFS_BACKGROUND_UPLOAD  = "ShiroOutfitUploader_BackgroundUpload";
        private const string PREFS_UPLOADS_AT_ONCE    = "ShiroOutfitUploader_UploadsAtOnce";
        private const string SESSION_BG_ON            = "Synthos_BgUpload_On";
        private const string SESSION_BG_JOBS          = "Synthos_BgUpload_Jobs";
        private const string SESSION_BG_FAILURE       = "Synthos_BgUpload_Failure";
        private const string FALLBACK_TAG             = "author_quest_fallback";

        /// <summary>Test seam: replaces the SDK build (returns the built file). Never set outside tests.</summary>
        internal static Func<GameObject, Task<string>> BackgroundBuildOverride;
        /// <summary>Test seam: replaces one upload (avatar ID, platform, file). Never set outside tests.</summary>
        internal static Func<string, string, string, CancellationToken, Task> BackgroundUploadOverride;
        /// <summary>Test seam: replaces the platform switch. Never set outside tests.</summary>
        internal static Func<VRCPlatform, bool> SwitchPlatformOverride;

        [NonSerialized] private readonly List<Task> _bgWorkers = new List<Task>();
        /// <summary>The jobs being uploaded now, in the order they started.</summary>
        [NonSerialized] private readonly List<BgJob> _bgActive = new List<BgJob>();

        private bool BackgroundWorkersRunning => _bgWorkers.Any(t => !t.IsCompleted);

        /// <summary>How many background uploads run side by side (1–3).</summary>
        internal static int UploadsAtOnce
        {
            get => Mathf.Clamp(EditorPrefs.GetInt(PREFS_UPLOADS_AT_ONCE, 2), 1, 3);
            set => EditorPrefs.SetInt(PREFS_UPLOADS_AT_ONCE, Mathf.Clamp(value, 1, 3));
        }

        private static bool BackgroundUploadEnabled
        {
            get => EditorPrefs.GetBool(PREFS_BACKGROUND_UPLOAD, false);
            set => EditorPrefs.SetBool(PREFS_BACKGROUND_UPLOAD, value);
        }

        /// <summary>This batch uploads in the background (decided when it started).</summary>
        private static bool BackgroundUploadActive => SessionState.GetBool(SESSION_BG_ON, false);

        private static string BackgroundUploadFolder =>
            Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Library", "SynthosBatchUploader", "Uploads"));

        /// <summary>One built outfit waiting to be uploaded.</summary>
        internal sealed class BgJob
        {
            public string Label, Id, Platform, Path, Version;
            public bool FallbackInvalid;
            /// <summary>Built uncompressed: the job packs it with LZMA before uploading.</summary>
            public bool NeedsPack;
            /// <summary>How long packing took (not saved).</summary>
            public double PackSeconds = -1;
            /// <summary>Sending the file: how long and how big (not saved).</summary>
            public double SendSeconds = -1;
            public long SendBytes;
            /// <summary>The job's path when a worker took it (packing changes <see cref="Path"/>; not saved).</summary>
            public string Key;
            /// <summary>Shown under the progress bar while it uploads; written from the upload's thread.</summary>
            public volatile string Stage = "";
            public volatile float Progress;

            public string Serialize() =>
                string.Join("\t", Clean(Label), Id, Platform, Path, Clean(Version), FallbackInvalid ? "1" : "0", NeedsPack ? "1" : "0");

            public static BgJob Parse(string line)
            {
                var p = line.Split('\t');
                if (p.Length < 6) return null;
                return new BgJob
                {
                    Label = p[0], Id = p[1], Platform = p[2], Path = p[3], Version = p[4], FallbackInvalid = p[5] == "1",
                    NeedsPack = p.Length > 6 && p[6] == "1",
                };
            }

            /// <summary>Where the LZMA bundle goes when <see cref="NeedsPack"/>.</summary>
            public string PackedPath => System.IO.Path.ChangeExtension(Path, ".lzma.vrca");

            private static string Clean(string s) => (s ?? "").Replace('\t', ' ').Replace('\n', ' ');
        }

        internal static List<BgJob> LoadBgJobs() =>
            SessionState.GetString(SESSION_BG_JOBS, "")
                .Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(BgJob.Parse).Where(j => j != null).ToList();

        private static void SaveBgJobs(List<BgJob> jobs) =>
            SessionState.SetString(SESSION_BG_JOBS, string.Join("\n", jobs.Select(j => j.Serialize())));

        private static bool HasBackgroundUploads => LoadBgJobs().Count > 0;

        /// <summary>Called when a batch starts: decides whether it uploads in the background.</summary>
        private static void BeginBackgroundUploads(bool isDirectUpload)
        {
            SessionState.SetBool(SESSION_BG_ON, BackgroundUploadEnabled && !isDirectUpload);
            SessionState.EraseString(SESSION_BG_JOBS);
            SessionState.EraseString(SESSION_BG_FAILURE);
        }

        /// <summary>Stop: drops the uploads not done yet and their files.</summary>
        private void ClearBackgroundUploads()
        {
            if (BackgroundWorkersRunning) _cts?.Cancel();
            foreach (var job in LoadBgJobs()) { TryDelete(job.Path); TryDelete(job.PackedPath); }
            SessionState.EraseString(SESSION_BG_JOBS);
            SessionState.EraseString(SESSION_BG_FAILURE);
            SessionState.EraseBool(SESSION_BG_ON);
            _bgActive.Clear();
        }

        // ------------------------------------------------------------------ build side

        /// <summary>
        /// One queue step with background upload: builds the active outfit, does what the SDK's
        /// upload would check right after a build, and queues the file. Throws like Build & Upload
        /// would, so the batch's error handling (and Avatar Compressor's rebuild) works the same.
        /// </summary>
        private async Task BuildForBackgroundUploadAsync(string outfitName, GameObject avatarRoot, string blueprintId,
                                                         VRCPlatform platform, string version)
        {
            string built;
            if (BackgroundBuildOverride != null)
            {
                built = await BackgroundBuildOverride(avatarRoot);
            }
            else
            {
                EnsureHiddenSdkPanel();
                if (!VRCSdkControlPanel.TryGetBuilder<IVRCSdkAvatarBuilderApi>(out var builder))
                    throw new Exception("SDK Builder not available.");
                // Built as an upload, like Build & Upload does (VRCFury and others check this).
                // Written uncompressed: the upload job packs it with LZMA off the main thread.
                SetActiveBuildType("Publish");
                BundlePacker.BuildUncompressed = BundlePacker.EnsurePatched();
                try { built = await builder.Build(avatarRoot); }
                finally
                {
                    BundlePacker.BuildUncompressed = false;
                    SetActiveBuildType("None");
                }
            }

            // Avatar Compressor stopped the build to build it again with its learned size
            if (SessionState.GetBool(COMPRESSOR_RETRY_REQUESTED, false))
                throw new Exception("Avatar Compressor stopped the build to build it again with its learned size.");
            if (string.IsNullOrEmpty(built) || !File.Exists(built))
                throw new Exception("Failed to find the built avatar bundle, the build likely failed");

            bool needsPack = BundlePacker.IsUncompressed(built);
            if (BackgroundBuildOverride == null)
            {
                // The download size is checked once the job has packed it
                CheckBuiltSizeLimits(built, checkDownload: !needsPack);
                // VRCFury saves the PC parameter layout for Mobile Sync when it hears of an upload, and
                // forgets it when the next build starts, which is before this upload finishes
                if (platform == VRCPlatform.Windows)
                    SaveVrcFuryDesktopSync(blueprintId, "Background upload");
                // Here, not in the upload: it can show a dialog and needs the main thread, which the next build takes
                await CheckCopyrightForUpload(blueprintId, new VRCAvatar { ID = blueprintId });
            }

            var pm = avatarRoot != null ? avatarRoot.GetComponentInChildren<PipelineManager>() : null;
            bool fallbackInvalid = pm != null &&
                                   (pm.fallbackStatus == PipelineManager.FallbackStatus.InvalidPerformance ||
                                    pm.fallbackStatus == PipelineManager.FallbackStatus.InvalidRig);

            Directory.CreateDirectory(BackgroundUploadFolder);
            string copy = Path.Combine(BackgroundUploadFolder, $"{blueprintId}_{platform}_{DateTime.Now:HHmmssfff}.vrca");
            File.Copy(built, copy, true);
            CollectSizeReports(outfitName, platform);

            var jobs = LoadBgJobs();
            jobs.Add(new BgJob
            {
                Label = outfitName, Id = blueprintId, Platform = platform.ToString(), Path = copy,
                Version = version ?? "", FallbackInvalid = fallbackInvalid, NeedsPack = needsPack,
            });
            SaveBgJobs(jobs);
            EnsureBackgroundUploads();
        }

        /// <summary>The SDK's upload checks these from the last build: here they run right after it.</summary>
        /// <remarks>Reached by name: SDK versions keep these in different places, and one without them
        /// only skips the check (VRChat still has its own limits).</remarks>
        private static void CheckBuiltSizeLimits(string bundlePath, bool checkDownload = true)
        {
            const BindingFlags S = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;
            MethodInfo tooLarge = null, uncompressedTooLarge = null;
            try
            {
                var editorHelpers = FindSdkType("ValidationEditorHelpers");
                tooLarge = editorHelpers?.GetMethods(S).FirstOrDefault(m => m.Name == "CheckIfAssetBundleFileTooLarge" && m.GetParameters().Length == 4);
                uncompressedTooLarge = editorHelpers?.GetMethods(S).FirstOrDefault(m => m.Name == "CheckIfUncompressedAssetBundleFileTooLarge" && m.GetParameters().Length == 3);
            }
            catch (Exception) { }
            if (tooLarge == null && uncompressedTooLarge == null) return;

            bool mobile = EditorUserBuildSettings.activeBuildTarget == BuildTarget.Android ||
                          EditorUserBuildSettings.activeBuildTarget == BuildTarget.iOS;
            string Mb(object bytes) => $"{Convert.ToInt64(bytes) / (1024.0 * 1024.0):0.00} MB";

            if (tooLarge != null && checkDownload)
            {
                object avatar = Enum.Parse(tooLarge.GetParameters()[0].ParameterType, "Avatar");
                var args = new object[] { avatar, bundlePath, 0, mobile };
                if (TryCheck(tooLarge, args))
                    throw new Exception($"Avatar download size is too large for the target platform ({Mb(args[2])}).");
            }
            if (uncompressedTooLarge != null)
            {
                object avatar = Enum.Parse(uncompressedTooLarge.GetParameters()[0].ParameterType, "Avatar");
                var args = new object[] { avatar, 0, mobile };
                if (TryCheck(uncompressedTooLarge, args))
                    throw new Exception($"Avatar uncompressed size is too large for the target platform ({Mb(args[1])}).");
            }
        }

        /// <summary>
        /// The SDK's download-size check for a packed bundle, set up on the main thread and run where
        /// the packing ran. Returns why it's too large, or null.
        /// </summary>
        private static Func<string, string> DownloadSizeCheck()
        {
            const BindingFlags S = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;
            MethodInfo tooLarge = null;
            try
            {
                tooLarge = FindSdkType("ValidationEditorHelpers")?.GetMethods(S)
                    .FirstOrDefault(m => m.Name == "CheckIfAssetBundleFileTooLarge" && m.GetParameters().Length == 4);
            }
            catch (Exception) { }
            if (tooLarge == null) return path => null;
            bool mobile = EditorUserBuildSettings.activeBuildTarget == BuildTarget.Android ||
                          EditorUserBuildSettings.activeBuildTarget == BuildTarget.iOS;
            object avatar = Enum.Parse(tooLarge.GetParameters()[0].ParameterType, "Avatar");
            return path =>
            {
                var args = new object[] { avatar, path, 0, mobile };
                return TryCheck(tooLarge, args)
                    ? $"Avatar download size is too large for the target platform ({Convert.ToInt64(args[2]) / (1024.0 * 1024.0):0.00} MB)."
                    : null;
            };
        }

        private sealed class SizeLimitFailure : Exception { public SizeLimitFailure(string m) : base(m) { } }

        /// <summary>
        /// Packs a job built uncompressed (off the main thread when Unity allows it), then checks its
        /// download size. Afterwards <see cref="BgJob.Path"/> is the packed file.
        /// </summary>
        private async Task PackIfNeededAsync(BgJob job, Func<string, string> checkDownload, CancellationToken ct)
        {
            if (!job.NeedsPack) return;
            job.Stage = "compressing";
            string raw = job.Path, packed = job.PackedPath;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            if (BundlePacker.CanPackOffMainThread)
                await Task.Run(() => BundlePacker.PackLzma(raw, packed), ct);
            else
                BundlePacker.PackLzma(raw, packed);
            job.Path = packed;
            job.NeedsPack = false;
            TryDelete(raw);
            job.PackSeconds = sw.Elapsed.TotalSeconds;
            string tooLarge = checkDownload(packed);
            if (tooLarge != null) throw new SizeLimitFailure(tooLarge);
        }

        /// <summary>A check that fails to run never stops the upload; only "too large" does.</summary>
        private static bool TryCheck(MethodInfo check, object[] args)
        {
            try { return check.Invoke(null, args) is bool big && big; }
            catch (Exception ex)
            {
                Debug.LogWarning($"[OutfitBatchUploader] Couldn't run the SDK's {check.Name}: {(ex.InnerException ?? ex).Message}");
                return false;
            }
        }

        private static Type FindSdkType(string name)
        {
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                string n = asm.GetName().Name;
                if (n.IndexOf("SDK", StringComparison.OrdinalIgnoreCase) < 0 && n.IndexOf("VRC", StringComparison.OrdinalIgnoreCase) < 0) continue;
                Type[] types;
                try { types = asm.GetTypes(); } catch (ReflectionTypeLoadException e) { types = e.Types.Where(t => t != null).ToArray(); }
                var t = types.FirstOrDefault(x => x.Name == name);
                if (t != null) return t;
            }
            return null;
        }

        // ------------------------------------------------------------------ waiting

        /// <summary>Waits for every background upload (before a platform switch, or at the end).</summary>
        private async Task DrainBackgroundUploadsAsync(string why)
        {
            EnsureBackgroundUploads();
            int waitingFor = LoadBgJobs().Count;
            var waited = System.Diagnostics.Stopwatch.StartNew();
            while (HasBackgroundUploads || BackgroundWorkersRunning)
            {
                _cts?.Token.ThrowIfCancellationRequested();
                int n = LoadBgJobs().Count;
                SetStatus($"Waiting for {n} upload{(n == 1 ? "" : "s")} to finish {why}...", MessageType.Info);
                Repaint();
                await Task.Delay(250, _cts?.Token ?? CancellationToken.None);
                EnsureBackgroundUploads();
            }
            if (waitingFor > 0)
                Debug.Log($"[OutfitBatchUploader] Waited {waited.Elapsed.TotalSeconds:0.0} s for {waitingFor} upload{(waitingFor == 1 ? "" : "s")} {why} " +
                          $"({UploadsAtOnce} at once).");
        }

        /// <summary>
        /// A background upload failed and the batch doesn't proceed on errors: asks, like a failed upload
        /// does today. Returns true when the batch was stopped.
        /// </summary>
        private bool HandleBackgroundFailure()
        {
            string failure = SessionState.GetString(SESSION_BG_FAILURE, "");
            if (failure.Length == 0) return false;
            SessionState.EraseString(SESSION_BG_FAILURE);
            var p = failure.Split('\t');
            string name = p[0], platform = p.Length > 1 ? p[1] : "", msg = p.Length > 2 ? p[2] : "";

            bool cont = EditorUtility.DisplayDialog(
                "Upload Failed",
                $"Upload failed for '{name}' on {platform}:\n{msg}\n\nContinue with remaining queue?",
                "Continue", "Stop");
            if (cont) return false;
            ClearBackgroundUploads();
            CancelBatch($"Batch stopped after an error on {name}: {msg}", MessageType.Error);
            return true;
        }

        /// <summary>FinishBatch while uploads still run (an error path): finishes once they're done.</summary>
        private async void FinishAfterBackgroundUploads()
        {
            try
            {
                await DrainBackgroundUploadsAsync("before finishing");
                HandleBackgroundFailure();
                if (SessionState.GetBool(SESSION_BATCH_ACTIVE, false)) FinishBatch();
            }
            catch (OperationCanceledException) { CancelBatch(); }
        }

        // ------------------------------------------------------------------ upload side

        /// <summary>Starts upload workers, up to "Uploads at once", while jobs wait that none has taken.</summary>
        private void EnsureBackgroundUploads()
        {
            _bgWorkers.RemoveAll(t => t.IsCompleted);
            while (_bgWorkers.Count < UploadsAtOnce && NextBgJob() != null)
            {
                if (_cts == null) _cts = new CancellationTokenSource();
                if (UploadsAtOnce > 1) ConnectionLimits.Raise(8);
                // Takes its first job before it returns, so the loop sees it taken
                _bgWorkers.Add(RunBackgroundUploadsAsync(_cts.Token));
            }
        }

        /// <summary>
        /// The oldest job no worker has taken. Never a second upload of an avatar that's uploading now:
        /// two at once of the same avatar could finish in either order.
        /// </summary>
        private BgJob NextBgJob() =>
            LoadBgJobs().FirstOrDefault(j => _bgActive.All(a => a.Key != j.Path && a.Id != j.Id));

        private async Task RunBackgroundUploadsAsync(CancellationToken ct)
        {
            while (!ct.IsCancellationRequested)
            {
                var job = NextBgJob();
                if (job == null) break;
                string jobKey = job.Path, packedPath = job.PackedPath;
                job.Key = jobKey;
                job.Stage = "starting";
                job.Progress = 0f;
                _bgActive.Add(job);
                try
                {
                    Exception error = null;
                    for (int attempt = 1; attempt <= 2; attempt++)
                    {
                        try
                        {
                            await UploadJobAsync(job, ct);
                            error = null;
                            break;
                        }
                        catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
                        catch (Exception ex)
                        {
                            error = ex;
                            if (attempt == 1 && !(ex is OwnershipFailure) && !(ex is SizeLimitFailure))
                            {
                                Debug.LogWarning($"[OutfitBatchUploader] Background upload of '{job.Label}' ({job.Platform}) failed, trying again: {GetFailureReason(ex)}");
                                job.Stage = "trying again";
                                try { await Task.Delay(5000, ct); } catch (OperationCanceledException) { return; }
                            }
                            else break;
                        }
                    }

                    if (error != null)
                    {
                        string reason = GetFailureReason(error);
                        Debug.LogError($"[OutfitBatchUploader] '{job.Label}' ({job.Platform}) failed to upload: {reason}\n\n{error}");
                        PlayErrorSound();
                        Enum.TryParse(job.Platform, out VRCPlatform plat);
                        AddSkipped(job.Label, plat, reason);
                        if (!SessionState.GetBool(SESSION_PROCEED_ON_ERROR, _proceedOnError))
                        {
                            string shortMsg = reason.Length > 120 ? reason.Substring(0, 120) + "…" : reason;
                            // The first failure is the one the batch asks about
                            if (SessionState.GetString(SESSION_BG_FAILURE, "").Length == 0)
                                SessionState.SetString(SESSION_BG_FAILURE, $"{job.Label}\t{job.Platform}\t{shortMsg.Replace('\t', ' ')}");
                        }
                    }

                    // Done with it either way
                    var left = LoadBgJobs();
                    int i = left.FindIndex(j => j.Path == jobKey);
                    if (i >= 0) left.RemoveAt(i);
                    SaveBgJobs(left);
                    TryDelete(jobKey);
                    TryDelete(packedPath);
                }
                finally { _bgActive.Remove(job); }
            }
            Repaint();
        }

        private sealed class OwnershipFailure : Exception { public OwnershipFailure(string m) : base(m) { } }

        /// <summary>The network side of one upload: our client (off the main thread) or the SDK's (on it).</summary>
        private sealed class UploadApi
        {
            public Func<string, CancellationToken, Task<VRCAvatar>> GetAvatar;
            public Func<string, VRCAvatar, CancellationToken, Task<VRCAvatar>> UpdateInfo;
            public Func<string, VRCAvatar, string, Action<string, float>, CancellationToken, Task<VRCAvatar>> UpdateBundle;
        }

        private static readonly UploadApi SdkApi = new UploadApi
        {
            GetAvatar = (id, ct) => VRCApi.GetAvatar(id, true, ct),
            UpdateInfo = (id, av, ct) => VRCApi.UpdateAvatarInfo(id, av, ct),
            UpdateBundle = (id, av, path, progress, ct) => VRCApi.UpdateAvatarBundle(id, av, path, progress, ct),
        };

        private static UploadApi ClientApi(BackgroundUploadClient c) => new UploadApi
        {
            GetAvatar = c.GetAvatar,
            UpdateInfo = c.UpdateAvatarInfo,
            UpdateBundle = c.UpdateAvatarBundle,
        };

        /// <summary>How far one upload got, so a switch to the SDK carries on instead of starting over.</summary>
        private sealed class UploadProgress
        {
            public bool InfoDone, Finished;
            public VRCAvatar Avatar;
            public string Before;
            public readonly List<string> Notes = new List<string>(), Warnings = new List<string>();
        }

        /// <summary>Test seam: the API our client uses in tests (instead of the SDK's, after a failure).</summary>
        internal static Func<string, string, string, CancellationToken, Task> SdkFallbackOverride;

        private async Task UploadJobAsync(BgJob job, CancellationToken ct)
        {
            if (!File.Exists(job.Path)) throw new Exception("The built file is gone (was the Library folder cleaned?).");
            if (job.Platform != GetCurrentPlatform().ToString())
                throw new Exception($"Unity switched to {GetCurrentPlatform()} before this {job.Platform} upload ran.");

            var checkDownload = DownloadSizeCheck();
            if (BackgroundUploadOverride != null)
            {
                await PackIfNeededAsync(job, checkDownload, ct);
                await BackgroundUploadOverride(job.Id, job.Platform, job.Path, ct);
                FinishedUpload(job);
                return;
            }

            // Main thread: everything that needs Unity, before the network part starts
            string userId = BackgroundUploadClient.BaseUrlOverride != null ? BackgroundUploadClient.TestUserId : APIUser.CurrentUser?.id;
            if (string.IsNullOrEmpty(userId)) throw new Exception("Not logged in to VRChat.");
            string previousVersion = string.IsNullOrWhiteSpace(job.Version) ? "" : AvatarVersionManager.GetUploadedVersion(job.Id);
            string platform = VRC.Tools.Platform;
            BackgroundUploadClient client = null;
            try { client = BackgroundUploadClient.Capture(Path.Combine(BackgroundUploadFolder, "sig")); }
            catch (Exception ex)
            {
                Debug.LogWarning($"[OutfitBatchUploader] Background upload client unavailable ({ex.Message}); using the SDK's upload, which waits for builds.");
            }

            var state = new UploadProgress();
            if (client != null)
            {
                // Off the main thread: keeps going while the next outfit builds
                var api = ClientApi(client);
                try
                {
                    await Task.Run(async () =>
                    {
                        await PackIfNeededAsync(job, checkDownload, ct);
                        await UploadStepsAsync(job, api, state, userId, previousVersion, platform, ct);
                    }, ct);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                catch (OwnershipFailure) { throw; }
                catch (SizeLimitFailure) { throw; }
                catch (Exception ex) when (!state.Finished)
                {
                    Debug.LogWarning($"[OutfitBatchUploader] '{job.Label}' ({job.Platform}): background upload stopped " +
                                     $"({GetFailureReason(ex)}). Finishing it with the SDK's upload.");
                    client = null;
                }
            }
            if (client == null)
            {
                // Not packed yet (no client, or packing failed): pack here, or fail; never upload it uncompressed
                await PackIfNeededAsync(job, checkDownload, ct);
                if (SdkFallbackOverride != null)
                {
                    await SdkFallbackOverride(job.Id, job.Platform, job.Path, ct);
                    state.Finished = true;
                }
                else
                {
                    await UploadStepsAsync(job, SdkApi, state, userId, previousVersion, platform, ct);
                }
            }

            foreach (var n in state.Notes) Debug.Log($"[OutfitBatchUploader] {n}");
            foreach (var w in state.Warnings) Debug.LogWarning($"[OutfitBatchUploader] {w}");
            if (!string.IsNullOrWhiteSpace(job.Version)) AvatarVersionManager.SetVersion(job.Id, job.Version);
            FinishedUpload(job);
        }

        /// <summary>
        /// The upload's network steps. Runs off the main thread with our client, so it must not touch
        /// Unity: it only reads what UploadJobAsync handed it and records notes for the main thread.
        /// </summary>
        private async Task UploadStepsAsync(BgJob job, UploadApi api, UploadProgress state, string userId,
                                            string previousVersion, string platform, CancellationToken ct)
        {
            if (!state.InfoDone)
            {
                job.Stage = "checking the avatar";
                var avatar = await api.GetAvatar(job.Id, ct);
                if (avatar.AuthorId != userId)
                    throw new OwnershipFailure("Avatar's current ID belongs to a different user, assign a different ID");

                bool changed = false;
                if (!string.IsNullOrWhiteSpace(job.Version))
                {
                    string newDesc = AvatarVersionManager.UpdateVersionInDescription(avatar.Description, previousVersion, job.Version);
                    if (newDesc == null)
                        state.Warnings.Add($"'{job.Label}': could not find the old version " +
                                           $"{(string.IsNullOrEmpty(previousVersion) ? "" : $"\"{previousVersion}\" ")}in the description - left it unchanged.");
                    else if (newDesc != avatar.Description)
                    {
                        avatar.Description = newDesc;
                        changed = true;
                        state.Notes.Add($"Updating '{job.Label}' description to version: {job.Version}");
                    }
                }
                if (job.FallbackInvalid && avatar.Tags != null && avatar.Tags.Contains(FALLBACK_TAG))
                {
                    avatar.Tags = avatar.Tags.Where(t => t != FALLBACK_TAG).ToList();
                    changed = true;
                }
                if (changed)
                {
                    job.Stage = "updating the description";
                    avatar = await api.UpdateInfo(job.Id, avatar, ct);
                }
                state.Avatar = avatar;
                state.Before = avatar.GetLatestAssetUrlForPlatform(platform);
                state.InfoDone = true;
            }

            job.Stage = "uploading";
            job.Progress = 0f;
            VRCAvatar result;
            try
            {
                // Progress arrives on a background thread: only store it
                if (job.NeedsPack) throw new Exception("The bundle wasn't compressed yet."); // never upload it uncompressed
                var send = System.Diagnostics.Stopwatch.StartNew();
                job.SendBytes = new FileInfo(job.Path).Length;
                result = await api.UpdateBundle(job.Id, state.Avatar, job.Path, (s, p) => { job.Stage = s; job.Progress = p; }, ct);
                job.SendSeconds = send.Elapsed.TotalSeconds;
            }
            catch (Exception ex) when (!(ex is OperationCanceledException) && (ex.Message ?? "").Contains("already uploaded"))
            {
                // A retry after the file reached VRChat: fine only if the avatar uses it now
                result = await api.GetAvatar(job.Id, ct);
                if (result.GetLatestAssetUrlForPlatform(platform) == state.Before) throw;
                state.Notes.Add($"'{job.Label}' ({job.Platform}): the file was already on VRChat.");
            }
            // The SDK can give up without an error: only a new file on the avatar counts
            if (result.GetLatestAssetUrlForPlatform(platform) == state.Before)
                throw new Exception("The upload finished, but the avatar didn't get the new file.");
            state.Finished = true;
        }

        private void FinishedUpload(BgJob job)
        {
            if (!string.IsNullOrWhiteSpace(job.Version))
                AvatarVersionManager.SetUploadedVersion(job.Id, job.Version);
            if (BackgroundUploadOverride == null) NotifyQuestToolsUploaded(job.Id);
            var parts = new List<string>();
            if (job.PackSeconds >= 0) parts.Add($"compressed off the main thread in {job.PackSeconds:0.0} s");
            if (job.SendSeconds > 0)
                parts.Add($"sent {job.SendBytes / (1024.0 * 1024.0):0.0} MB in {job.SendSeconds:0.0} s, " +
                          $"{job.SendBytes / (1024.0 * 1024.0) / job.SendSeconds:0.0} MB/s");
            Debug.Log($"[OutfitBatchUploader] Uploaded '{job.Label}' ({job.Platform}) in the background" +
                      (parts.Count > 0 ? $" ({string.Join("; ", parts)})." : "."));
        }

        private static async Task CheckCopyrightForUpload(string avatarId, VRCAvatar avatar)
        {
            var temp = new GameObject("Synthos Batch Uploader") { hideFlags = HideFlags.HideAndDontSave };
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

        private static MethodInfo _questToolsUploaded;
        private static bool _questToolsLooked;

        /// <summary>
        /// Quest Tools sets the fallback tag on mobile when the SDK reports an upload. A background upload
        /// isn't the SDK's, so this tells it directly. Found by name: without Quest Tools nothing happens.
        /// </summary>
        private static void NotifyQuestToolsUploaded(string avatarId)
        {
            if (!_questToolsLooked)
            {
                _questToolsLooked = true;
                foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
                {
                    if (asm.GetName().Name.IndexOf("QuestTools", StringComparison.OrdinalIgnoreCase) < 0) continue;
                    Type[] types;
                    try { types = asm.GetTypes(); } catch (ReflectionTypeLoadException e) { types = e.Types.Where(t => t != null).ToArray(); }
                    var m = types.Where(t => t.Name == "FallbackAvatarCallback")
                        .Select(t => t.GetMethod("OnSdkUploadSuccess", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public))
                        .FirstOrDefault(x => x != null && x.GetParameters().Length == 2);
                    if (m != null) { _questToolsUploaded = m; break; }
                }
            }
            if (_questToolsUploaded == null) return;
            try { _questToolsUploaded.Invoke(null, new object[] { null, avatarId }); }
            catch (Exception ex) { Debug.LogWarning($"[OutfitBatchUploader] Couldn't tell Quest Tools about the upload: {ex.Message}"); }
        }

        private static void TryDelete(string path)
        {
            try { if (!string.IsNullOrEmpty(path) && File.Exists(path)) File.Delete(path); } catch (Exception) { }
        }

        // ------------------------------------------------------------------ UI

        private void DrawBackgroundUploadOption()
        {
            EditorGUI.BeginChangeCheck();
            bool on = EditorGUILayout.ToggleLeft(new GUIContent("Upload while the next outfit builds",
                "Builds each outfit, then uploads it in the background while the next one builds, so uploads stop adding to the " +
                "batch's time (about 12–15 s per outfit). The batch waits for the uploads before switching platform and at the end."),
                BackgroundUploadEnabled);
            if (EditorGUI.EndChangeCheck()) BackgroundUploadEnabled = on;

            using (new EditorGUI.DisabledScope(!on))
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Space(18);
                EditorGUI.BeginChangeCheck();
                int n = EditorGUILayout.IntPopup(new GUIContent("Uploads at once",
                        "How many finished outfits upload side by side. More helps when builds finish faster than " +
                        "uploads (PC, with warm caches); use 1 if your internet upload is slow."),
                    UploadsAtOnce, new[] { new GUIContent("1"), new GUIContent("2"), new GUIContent("3") }, new[] { 1, 2, 3 });
                if (EditorGUI.EndChangeCheck()) UploadsAtOnce = n;
            }
        }

        /// <summary>The line under the progress bar while a background upload runs.</summary>
        private void DrawBackgroundUploadStatus()
        {
            if (!BackgroundUploadActive) return;
            int waiting = LoadBgJobs().Count;
            if (waiting == 0 || _bgActive.Count == 0) return;
            foreach (var job in _bgActive.ToArray())
                EditorGUILayout.LabelField($"Uploading {job.Label} ({job.Platform}) in the background: {job.Stage} ({job.Progress * 100f:0}%)",
                    EditorStyles.miniLabel);
            int more = waiting - _bgActive.Count;
            if (more > 0) EditorGUILayout.LabelField($"{more} more waiting to upload", EditorStyles.miniLabel);
        }
    }
}
