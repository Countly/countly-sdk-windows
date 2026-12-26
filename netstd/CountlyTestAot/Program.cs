using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using CountlySDK;
using CountlySDK.CountlyCommon;
using CountlySDK.Entities;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using static CountlySDK.CountlyCommon.CountlyBase;

namespace CountlyTestAot
{
    /// <summary>
    /// Runs the SDK feature scenarios as a Native AOT executable. With no arguments it runs every launch as a
    /// child process, because persistence is only proven when a later process reads what an earlier one stored.
    /// </summary>
    internal static class Program
    {
        private const string AppKey = "aot-test-app-key";
        private const string PurchasedAt = "2024-05-01T10:00:00.1234567Z";
        private const int LaunchTimeoutMs = 180000;
        private static int failures;

        /// <summary>
        /// Runs every launch in order (no arguments), or one launch (launch name, storage folder, state file).
        /// </summary>
        private static async Task<int> Main(string[] args)
        {
            if (args.Length == 0) {
                return RunAllLaunches();
            }

            string launch = args[0];
            string folder = args[1];
            string stateFile = args[2];
            try {
                switch (launch) {
                    case "offline":
                        await OfflineLaunch(folder, stateFile);
                        break;
                    case "online":
                        await OnlineLaunch(folder, stateFile);
                        break;
                    case "consent":
                        await ConsentLaunch(folder);
                        break;
                    case "backend":
                        await BackendLaunch(folder);
                        break;
                    default:
                        Fail(launch, "unknown launch");
                        break;
                }
            } catch (Exception ex) {
                Fail(launch, "threw " + ex.GetType().Name + ": " + ex.Message);
            }
            return failures;
        }

        /// <summary>
        /// Starts each launch as a child of this executable and reports the overall result.
        /// </summary>
        private static int RunAllLaunches()
        {
            string runId = Guid.NewGuid().ToString("N").Substring(0, 8);
            string folder = "countly-aot-" + runId;
            string stateFile = Path.Combine(Path.GetTempPath(), "countly-aot-" + runId + ".state");
            string[] launches = { "offline", "online", "consent", "backend" };

            int failedLaunches = 0;
            foreach (string launch in launches) {
                ProcessStartInfo start = new ProcessStartInfo(Environment.ProcessPath) { UseShellExecute = false };
                start.ArgumentList.Add(launch);
                start.ArgumentList.Add(launch == "consent" || launch == "backend" ? folder + "-" + launch : folder);
                start.ArgumentList.Add(stateFile);

                Console.WriteLine("=== launch: " + launch);
                using (Process child = Process.Start(start)) {
                    if (!child.WaitForExit(LaunchTimeoutMs)) {
                        child.Kill();
                        child.WaitForExit();
                        failedLaunches++;
                        Console.WriteLine("=== launch " + launch + " FAILED (no exit within " + LaunchTimeoutMs / 1000 + " s, killed)");
                    } else if (child.ExitCode != 0) {
                        failedLaunches++;
                        Console.WriteLine("=== launch " + launch + " FAILED (exit code " + child.ExitCode + ")");
                    }
                }
            }

            File.Delete(stateFile);
            Console.WriteLine(failedLaunches == 0 ? "ALL LAUNCHES PASSED" : failedLaunches + " LAUNCH(ES) FAILED");
            return failedLaunches == 0 ? 0 : 1;
        }

        /// <summary>
        /// First launch, server unreachable: records data from every core feature so that it has to be persisted.
        /// </summary>
        private static async Task OfflineLaunch(string folder, string stateFile)
        {
            await Countly.Instance.Init(Config(folder, "http://127.0.0.1:" + StandInServer.FreePort()));

            await Countly.Instance.SessionBegin();

            Segmentation segmentation = new Segmentation();
            segmentation.Add("source", "aot");
            segmentation.Add("purchased_at", PurchasedAt);
            segmentation.Add("level", 3);
            segmentation.Add("tags", new[] { "new", PurchasedAt });
            await Countly.RecordEvent("aot_event", 3, 4.5, 1.5, segmentation);

            Countly.Instance.StartEvent("aot_timed");
            await Task.Delay(1100);
            await Countly.Instance.EndEvent("aot_timed");

            Segmentation viewSegmentation = new Segmentation();
            viewSegmentation.Add("screen", "main");
            await Countly.Instance.RecordView("aot_view", viewSegmentation);

            Countly.AddBreadCrumb("aot_breadcrumb");
            await Countly.RecordException("aot_error", "aot stack", new Dictionary<string, string> { { "build", "aot" } }, false);

            Countly.UserDetails.Name = "AOT Tester";
            Countly.UserDetails.Email = "aot@example.com";
            Countly.UserDetails.Custom.Add("plan", "free");
            Countly.UserDetails.Save();

            await Countly.Instance.SetLocation("41.0,29.0", null, "TR", "Istanbul");
            await Task.Delay(1000);

            string deviceId = await Countly.GetDeviceId();
            Check("offline", "a device ID is generated", !string.IsNullOrEmpty(deviceId), deviceId);
            File.WriteAllText(stateFile, deviceId ?? "");
        }

