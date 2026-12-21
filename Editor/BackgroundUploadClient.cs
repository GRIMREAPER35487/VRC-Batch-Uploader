// Uploads a built avatar to VRChat without needing Unity's main thread, so it keeps going while the
// next outfit builds. The SDK's own upload (VRCApi) can't do that: before every request it writes
// the server setting to EditorPrefs, and its upload reads EditorPrefs and Unity's temp-folder path,
// all of which Unity only allows on the main thread.
//
// This sends the same requests, in the same order and with the same headers, as the SDK's
// VRCApi.UpdateAvatarInfo / UpdateAvatarBundle (com.vrchat.base VRCApi.cs, SDK 3.11): file record,
// new version, file and signature (single or multipart), then the avatar's asset URL. It reuses the
// SDK's own pieces where they are thread-safe: request headers, JSON settings, data types, the file
// MD5, the signature, and its send-buffer speed-up. Everything Unity-only is read once on the main
// thread by Capture(). The login cookie is only ever sent to VRChat's API host.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using VRC.Core;
using VRC.SDKBase.Editor.Api;

namespace Synthos.BatchUploader
{
    internal sealed class BackgroundUploadClient
    {
        private const int MultipartPartSize = 100 * 1024 * 1024;   // the SDK's MULTIPART_PART_SIZE
        private const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;

        /// <summary>Test seam: send everything to this address instead of VRChat's (a local fake server).</summary>
        internal static Uri BaseUrlOverride;
        /// <summary>Test seam: with BaseUrlOverride, the cookies and user sent instead of the real login (never read in tests).</summary>
        internal static Cookie[] TestCookies = new Cookie[0];
        internal static string TestUserId;
        /// <summary>Test seam: shortens the SDK's fixed waits (1 s, 5 s). 1 = the SDK's timing.</summary>
        internal static double WaitScale = 1.0;

        private Uri _base, _cookieHost;
        private KeyValuePair<string, string>[] _headers;
        private Cookie[] _cookies;
        private JsonSerializerSettings _json;
        private string _platform, _unityVersion, _fileNameSuffix, _sigFolder;
        private MethodInfo _md5, _signature, _increaseSendBuffer;
        private ConstructorInfo _progressContent;

        private BackgroundUploadClient() { }

        /// <summary>
        /// Reads what the requests need from Unity and the SDK. Main thread only; the client itself can
        /// then run anywhere. Throws when the SDK has changed so much that a piece can't be found, and
        /// the caller uses the SDK's own upload instead.
        /// </summary>
        public static BackgroundUploadClient Capture(string sigFolder)
        {
            var c = new BackgroundUploadClient();
            var api = typeof(VRCApi);
            RuntimeHelpers.RunClassConstructor(api.TypeHandle);

            if (BaseUrlOverride != null)
            {
                c._base = BaseUrlOverride;
            }
            else
            {
                VRCSdkControlPanel.RefreshApiUrlSetting();
                c._base = new Uri(API.GetApiUrlForEnvironment(VRCSdkControlPanel.ApiEnvironment));
            }
            c._cookieHost = new Uri($"{c._base.Scheme}://{c._base.Host}");

            var headers = api.GetField("Headers", Any)?.GetValue(null) as Dictionary<string, string>
                          ?? throw new Exception("couldn't read the SDK's request headers");
            c._headers = headers.ToArray();
            c._json = api.GetField("JSON_OPTIONS", Any)?.GetValue(null) as JsonSerializerSettings
                      ?? throw new Exception("couldn't read the SDK's JSON settings");

            var cookies = new List<Cookie>();
            if (BaseUrlOverride != null)
            {
                cookies.AddRange(TestCookies);
            }
            else
            {
                if (!ApiCredentials.IsLoaded()) ApiCredentials.Load();
                foreach (var ck in new[] { ApiCredentials.GetAuthTokenCookie(), ApiCredentials.GetTwoFactorAuthTokenCookie() })
                    if (ck != null) cookies.Add(new Cookie(ck.Name, ck.Value));
                if (cookies.Count == 0) throw new Exception("not logged in");
            }
            c._cookies = cookies.ToArray();

            c._platform = VRC.Tools.Platform;
            c._unityVersion = VRC.Tools.UnityVersion.ToString();
            // Only used when this platform has no file yet (the SDK names new files this way)
            string apiVersion = "";
            try { apiVersion = ApiAvatar.VERSION.ApiVersion.ToString(); } catch (Exception) { }
            c._fileNameSuffix = UnityEngine.Application.unityVersion + "_" + apiVersion + "_" + VRC.Tools.Platform + "_" +
                                API.GetServerEnvironmentForApiUrl();

            var tools = api.Assembly.GetType("VRC.SDKBase.Editor.Api.VRCTools") ?? throw new Exception("couldn't find VRCTools");
            c._md5 = tools.GetMethod("GetFileMD5", Any) ?? throw new Exception("couldn't find GetFileMD5");
            c._signature = tools.GetMethod("GenerateFileSignature", Any) ?? throw new Exception("couldn't find GenerateFileSignature");
            c._increaseSendBuffer = tools.GetMethod("IncreaseSendBuffer", Any);   // optional: only makes sending faster
            c._progressContent = api.Assembly.GetType("VRC.SDKBase.Editor.Api.VRCProgressContent")
                ?.GetConstructor(Any, null, new[] { typeof(HttpContent), typeof(Action<float>) }, null);   // optional

            c._sigFolder = sigFolder;
            Directory.CreateDirectory(sigFolder);
            return c;
        }

