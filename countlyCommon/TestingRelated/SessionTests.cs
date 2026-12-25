using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Linq;
using System.Web;
using CountlySDK;
using CountlySDK.CountlyCommon.Entities;
using CountlySDK.Entities;
using CountlySDK.Helpers;
using Newtonsoft.Json.Linq;
using Xunit;
using static CountlySDK.CountlyCommon.CountlyBase;

namespace TestProject_common
{
    public class SessionTests : IDisposable
    {
        /// <summary>
        /// Test setup
        /// </summary>
        public SessionTests()
        {
            CountlyImpl.SetPCLStorageIfNeeded();
            Countly.Instance.HaltInternal().Wait(); // synchronous teardown: avoid async-void Halt racing with the next Init
            TestHelper.CleanDataFiles();
            Countly.Instance.deferUpload = true;
        }

        /// <summary>
        /// Test cleanup
        /// </summary>
        public void Dispose()
        {
            Countly.Instance.HaltInternal().Wait();
        }

        /// <summary>
        /// Config that sends every request to the given mock server right away, without the health check
        /// </summary>
        private static CountlyConfig MockServerConfig(MockHttpServer server, bool consentRequired, params ConsentFeatures[] consents)
        {
            Countly.Instance.deferUpload = false;
            CountlyConfig cc = TestHelper.GetConfig();
            cc.serverUrl = server.Url;
            cc.DisableHealthCheck();
            cc.consentRequired = consentRequired;
            if (consents.Length > 0) {
                cc.givenConsent = new Dictionary<ConsentFeatures, bool>();
                foreach (ConsentFeatures consent in consents) {
                    cc.givenConsent[consent] = true;
                }
            }
            return cc;
        }

        /// <summary>
        /// The session requests the server received, in order
        /// </summary>
        private static List<Dictionary<string, string>> SessionRequests(MockHttpServer server)
        {
            return server.Requests.Select(r => r.Params)
                .Where(p => p.ContainsKey("begin_session") || p.ContainsKey("session_duration"))
                .ToList();
        }

        /// <summary>
        /// The kind of each session request the server received, in order: "begin", "update" or "end"
        /// </summary>
        private static List<string> SessionCalls(MockHttpServer server)
        {
            List<string> calls = new List<string>();
            foreach (Dictionary<string, string> p in SessionRequests(server)) {
                if (p.ContainsKey("begin_session")) {
                    calls.Add("begin");
                } else if (p.ContainsKey("end_session")) {
                    calls.Add("end");
                } else {
                    calls.Add("update");
                }
            }
            return calls;
        }

        /// <summary>
        /// Whether the request carries the end of the "home" view, which is the view event with a duration
        /// </summary>
        private static bool IsViewEnd(MockHttpServer.RequestInfo request)
        {
            return request.Params.ContainsKey("events") && request.Params["events"].Contains("\"home\"") && request.Params["events"].Contains("\"dur\"");
        }

        /// <summary>
        /// Gives or removes only the sessions consent
        /// </summary>
        private static void SetSessionsConsent(bool given)
        {
            Countly.Instance.SetConsent(new Dictionary<ConsentFeatures, bool> { { ConsentFeatures.Sessions, given } }).Wait();
        }

        [Fact]
        /// <summary>
        /// What was recorded in a session is sent before the end of the session: an event, a handled exception and the end
        /// of the running view.
        /// </summary>
        public void SessionEnd_SendsWhatWasRecordedBefore()
        {
            using (MockHttpServer server = new MockHttpServer()) {
                Countly.Instance.Init(MockServerConfig(server, false)).Wait();
                Countly.Instance.SessionBegin().Wait();

                Countly.Instance.deferUpload = true;
                Countly.RecordEvent("purchase").Wait();
                Countly.RecordException("handled").Wait();
                Countly.Instance.RecordView("home").Wait();
                Countly.Instance.SessionEnd().Wait();
                Assert.Empty(Countly.Instance.Events);
                Countly.Instance.deferUpload = false;
                Countly.Instance.Upload().Wait();

                List<Dictionary<string, string>> sent = server.Requests.Select(r => r.Params).ToList();
                int end = sent.FindIndex(p => p.ContainsKey("end_session"));
                Assert.Equal(sent.Count - 1, end);
                Assert.Single(sent, p => p.ContainsKey("crash"));
                List<string> keys = sent.Where(p => p.ContainsKey("events")).SelectMany(p => JArray.Parse(p["events"])).Select(e => (string)e["key"]).ToList();
                Assert.Equal(new[] { "purchase", "[CLY]_view", "[CLY]_view" }, keys);
            }
        }

        [Fact]
        /// <summary>
        /// Without the sessions consent the session calls of the app and the session timer send no session request.
        /// </summary>
        public void NoSessionsConsent_SessionCallsSendNothing()
        {
            using (MockHttpServer server = new MockHttpServer()) {
                Countly.Instance.Init(MockServerConfig(server, true, ConsentFeatures.Events)).Wait();

                Countly.Instance.SessionBegin().Wait();
                Countly.Instance.UpdateSessionInternal().Wait();
                Countly.Instance.SessionUpdate(10).Wait();
                Countly.Instance.SessionEnd().Wait();

                Assert.Empty(SessionCalls(server));
                Assert.DoesNotContain(server.Requests, r => r.Params.ContainsKey("metrics"));
            }
        }

