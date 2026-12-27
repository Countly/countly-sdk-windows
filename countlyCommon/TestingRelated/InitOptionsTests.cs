using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading.Tasks;
using CountlySDK;
using CountlySDK.CountlyCommon;
using CountlySDK.CountlyCommon.Entities;
using CountlySDK.CountlyCommon.Helpers;
using CountlySDK.Entities;
using CountlySDK.Helpers;
using Newtonsoft.Json.Linq;
using Xunit;
using static CountlySDK.CountlyCommon.CountlyBase;

namespace TestProject_common
{
    /// <summary>
    /// The config options for the request timeout, the request drop age and the length of the user picture, and the metrics request
    /// </summary>
    public class InitOptionsTests : IDisposable
    {
        private const long HOUR_MS = 60L * 60L * 1000L;

        private readonly List<string> warnings = new List<string>();

        /// <summary>
        /// Test setup
        /// </summary>
        public InitOptionsTests()
        {
            CountlyImpl.SetPCLStorageIfNeeded();
            Countly.Instance.HaltInternal().Wait();
            TestHelper.CleanDataFiles();
            Countly.Instance.deferUpload = false;
        }

        /// <summary>
        /// Test cleanup
        /// </summary>
        public void Dispose()
        {
            Countly.Instance.HaltInternal().Wait();
        }

        [Fact]
        /// <summary>
        /// With a drop age, only the requests that are not older go to the server. Without one, all do.
        /// </summary>
        public void SetRequestDropAgeHours_OlderRequestsAreDropped()
        {
            Assert.Equal(new[] { "recent" }, DeliveredRequests(cc => cc.SetRequestDropAgeHours(1)));
            Assert.Equal(new[] { "old", "recent" }, DeliveredRequests(cc => cc.SetRequestDropAgeHours(3)));
            Assert.Equal(new[] { "old", "recent" }, DeliveredRequests(cc => cc.SetRequestDropAgeHours(0)));
            Assert.Equal(new[] { "old", "recent" }, DeliveredRequests(cc => { }));
        }

        [Fact]
        /// <summary>
        /// The drop age of the SDK behavior settings wins over the one of the config, also when it turns the drop off
        /// </summary>
        public void SetRequestDropAgeHours_BehaviorSettingsWin()
        {
            Assert.Equal(new[] { "old", "recent" }, DeliveredRequests(cc => cc.SetRequestDropAgeHours(1).SetSDKBehaviorSettings("{\"c\":{\"dort\":0}}")));
            Assert.Equal(new[] { "recent" }, DeliveredRequests(cc => cc.SetRequestDropAgeHours(3).SetSDKBehaviorSettings("{\"c\":{\"dort\":1}}")));
        }

        [Fact]
        /// <summary>
        /// Backend mode records data with the time the app gives, so the drop age does not touch it
        /// </summary>
        public void SetRequestDropAgeHours_IgnoredInBackendMode()
        {
            using (MockHttpServer server = new MockHttpServer()) {
                CountlyConfig cc = ConfigFor(server.Url);
                cc.EnableBackendMode().SetRequestDropAgeHours(1);
                Countly.Instance.Init(cc).Wait();

                Countly.Instance.deferUpload = true; // the call sends on its own, and the test has to see the end of it
                Countly.Instance.BackendMode().BeginSession("device", TestHelper.APP_KEY, timestamp: Now() - 2 * HOUR_MS);
                Countly.Instance.deferUpload = false;
                Countly.Instance.Upload().Wait();

                Assert.Single(server.Requests, request => request.Params.ContainsKey("begin_session"));
            }
        }

        [Fact]
        /// <summary>
        /// A request that the server does not answer fails after the given time, and what it carried stays for a later try
        /// </summary>
        public void SetRequestTimeoutDuration_UnansweredRequestFailsAfterIt()
        {
            TcpListener silentServer = new TcpListener(IPAddress.Loopback, 0);
            silentServer.Start();
            try {
                CountlyConfig cc = ConfigFor("http://127.0.0.1:" + ((IPEndPoint)silentServer.LocalEndpoint).Port);
                cc.SetRequestTimeoutDuration(1);
                Countly.Instance.Init(cc).Wait();

                Stopwatch watch = Stopwatch.StartNew();
                Assert.False(Countly.RecordEvent("unanswered").Result);

                Assert.InRange(watch.Elapsed.TotalSeconds, 0.9, 20);
                Assert.Equal(new[] { "unanswered" }, Countly.Instance.Events.Select(e => e.Key));
            } finally {
                silentServer.Stop();
            }
        }

