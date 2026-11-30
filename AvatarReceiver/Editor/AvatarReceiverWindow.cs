// ============================================================
//  Synthos Avatar Receiver
//  Window: Tools > Synthos > Avatar Receiver
//
//  For people getting an avatar made by someone else, without handing over their VRChat login:
//    1. Request: pick (or upload) an avatar on your account, pick a password, send the
//       .synrequest file to the maker.
//    2. Upload: open the .synavatar file the maker sends back, type the password, upload.
// ============================================================

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Synthos.AvatarReceiver.Crypto;
using UnityEditor;
using UnityEngine;
using VRC.Core;
using VRC.SDKBase.Editor.Api;

namespace Synthos.AvatarReceiver
{
    public class AvatarReceiverWindow : EditorWindow
    {
        private enum Page { Request, Upload }

        [SerializeField] private Page _page;
        private Vector2 _scroll;

        // Request
        [SerializeField] private string _avatarId = "";
        [SerializeField] private string _avatarName = "";
        [SerializeField] private string _placeholderName = BlankAvatar.DefaultName;
        private List<VRCAvatar> _myAvatars;
        private int _myAvatarIndex = -1;
        [SerializeField] private bool _wantPC = true, _wantAndroid, _wantIOS;
        private string _password = "", _passwordConfirm = "";
        private bool _busy;
        private string _requestStatus = "";
        private MessageType _requestStatusType = MessageType.None;

        // Upload
        [SerializeField] private string _handoffPath = "";
        private string _unlockPassword = "";
        private HandoffManifest _manifest;
        [SerializeField] private string _unlockedFolder = "";
        private string _ownerCheck = "";
        private bool _ownerOk;
        private string _uploadStatus = "";
        private MessageType _uploadStatusType = MessageType.None;

        [MenuItem("Tools/Synthos/Avatar Receiver")]
        public static void Open()
        {
            var w = GetWindow<AvatarReceiverWindow>("Avatar Receiver");
            w.minSize = new Vector2(420, 480);
        }

        private void OnEnable()
        {
            HandoffUploader.Changed += Repaint;
            // A build target switch reloads scripts and resets everything not serialized:
            // bring back the unlocked handoff so a failed upload can simply be tried again
            if (_manifest == null && !string.IsNullOrEmpty(_unlockedFolder) && Directory.Exists(_unlockedFolder))
            {
                try
                {
                    _manifest = HandoffPackage.LoadUnlocked(_unlockedFolder);
                    string id = _manifest.avatarId;
                    Defer(() => _ = CheckOwner(id));
                }
                catch (Exception) { _manifest = null; }
            }
        }

        /// <summary>
        /// Runs a button's action after this GUI pass. Dialogs, file pickers and anything that changes
        /// what the window draws must not happen in the middle of OnGUI, or Unity's layout breaks and
        /// the window stops drawing.
        /// </summary>
        private void Defer(Action action)
        {
            EditorApplication.delayCall += () =>
            {
                if (this == null) return;
                action();
                Repaint();
            };
        }
        private void OnDisable() => HandoffUploader.Changed -= Repaint;

        private void OnGUI()
        {
            DrawAccount();
            EditorGUILayout.Space(4);
            _page = (Page)GUILayout.Toolbar((int)_page, new[] { "1. Request an avatar", "2. Upload what you got" }, GUILayout.Height(26));
            EditorGUILayout.Space(6);

            _scroll = EditorGUILayout.BeginScrollView(_scroll);
            if (_page == Page.Request) DrawRequest();
            else DrawUpload();
            EditorGUILayout.EndScrollView();
        }

        // ---------------------------------------------------------------- account