        /// <summary>
        /// Second launch, server reachable: everything stored by the first launch must arrive intact,
        /// then the network features run against the stand-in server.
        /// </summary>
        private static async Task OnlineLaunch(string folder, string stateFile)
        {
            string offlineDeviceId = File.ReadAllText(stateFile);
            using (StandInServer server = new StandInServer()) {
                await Countly.Instance.Init(Config(folder, server.Url));
                Check("persistence", "user details survive a restart", Countly.UserDetails.Name == "AOT Tester" && Countly.UserDetails.Email == "aot@example.com", Countly.UserDetails.Name);
                await Countly.Instance.AttemptToSendStoredRequests();

                string deviceId = await Countly.GetDeviceId();
                Check("persistence", "the device ID survives a restart", deviceId == offlineDeviceId, deviceId + " vs " + offlineDeviceId);

                CapturedRequest begin = server.WaitFor(r => r.Get("begin_session") == "1");
                Check("sessions", "begin_session arrives with metrics", begin != null && Has(begin.Get("metrics"), "_app_version"), begin?.Get("metrics"));
                Check("sessions", "stored requests keep the device ID", begin != null && begin.Get("device_id") == offlineDeviceId, begin?.Get("device_id"));

                JObject customEvent = WaitForEvent(server, "aot_event");
                Check("events", "event key, count, sum, dur", customEvent != null && (int)customEvent["count"] == 3 && (double)customEvent["sum"] == 4.5 && (double)customEvent["dur"] == 1.5, customEvent?.ToString());
                Check("events", "event segmentation, date-like values unchanged", customEvent != null && (string)customEvent["segmentation"]?["source"] == "aot" && (string)customEvent["segmentation"]?["purchased_at"] == PurchasedAt, customEvent?.ToString());

                JToken tags = customEvent?["segmentation"]?["tags"];
                Check("events", "numbers and lists in the segmentation keep their type", customEvent?["segmentation"]?["level"]?.Type == JTokenType.Integer && tags?.Type == JTokenType.Array && (string)tags[1] == PurchasedAt, customEvent?.ToString());

                JObject timed = WaitForEvent(server, "aot_timed");
                Check("timed events", "timed event has a duration", timed != null && (double?)timed["dur"] >= 1, timed?.ToString());

                JObject view = WaitForEvent(server, "[CLY]_view");
                Check("views", "view name and segmentation", view != null && (string)view["segmentation"]?["name"] == "aot_view" && (string)view["segmentation"]?["screen"] == "main", view?.ToString());

                CapturedRequest crashRequest = server.WaitFor(r => Has(r.Get("crash"), "aot_error"));
                JObject crash = crashRequest == null ? null : (JObject)Parse(crashRequest.Get("crash"));
                Check("crashes", "crash name and stack", crash != null && (string)crash["_name"] == "aot_error" && (string)crash["_error"] == "aot stack", crash?.ToString());
                Check("crashes", "crash custom info and breadcrumb", crash != null && (string)crash["_custom"]?["build"] == "aot" && Has((string)crash["_logs"], "aot_breadcrumb"), crash?.ToString());

                CapturedRequest userRequest = server.WaitFor(r => Has(r.Get("user_details"), "AOT Tester"));
                JObject user = userRequest == null ? null : (JObject)Parse(userRequest.Get("user_details"));
                Check("user profiles", "name, email and custom property", user != null && (string)user["email"] == "aot@example.com" && (string)user["custom"]?["plan"] == "free", user?.ToString());

                CapturedRequest location = server.WaitFor(r => r.Get("location") == "41.0,29.0");
                Check("location", "location, country and city", location != null && location.Get("country_code") == "TR" && location.Get("city") == "Istanbul", location == null ? null : string.Join("&", location.Params.Select(p => p.Key + "=" + p.Value)));

                await Countly.Instance.RemoteConfig().DownloadKeys();
                IDictionary<string, RCData> values = Countly.Instance.RemoteConfig().GetValues();
                Check("remote config", "downloaded values are readable", values != null && values.ContainsKey("color") && (string)values["color"].Value == "red", values == null ? null : string.Join(",", values.Keys));

                CountlyFeedbackWidget[] widgets = await Countly.Instance.Feedback().GetAvailableFeedbackWidgets();
                Check("feedback", "widget list is parsed", widgets != null && widgets.Length == 1 && widgets[0].widgetId == "aot-widget" && widgets[0].type == FeedbackWidgetType.nps, widgets == null ? null : widgets.Length.ToString());
                if (widgets != null && widgets.Length == 1) {
                    JObject widgetData = await Countly.Instance.Feedback().GetFeedbackWidgetData(widgets[0]);
                    Check("feedback", "widget data is parsed", widgetData != null && (string)widgetData["_id"] == "aot-widget", widgetData?.ToString());
                    await Countly.Instance.Feedback().ReportFeedbackWidgetManually(widgets[0], widgetData, new Dictionary<string, object> { { "rating", 9 } });
                    JObject npsEvent = WaitForEvent(server, "[CLY]_nps");
                    Check("feedback", "widget result is reported", npsEvent != null && (string)npsEvent["segmentation"]?["widget_id"] == "aot-widget", npsEvent?.ToString());
                }

                await Countly.Instance.ChangeDeviceId("aot-merged-device", true);
                CapturedRequest merge = server.WaitFor(r => r.Get("old_device_id") == offlineDeviceId);
                Check("device ID", "change with merge sends old_device_id", merge != null && merge.Get("device_id") == "aot-merged-device", merge?.Get("device_id"));

                await Countly.Instance.SessionBegin();
                await Countly.Instance.SessionEnd();
                CapturedRequest end = server.WaitFor(r => r.Get("end_session") == "1");
                Check("sessions", "end_session arrives", end != null, null);
            }
        }