        // ------------------------------------------------------------------ avatar

        public Task<VRCAvatar> GetAvatar(string id, CancellationToken ct) =>
            Send<VRCAvatar>(HttpMethod.Get, $"avatars/{id}", null, ct);

        /// <summary>VRCApi.UpdateAvatarInfo: the same fields, the same request.</summary>
        public Task<VRCAvatar> UpdateAvatarInfo(string id, VRCAvatar data, CancellationToken ct)
        {
            var changes = new VRCAvatarChanges
            {
                Name = data.Name,
                Description = data.Description,
                Tags = data.Tags,
                ReleaseStatus = data.ReleaseStatus,
                PrimaryStyle = data.Styles.Primary ?? string.Empty,
                SecondaryStyle = data.Styles.Secondary ?? string.Empty,
            };
            return Send<VRCAvatar>(HttpMethod.Put, $"avatars/{id}", changes, ct);
        }

        /// <summary>VRCApi.UpdateAvatarBundle: uploads the file, then points the avatar at it.</summary>
        public async Task<VRCAvatar> UpdateAvatarBundle(string id, VRCAvatar data, string pathToBundle,
                                                        Action<string, float> onProgress, CancellationToken ct)
        {
            string currentAssetUrl = data.GetLatestAssetUrlForPlatform(_platform);
            string fileId = string.IsNullOrWhiteSpace(currentAssetUrl) ? "" : ApiFile.ParseFileIdFromFileAPIUrl(currentAssetUrl);
            string fileName = "Avatar - " + data.Name + " - Asset bundle - " + _fileNameSuffix;

            string newBundleUrl = await UploadFile(pathToBundle, fileId, fileName, onProgress, ct).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(newBundleUrl))
                throw new Exception("VRChat gave no address for the uploaded file.");

            var bundleUpdateRequest = new Dictionary<string, object>
            {
                { "assetUrl", newBundleUrl },
                { "platform", _platform },
                { "unityVersion", _unityVersion },
                { "assetVersion", 1 },
            };
            await Send<VRCAvatar>(HttpMethod.Put, $"avatars/{id}", bundleUpdateRequest, ct).ConfigureAwait(false);
            return await GetAvatar(id, ct).ConfigureAwait(false);
        }

        // ------------------------------------------------------------------ files (VRCApi.UploadFile)

        private enum Part { File, Signature }