        private static void DrawAccount()
        {
            using (new EditorGUILayout.HorizontalScope(EditorStyles.helpBox))
            {
                if (APIUser.IsLoggedIn && APIUser.CurrentUser != null)
                {
                    EditorGUILayout.LabelField($"Logged in as {APIUser.CurrentUser.displayName}", EditorStyles.boldLabel);
                }
                else
                {
                    EditorGUILayout.LabelField("Not logged in. Open the SDK panel to log in.", EditorStyles.wordWrappedLabel);
                }
                if (GUILayout.Button("SDK panel", GUILayout.Width(80)))
                    EditorApplication.delayCall += () => EditorApplication.ExecuteMenuItem("VRChat SDK/Show Control Panel");
                if (GUILayout.Button(new GUIContent("Help", "Open the step-by-step guide in your browser"), GUILayout.Width(50)))
                    EditorApplication.delayCall += () => Application.OpenURL(ReceiverPaths.GuideUrl);
            }
        }

        // ---------------------------------------------------------------- request

        private void DrawRequest()
        {
            EditorGUILayout.HelpBox(
                "Your maker builds the avatar and you upload it yourself, so you don't have to give them your login. " +
                "Choose an avatar, set a password, then send the request file to your maker.",
                MessageType.None);

            EditorGUILayout.LabelField("Avatar it goes on", EditorStyles.boldLabel);
            using (new EditorGUI.DisabledScope(_busy || !APIUser.IsLoggedIn))
            {
                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                {
                    EditorGUILayout.LabelField("New placeholder (easiest)", EditorStyles.miniBoldLabel);
                    EditorGUILayout.LabelField(
                        "Uploads a small private cube. Your finished avatar replaces it later.",
                        EditorStyles.wordWrappedMiniLabel);
                    _placeholderName = EditorGUILayout.TextField("Name", _placeholderName);
                    if (GUILayout.Button("Upload placeholder avatar"))
                        Defer(() => _ = UploadPlaceholder());
                }

                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                {
                    EditorGUILayout.LabelField("Or use one of your avatars (it gets replaced)", EditorStyles.miniBoldLabel);
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        if (_myAvatars != null && _myAvatars.Count > 0)
                        {
                            var names = _myAvatars.Select(a => $"{a.Name}  ({a.ReleaseStatus})").ToArray();
                            int picked = EditorGUILayout.Popup(_myAvatarIndex, names);
                            if (picked != _myAvatarIndex && picked >= 0)
                            {
                                var chosen = _myAvatars[picked];
                                Defer(() =>
                                {
                                    _myAvatarIndex = picked;
                                    _avatarId = chosen.ID;
                                    _avatarName = chosen.Name;
                                });
                            }
                        }
                        if (GUILayout.Button(_myAvatars == null ? "Load my avatars" : "Reload", GUILayout.Width(_myAvatars == null ? 120 : 60)))
                            Defer(() => _ = LoadMyAvatars());
                    }
                }
            }

            if (!string.IsNullOrEmpty(_avatarId))
                EditorGUILayout.HelpBox($"Avatar: {_avatarName}\n{_avatarId}", MessageType.Info);

            EditorGUILayout.Space(6);
            EditorGUILayout.LabelField("Platforms you want", EditorStyles.boldLabel);
            using (new EditorGUILayout.HorizontalScope())
            {
                _wantPC = EditorGUILayout.ToggleLeft("PC", _wantPC, GUILayout.Width(60));
                _wantAndroid = EditorGUILayout.ToggleLeft("Android / Quest", _wantAndroid, GUILayout.Width(120));
                _wantIOS = EditorGUILayout.ToggleLeft("iOS", _wantIOS, GUILayout.Width(60));
            }

            EditorGUILayout.Space(6);
            EditorGUILayout.LabelField("Password", EditorStyles.boldLabel);
            EditorGUILayout.LabelField(
                "You'll need this to open the avatar when it comes back. It isn't saved anywhere or put in the request file. " +
                "If you forget it, just make a new request for the same avatar and your maker can lock it again.",
                EditorStyles.wordWrappedMiniLabel);
            _password = EditorGUILayout.PasswordField("Password", _password);
            _passwordConfirm = EditorGUILayout.PasswordField("Again", _passwordConfirm);