        /// <summary>
        /// Consent launch: only the features with consent may send data.
        /// </summary>
        private static async Task ConsentLaunch(string folder)
        {
            using (StandInServer server = new StandInServer()) {
                CountlyConfig config = Config(folder, server.Url);
                config.consentRequired = true;
                config.givenConsent = new Dictionary<ConsentFeatures, bool> { { ConsentFeatures.Events, true } };
                await Countly.Instance.Init(config);

                await Countly.Instance.RecordView("aot_view_without_consent");
                await Countly.RecordEvent("aot_consented_event");
                await Countly.Instance.SetConsent(new Dictionary<ConsentFeatures, bool> { { ConsentFeatures.Views, true } });
                await Countly.Instance.RecordView("aot_view_with_consent");
                await Countly.Instance.AttemptToSendStoredRequests();

                CapturedRequest consent = server.WaitFor(r => Has(r.Get("consent"), "\"views\":true"));
                Check("consent", "consent changes are sent", consent != null, consent?.Get("consent"));
                Check("consent", "event with consent is sent", WaitForEvent(server, "aot_consented_event") != null, null);
                JObject consentedView = WaitForView(server, "aot_view_with_consent");
                JObject blockedView = WaitForView(server, "aot_view_without_consent", 2000);
                Check("consent", "view is sent only after consent", consentedView != null && blockedView == null, null);
            }
        }