        private async Task<string> UploadFile(string filename, string fileId, string friendlyName,
                                              Action<string, float> onProgress, CancellationToken ct)
        {
            string extension = Path.GetExtension(filename);
            string mimeType = MimeType(extension);
            bool creatingNewFile = fileId == "";
            VRCFile file;
            if (!creatingNewFile)
            {
                file = await Send<VRCFile>(HttpMethod.Get, "file/" + fileId, null, ct).ConfigureAwait(false);
            }
            else
            {
                file = await Send<VRCFile>(HttpMethod.Post, "file", new Dictionary<string, string>
                {
                    { "name", friendlyName }, { "mimeType", mimeType }, { "extension", extension },
                }, ct).ConfigureAwait(false);
                fileId = file.ID;
            }
            onProgress?.Invoke("Preparing for file upload...", 0f);
            if (string.IsNullOrWhiteSpace(file.ID)) throw new Exception("Failed to load file info.");

            if (file.HasQueuedOperation())
            {
                await Send<JToken>(HttpMethod.Delete, $"file/{file.ID}/{file.GetLatestVersion()}", null, ct).ConfigureAwait(false);
                await Wait(1000, ct).ConfigureAwait(false);
                file = await Send<VRCFile>(HttpMethod.Get, "file/" + fileId, null, ct).ConfigureAwait(false);
            }
            if (file.IsLatestVersionErrored())
            {
                await Send<JToken>(HttpMethod.Delete, $"file/{file.ID}/{file.GetLatestVersion()}", null, ct).ConfigureAwait(false);
                await Wait(1000, ct).ConfigureAwait(false);
                file = await Send<VRCFile>(HttpMethod.Get, "file/" + fileId, null, ct).ConfigureAwait(false);
            }

            onProgress?.Invoke("Processing file...", 0.05f);
            byte[] fileMd5 = (byte[])_md5.Invoke(null, new object[] { filename });
            string fileMd5b64 = Convert.ToBase64String(fileMd5);

            string sigPath = Path.Combine(_sigFolder, Guid.NewGuid().ToString("N") + ".sig");
            try
            {
                await ((Task)_signature.Invoke(null, new object[] { filename, sigPath })).ConfigureAwait(false);
                long sigSize = new FileInfo(sigPath).Length;
                byte[] sigMd5 = (byte[])_md5.Invoke(null, new object[] { sigPath });
                string sigMd5b64 = Convert.ToBase64String(sigMd5);
                long fullSize = new FileInfo(filename).Length;

                onProgress?.Invoke("Checking existing records...", 0.1f);
                bool isRetrying = false;
                if (file.HasExistingOrPendingVersion())
                {
                    if (string.Equals(fileMd5b64, file.Versions[file.GetLatestVersion()]?.File?.MD5 ?? ""))
                    {
                        if (!file.IsLatestVersionWaiting())
                        {
                            // The same file is already on VRChat (an earlier try got this far): use it
                            var same = file.Versions[file.GetLatestVersion()];
                            if (same.File?.Status == "complete" && same.Signature?.Status == "complete" &&
                                !string.IsNullOrWhiteSpace(same.File.URL))
                                return same.File.URL;
                            throw new Exception("This file was already uploaded");
                        }
                        isRetrying = true;
                    }
                    else if (file.IsLatestVersionWaiting())
                    {
                        await Send<JToken>(HttpMethod.Delete, $"file/{file.ID}/{file.GetLatestVersion()}", null, ct).ConfigureAwait(false);
                        await Wait(1000, ct).ConfigureAwait(false);
                        file = await Send<VRCFile>(HttpMethod.Get, "file/" + fileId, null, ct).ConfigureAwait(false);
                    }
                }

                bool versionAlreadyExists = false;
                if (isRetrying)
                {
                    var v = file.Versions[file.GetLatestVersion()];
                    bool match = fullSize == v.File.SizeInBytes && string.Equals(fileMd5b64, v.File.MD5) &&
                                 sigSize == v.Signature.SizeInBytes && string.Equals(sigMd5b64, v.Signature.MD5);
                    if (match) versionAlreadyExists = true;
                    else
                    {
                        await Send<JToken>(HttpMethod.Delete, $"file/{file.ID}/{file.GetLatestVersion()}", null, ct).ConfigureAwait(false);
                        await Wait(1000, ct).ConfigureAwait(false);
                        file = await Send<VRCFile>(HttpMethod.Get, "file/" + fileId, null, ct).ConfigureAwait(false);
                    }
                }

                if (!versionAlreadyExists)
                {
                    var updated = await Send<VRCFile>(HttpMethod.Post, $"file/{file.ID}", new Dictionary<string, object>
                    {
                        { "signatureMd5", sigMd5b64 }, { "signatureSizeInBytes", sigSize },
                        { "fileMd5", fileMd5b64 }, { "fileSizeInBytes", fullSize },
                    }, ct).ConfigureAwait(false);
                    if (string.IsNullOrWhiteSpace(updated.ID)) throw new Exception("Failed to create new file version.");
                    file = updated;
                    await Wait(1000, ct).ConfigureAwait(false);
                }

                onProgress?.Invoke("Starting file upload...", 0.15f);
                var latest = file.Versions[file.GetLatestVersion()];
                if (latest.File.Status != "waiting")
                    throw new Exception("This file was already uploaded, you should make a new build");
                if (latest.File.Category != "simple")
                    await UploadMultipart(filename, Part.File, file, (s, p) => onProgress?.Invoke(s, 0.15f + p * 0.75f), ct).ConfigureAwait(false);
                else
                    await UploadSimple(filename, Part.File, file, mimeType, fileMd5, (s, p) => onProgress?.Invoke(s, 0.15f + p * 0.75f), ct).ConfigureAwait(false);
                onProgress?.Invoke("File Uploaded!", 0.9f);

                onProgress?.Invoke("Starting signature upload...", 0.95f);
                if (latest.Signature.Status != "waiting")
                    throw new Exception("The signature was already uploaded.");
                if (latest.Signature.Category != "simple")
                    await UploadMultipart(sigPath, Part.Signature, file, (s, p) => onProgress?.Invoke(s, 0.95f + p * 0.04f), ct).ConfigureAwait(false);
                else
                    await UploadSimple(sigPath, Part.Signature, file, MimeType(".sig"), sigMd5, (s, p) => onProgress?.Invoke(s, 0.95f + p * 0.04f), ct).ConfigureAwait(false);
                onProgress?.Invoke("Signature Uploaded!", 0.99f);

                // The SDK pauses 1 s after each transfer, then waits a fixed 5 s and reads the record once (~8 s of
                // waiting per upload, whatever its size). Instead, read it right away and then every second until
                // VRChat says the file and signature are complete, so the avatar is never pointed at a file that's
                // still being processed. Slower checks after the first few; gives up after a minute.
                onProgress?.Invoke("Refreshing data...", 0.99f);
                for (int waited = 0; ; )
                {
                    file = await Send<VRCFile>(HttpMethod.Get, $"file/{file.ID}", null, ct).ConfigureAwait(false);
                    var v = file.Versions[file.GetLatestVersion()];
                    if (v.File?.Status == "complete" && v.Signature?.Status == "complete") break;
                    if (v.Status == "error" || v.File?.Status == "error")
                        throw new Exception("VRChat couldn't process the uploaded file.");
                    if (waited >= 60000) throw new Exception("VRChat is still processing the uploaded file after a minute.");
                    int ms = waited < 5000 ? 1000 : 5000;
                    await Wait(ms, ct).ConfigureAwait(false);
                    waited += ms;
                }
                onProgress?.Invoke("File upload finished", 1f);
                return file.Versions[file.GetLatestVersion()].File.URL;
            }
            finally
            {
                try { if (File.Exists(sigPath)) File.Delete(sigPath); } catch (Exception) { }
            }
        }

