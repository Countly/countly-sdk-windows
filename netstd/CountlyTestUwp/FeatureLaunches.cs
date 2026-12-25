using System;
using System.Collections.Generic;
using System.IO;
using System.IO.IsolatedStorage;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using CountlySDK;
using CountlySDK.Entities;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Windows.Storage;
using static CountlySDK.CountlyCommon.CountlyBase;

namespace CountlyTestUwp
{
    /// <summary>
    /// The SDK feature scenarios, one per app launch. Persistence is only proven when a later launch reads what an
    /// earlier one stored, so the CI job runs "offline" (server unreachable), then "online", then "backend".
    /// </summary>
    internal static class FeatureLaunches
    {
        private const string AppKey = "uwp-test-app-key";
        private const string MainFolder = "countly-uwp";
        private const string BackendFolder = "countly-uwp-backend";
        private const string UserName = "UwpTester";
        private const string BackendDevice = "uwp-backend-device";
        private static readonly string[] OfflineMarkers = { "uwp_event", "uwp_view", "uwp_error", UserName };
        private static readonly List<string> storageErrors = new List<string>();

        /// <summary>
        /// Runs the launch named by the activation arguments "&lt;launch&gt; &lt;server URL&gt;" and finishes its result file.
        /// </summary>
        internal static async Task Run(string arguments)
        {
            string[] parts = (arguments ?? "").Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            string launch = parts.Length > 0 ? parts[0] : "none";
            Results.Start(launch);
            try {
                if (parts.Length != 2) {
                    Results.Fail(launch, "expected the arguments <launch> <server URL>, got: " + arguments);
                } else if (launch == "offline") {
                    await OfflineLaunch(parts[1]);
                } else if (launch == "online") {
                    await OnlineLaunch(parts[1]);
                } else if (launch == "backend") {
                    await BackendLaunch(parts[1]);
                } else {
                    Results.Fail(launch, "unknown launch");
                }
            } catch (Exception ex) {
                Results.Fail(launch, "threw " + ex);
            } finally {
                Results.Finish();
            }
        }

        /// <summary>
        /// First launch, server unreachable: records an event, a view, a crash and user details, which the SDK
        /// has to store, and checks that it stores them as XML.
        /// </summary>
        private static async Task OfflineLaunch(string serverUrl)
        {
            ClearStoredState();
            Results.Info("RuntimeFeature.IsDynamicCodeSupported, read by name: " + DynamicCodeSupported());
            await Countly.Instance.Init(Config(MainFolder, serverUrl));
            string deviceId = await Countly.GetDeviceId();
            Results.Check("init", "the SDK starts and generates a device ID", !string.IsNullOrEmpty(deviceId), deviceId);

            await Countly.Instance.SessionBegin();

            Segmentation segmentation = new Segmentation();
            segmentation.Add("source", "uwp");
            segmentation.Add("level", 3);
            segmentation.Add("tags", new[] { "a", "b" });
            await Countly.RecordEvent("uwp_event", 3, 4.5, 1.5, segmentation);

            Segmentation viewSegmentation = new Segmentation();
            viewSegmentation.Add("screen", "main");
            await Countly.Instance.RecordView("uwp_view", viewSegmentation);

            Countly.Instance.AddCrashBreadCrumb("uwp_breadcrumb");
            await Countly.RecordException("uwp_error", "uwp stack", new Dictionary<string, string> { { "build", "uwp" } }, false);

            Countly.UserDetails.Name = UserName;
            Countly.UserDetails.Email = "uwp@example.com";
            Countly.UserDetails.Custom.Add("plan", "free");
            Countly.UserDetails.Save();

            string missing = await WaitForStoredText(MainFolder, OfflineMarkers);
            Results.Check("persistence", "the event, view, crash and user details are stored", missing.Length == 0, "missing " + missing);
            CheckXmlStorage(MainFolder);

            File.WriteAllText(DeviceIdPath(), deviceId ?? "");
        }