        [Fact]
        /// <summary>
        /// A session the app began without the sessions consent begins once the consent is given.
        /// </summary>
        public void SessionsConsentGivenLater_BeginsOneSession()
        {
            using (MockHttpServer server = new MockHttpServer()) {
                Countly.Instance.Init(MockServerConfig(server, true)).Wait();
                Countly.Instance.SessionBegin().Wait();

                SetSessionsConsent(true);
                Assert.Equal(new List<string> { "begin" }, SessionCalls(server));
                Assert.True(SessionRequests(server)[0].ContainsKey("metrics"));

                Countly.Instance.SessionUpdate(10).Wait();
                Countly.Instance.SessionEnd().Wait();
                Assert.Equal(new List<string> { "begin", "update", "end" }, SessionCalls(server));
                Assert.Equal("10", SessionRequests(server)[1]["session_duration"]);
            }
        }

        [Fact]
        /// <summary>
        /// A session the app began and ended without the sessions consent does not begin when the consent is given.
        /// </summary>
        public void SessionEndedBeforeConsent_DoesNotBeginOnConsent()
        {
            using (MockHttpServer server = new MockHttpServer()) {
                Countly.Instance.Init(MockServerConfig(server, true)).Wait();
                Countly.Instance.SessionBegin().Wait();
                Countly.Instance.SessionEnd().Wait();

                SetSessionsConsent(true);

                Assert.Empty(SessionCalls(server));
            }
        }

        [Fact]
        /// <summary>
        /// After the app ended its session, a device ID change without merge begins no session under the new ID.
        /// </summary>
        public void DeviceIdChangeAfterSessionEnd_BeginsNoSession()
        {
            using (MockHttpServer server = new MockHttpServer()) {
                Countly.Instance.Init(MockServerConfig(server, false)).Wait();
                Countly.Instance.SessionBegin().Wait();
                Countly.Instance.SessionEnd().Wait();

                Countly.Instance.ChangeDeviceId("new-device-id", false).Wait();

                Assert.Equal(new List<string> { "begin", "end" }, SessionCalls(server));
            }
        }

        [Fact]
        /// <summary>
        /// Removing the sessions consent ends the running session once, and the later session calls send nothing.
        /// </summary>
        public void SessionsConsentRemoved_EndsRunningSessionOnce()
        {
            using (MockHttpServer server = new MockHttpServer()) {
                Countly.Instance.Init(MockServerConfig(server, true, ConsentFeatures.Sessions)).Wait();
                Countly.Instance.SessionBegin().Wait();

                SetSessionsConsent(false);
                Countly.Instance.UpdateSessionInternal().Wait();
                Countly.Instance.SessionEnd().Wait();

                Assert.Equal(new List<string> { "begin", "end" }, SessionCalls(server));
            }
        }

        [Fact]
        /// <summary>
        /// Removing the sessions consent after the app ended the session sends no second end_session.
        /// </summary>
        public void SessionsConsentRemovedAfterSessionEnd_SendsNoSecondEnd()
        {
            using (MockHttpServer server = new MockHttpServer()) {
                Countly.Instance.Init(MockServerConfig(server, true, ConsentFeatures.Sessions)).Wait();
                Countly.Instance.SessionBegin().Wait();
                Countly.Instance.SessionEnd().Wait();

                SetSessionsConsent(false);

                Assert.Equal(new List<string> { "begin", "end" }, SessionCalls(server));
            }
        }

        [Fact]
        /// <summary>
        /// A device ID change without merge ends the session under the old ID, and the session under the new ID
        /// begins only when the sessions consent is given again.
        /// </summary>
        public void DeviceIdChangeWithoutMerge_NewSessionWaitsForConsent()
        {
            using (MockHttpServer server = new MockHttpServer()) {
                Countly.Instance.Init(MockServerConfig(server, true, ConsentFeatures.Sessions)).Wait();
                Countly.Instance.SessionBegin().Wait();

                Countly.Instance.ChangeDeviceId("new-device-id", false).Wait();
                Assert.Equal(new List<string> { "begin", "end" }, SessionCalls(server));
                Assert.Equal(TestHelper.DEVICE_ID, SessionRequests(server)[1]["device_id"]);

                SetSessionsConsent(true);
                Assert.Equal(new List<string> { "begin", "end", "begin" }, SessionCalls(server));
                Assert.Equal("new-device-id", SessionRequests(server)[2]["device_id"]);
            }
        }

        [Fact]
        /// <summary>
        /// When consent is not required every session call is sent.
        /// </summary>
        public void ConsentNotRequired_SessionCallsAreSent()
        {
            using (MockHttpServer server = new MockHttpServer()) {
                Countly.Instance.Init(MockServerConfig(server, false)).Wait();

                Countly.Instance.SessionBegin().Wait();
                Countly.Instance.SessionUpdate(10).Wait();
                Countly.Instance.SessionEnd().Wait();

                Assert.Equal(new List<string> { "begin", "update", "end" }, SessionCalls(server));
            }
        }