        private string MimeType(string extension)
        {
            var m = _md5.DeclaringType.GetMethod("GetMimeTypeFromExtension", Any);
            return m != null ? (string)m.Invoke(null, new object[] { extension }) : "application/x-avatar";
        }

        private string PartPath(VRCFile f, Part p) => $"file/{f.ID}/{f.GetLatestVersion()}/{p.ToString().ToLowerInvariant()}";

        private async Task UploadSimple(string filename, Part part, VRCFile file, string mimeType, byte[] md5,
                                        Action<string, float> onProgress, CancellationToken ct)
        {
            var start = await Send<JObject>(HttpMethod.Put, PartPath(file, part) + "/start", null, ct).ConfigureAwait(false);
            string url = start.Value<string>("url");
            if (string.IsNullOrWhiteSpace(url)) throw new Exception("Got an invalid upload address.");

            byte[] data = File.ReadAllBytes(filename);
            onProgress?.Invoke($"Uploading {part.ToString().ToLowerInvariant()}...", 0f);
            await SendBytes(url, data, mimeType, md5, p => onProgress?.Invoke($"Uploading {part} ({p * 100:F0}%)...", p), ct).ConfigureAwait(false);
            await Send<JToken>(HttpMethod.Put, PartPath(file, part) + "/finish", null, ct).ConfigureAwait(false);
        }