            string problem = RequestProblem();
            if (problem != null) EditorGUILayout.HelpBox(problem, MessageType.None);

            using (new EditorGUI.DisabledScope(_busy || problem != null))
            {
                if (GUILayout.Button("Save request file...", GUILayout.Height(28)))
                    Defer(SaveRequest);
            }

            if (!string.IsNullOrEmpty(_requestStatus))
                EditorGUILayout.HelpBox(_requestStatus, _requestStatusType);
        }

        private string RequestProblem()
        {
            if (!APIUser.IsLoggedIn) return "Log in to the VRChat SDK panel first.";
            if (string.IsNullOrEmpty(_avatarId)) return "Upload a placeholder or choose one of your avatars.";
            if (!_wantPC && !_wantAndroid && !_wantIOS) return "Tick at least one platform.";
            if (_password.Length < 8) return "The password needs to be at least 8 characters.";
            if (_password != _passwordConfirm) return "The two passwords don't match.";
            return null;
        }

        private async Task UploadPlaceholder()
        {
            _busy = true;
            try
            {
                string id = await BlankAvatar.UploadAsync(_placeholderName, s => SetRequestStatus(s, MessageType.Info));
                _avatarId = id;
                _avatarName = string.IsNullOrWhiteSpace(_placeholderName) ? BlankAvatar.DefaultName : _placeholderName.Trim();
                _myAvatars = null;
                SetRequestStatus("Placeholder uploaded. Now tick your platforms and set a password.", MessageType.Info);
            }
            catch (Exception ex)
            {
                SetRequestStatus($"Placeholder upload failed: {ex.Message}", MessageType.Error);
            }
            finally
            {
                _busy = false;
                Repaint();
            }
        }

        private async Task LoadMyAvatars()
        {
            _busy = true;
            try
            {
                var query = new Dictionary<string, string>
                {
                    { "user", "me" }, { "releaseStatus", "all" }, { "n", "100" },
                    { "sort", "updated" }, { "order", "descending" },
                };
                _myAvatars = await VRCApi.Get<List<VRCAvatar>>("avatars", query, forceRefresh: true) ?? new List<VRCAvatar>();
                _myAvatarIndex = _myAvatars.FindIndex(a => a.ID == _avatarId);
                SetRequestStatus(_myAvatars.Count == 0 ? "You don't have any avatars yet. Upload a placeholder instead." : "", MessageType.Info);
            }
            catch (Exception ex)
            {
                _myAvatars = null;
                SetRequestStatus($"Couldn't load your avatars: {ex.Message}", MessageType.Error);
            }
            finally
            {
                _busy = false;
                Repaint();
            }
        }

        private void SaveRequest()
        {
            string safe = string.Join("_", (_avatarName ?? "avatar").Split(Path.GetInvalidFileNameChars()));
            string path = EditorUtility.SaveFilePanel("Save request file", "", $"{safe} request.{HandoffRequest.Extension}", HandoffRequest.Extension);
            if (string.IsNullOrEmpty(path)) return;

            try
            {
                EditorUtility.DisplayProgressBar("Avatar Receiver", "Setting up your password...", 0.5f);
                byte[] salt = HandoffCrypto.RandomBytes(HandoffCrypto.SaltSize);
                int iterations = HandoffCrypto.DefaultIterations;
                byte[] publicKey = HandoffCrypto.DerivePublicKey(_password, salt, iterations);

                var request = new HandoffRequest
                {
                    avatarId = _avatarId,
                    avatarName = _avatarName,
                    ownerUserId = APIUser.CurrentUser?.id ?? "",
                    ownerDisplayName = APIUser.CurrentUser?.displayName ?? "",
                    platforms = new List<string>(),
                    unityVersion = Application.unityVersion,
                    publicKey = HandoffCrypto.ToHex(publicKey),
                    salt = HandoffCrypto.ToHex(salt),
                    kdfIterations = iterations,
                    createdUtc = DateTime.UtcNow.ToString("o"),
                };
                if (_wantPC) request.platforms.Add(HandoffPlatforms.Windows);
                if (_wantAndroid) request.platforms.Add(HandoffPlatforms.Android);
                if (_wantIOS) request.platforms.Add(HandoffPlatforms.IOS);
                request.Save(path);

                _password = _passwordConfirm = "";
                SetRequestStatus($"Saved. Send this file to your maker:\n{path}\nYour password and login aren't in it.", MessageType.Info);
                EditorUtility.RevealInFinder(path);
            }
            catch (Exception ex)
            {
                SetRequestStatus($"Couldn't save the request: {ex.Message}", MessageType.Error);
            }
            finally
            {
                EditorUtility.ClearProgressBar();
            }
        }