        /// <summary>
        /// Second launch, server reachable: everything the first launch stored must arrive intact, sent with the
        /// device ID the first launch generated.
        /// </summary>
        private static async Task OnlineLaunch(string serverUrl)
        {
            string offlineDeviceId = File.ReadAllText(DeviceIdPath());
            ReceivedRequests server = new ReceivedRequests(serverUrl);
            await server.Clear();

            await Countly.Instance.Init(Config(MainFolder, serverUrl));
            Results.Check("persistence", "user details survive a restart", Countly.UserDetails.Name == UserName && Countly.UserDetails.Email == "uwp@example.com", Countly.UserDetails.Name);
            string deviceId = await Countly.GetDeviceId();
            Results.Check("persistence", "the device ID survives a restart", deviceId == offlineDeviceId, deviceId + " vs " + offlineDeviceId);
            await Countly.Instance.AttemptToSendStoredRequests();

            JObject begin = await server.WaitFor(r => ReceivedRequests.Get(r, "begin_session") == "1");
            Results.Check("sessions", "the stored begin_session arrives with the first launch's device ID", begin != null && ReceivedRequests.Get(begin, "device_id") == offlineDeviceId, begin?.ToString(Formatting.None));

            JObject customEvent = await server.WaitForEvent("uwp_event");
            Results.Check("events", "event key, count, sum, dur and segmentation", customEvent != null && (int?)customEvent["count"] == 3 && (double?)customEvent["sum"] == 4.5 && (double?)customEvent["dur"] == 1.5 && (string)customEvent["segmentation"]?["source"] == "uwp", customEvent?.ToString(Formatting.None));

            JToken tags = customEvent?["segmentation"]?["tags"];
            Results.Check("events", "numbers and lists in the segmentation keep their type", customEvent?["segmentation"]?["level"]?.Type == JTokenType.Integer && tags?.Type == JTokenType.Array && (string)tags[1] == "b", customEvent?.ToString(Formatting.None));

            JObject view = await server.WaitForEvent("[CLY]_view", "uwp_view");
            Results.Check("views", "view name and segmentation", view != null && (string)view["segmentation"]?["screen"] == "main", view?.ToString(Formatting.None));

            JObject crashRequest = await server.WaitFor(r => Has(ReceivedRequests.Get(r, "crash"), "uwp_error"));
            JObject crash = crashRequest == null ? null : (JObject)ReceivedRequests.Parse(ReceivedRequests.Get(crashRequest, "crash"));
            Results.Check("crashes", "crash name, stack, custom info and breadcrumb", crash != null && (string)crash["_name"] == "uwp_error" && (string)crash["_error"] == "uwp stack" && (string)crash["_custom"]?["build"] == "uwp" && Has((string)crash["_logs"], "uwp_breadcrumb"), crash?.ToString(Formatting.None));

            JObject userRequest = await server.WaitFor(r => Has(ReceivedRequests.Get(r, "user_details"), UserName));
            JObject user = userRequest == null ? null : (JObject)ReceivedRequests.Parse(ReceivedRequests.Get(userRequest, "user_details"));
            Results.Check("user profiles", "name, email and custom property", user != null && (string)user["name"] == UserName && (string)user["email"] == "uwp@example.com" && (string)user["custom"]?["plan"] == "free", user?.ToString(Formatting.None));

            CheckXmlStorage(MainFolder);
        }

        /// <summary>
        /// Third launch, backend mode: an event recorded for a named device is sent for that device.
        /// </summary>
        private static async Task BackendLaunch(string serverUrl)
        {
            ReceivedRequests server = new ReceivedRequests(serverUrl);
            await server.Clear();
            CountlyConfig config = Config(BackendFolder, serverUrl);
            config.EnableBackendMode();
            config.SetEventQueueSizeToSend(1);
            config.SetBackendModeAppEQSizeToSend(1);
            await Countly.Instance.Init(config);

            Segmentation segmentation = new Segmentation();
            segmentation.Add("tier", "gold");
            Countly.Instance.BackendMode().RecordEvent(BackendDevice, eventKey: "uwp_backend_event", eventCount: 2, eventSum: 7, segmentations: segmentation);

            JObject request = await server.WaitFor(r => ReceivedRequests.FindEvent(r, "uwp_backend_event", null) != null);
            JObject backendEvent = request == null ? null : ReceivedRequests.FindEvent(request, "uwp_backend_event", null);
            Results.Check("backend mode", "event for the named device", backendEvent != null && ReceivedRequests.Get(request, "device_id") == BackendDevice && (int?)backendEvent["count"] == 2 && (string)backendEvent["segmentation"]?["tier"] == "gold", request?.ToString(Formatting.None));
            CheckNoStorageErrors();
        }

        /// <summary>
        /// Returns the SDK configuration every launch shares: the app key, storage folder and server, and a log
        /// listener that collects storage errors.
        /// </summary>
        private static CountlyConfig Config(string folder, string serverUrl)
        {
            return new CountlyConfig {
                serverUrl = serverUrl,
                appKey = AppKey,
                appVersion = "1.0-uwp",
                sdkFolderName = folder,
                LogListener = (message, level) => {
                    if (level == LogLevel.ERROR && message.Contains("[StorageNetStd]")) {
                        lock (storageErrors) {
                            storageErrors.Add(message);
                        }
                    }
                },
            };
        }