        [Fact]
        /// <summary>
        /// The picture has a limit of its own, 4096 characters by default
        /// </summary>
        public void MaxValueSizePicture_CutsThePictureOnly()
        {
            string picture = "https://example.com/" + new string('p', 5000);
            using (MockHttpServer server = new MockHttpServer()) {
                CountlyConfig cc = ConfigFor(server.Url);
                cc.MaxValueSizePicture = 30;
                Countly.Instance.Init(cc).Wait();
                SaveUser("a name of more than thirty characters", picture);
                Assert.Equal("{\"name\":\"a name of more than thirty characters\",\"picture\":\"https://example.com/pppppppppp\"}", UserDetailsOf(server));
            }

            Countly.Instance.HaltInternal().Wait();
            using (MockHttpServer server = new MockHttpServer()) {
                Countly.Instance.Init(ConfigFor(server.Url)).Wait();
                SaveUser("John", picture);
                Assert.Equal(picture.Substring(0, 4096), JObject.Parse(UserDetailsOf(server)).Value<string>("picture"));
            }
        }

        [Fact]
        /// <summary>
        /// A value outside its range is ignored: the value from before stays, the log listener gets a warning and the health check
        /// counts it
        /// </summary>
        public void InvalidValues_AreIgnoredWithAWarning()
        {
            using (MockHttpServer server = new MockHttpServer()) {
                CountlyConfig cc = ConfigFor(server.Url);
                cc.SetRequestTimeoutDuration(7).SetRequestTimeoutDuration(0).SetRequestDropAgeHours(5).SetRequestDropAgeHours(-1);
                cc.MaxValueSizePicture = 0;
                Countly.Instance.Init(cc).Wait();

                Assert.Equal(7, cc.RequestTimeoutDuration);
                Assert.Equal(5, Countly.Instance.moduleServerConfig.GetDropOldRequestTimeHours());
                Assert.Equal(4096, cc.MaxValueSizePicture);
                foreach (string option in new[] { "SetRequestTimeoutDuration", "SetRequestDropAgeHours", "MaxValueSizePicture" }) {
                    Assert.Single(warnings, warning => warning.Contains(option));
                }
                Assert.Equal(3, Countly.Instance.moduleHealthCheck.LogCodeCount("w121"));
            }
        }

        [Fact]
        /// <summary>
        /// The metrics go out in a request of their own, without a session. The values of the call win over the ones of the
        /// config, and an entry without a value is ignored.
        /// </summary>
        public void RecordMetrics_SendsTheMetricsWithoutASession()
        {
            using (MockHttpServer server = new MockHttpServer()) {
                CountlyConfig cc = ConfigFor(server.Url);
                cc.SetMetricOverride(new Dictionary<string, string> { { "_device", "config-device" }, { "_carrier", "config-carrier" } });
                Countly.Instance.Init(cc).Wait();

                Countly.Instance.RecordMetrics().Wait();
                Countly.Instance.RecordMetrics(new Dictionary<string, string> { { "_device", "new-device" }, { "_app_version", "2.0" }, { "_locale", "" } }).Wait();

                List<Dictionary<string, string>> sent = server.Requests.Select(request => request.Params).Where(p => p.ContainsKey("metrics")).ToList();
                Assert.Equal(2, sent.Count);
                Assert.All(sent, p => Assert.DoesNotContain("begin_session", p.Keys));
                JObject first = JObject.Parse(sent[0]["metrics"]);
                JObject second = JObject.Parse(sent[1]["metrics"]);
                Assert.Equal(new[] { "config-device", "config-carrier", TestHelper.APP_VERSION }, new[] { "_device", "_carrier", "_app_version" }.Select(first.Value<string>));
                Assert.Equal(new[] { "new-device", "config-carrier", "2.0" }, new[] { "_device", "_carrier", "_app_version" }.Select(second.Value<string>));
                Assert.Equal(first["_os"], second["_os"]);
                Assert.Equal(first["_locale"], second["_locale"]);
                Assert.Single(warnings, warning => warning.Contains("RecordMetrics"));
                Assert.Equal(1, Countly.Instance.moduleHealthCheck.LogCodeCount("w700"));
            }
        }