        /// <summary>
        /// Backend-mode launch: the server-side API sends each call for the device it names.
        /// </summary>
        private static async Task BackendLaunch(string folder)
        {
            using (StandInServer server = new StandInServer()) {
                CountlyConfig config = Config(folder, server.Url);
                config.EnableBackendMode();
                config.SetEventQueueSizeToSend(1);
                config.SetBackendModeAppEQSizeToSend(1);
                await Countly.Instance.Init(config);

                Segmentation segmentation = new Segmentation();
                segmentation.Add("tier", "gold");
                Countly.Instance.BackendMode().RecordEvent("backend-device", eventKey: "aot_backend_event", eventCount: 2, eventSum: 7, segmentations: segmentation);
                Countly.Instance.BackendMode().RecordException("backend-device", "aot_backend_error", "backend stack");
                Countly.Instance.BackendMode().RecordUserProperties("backend-device", new Dictionary<string, object> { { "name", "Backend User" }, { "level", 3 } });
                Countly.Instance.BackendMode().StartView("backend-device", "aot_backend_view");
                Countly.Instance.BackendMode().ChangeDeviceIdWithMerge("backend-device-2", "backend-device");
                Countly.Instance.BackendMode().RecordDirectRequest("backend-device", new Dictionary<string, string> { { "aot_direct", "1" } });

                JObject backendEvent = WaitForEvent(server, "aot_backend_event");
                Check("backend mode", "event for the named device", backendEvent != null && (int)backendEvent["count"] == 2 && (string)backendEvent["segmentation"]?["tier"] == "gold", backendEvent?.ToString());
                CapturedRequest crash = server.WaitFor(r => Has(r.Get("crash"), "aot_backend_error"));
                Check("backend mode", "crash for the named device", crash != null && crash.Get("device_id") == "backend-device", crash?.Get("device_id"));
                CapturedRequest user = server.WaitFor(r => Has(r.Get("user_details"), "Backend User"));
                Check("backend mode", "user properties", user != null && Has(user.Get("user_details"), "level"), user?.Get("user_details"));
                Check("backend mode", "view", WaitForView(server, "aot_backend_view") != null, null);
                Check("backend mode", "device ID merge", server.WaitFor(r => r.Get("old_device_id") == "backend-device" && r.Get("device_id") == "backend-device-2") != null, null);
                CapturedRequest direct = server.WaitFor(r => r.Get("aot_direct") == "1", 3000);
                if (direct == null) {
                    // A request queued while another upload runs is sent by the next upload trigger.
                    await Countly.Instance.AttemptToSendStoredRequests();
                    direct = server.WaitFor(r => r.Get("aot_direct") == "1");
                }
                Check("backend mode", "direct request", direct != null, null);
            }
        }

        /// <summary>
        /// Returns the SDK configuration every launch shares: the app key, storage folder and server.
        /// </summary>
        private static CountlyConfig Config(string folder, string serverUrl)
        {
            return new CountlyConfig {
                serverUrl = serverUrl,
                appKey = AppKey,
                appVersion = "1.0-aot",
                sdkFolderName = folder,
            };
        }

        /// <summary>
        /// Waits for an event with the given key in any received events parameter and returns it.
        /// </summary>
        private static JObject WaitForEvent(StandInServer server, string key, int timeoutMs = 15000)
        {
            return WaitForMatch(server, r => FindEvent(r, key, null), timeoutMs);
        }

        /// <summary>
        /// Waits for a view event with the given view name and returns it.
        /// </summary>
        private static JObject WaitForView(StandInServer server, string name, int timeoutMs = 15000)
        {
            return WaitForMatch(server, r => FindEvent(r, "[CLY]_view", name), timeoutMs);
        }

        /// <summary>
        /// Waits for a request in which the finder locates an event, and returns that event, or null after the timeout.
        /// </summary>
        private static JObject WaitForMatch(StandInServer server, Func<CapturedRequest, JObject> find, int timeoutMs)
        {
            CapturedRequest request = server.WaitFor(r => find(r) != null, timeoutMs);
            return request == null ? null : find(request);
        }

        /// <summary>
        /// Returns the event with the given key (and view name, when given) from one request, or null.
        /// </summary>
        private static JObject FindEvent(CapturedRequest request, string key, string viewName)
        {
            string events = request.Get("events");
            if (string.IsNullOrEmpty(events) || !events.TrimStart().StartsWith("[", StringComparison.Ordinal)) {
                return null;
            }
            foreach (JToken token in (JArray)Parse(events)) {
                if (token is JObject candidate && (string)candidate["key"] == key) {
                    if (viewName == null || (string)candidate["segmentation"]?["name"] == viewName) {
                        return candidate;
                    }
                }
            }
            return null;
        }

        /// <summary>
        /// Parses JSON from a request and keeps date-like strings as the SDK sent them.
        /// </summary>
        private static JToken Parse(string json)
        {
            using (JsonTextReader reader = new JsonTextReader(new StringReader(json)) { DateParseHandling = DateParseHandling.None }) {
                return JToken.ReadFrom(reader);
            }
        }

        /// <summary>
        /// Returns whether the text contains the fragment.
        /// </summary>
        private static bool Has(string text, string fragment)
        {
            return text != null && text.Contains(fragment);
        }

        /// <summary>
        /// Prints one result line and counts a failure.
        /// </summary>
        private static void Check(string feature, string expectation, bool passed, string actual)
        {
            if (passed) {
                Console.WriteLine("[PASS] " + feature + ": " + expectation);
            } else {
                Fail(feature, expectation + " (got: " + (actual ?? "nothing") + ")");
            }
        }

        /// <summary>
        /// Prints a failure line and counts it.
        /// </summary>
        private static void Fail(string feature, string detail)
        {
            failures++;
            Console.WriteLine("[FAIL] " + feature + ": " + detail);
        }
    }
}