        private void SetRequestStatus(string s, MessageType t)
        {
            _requestStatus = s;
            _requestStatusType = t;
            Repaint();
        }

        // ---------------------------------------------------------------- upload

        private void DrawUpload()
        {
            bool running = HandoffUploader.IsRunning;

            using (new EditorGUI.DisabledScope(running))
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    EditorGUILayout.TextField("Handoff file", _handoffPath);
                    if (GUILayout.Button("Choose...", GUILayout.Width(80)))
                    {
                        Defer(() =>
                        {
                            string p = EditorUtility.OpenFilePanel("Open handoff file", "", HandoffManifest.Extension);
                            if (!string.IsNullOrEmpty(p))
                            {
                                _handoffPath = p;
                                _manifest = null;
                                _uploadStatus = "";
                            }
                        });
                    }
                }
                _unlockPassword = EditorGUILayout.PasswordField("Password", _unlockPassword);

                using (new EditorGUI.DisabledScope(string.IsNullOrEmpty(_handoffPath) || string.IsNullOrEmpty(_unlockPassword)))
                {
                    if (GUILayout.Button("Unlock", GUILayout.Height(24)))
                        Defer(Unlock);
                }
            }

            if (_manifest != null)
            {
                EditorGUILayout.Space(6);
                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                {
                    EditorGUILayout.LabelField(string.IsNullOrEmpty(_manifest.name) ? "(keeps your current avatar name)" : _manifest.name, EditorStyles.boldLabel);
                    if (!string.IsNullOrEmpty(_manifest.description))
                        EditorGUILayout.LabelField(_manifest.description, EditorStyles.wordWrappedMiniLabel);
                    EditorGUILayout.LabelField("Avatar", _manifest.avatarId);
                    if (!string.IsNullOrEmpty(_manifest.makerDisplayName))
                        EditorGUILayout.LabelField("Made by", _manifest.makerDisplayName);
                    EditorGUILayout.LabelField("Built with", "Unity " + _manifest.unityVersion);
                    foreach (var f in _manifest.files)
                    {
                        string support = HandoffUploader.CanBuildFor(f.platform) ? "" : "  (needs build support installed)";
                        EditorGUILayout.LabelField(HandoffPlatforms.Label(f.platform), $"{f.size / (1024f * 1024f):0.00} MiB{support}");
                    }
                    if (_manifest.hasThumbnail) EditorGUILayout.LabelField("Thumbnail", "Yes");
                    if (!string.IsNullOrEmpty(_manifest.note))
                        EditorGUILayout.HelpBox("From your maker: " + _manifest.note, MessageType.None);
                }

                string blocker = UploadBlocker();
                if (blocker != null) EditorGUILayout.HelpBox(blocker, MessageType.Warning);
                else if (!string.IsNullOrEmpty(_ownerCheck)) EditorGUILayout.HelpBox(_ownerCheck, _ownerOk ? MessageType.Info : MessageType.Warning);

                using (new EditorGUI.DisabledScope(running || blocker != null || !_ownerOk))
                {
                    if (GUILayout.Button("Upload to my avatar", GUILayout.Height(30)))
                    {
                        var manifest = _manifest;
                        string folder = _unlockedFolder;
                        Defer(() =>
                        {
                            _uploadStatus = "";
                            try { HandoffUploader.Start(manifest, folder); }
                            catch (Exception ex) { _uploadStatus = ex.Message; _uploadStatusType = MessageType.Error; }
                        });
                    }
                }
            }

            if (running || !string.IsNullOrEmpty(HandoffUploader.Status))
            {
                EditorGUILayout.Space(6);
                var r = EditorGUILayout.GetControlRect(GUILayout.Height(20));
                EditorGUI.ProgressBar(r, HandoffUploader.Progress, running ? "Uploading..." : "");
                EditorGUILayout.HelpBox(HandoffUploader.Status, HandoffUploader.StatusType == MessageType.None ? MessageType.Info : HandoffUploader.StatusType);
                if (running && GUILayout.Button("Cancel")) Defer(HandoffUploader.Cancel);
            }

            if (!string.IsNullOrEmpty(_uploadStatus))
                EditorGUILayout.HelpBox(_uploadStatus, _uploadStatusType);
        }

        private string UploadBlocker()
        {
            if (!APIUser.IsLoggedIn) return "Log in to the VRChat SDK panel first.";
            string mine = HandoffPackage.UnityMajorMinor(Application.unityVersion);
            string theirs = HandoffPackage.UnityMajorMinor(_manifest.unityVersion);
            if (mine != theirs)
                return $"This avatar was built with Unity {_manifest.unityVersion}, but this project is on Unity {Application.unityVersion}. " +
                       $"Upload it from a Unity {theirs} project instead, or VRChat won't load it properly.";
            var missing = _manifest.files.Where(f => !HandoffUploader.CanBuildFor(f.platform)).Select(f => HandoffPlatforms.Label(f.platform)).ToList();
            if (missing.Count > 0)
                return $"You need {string.Join(" and ", missing)} build support for this Unity version. " +
                       "Add it in Unity Hub under Installs > Add modules.";
            return null;
        }

        private void Unlock()
        {
            _manifest = null;
            _ownerOk = false;
            _ownerCheck = "";
            try
            {
                EditorUtility.DisplayProgressBar("Avatar Receiver", "Unlocking...", 0.5f);
                string folder = Path.Combine(ReceiverPaths.WorkFolder, "Unlocked");
                _manifest = HandoffPackage.Unlock(_handoffPath, _unlockPassword, folder);
                _unlockedFolder = folder;
                _uploadStatus = "";
                _ = CheckOwner(_manifest.avatarId);
            }
            catch (HandoffUnlockException ex)
            {
                _uploadStatus = ex.Message;
                _uploadStatusType = MessageType.Error;
            }
            catch (Exception ex)
            {
                _uploadStatus = $"Couldn't open the handoff file: {ex.Message}";
                _uploadStatusType = MessageType.Error;
            }
            finally
            {
                EditorUtility.ClearProgressBar();
            }
        }

        private async Task CheckOwner(string avatarId)
        {
            _ownerCheck = "Checking the avatar is on your account...";
            Repaint();
            try
            {
                var avatar = await VRCApi.GetAvatar(avatarId, true);
                _ownerOk = avatar.AuthorId == APIUser.CurrentUser?.id;
                _ownerCheck = _ownerOk
                    ? $"This goes on your avatar \"{avatar.Name}\" and replaces what's on it now."
                    : "This avatar isn't on the account you're logged in with. Log in with the account you made the request on.";
            }
            catch (Exception ex)
            {
                _ownerOk = false;
                _ownerCheck = $"Couldn't find the avatar on your account ({ex.Message}).";
            }
            Repaint();
        }
    }
}