        [Fact]
        /// <summary>
        /// While consent is required, the metrics need the "Sessions" consent
        /// </summary>
        public void RecordMetrics_NeedsTheSessionsConsent()
        {
            using (MockHttpServer server = new MockHttpServer()) {
                CountlyConfig cc = ConfigFor(server.Url);
                cc.consentRequired = true;
                Countly.Instance.Init(cc).Wait();

                Countly.Instance.RecordMetrics(new Dictionary<string, string> { { "_device", "without-consent" } }).Wait();
                Countly.Instance.SetConsent(new Dictionary<ConsentFeatures, bool> { { ConsentFeatures.Sessions, true } }).Wait();
                Countly.Instance.RecordMetrics(new Dictionary<string, string> { { "_device", "with-consent" } }).Wait();

                Assert.Equal(new[] { "with-consent" }, DevicesOf(server));
            }
        }

        [Fact]
        /// <summary>
        /// Before the init and in backend mode the call is ignored without throwing
        /// </summary>
        public void RecordMetrics_IgnoredBeforeInitAndInBackendMode()
        {
            using (MockHttpServer server = new MockHttpServer()) {
                Countly.Instance.RecordMetrics().Wait();

                CountlyConfig cc = ConfigFor(server.Url);
                cc.EnableBackendMode();
                Countly.Instance.Init(cc).Wait();
                Countly.Instance.RecordMetrics().Wait();
                Countly.Instance.Upload().Wait();

                Assert.Empty(server.Requests);
            }
        }

        /// <summary>
        /// Starts the SDK with the given options and two stored requests, two hours and one minute old, and sends them
        /// </summary>
        /// <param name="setOptions">sets the options to test</param>
        /// <returns>the names of the requests that the server got: "old" and "recent" when none was dropped</returns>
        private string[] DeliveredRequests(Action<CountlyConfigBase> setOptions)
        {
            Countly.Instance.HaltInternal().Wait();
            using (MockHttpServer server = new MockHttpServer()) {
                CountlyConfig cc = ConfigFor(server.Url);
                setOptions(cc);
                Countly.Instance.Init(cc).Wait();
                Countly.Instance.StoredRequests.Enqueue(new StoredRequest("/i?app_key=APP_KEY&name=old&timestamp=" + (Now() - 2 * HOUR_MS)));
                Countly.Instance.StoredRequests.Enqueue(new StoredRequest("/i?app_key=APP_KEY&name=recent&timestamp=" + (Now() - 60000)));

                Countly.Instance.Upload().Wait();

                Assert.Empty(Countly.Instance.StoredRequests);
                return server.Requests.Where(request => request.Params.ContainsKey("name")).Select(request => request.Params["name"]).ToArray();
            }
        }

        private static long Now()
        {
            return (long)(DateTime.UtcNow - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalMilliseconds;
        }

        private static void SaveUser(string name, string picture)
        {
            Countly.UserDetails.Name = name;
            Countly.UserDetails.Picture = picture;
            Countly.UserDetails.Save();
            Countly.Instance.Upload().Wait();
        }

        private static string UserDetailsOf(MockHttpServer server)
        {
            return Assert.Single(server.Requests, request => request.Params.ContainsKey("user_details")).Params["user_details"];
        }

        private static string[] DevicesOf(MockHttpServer server)
        {
            return server.Requests.Where(request => request.Params.ContainsKey("metrics"))
                .Select(request => JObject.Parse(request.Params["metrics"]).Value<string>("_device")).ToArray();
        }

        /// <summary>
        /// A config for the given server that makes no request of its own at the init, and collects the warnings
        /// </summary>
        private CountlyConfig ConfigFor(string serverUrl)
        {
            CountlyConfig cc = TestHelper.GetConfig();
            cc.serverUrl = serverUrl;
            cc.DisableSDKBehaviorSettingsUpdates().DisableHealthCheck();
            cc.SetLogListener((message, level) => {
                if (level == LogLevel.WARNING) {
                    lock (warnings) {
                        warnings.Add(message);
                    }
                }
            });
            return cc;
        }
    }
}