        [Fact]
        /// <summary>
        /// Without the sessions consent, and so without the session timer, events with consent are still sent.
        /// </summary>
        public void NoSessionsConsent_EventsAreStillSent()
        {
            using (MockHttpServer server = new MockHttpServer()) {
                Countly.Instance.Init(MockServerConfig(server, true, ConsentFeatures.Events)).Wait();
                Countly.Instance.SessionBegin().Wait();

                Countly.RecordEvent("purchase").Wait();

                Assert.Contains(server.Requests, r => r.Params.ContainsKey("events") && r.Params["events"].Contains("\"purchase\""));
                Assert.Empty(SessionCalls(server));
            }
        }

        [Fact]
        /// <summary>
        /// Without the sessions consent "SessionEnd" sends no end_session but still ends the running view.
        /// </summary>
        public void NoSessionsConsent_SessionEndStillEndsView()
        {
            using (MockHttpServer server = new MockHttpServer()) {
                Countly.Instance.Init(MockServerConfig(server, true, ConsentFeatures.Views)).Wait();
                Countly.Instance.RecordView("home").Wait();

                Countly.Instance.SessionEnd().Wait();
                Countly.Instance.SessionEnd().Wait();

                DateTime deadline = DateTime.UtcNow.AddSeconds(10);
                while ((!server.Requests.Any(IsViewEnd) || Countly.Instance.Events.Count > 0) && DateTime.UtcNow < deadline) {
                    System.Threading.Thread.Sleep(20);
                }

                Assert.Single(server.Requests.Where(IsViewEnd));
                Assert.Empty(SessionCalls(server));
            }
        }