        private async Task UploadMultipart(string filename, Part part, VRCFile file,
                                           Action<string, float> onProgress, CancellationToken ct)
        {
            var status = await Send<JObject>(HttpMethod.Get, PartPath(file, part) + "/status", null, ct).ConfigureAwait(false);
            int nextPart = 1 + status.Value<int>("nextPartNumber");
            var etags = new List<string>(status.Value<JArray>("etags")?.ToObject<List<string>>() ?? new List<string>());

            using (var stream = File.OpenRead(filename))
            {
                int parts = Math.Max(1, (int)Math.Floor((float)stream.Length / MultipartPartSize));
                float perPart = 1f / parts;
                for (int n = nextPart; n <= parts; n++)
                {
                    ct.ThrowIfCancellationRequested();
                    float partStart = (float)(n - 1) / parts;
                    var start = await Send<JObject>(HttpMethod.Put, PartPath(file, part) + "/start", null, ct,
                        new Dictionary<string, string> { { "partNumber", n.ToString() } }).ConfigureAwait(false);
                    string url = start.Value<string>("url");
                    if (string.IsNullOrWhiteSpace(url)) throw new Exception("Got an invalid upload address.");

                    // Like the SDK: the last part takes the rest of the file
                    long toRead = n < parts ? MultipartPartSize : stream.Length - stream.Position;
                    var chunk = new byte[toRead];
                    int read = 0;
                    while (read < toRead)
                    {
                        int r = await stream.ReadAsync(chunk, read, (int)(toRead - read), ct).ConfigureAwait(false);
                        if (r == 0) break;
                        read += r;
                    }
                    if (read != toRead) Array.Resize(ref chunk, read);

                    onProgress?.Invoke($"Uploading {part}...", partStart);
                    var response = await SendBytes(url, chunk, null, null,
                        p => onProgress?.Invoke($"Uploading {part} ({p * 100:F0}%)...", partStart + p * perPart), ct).ConfigureAwait(false);
                    if (response.Headers.ETag != null) etags.Add(response.Headers.ETag.Tag.Trim('"', '\''));
                    await Wait(1000, ct).ConfigureAwait(false);
                }
            }
            await Send<JToken>(HttpMethod.Put, PartPath(file, part) + "/finish",
                new Dictionary<string, List<string>> { { "etags", etags } }, ct).ConfigureAwait(false);
        }

        // ------------------------------------------------------------------ HTTP (VRCApi.MakeRequest)

        private Uri BuildUrl(string requestUrl, Dictionary<string, string> query)
        {
            if (requestUrl.StartsWith("https://") || requestUrl.StartsWith("http://")) return new Uri(requestUrl);
            var b = new UriBuilder(_base);
            b.Path += requestUrl;
            if (query != null)
                b.Query = string.Join("&", query.Select(kv => Uri.EscapeDataString(kv.Key) + "=" + Uri.EscapeDataString(kv.Value)));
            return b.Uri;
        }