        /// <summary>
        /// Checks that the SDK stored its state as XML files and wrote no JSON file, and that no storage error was logged.
        /// </summary>
        private static void CheckXmlStorage(string folder)
        {
            string[] files;
            using (IsolatedStorageFile store = IsolatedStorageFile.GetUserStoreForAssembly()) {
                files = StoredFileNames(store, folder);
            }
            string listing = string.Join(", ", files);
            Results.Info("stored files in " + folder + ": " + listing);
            Results.Check("storage format", "device ID and request queue are stored as XML", files.Contains("device.xml") && files.Contains("storedRequests.xml"), listing);
            Results.Check("storage format", "no JSON file is stored", !files.Any(f => f.EndsWith(".json", StringComparison.OrdinalIgnoreCase)), listing);
            CheckNoStorageErrors();
        }

        /// <summary>
        /// Checks that the SDK logged no storage error so far.
        /// </summary>
        private static void CheckNoStorageErrors()
        {
            lock (storageErrors) {
                Results.Check("storage", "no storage error is logged", storageErrors.Count == 0, string.Join(" | ", storageErrors));
            }
        }

        /// <summary>
        /// Waits until the SDK's stored files contain every marker, and returns the markers still missing after the timeout.
        /// </summary>
        private static async Task<string> WaitForStoredText(string folder, string[] markers, int timeoutMs = 15000)
        {
            DateTime deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
            while (true) {
                string text = StoredText(folder);
                string[] missing = markers.Where(m => !text.Contains(m)).ToArray();
                if (missing.Length == 0 || DateTime.UtcNow >= deadline) {
                    return string.Join(", ", missing);
                }
                await Task.Delay(200);
            }
        }

        /// <summary>
        /// Returns the names of the files the SDK stored in its folder of the isolated storage the SDK uses.
        /// </summary>
        private static string[] StoredFileNames(IsolatedStorageFile store, string folder)
        {
            return store.DirectoryExists(folder) ? store.GetFileNames(Path.Combine(folder, "*")) : new string[0];
        }

        /// <summary>
        /// Returns the text of every file the SDK stored in its folder. A file the SDK is writing at that moment is skipped.
        /// </summary>
        private static string StoredText(string folder)
        {
            StringBuilder text = new StringBuilder();
            using (IsolatedStorageFile store = IsolatedStorageFile.GetUserStoreForAssembly()) {
                foreach (string name in StoredFileNames(store, folder)) {
                    try {
                        using (IsolatedStorageFileStream stream = store.OpenFile(Path.Combine(folder, name), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) {
                            using (StreamReader reader = new StreamReader(stream)) {
                                text.Append(reader.ReadToEnd());
                            }
                        }
                    } catch (Exception ex) when (ex is IOException || ex is IsolatedStorageException) {
                        // The SDK is writing the file; the caller reads it again on its next poll.
                    }
                }
            }
            return text.ToString();
        }

        /// <summary>
        /// Deletes what an earlier run of the launches stored, so every check reads only what this run stored.
        /// </summary>
        private static void ClearStoredState()
        {
            using (IsolatedStorageFile store = IsolatedStorageFile.GetUserStoreForAssembly()) {
                foreach (string folder in new[] { MainFolder, BackendFolder }) {
                    foreach (string name in StoredFileNames(store, folder)) {
                        store.DeleteFile(Path.Combine(folder, name));
                    }
                    if (store.DirectoryExists(folder)) {
                        store.DeleteDirectory(folder);
                    }
                }
            }
            File.Delete(DeviceIdPath());
        }

        /// <summary>
        /// Returns the file where the first launch leaves its device ID for the second launch.
        /// </summary>
        private static string DeviceIdPath()
        {
            return Path.Combine(ApplicationData.Current.LocalFolder.Path, "offline-device-id.txt");
        }

        /// <summary>
        /// Returns what the SDK's storage format check reads: RuntimeFeature.IsDynamicCodeSupported, looked up by name.
        /// </summary>
        private static string DynamicCodeSupported()
        {
            try {
                Type runtimeFeature = Type.GetType("System.Runtime.CompilerServices.RuntimeFeature");
                PropertyInfo property = runtimeFeature?.GetProperty("IsDynamicCodeSupported", BindingFlags.Public | BindingFlags.Static);
                return property == null ? "not found" : Convert.ToString(property.GetValue(null));
            } catch (Exception ex) {
                return "lookup threw " + ex.GetType().Name;
            }
        }

        /// <summary>
        /// Returns whether the text contains the fragment.
        /// </summary>
        private static bool Has(string text, string fragment)
        {
            return text != null && text.Contains(fragment);
        }
    }
}