        [Fact]
        /// <summary>
        /// "SessionBegin" while a session is running is ignored and counted as w760.
        /// </summary>
        public void SessionBegin_WhileSessionRunning_IsIgnoredAndCounted()
        {
            using (MockHttpServer server = new MockHttpServer()) {
                Countly.Instance.Init(MockServerConfig(server, false)).Wait();

                Countly.Instance.SessionBegin().Wait();
                Countly.Instance.SessionBegin().Wait();

                Assert.Equal(new List<string> { "begin" }, SessionCalls(server));
                Assert.Equal(1, Countly.Instance.moduleHealthCheck.LogCodeCount("w760"));
            }
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        /// <summary>
        /// No update follows the end of a session that was asked for twice: by the app, or by the consent given after a
        /// device ID change without merge. Each time a second timer was started, which nothing stopped.
        /// </summary>
        public void SessionBegunTwice_NoUpdateAfterTheEnd(bool byDeviceIdChange)
        {
            using (MockHttpServer server = new MockHttpServer()) {
                CountlyConfig cc = MockServerConfig(server, byDeviceIdChange, ConsentFeatures.Sessions);
                cc.sessionUpdateInterval = 1;
                Countly.Instance.Init(cc).Wait();
                Countly.Instance.SessionBegin().Wait();
                if (byDeviceIdChange) {
                    Countly.Instance.ChangeDeviceId("new-device-id", false).Wait();
                    SetSessionsConsent(true);
                } else {
                    Countly.Instance.SessionBegin().Wait();
                }

                Countly.Instance.SessionEnd().Wait();
                System.Threading.Thread.Sleep(1500);

                Assert.Equal("end", SessionCalls(server).Last());
            }
        }

        [Fact]
        /// <summary>
        /// "SessionUpdate" and "SessionEnd" without a running session are ignored and counted as w760.
        /// </summary>
        public void SessionUpdateAndEnd_WithoutSession_AreIgnoredAndCounted()
        {
            using (MockHttpServer server = new MockHttpServer()) {
                Countly.Instance.Init(MockServerConfig(server, false)).Wait();

                Countly.Instance.SessionUpdate(10).Wait();
                Countly.Instance.SessionEnd().Wait();
                Assert.Empty(SessionCalls(server));
                Assert.Equal(2, Countly.Instance.moduleHealthCheck.LogCodeCount("w760"));

                Countly.Instance.SessionBegin().Wait();
                Countly.Instance.SessionEnd().Wait();
                Countly.Instance.SessionEnd().Wait();
                Assert.Equal(new List<string> { "begin", "end" }, SessionCalls(server));
                Assert.Equal(3, Countly.Instance.moduleHealthCheck.LogCodeCount("w760"));
            }
        }

        [Fact]
        /// <summary>
        /// Session calls without the sessions consent are not counted as w760.
        /// </summary>
        public void SessionCallsWithoutConsent_AreNotCounted()
        {
            using (MockHttpServer server = new MockHttpServer()) {
                Countly.Instance.Init(MockServerConfig(server, true)).Wait();

                Countly.Instance.SessionBegin().Wait();
                Countly.Instance.SessionBegin().Wait();
                Countly.Instance.SessionUpdate(10).Wait();
                Countly.Instance.SessionEnd().Wait();

                Assert.Empty(SessionCalls(server));
                Assert.Equal(0, Countly.Instance.moduleHealthCheck.LogCodeCount("w760"));
            }
        }

        [Fact]
        /// <summary>
        /// The session calls the SDK makes itself are not counted as w760.
        /// </summary>
        public void SdkSessionCalls_AreNotCounted()
        {
            using (MockHttpServer server = new MockHttpServer()) {
                Countly.Instance.Init(MockServerConfig(server, true, ConsentFeatures.Sessions)).Wait();
                Countly.Instance.SessionBegin().Wait();

                Countly.Instance.ChangeDeviceId("new-device-id", false).Wait();
                Countly.Instance.UpdateSessionInternal().Wait();
                SetSessionsConsent(true);
                SetSessionsConsent(false);
                Countly.Instance.UpdateSessionInternal().Wait();

                Assert.Equal(new List<string> { "begin", "end", "begin", "end" }, SessionCalls(server));
                Assert.Equal(0, Countly.Instance.moduleHealthCheck.LogCodeCount("w760"));
            }
        }

        /// <summary>
        /// Waits until the server received a request the condition accepts, and returns its parameters
        /// </summary>
        private static Dictionary<string, string> WaitForRequest(MockHttpServer server, Func<Dictionary<string, string>, bool> condition)
        {
            DateTime deadline = DateTime.UtcNow.AddSeconds(10);
            while (true) {
                Dictionary<string, string> request = server.Requests.Select(r => r.Params).FirstOrDefault(condition);
                if (request != null) {
                    return request;
                }
                Assert.True(DateTime.UtcNow < deadline, "The server did not receive the request");
                System.Threading.Thread.Sleep(20);
            }
        }

        /// <summary>
        /// Whether the request carries user details with the given text
        /// </summary>
        private static bool HasUserDetails(Dictionary<string, string> request, string text)
        {
            return request.ContainsKey("user_details") && request["user_details"].Contains(text);
        }

        [Fact]
        /// <summary>
        /// Without the sessions consent the session calls and the timer still send the pending user details.
        /// </summary>
        public void NoSessionsConsent_SessionCallsSendUserDetails()
        {
            using (MockHttpServer server = new MockHttpServer()) {
                Countly.Instance.Init(MockServerConfig(server, true, ConsentFeatures.Users)).Wait();

                Countly.UserDetails.Name = "John";
                Countly.Instance.SessionBegin().Wait();
                WaitForRequest(server, p => HasUserDetails(p, "John"));

                Countly.UserDetails.Email = "john@example.com";
                Countly.Instance.UpdateSessionInternal().Wait();
                WaitForRequest(server, p => HasUserDetails(p, "john@example.com"));

                Countly.UserDetails.Phone = "123";
                Countly.Instance.SessionUpdate(10).Wait();
                WaitForRequest(server, p => HasUserDetails(p, "123"));

                Countly.UserDetails.Organization = "Org";
                Countly.Instance.SessionEnd().Wait();
                WaitForRequest(server, p => HasUserDetails(p, "Org"));

                Assert.Empty(SessionCalls(server));
            }
        }

        [Fact]
        /// <summary>
        /// Without the sessions consent the timer sends a location removal, which is only queued when the app asks for it.
        /// </summary>
        public void NoSessionsConsent_TimerSendsQueuedRequests()
        {
            using (MockHttpServer server = new MockHttpServer()) {
                Countly.Instance.Init(MockServerConfig(server, true, ConsentFeatures.Location)).Wait();
                Countly.Instance.SessionBegin().Wait();
                Countly.Instance.DisableLocation().Wait();
                Assert.NotEmpty(Countly.Instance.StoredRequests);

                Countly.Instance.UpdateSessionInternal().Wait();

                Assert.Empty(Countly.Instance.StoredRequests);
                WaitForRequest(server, p => p.ContainsKey("location"));
                Assert.Empty(SessionCalls(server));
            }
        }

        [Fact]
        /// <summary>
        /// The health check counters of ignored session calls are kept for the next start.
        /// </summary>
        public void IgnoredSessionCalls_AreKeptForTheNextStart()
        {
            using (MockHttpServer server = new MockHttpServer()) {
                CountlyConfig cc = MockServerConfig(server, false);
                cc.healthCheckDisabled = false;
                Countly.Instance.Init(cc).Wait();
                Countly.Instance.SessionUpdate(10).Wait();
                Countly.Instance.SessionEnd().Wait();
                Countly.Instance.HaltInternal(false).Wait();

                cc = MockServerConfig(server, false);
                cc.healthCheckDisabled = false;
                Countly.Instance.Init(cc).Wait();

                Dictionary<string, string> healthCheck = WaitForRequest(server, p => p.ContainsKey("hc") && p["hc"].Contains("w760"));
                Assert.Contains("\"w760\":2", healthCheck["hc"]);
            }
        }

        [Fact]
        /// <summary>
        /// The app run time of a crash report counts from init, also when no session began.
        /// </summary>
        public void CrashWithoutSession_RunTimeCountsFromInit()
        {
            using (MockHttpServer server = new MockHttpServer()) {
                Countly.Instance.Init(MockServerConfig(server, true, ConsentFeatures.Crashes)).Wait();
                Countly.Instance.SessionBegin().Wait();

                Countly.RecordException("error").Wait();

                string crash = WaitForRequest(server, p => p.ContainsKey("crash"))["crash"];
                Assert.InRange(JObject.Parse(crash)["_run"].Value<long>(), 0, 60);
            }
        }

        [Fact]
        /// <summary>
        /// What was recorded before a device ID change without merge goes out under the old device ID, also without a session.
        /// </summary>
        public void DeviceIdChangeWithoutSession_OldDataKeepsOldId()
        {
            using (MockHttpServer server = new MockHttpServer()) {
                Countly.Instance.Init(MockServerConfig(server, false)).Wait();
                Countly.Instance.RecordView("home").Wait();
                Countly.UserDetails.Name = "Old User";

                Countly.Instance.ChangeDeviceId("new-device-id", false).Wait();
                Countly.Instance.RecordView("next").Wait();

                Assert.Equal(TestHelper.DEVICE_ID, WaitForRequest(server, p => HasUserDetails(p, "Old User"))["device_id"]);
                Assert.Equal(TestHelper.DEVICE_ID, Assert.Single(server.Requests.Where(IsViewEnd)).Params["device_id"]);
                Assert.Equal("new-device-id", WaitForRequest(server, p => p.ContainsKey("events") && p["events"].Contains("\"next\""))["device_id"]);
            }
        }

        [Fact]
        /// <summary>
        /// An event the server could not take before a device ID change without merge is sent under the old device ID.
        /// </summary>
        public void DeviceIdChange_UnsentEventKeepsOldId()
        {
            bool serverWorks = false;
            using (MockHttpServer server = new MockHttpServer(null, body => serverWorks || !body.Contains("events=") ? 200 : 500)) {
                Countly.Instance.Init(MockServerConfig(server, false)).Wait();
                Countly.RecordEvent("purchase").Wait();
                Assert.Single(Countly.Instance.Events);
                serverWorks = true;

                Countly.Instance.ChangeDeviceId("new-device-id", false).Wait();

                Assert.Empty(Countly.Instance.Events);
                Assert.Empty(Countly.Instance.StoredRequests);
                Assert.All(server.Requests.Where(r => r.Params.ContainsKey("events")), r => Assert.Equal(TestHelper.DEVICE_ID, r.Params["device_id"]));
            }
        }

        [Fact]
        /// <summary>
        /// A session the app begins while the device ID changes begins once, under the new device ID.
        /// </summary>
        public void SessionBeginDuringDeviceIdChange_BeginsUnderNewId()
        {
            using (MockHttpServer server = new MockHttpServer()) {
                Countly.Instance.Init(MockServerConfig(server, false)).Wait();
                Countly.Instance.SessionBegin().Wait();

                var change = Countly.Instance.ChangeDeviceId("new-device-id", false);
                var begin = Countly.Instance.SessionBegin();
                change.Wait();
                begin.Wait();

                Assert.Equal(new List<string> { "begin", "end", "begin" }, SessionCalls(server));
                Assert.Equal(new List<string> { TestHelper.DEVICE_ID, TestHelper.DEVICE_ID, "new-device-id" },
                    SessionRequests(server).Select(p => p["device_id"]).ToList());
            }
        }

        [Fact]
        /// <summary>
        /// A session the app begins while the app key changes begins once, with the new app key.
        /// </summary>
        public void SessionBeginDuringAppKeyChange_BeginsWithNewAppKey()
        {
            using (MockHttpServer server = new MockHttpServer()) {
                CountlyConfig cc = MockServerConfig(server, false);
                Countly.Instance.Init(cc).Wait();
                Countly.Instance.SessionBegin().Wait();

                var change = Countly.Instance.ChangeAppKey("NEW_APP_KEY");
                var begin = Countly.Instance.SessionBegin();
                change.Wait();
                begin.Wait();

                Assert.Equal(new List<string> { "begin", "end", "begin" }, SessionCalls(server));
                Assert.Equal(new List<string> { cc.appKey, cc.appKey, "NEW_APP_KEY" },
                    SessionRequests(server).Select(p => p["app_key"]).ToList());
            }
        }

        [Fact]
        /// <summary>
        /// A session that runs when the SDK behavior settings turn session tracking off still ends, and the next one begins
        /// once they turn it on again.
        /// </summary>
        public void SessionTrackingTurnedOff_RunningSessionStillEnds()
        {
            string settings = "{\"v\":1,\"t\":1,\"c\":{}}";
            using (MockHttpServer server = new MockHttpServer(body => body.Contains("method=sc") ? settings : null)) {
                Countly.Instance.Init(MockServerConfig(server, false)).Wait();
                Countly.Instance.SessionBegin().Wait();

                settings = "{\"v\":1,\"t\":2,\"c\":{\"st\":false}}";
                Countly.Instance.moduleServerConfig.FetchServerConfig().Wait();
                Countly.Instance.SessionUpdate(10).Wait();
                Countly.Instance.SessionEnd().Wait();
                Countly.Instance.SessionBegin().Wait();
                Assert.Equal(new List<string> { "begin", "end" }, SessionCalls(server));

                settings = "{\"v\":1,\"t\":3,\"c\":{\"st\":true}}";
                Countly.Instance.moduleServerConfig.FetchServerConfig().Wait();
                Countly.Instance.SessionBegin().Wait();
                Assert.Equal(new List<string> { "begin", "end", "begin" }, SessionCalls(server));
            }
        }

        [Fact]
        /// <summary>
        /// "SessionEnd" without a session is counted as w760 also while session tracking is off, since it needs only the consent.
        /// </summary>
        public void SessionTrackingOff_SessionEndWithoutSessionIsCounted()
        {
            using (MockHttpServer server = new MockHttpServer(body => body.Contains("method=sc") ? "{\"v\":1,\"t\":1,\"c\":{\"st\":false}}" : null)) {
                Countly.Instance.Init(MockServerConfig(server, false)).Wait();

                Countly.Instance.SessionEnd().Wait();

                Assert.Empty(SessionCalls(server));
                Assert.Equal(1, Countly.Instance.moduleHealthCheck.LogCodeCount("w760"));
            }
        }

        /// <summary>
        /// Server that answers requests with the given text late, as on a slow network
        /// </summary>
        private static MockHttpServer SlowServer(string text, int delayMs)
        {
            return new MockHttpServer(body => {
                if (body.Contains(text)) {
                    System.Threading.Thread.Sleep(delayMs);
                }
                return null;
            });
        }

        [Fact]
        /// <summary>
        /// Removing the sessions consent ends the session before the SDK waits for the answer to the consent request.
        /// </summary>
        public void SessionsConsentRemoved_SessionEndDoesNotWaitForTheServer()
        {
            using (MockHttpServer server = SlowServer("consent=", 500)) {
                Countly.Instance.Init(MockServerConfig(server, true, ConsentFeatures.Sessions)).Wait();
                Countly.Instance.SessionBegin().Wait();

                var removal = Countly.Instance.SetConsent(new Dictionary<ConsentFeatures, bool> { { ConsentFeatures.Sessions, false } });
                Assert.Contains(Countly.Instance.StoredRequests.ToArray(), r => r.Request.Contains("end_session=1"));
                Countly.Instance.SessionUpdate(7).Wait();
                removal.Wait();
                Countly.Instance.Upload().Wait();

                Assert.Equal(new List<string> { "begin", "end" }, SessionCalls(server));
            }
        }

        [Fact]
        /// <summary>
        /// When the app gives the sessions consent and takes it back at once, the last choice counts, however slow the server is.
        /// </summary>
        public void SessionsConsentTakenBackAtOnce_LastChoiceCounts()
        {
            using (MockHttpServer server = SlowServer("consent=", 300)) {
                Countly.Instance.Init(MockServerConfig(server, true)).Wait();
                Countly.Instance.SessionBegin().Wait();

                var given = Countly.Instance.SetConsent(new Dictionary<ConsentFeatures, bool> { { ConsentFeatures.Sessions, true } });
                var removed = Countly.Instance.SetConsent(new Dictionary<ConsentFeatures, bool> { { ConsentFeatures.Sessions, false } });
                given.Wait();
                removed.Wait();

                Assert.False(Countly.Instance.IsConsentGiven(ConsentFeatures.Sessions));
                Assert.Empty(SessionCalls(server));
            }
        }

        [Fact]
        /// <summary>
        /// When only the SDK behavior settings require consent, the consent given in the config counts from the first start on.
        /// </summary>
        public void ConsentRequiredBySettings_ConfigConsentCounts()
        {
            using (MockHttpServer server = new MockHttpServer(body => body.Contains("method=sc") ? "{\"v\":1,\"t\":1,\"c\":{\"cr\":true}}" : null)) {
                Countly.Instance.Init(MockServerConfig(server, false, ConsentFeatures.Sessions)).Wait();
                Assert.True(Countly.Instance.consentRequired);
                Assert.False(Countly.Instance.IsConsentGiven(ConsentFeatures.Events));

                Countly.Instance.SessionBegin().Wait();
                Countly.Instance.SessionEnd().Wait();

                Assert.Contains("\"sessions\":true", WaitForRequest(server, p => p.ContainsKey("consent"))["consent"]);
                Assert.Equal(new List<string> { "begin", "end" }, SessionCalls(server));
            }
        }

        /// <summary>
        /// The names of the views the server got an end event for, in order
        /// </summary>
        private static List<string> EndedViews(MockHttpServer server)
        {
            return server.Requests.Where(r => r.Params.ContainsKey("events"))
                .SelectMany(r => JArray.Parse(r.Params["events"]))
                .Select(e => e["segmentation"])
                .Where(s => s?["dur"] != null)
                .Select(s => s["name"].ToString()).ToList();
        }

        [Fact]
        /// <summary>
        /// A view that starts while the session end is still being sent keeps its own end, and the view before it ends once.
        /// </summary>
        public void ViewStartedDuringSessionEnd_EveryViewEndsOnce()
        {
            using (MockHttpServer server = SlowServer("events=", 100)) {
                Countly.Instance.Init(MockServerConfig(server, false)).Wait();
                Countly.Instance.SessionBegin().Wait();
                Countly.Instance.RecordView("first").Wait();

                var end = Countly.Instance.SessionEnd();
                var next = Countly.Instance.RecordView("second");
                end.Wait();
                next.Wait();
                Countly.Instance.RecordView("third").Wait();

                DateTime deadline = DateTime.UtcNow.AddSeconds(10);
                while (Countly.Instance.Events.Count > 0 && DateTime.UtcNow < deadline) {
                    System.Threading.Thread.Sleep(20);
                }
                Assert.Equal(new List<string> { "first", "second" }, EndedViews(server));
            }
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        /// <summary>
        /// A view that starts while a device ID or app key change records the end of the running view keeps its own end, and
        /// the view before it ends once.
        /// </summary>
        public void ViewStartedDuringUserChange_EveryViewEndsOnce(bool changeAppKey)
        {
            using (MockHttpServer server = new MockHttpServer()) {
                Countly.Instance.Init(MockServerConfig(server, false)).Wait();
                Countly.Instance.RecordView("first").Wait();

                bool started = false;
                UtilityHelper.LogListenerHook = (message, _) => {
                    if (!started && message.Contains("Calling 'RecordEventInternal'")) {
                        started = true;
                        Countly.Instance.RecordView("second").Wait();
                    }
                };
                (changeAppKey ? Countly.Instance.ChangeAppKey("NEW_APP_KEY") : Countly.Instance.ChangeDeviceId("new-device-id")).Wait();
                Countly.Instance.RecordView("third").Wait();

                DateTime deadline = DateTime.UtcNow.AddSeconds(10);
                while (Countly.Instance.Events.Count > 0 && DateTime.UtcNow < deadline) {
                    System.Threading.Thread.Sleep(20);
                }
                Assert.Equal(new List<string> { "first", "second" }, EndedViews(server));
            }
        }

        [Fact]
        /// <summary>
        /// A session-timer tick that lands after Halt must not throw: Halt nulls the modules while
        /// the old Configuration object (here with backend mode on) stays visible to the in-flight tick.
        /// </summary>
        public void UpdateSession_TimerTickAfterHalt_DoesNotThrow()
        {
            CountlyConfig cc = TestHelper.GetConfig();
            cc.EnableBackendMode();
            Countly.Instance.Init(cc).Wait();
            Countly.Instance.HaltInternal().Wait();

            // the body the session timer runs; used to NRE on the nulled moduleBackendMode
            Countly.Instance.UpdateSessionInternal().Wait();
        }

        [Fact]
        /// <summary>Calling SessionUpdate before the first Init (Configuration is null) must not throw.</summary>
        public void SessionUpdate_BeforeInit_DoesNotThrow()
        {
            Countly.Instance.Configuration = null; // what a fresh, never-initialized process looks like

            Countly.Instance.SessionUpdate(10).Wait();
        }

        private void ValidateSessionRequestParams(NameValueCollection collection, string appKey, string deviceId, string deviceIdType)
        {
            Assert.False(string.IsNullOrEmpty(collection.Get("sdk_version")));
            Assert.False(string.IsNullOrEmpty(collection.Get("sdk_name")));
            Assert.False(string.IsNullOrEmpty(collection.Get("dow")));
            Assert.False(string.IsNullOrEmpty(collection.Get("hour")));
            Assert.False(string.IsNullOrEmpty(collection.Get("tz")));
            Assert.False(string.IsNullOrEmpty(collection.Get("timestamp")));

            Assert.Equal(appKey, collection.Get("app_key"));
            Assert.Equal(deviceIdType, collection.Get("t"));
            Assert.Equal(deviceId, collection.Get("device_id"));
        }

        [Fact]
        /// <summary>
        /// It validates 'SessionBegin' method.
        /// </summary>
        public async void TestSessionBegin()
        {
            CountlyConfig cc = new CountlyConfig {
                serverUrl = "https://try.count.ly",
                appKey = "YOUR_APP_KEY",
                developerProvidedDeviceId = "device-id"
            };

            await Countly.Instance.Init(cc);
            await Countly.Instance.SessionBegin();

            StoredRequest model = Countly.Instance.StoredRequests.Dequeue();
            NameValueCollection collection = HttpUtility.ParseQueryString(model.Request);

            Assert.Equal("1", collection.Get("begin_session"));
            Assert.False(string.IsNullOrEmpty(collection.Get("metrics")));
            ValidateSessionRequestParams(collection, "YOUR_APP_KEY", "device-id", "0");
        }

        [Fact]
        /// <summary>
        /// It validates 'SessionBegin' method with location values.
        /// </summary>
        public async void TestSessionBeginWithLocation()
        {
            CountlyConfig cc = new CountlyConfig {
                serverUrl = "https://try.count.ly",
                appKey = "YOUR_APP_KEY",
                developerProvidedDeviceId = "device-id"
            };
            cc.SetLocation("PK", "Lahore", "0,0", "192.0.0.0.1");

            await Countly.Instance.Init(cc);
            await Countly.Instance.SessionBegin();

            StoredRequest model = Countly.Instance.StoredRequests.Dequeue();
            NameValueCollection collection = HttpUtility.ParseQueryString(model.Request);

            Assert.Equal("1", collection.Get("begin_session"));

            Assert.Equal("PK", collection.Get("country_code"));
            Assert.Equal("Lahore", collection.Get("city"));
            Assert.Equal("0,0", collection.Get("location"));
            Assert.Equal("192.0.0.0.1", collection.Get("ip_address"));

            Assert.False(string.IsNullOrEmpty(collection.Get("metrics")));
            ValidateSessionRequestParams(collection, "YOUR_APP_KEY", "device-id", "0");
        }

        [Fact]
        /// <summary>
        /// It validates 'SessionBegin' method with location disable.
        /// </summary>
        public async void TestSessionBeginWithLocationDisabled()
        {
            CountlyConfig cc = new CountlyConfig {
                serverUrl = "https://try.count.ly",
                appKey = "YOUR_APP_KEY",
                developerProvidedDeviceId = "device-id"
            };
            cc.DisableLocation();

            await Countly.Instance.Init(cc);
            await Countly.Instance.SessionBegin();

            StoredRequest model = Countly.Instance.StoredRequests.Dequeue();
            NameValueCollection collection = HttpUtility.ParseQueryString(model.Request);

            Assert.Equal("1", collection.Get("begin_session"));
            Assert.Equal(string.Empty, collection.Get("location"));

            Assert.False(string.IsNullOrEmpty(collection.Get("metrics")));
            ValidateSessionRequestParams(collection, "YOUR_APP_KEY", "device-id", "0");
        }

        [Fact]
        /// <summary>
        /// It validates 'SessionBegin' method with no location consent.
        /// </summary>
        public async void TestSessionBeginWithoutLocationConsent()
        {
            CountlyConfig cc = new CountlyConfig {
                serverUrl = "https://try.count.ly",
                appKey = "YOUR_APP_KEY",
                developerProvidedDeviceId = "device-id",
                consentRequired = true
            };

            Dictionary<ConsentFeatures, bool> consent = new Dictionary<ConsentFeatures, bool>();
            consent.Add(ConsentFeatures.Location, false);
            consent.Add(ConsentFeatures.Sessions, true);
            cc.givenConsent = consent;

            await Countly.Instance.Init(cc);
            Countly.Instance.StoredRequests.Clear();

            await Countly.Instance.SessionBegin();

            StoredRequest model = Countly.Instance.StoredRequests.Dequeue();
            NameValueCollection collection = HttpUtility.ParseQueryString(model.Request);

            Assert.Equal("1", collection.Get("begin_session"));
            Assert.Equal(string.Empty, collection.Get("location"));

            Assert.False(string.IsNullOrEmpty(collection.Get("metrics")));
            ValidateSessionRequestParams(collection, "YOUR_APP_KEY", "device-id", "0");
        }

        [Fact]
        /// <summary>
        /// It validates 'SessionUpdate' method.
        /// </summary>
        public async void TestSessionUpdate()
        {
            CountlyConfig cc = new CountlyConfig {
                serverUrl = "https://try.count.ly",
                appKey = "YOUR_APP_KEY",
                developerProvidedDeviceId = "device-id"
            };

            await Countly.Instance.Init(cc);
            await Countly.Instance.SessionBegin();
            Countly.Instance.StoredRequests.Clear();

            await Countly.Instance.SessionUpdate(60);

            StoredRequest model = Countly.Instance.StoredRequests.Dequeue();
            NameValueCollection collection = HttpUtility.ParseQueryString(model.Request);

            Assert.Equal("60", collection.Get("session_duration"));
            ValidateSessionRequestParams(collection, "YOUR_APP_KEY", "device-id", "0");
        }

        [Fact]
        /// <summary>
        /// It validates 'SessionEnd' method.
        /// </summary>
        public async void TestSessionEnd()
        {
            CountlyConfig cc = new CountlyConfig {
                serverUrl = "https://try.count.ly",
                appKey = "YOUR_APP_KEY",
                developerProvidedDeviceId = "device-id"
            };

            await Countly.Instance.Init(cc);
            await Countly.Instance.SessionBegin();
            Countly.Instance.StoredRequests.Clear();

            await Countly.Instance.SessionEnd();

            StoredRequest model = Countly.Instance.StoredRequests.Dequeue();
            NameValueCollection collection = HttpUtility.ParseQueryString(model.Request);

            Assert.Equal("1", collection.Get("end_session"));
            Assert.False(string.IsNullOrEmpty(collection.Get("session_duration")));
            ValidateSessionRequestParams(collection, "YOUR_APP_KEY", "device-id", "0");
        }
    }
}