        private HttpClient Client(Uri url, TimeSpan timeout)
        {
            var cookies = new CookieContainer();
            // The login only goes to VRChat's API host, never to the storage addresses files are sent to
            if (url.Host == _cookieHost.Host)
                foreach (var ck in _cookies) cookies.Add(_cookieHost, new Cookie(ck.Name, ck.Value));
            var client = new HttpClient(new HttpClientHandler { CookieContainer = cookies, UseProxy = false }) { Timeout = timeout };
            foreach (var h in _headers) client.DefaultRequestHeaders.TryAddWithoutValidation(h.Key, h.Value);
            return client;
        }

        private async Task<T> Send<T>(HttpMethod method, string path, object body, CancellationToken ct,
                                      Dictionary<string, string> query = null)
        {
            var uri = BuildUrl(path, query);
            using (var request = new HttpRequestMessage(method, uri))
            {
                if (body != null)
                {
                    request.Content = new StringContent(JsonConvert.SerializeObject(body, _json));
                    request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
                }
                using (var client = Client(uri, TimeSpan.FromSeconds(30)))
                using (var result = await client.SendAsync(request, ct).ConfigureAwait(false))
                {
                    string text = result.Content != null ? await result.Content.ReadAsStringAsync().ConfigureAwait(false) : "";
                    if (!result.IsSuccessStatusCode)
                        throw new BackgroundUploadHttpException(method, uri, result.StatusCode, text);
                    if (typeof(T) == typeof(JToken) && string.IsNullOrWhiteSpace(text)) return default;
                    return JsonConvert.DeserializeObject<T>(text, _json);
                }
            }
        }

        private async Task<HttpResponseMessage> SendBytes(string url, byte[] data, string contentType, byte[] md5,
                                                          Action<float> onProgress, CancellationToken ct)
        {
            var uri = new Uri(url);
            var request = new HttpRequestMessage(HttpMethod.Put, uri);
            HttpContent content = new StreamContent(new MemoryStream(data));
            if (_progressContent != null && onProgress != null)
                content = (HttpContent)_progressContent.Invoke(new object[] { content, onProgress });
            request.Content = content;
            if (!string.IsNullOrWhiteSpace(contentType)) request.Content.Headers.ContentType = new MediaTypeHeaderValue(contentType);
            if (md5 != null) request.Content.Headers.ContentMD5 = md5;

            using (var client = Client(uri, TimeSpan.FromHours(1)))
            {
                var send = client.SendAsync(request, ct);
                if (_increaseSendBuffer != null)
                {
                    Task faster = null;
                    try { faster = (Task)_increaseSendBuffer.Invoke(null, new object[] { uri, send, ct }); } catch (Exception) { }
                    if (faster != null)
                    {
                        try { await Task.WhenAll(send, faster).ConfigureAwait(false); }
                        catch (Exception) when (send.IsCompleted && !send.IsFaulted && !send.IsCanceled) { }   // only the speed-up failed
                    }
                }
                var result = await send.ConfigureAwait(false);
                if (!result.IsSuccessStatusCode)
                {
                    string text = result.Content != null ? await result.Content.ReadAsStringAsync().ConfigureAwait(false) : "";
                    throw new BackgroundUploadHttpException(HttpMethod.Put, new Uri(uri.GetLeftPart(UriPartial.Path)), result.StatusCode, text);
                }
                return result;
            }
        }

        private static Task Wait(int ms, CancellationToken ct) =>
            Task.Delay(Math.Max(0, (int)(ms * WaitScale)), ct);
    }

    internal sealed class BackgroundUploadHttpException : Exception
    {
        public readonly HttpStatusCode Status;
        public BackgroundUploadHttpException(HttpMethod method, Uri uri, HttpStatusCode status, string body)
            : base($"VRChat answered {(int)status} {status} to {method} {uri.AbsolutePath}{(string.IsNullOrWhiteSpace(body) ? "" : ": " + Trim(body))}")
        {
            Status = status;
        }
        private static string Trim(string s) => s.Length > 300 ? s.Substring(0, 300) + "…" : s;
    }
}
