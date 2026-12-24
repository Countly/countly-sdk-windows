using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using CountlySDK;
using CountlySDK.CountlyCommon;
using CountlySDK.CountlyCommon.Entities;
using CountlySDK.Entities;
using CountlySDK.Helpers;
using Xunit;

namespace TestProject_common
{
    public class ModuleServerConfigTests : IDisposable
    {
        public ModuleServerConfigTests()
        {
            CountlyImpl.SetPCLStorageIfNeeded();
            Countly.Instance.HaltInternal().Wait();
            TestHelper.CleanDataFiles();
            Countly.Instance.deferUpload = false;
        }

        public void Dispose()
        {
            Countly.Instance.HaltInternal().Wait();
            Countly.Instance.requestBackoff.clockMs = RequestBackoff.SystemClockMs;
        }

        [Fact]
        /// <summary>Config setters chain fluently and store their values.</summary>
        public void ConfigApi_SettersChainAndStore()
        {
            CountlyConfig cc = TestHelper.GetConfig();
            CountlyConfig returned = (CountlyConfig)cc
                .SetSDKBehaviorSettings("{\"c\":{\"tracking\":false}}")
                .DisableSDKBehaviorSettingsUpdates();

            Assert.Same(cc, returned);
            Assert.Equal("{\"c\":{\"tracking\":false}}", cc.providedSdkBehaviorSettings);
            Assert.True(cc.sdkBehaviorSettingsUpdatesDisabled);
        }

        [Fact]
        /// <summary>Developer-provided settings are applied to Configuration at init.</summary>
        public void ProvidedSettings_AppliedAtInit()
        {
            CountlyConfig cc = TestHelper.GetConfig();
            cc.SetSDKBehaviorSettings("{\"c\":{\"lkl\":40,\"rqs\":50,\"log\":true,\"tracking\":false}}");
            cc.DisableSDKBehaviorSettingsUpdates();
            Countly.Instance.Init(cc).Wait();

            Assert.Equal(40, Countly.Instance.Configuration.MaxKeyLength);
            Assert.Equal(50, Countly.Instance.Configuration.RequestQueueMaxSize);
            Assert.True(Countly.IsLoggingEnabled);
            Assert.False(Countly.Instance.moduleServerConfig.GetTrackingEnabled());
        }

        [Fact]
        /// <summary>Stored (server) settings take precedence over developer-provided settings.</summary>
        public void StoredSettings_OverrideProvided()
        {
            Storage.Instance.SaveToFile<ServerConfigEntity>(
                ModuleServerConfig.serverConfigFilename,
                new ServerConfigEntity { Json = "{\"v\":1,\"t\":1,\"c\":{\"lkl\":77}}" }).Wait();

            CountlyConfig cc = TestHelper.GetConfig();
            cc.SetSDKBehaviorSettings("{\"c\":{\"lkl\":40}}");
            cc.DisableSDKBehaviorSettingsUpdates();
            Countly.Instance.Init(cc).Wait();

            Assert.Equal(77, Countly.Instance.Configuration.MaxKeyLength);
        }

        [Fact]
        /// <summary>Server 'cr' can turn consent enforcement ON.</summary>
        public void ConsentRequired_ServerCanEnable()
        {
            Storage.Instance.SaveToFile<ServerConfigEntity>(
                ModuleServerConfig.serverConfigFilename,
                new ServerConfigEntity { Json = "{\"v\":1,\"t\":1,\"c\":{\"cr\":true}}" }).Wait();

            CountlyConfig cc = TestHelper.GetConfig();
            cc.DisableSDKBehaviorSettingsUpdates();
            Countly.Instance.Init(cc).Wait();

            Assert.True(Countly.Instance.Configuration.consentRequired);
        }

        [Fact]
        /// <summary>Server 'cr=false' can NOT turn OFF developer-required consent (enable-only).</summary>
        public void ConsentRequired_ServerCannotDisable()
        {
            Storage.Instance.SaveToFile<ServerConfigEntity>(
                ModuleServerConfig.serverConfigFilename,
                new ServerConfigEntity { Json = "{\"v\":1,\"t\":1,\"c\":{\"cr\":false}}" }).Wait();

            CountlyConfig cc = TestHelper.GetConfig();
            cc.consentRequired = true;
            cc.DisableSDKBehaviorSettingsUpdates();
            Countly.Instance.Init(cc).Wait();

            Assert.True(Countly.Instance.Configuration.consentRequired);
        }

        [Fact]
        /// <summary>A valid SBS response is fetched via method=sc on /o/sdk, applied and persisted.</summary>
        public void FetchServerConfig_ValidResponse_AppliedAndRequestShaped()
        {
            MockHttpServer server = new MockHttpServer((body) =>
                body.Contains("method=sc") ? "{\"v\":1,\"t\":1742459739383,\"c\":{\"lkl\":33,\"networking\":false}}" : null);
            CountlyConfig cc = TestHelper.GetConfig();
            cc.serverUrl = server.Url;
            Countly.Instance.Init(cc).Wait();

            bool scRequestSent = false;
            foreach (MockHttpServer.RequestInfo r in server.Requests) {
                if (r.Body.Contains("method=sc") && r.Path.Contains("/o/sdk")) { scRequestSent = true; }
            }
            Assert.True(scRequestSent);
            Assert.Equal(33, Countly.Instance.Configuration.MaxKeyLength);
            Assert.False(Countly.Instance.moduleServerConfig.GetNetworkingEnabled());
            server.Dispose();
        }

        [Fact]
        /// <summary>An invalid envelope (missing v/t/c) is rejected; defaults are kept.</summary>
        public void FetchServerConfig_InvalidResponse_KeepsDefaults()
        {
            MockHttpServer server = new MockHttpServer((body) =>
                body.Contains("method=sc") ? "{\"garbage\":true}" : null);
            CountlyConfig cc = TestHelper.GetConfig();
            cc.serverUrl = server.Url;
            Countly.Instance.Init(cc).Wait();

            Assert.Equal(128, Countly.Instance.Configuration.MaxKeyLength);
            Assert.True(Countly.Instance.moduleServerConfig.GetNetworkingEnabled());
            server.Dispose();
        }

        [Fact]
        /// <summary>DisableSDKBehaviorSettingsUpdates skips the fetch yet still applies stored settings.</summary>
        public void DisableUpdates_SkipsFetch_ButAppliesStored()
        {
            Storage.Instance.SaveToFile<ServerConfigEntity>(
                ModuleServerConfig.serverConfigFilename,
                new ServerConfigEntity { Json = "{\"v\":1,\"t\":1,\"c\":{\"lkl\":55}}" }).Wait();
            int scCalls = 0;
            MockHttpServer server = new MockHttpServer((body) => {
                if (body.Contains("method=sc")) { scCalls++; return "{\"v\":1,\"t\":2,\"c\":{\"lkl\":99}}"; }
                return null;
            });
            CountlyConfig cc = TestHelper.GetConfig();
            cc.serverUrl = server.Url;
            cc.DisableSDKBehaviorSettingsUpdates();
            Countly.Instance.Init(cc).Wait();

            Assert.Equal(0, scCalls);
            Assert.Equal(55, Countly.Instance.Configuration.MaxKeyLength);
            server.Dispose();
        }

        [Fact]
        /// <summary>Successive fetches merge per-key rather than replacing the stored config.</summary>
        public void FetchServerConfig_MergesAcrossFetches()
        {
            string response = "{\"v\":1,\"t\":1,\"c\":{\"lkl\":33}}";
            MockHttpServer server = new MockHttpServer((body) => body.Contains("method=sc") ? response : null);
            CountlyConfig cc = TestHelper.GetConfig();
            cc.serverUrl = server.Url;
            Countly.Instance.Init(cc).Wait();
            Assert.Equal(33, Countly.Instance.Configuration.MaxKeyLength);

            response = "{\"v\":1,\"t\":2,\"c\":{\"lvs\":44}}";
            Countly.Instance.moduleServerConfig.FetchServerConfig().Wait();
            Assert.Equal(33, Countly.Instance.Configuration.MaxKeyLength); // retained via merge
            Assert.Equal(44, Countly.Instance.Configuration.MaxValueSize); // newly added
            server.Dispose();
        }

        [Fact]
        /// <summary>tracking=false blocks event capture (event never enters the queue).</summary>
        public void Tracking_Disabled_BlocksEventCapture()
        {
            MockHttpServer server = new MockHttpServer((body) =>
                body.Contains("method=sc") ? "{\"v\":1,\"t\":1,\"c\":{\"tracking\":false}}" : null);
            CountlyConfig cc = TestHelper.GetConfig();
            cc.serverUrl = server.Url;
            Countly.Instance.Init(cc).Wait();
            Assert.False(Countly.Instance.moduleServerConfig.GetTrackingEnabled());

            Countly.RecordEvent("test_event", 1, null, null).Wait();
            Assert.Empty(Countly.Instance.Events);
            server.Dispose();
        }

        [Fact]
        /// <summary>networking=false stops sending but data stays queued locally.</summary>
        public void Networking_Disabled_BlocksUpload_ButQueues()
        {
            MockHttpServer server = new MockHttpServer((body) =>
                body.Contains("method=sc") ? "{\"v\":1,\"t\":1,\"c\":{\"networking\":false}}" : null);
            CountlyConfig cc = TestHelper.GetConfig();
            cc.serverUrl = server.Url;
            Countly.Instance.Init(cc).Wait();
            Assert.False(Countly.Instance.moduleServerConfig.GetNetworkingEnabled());

            Countly.RecordEvent("e", 1, null, null).Wait();
            Countly.Instance.Upload().Wait();
            Assert.NotEmpty(Countly.Instance.Events); // captured but not uploaded
            server.Dispose();
        }

        [Fact]
        /// <summary>Feature gates default to enabled (only 'ecz' defaults to disabled).</summary>
        public void FeatureGates_Defaults()
        {
            CountlyConfig cc = TestHelper.GetConfig();
            cc.DisableSDKBehaviorSettingsUpdates();
            Countly.Instance.Init(cc).Wait();

            ModuleServerConfig sc = Countly.Instance.moduleServerConfig;
            Assert.True(sc.GetSessionTrackingEnabled());
            Assert.True(sc.GetViewTrackingEnabled());
            Assert.True(sc.GetCustomEventTrackingEnabled());
            Assert.True(sc.GetCrashReportingEnabled());
            Assert.True(sc.GetLocationTrackingEnabled());
            Assert.True(sc.GetRefreshContentZoneEnabled());
            Assert.False(sc.GetEnterContentZoneEnabled());
        }

        [Fact]
        /// <summary>st=false blocks session begin/update/end requests.</summary>
        public void SessionTracking_Disabled_BlocksSessionRequests()
        {
            CountlyConfig cc = TestHelper.GetConfig();
            cc.SetSDKBehaviorSettings("{\"c\":{\"st\":false}}");
            cc.DisableSDKBehaviorSettingsUpdates();
            Countly.Instance.Init(cc).Wait();
            Countly.Instance.StoredRequests.Clear();

            Countly.Instance.SessionBegin().Wait();
            Countly.Instance.SessionUpdate(30).Wait();
            Countly.Instance.SessionEnd().Wait();

            Assert.Empty(Countly.Instance.StoredRequests);
        }

        [Fact]
        /// <summary>cet=false blocks custom events but reserved events (views) still record.</summary>
        public void CustomEventTracking_Disabled_BlocksCustomEvents_AllowsViews()
        {
            CountlyConfig cc = TestHelper.GetConfig();
            cc.SetSDKBehaviorSettings("{\"c\":{\"cet\":false}}");
            cc.DisableSDKBehaviorSettingsUpdates();
            Countly.Instance.Init(cc).Wait();

            Countly.RecordEvent("custom_event", 1, null, null).Wait();
            Assert.Empty(Countly.Instance.Events);

            Countly.Instance.RecordView("home").Wait();
            Assert.Single(Countly.Instance.Events);
            Assert.Equal("[CLY]_view", Countly.Instance.Events[0].Key);
        }

        [Fact]
        /// <summary>vt=false blocks view recording; custom events still record.</summary>
        public void ViewTracking_Disabled_BlocksViews_AllowsCustomEvents()
        {
            CountlyConfig cc = TestHelper.GetConfig();
            cc.SetSDKBehaviorSettings("{\"c\":{\"vt\":false}}");
            cc.DisableSDKBehaviorSettingsUpdates();
            Countly.Instance.Init(cc).Wait();

            bool viewResult = Countly.Instance.RecordView("home").Result;
            Assert.False(viewResult);
            Assert.Empty(Countly.Instance.Events);

            Countly.RecordEvent("custom_event", 1, null, null).Wait();
            Assert.Single(Countly.Instance.Events);
            Assert.Equal("custom_event", Countly.Instance.Events[0].Key);
        }

        [Fact]
        /// <summary>crt=false blocks crash recording.</summary>
        public void CrashReporting_Disabled_BlocksExceptions()
        {
            CountlyConfig cc = TestHelper.GetConfig();
            cc.SetSDKBehaviorSettings("{\"c\":{\"crt\":false}}");
            cc.DisableSDKBehaviorSettingsUpdates();
            Countly.Instance.Init(cc).Wait();

            Countly.RecordException("some error").Wait();
            Assert.Empty(Countly.Instance.Exceptions);
        }

        [Fact]
        /// <summary>lt=false ignores location calls and blanks the session location.</summary>
        public void LocationTracking_Disabled_IgnoresLocationCalls()
        {
            CountlyConfig cc = TestHelper.GetConfig();
            cc.SetSDKBehaviorSettings("{\"c\":{\"lt\":false}}");
            cc.DisableSDKBehaviorSettingsUpdates();
            Countly.Instance.Init(cc).Wait();
            Countly.Instance.StoredRequests.Clear();

            Countly.Instance.SetLocation("1.1,2.2", "1.1.1.1", "US", "Ankara").Wait();
            Countly.Instance.DisableLocation().Wait();
            Assert.Empty(Countly.Instance.StoredRequests);

            // with location tracking off, begin_session must carry an empty location param
            Countly.Instance.SessionBegin().Wait();
            Assert.Single(Countly.Instance.StoredRequests);
            StoredRequest sr = Countly.Instance.StoredRequests.Peek();
            Assert.Contains("begin_session", sr.Request);
            Assert.Contains("location=", sr.Request);
            Assert.DoesNotContain("1.1%2C2.2", sr.Request);
        }

        [Fact]
        /// <summary>Content keys apply: ecz/rcz to the provider, czi onto the configuration.</summary>
        public void ContentKeys_Applied()
        {
            CountlyConfig cc = TestHelper.GetConfig();
            cc.SetSDKBehaviorSettings("{\"c\":{\"ecz\":true,\"rcz\":false,\"czi\":20}}");
            cc.DisableSDKBehaviorSettingsUpdates();
            Countly.Instance.Init(cc).Wait();

            Assert.True(Countly.Instance.moduleServerConfig.GetEnterContentZoneEnabled());
            Assert.False(Countly.Instance.moduleServerConfig.GetRefreshContentZoneEnabled());
            Assert.Equal(20, Countly.Instance.Configuration.ContentZoneTimerInterval);
        }

        [Fact]
        /// <summary>czi accepts 15, the smallest valid interval.</summary>
        public void ContentZoneInterval_AcceptsFifteen()
        {
            CountlyConfig cc = TestHelper.GetConfig();
            cc.SetSDKBehaviorSettings("{\"c\":{\"czi\":15}}");
            cc.DisableSDKBehaviorSettingsUpdates();
            Countly.Instance.Init(cc).Wait();

            Assert.Equal(15, Countly.Instance.Configuration.ContentZoneTimerInterval);
        }

        [Fact]
        /// <summary>czi drops 14, one below the smallest valid interval.</summary>
        public void ContentZoneInterval_DropsFourteen()
        {
            CountlyConfig cc = TestHelper.GetConfig();
            cc.SetSDKBehaviorSettings("{\"c\":{\"czi\":14}}");
            cc.DisableSDKBehaviorSettingsUpdates();
            Countly.Instance.Init(cc).Wait();

            Assert.Equal(30, Countly.Instance.Configuration.ContentZoneTimerInterval);
        }

        [Fact]
        /// <summary>Invalid feature-gate values are dropped: wrong types, and czi below 15.</summary>
        public void Sanitize_DropsInvalidFeatureGateValues()
        {
            CountlyConfig cc = TestHelper.GetConfig();
            cc.SetSDKBehaviorSettings("{\"c\":{\"st\":\"nope\",\"vt\":1,\"czi\":10}}");
            cc.DisableSDKBehaviorSettingsUpdates();
            Countly.Instance.Init(cc).Wait();

            Assert.True(Countly.Instance.moduleServerConfig.GetSessionTrackingEnabled());
            Assert.True(Countly.Instance.moduleServerConfig.GetViewTrackingEnabled());
            Assert.Equal(30, Countly.Instance.Configuration.ContentZoneTimerInterval);
        }

        private static List<string> SegKeys(CountlyEvent e)
        {
            List<string> keys = new List<string>();
            foreach (SegmentationItem si in e.Segmentation.segmentation) { keys.Add(si.Key); }
            return keys;
        }

        [Fact]
        /// <summary>eb blocks the listed custom events, others still record.</summary>
        public void EventFilter_Blacklist_BlocksListedEvents()
        {
            CountlyConfig cc = TestHelper.GetConfig();
            cc.SetSDKBehaviorSettings("{\"c\":{\"eb\":[\"bad_event\"]}}");
            cc.DisableSDKBehaviorSettingsUpdates();
            Countly.Instance.Init(cc).Wait();

            Countly.RecordEvent("bad_event", 1, null, null).Wait();
            Assert.Empty(Countly.Instance.Events);

            Countly.RecordEvent("good_event", 1, null, null).Wait();
            Assert.Single(Countly.Instance.Events);
            Assert.Equal("good_event", Countly.Instance.Events[0].Key);
        }

        [Fact]
        /// <summary>ew allows only the listed custom events; reserved events are unaffected.</summary>
        public void EventFilter_Whitelist_AllowsOnlyListed_ReservedUnaffected()
        {
            CountlyConfig cc = TestHelper.GetConfig();
            cc.SetSDKBehaviorSettings("{\"c\":{\"ew\":[\"good_event\"]}}");
            cc.DisableSDKBehaviorSettingsUpdates();
            Countly.Instance.Init(cc).Wait();

            Countly.RecordEvent("other_event", 1, null, null).Wait();
            Assert.Empty(Countly.Instance.Events);

            Countly.RecordEvent("good_event", 1, null, null).Wait();
            Countly.Instance.RecordView("home").Wait();
            Assert.Equal(2, Countly.Instance.Events.Count); // whitelisted custom event + reserved view event
        }

        [Fact]
        /// <summary>sb strips the listed segmentation keys from custom events.</summary>
        public void SegmentationBlacklist_StripsKeys()
        {
            CountlyConfig cc = TestHelper.GetConfig();
            cc.SetSDKBehaviorSettings("{\"c\":{\"sb\":[\"secret\"]}}");
            cc.DisableSDKBehaviorSettingsUpdates();
            Countly.Instance.Init(cc).Wait();

            Segmentation seg = new Segmentation();
            seg.Add("secret", "1");
            seg.Add("keep", "2");
            Countly.RecordEvent("e", 1, seg).Wait();

            Assert.Single(Countly.Instance.Events);
            List<string> keys = SegKeys(Countly.Instance.Events[0]);
            Assert.DoesNotContain("secret", keys);
            Assert.Contains("keep", keys);
        }

        [Fact]
        /// <summary>sw keeps only the listed segmentation keys on custom events.</summary>
        public void SegmentationWhitelist_KeepsOnlyListed()
        {
            CountlyConfig cc = TestHelper.GetConfig();
            cc.SetSDKBehaviorSettings("{\"c\":{\"sw\":[\"keep\"]}}");
            cc.DisableSDKBehaviorSettingsUpdates();
            Countly.Instance.Init(cc).Wait();

            Segmentation seg = new Segmentation();
            seg.Add("keep", "1");
            seg.Add("other", "2");
            Countly.RecordEvent("e", 1, seg).Wait();

            List<string> keys = SegKeys(Countly.Instance.Events[0]);
            Assert.Contains("keep", keys);
            Assert.DoesNotContain("other", keys);
        }

        [Fact]
        /// <summary>esb applies per event: only the named event loses the listed keys.</summary>
        public void EventSegmentationFilter_AppliesPerEvent()
        {
            CountlyConfig cc = TestHelper.GetConfig();
            cc.SetSDKBehaviorSettings("{\"c\":{\"esb\":{\"e1\":[\"a\"]}}}");
            cc.DisableSDKBehaviorSettingsUpdates();
            Countly.Instance.Init(cc).Wait();

            Segmentation seg1 = new Segmentation();
            seg1.Add("a", "1");
            seg1.Add("b", "2");
            Countly.RecordEvent("e1", 1, seg1).Wait();

            Segmentation seg2 = new Segmentation();
            seg2.Add("a", "1");
            Countly.RecordEvent("e2", 1, seg2).Wait();

            List<string> e1Keys = SegKeys(Countly.Instance.Events[0]);
            Assert.DoesNotContain("a", e1Keys);
            Assert.Contains("b", e1Keys);
            Assert.Contains("a", SegKeys(Countly.Instance.Events[1])); // no rule for e2, all allowed
        }

        [Fact]
        /// <summary>upb removes the listed keys from custom user properties.</summary>
        public void UserPropertyFilter_Blacklist_RemovesFilteredKeys()
        {
            CountlyConfig cc = TestHelper.GetConfig();
            cc.SetSDKBehaviorSettings("{\"c\":{\"upb\":[\"secret\"]}}");
            cc.DisableSDKBehaviorSettingsUpdates();
            cc.DisableManualUserDetailsSave().DisableAutoSendUserDetails();
            Countly.Instance.Init(cc).Wait();

            Countly.UserDetails.Custom.Add("secret", "1");
            Countly.UserDetails.Custom.Add("ok", "2");

            Dictionary<string, string> custom = Countly.UserDetails.Custom.ToDictionary();
            Assert.False(custom.ContainsKey("secret"));
            Assert.Equal("2", custom["ok"]);
        }

        [Fact]
        /// <summary>upcl caps the custom user property count (oldest kept).</summary>
        public void UserPropertyCacheLimit_TrimsOverflow()
        {
            CountlyConfig cc = TestHelper.GetConfig();
            cc.SetSDKBehaviorSettings("{\"c\":{\"upcl\":2}}");
            cc.DisableSDKBehaviorSettingsUpdates();
            cc.DisableManualUserDetailsSave().DisableAutoSendUserDetails();
            Countly.Instance.Init(cc).Wait();

            Countly.UserDetails.Custom.Add("k1", "1");
            Countly.UserDetails.Custom.Add("k2", "2");
            Countly.UserDetails.Custom.Add("k3", "3");

            Dictionary<string, string> custom = Countly.UserDetails.Custom.ToDictionary();
            Assert.Equal(2, custom.Count);
            Assert.True(custom.ContainsKey("k1"));
            Assert.True(custom.ContainsKey("k2"));
            Assert.False(custom.ContainsKey("k3"));
        }

        [Fact]
        /// <summary>jte is parsed into the journey trigger set.</summary>
        public void JourneyTriggerEvents_Parsed()
        {
            CountlyConfig cc = TestHelper.GetConfig();
            cc.SetSDKBehaviorSettings("{\"c\":{\"jte\":[\"e1\"]}}");
            cc.DisableSDKBehaviorSettingsUpdates();
            Countly.Instance.Init(cc).Wait();

            Assert.True(Countly.Instance.moduleServerConfig.IsJourneyTriggerEvent("e1"));
            Assert.False(Countly.Instance.moduleServerConfig.IsJourneyTriggerEvent("e2"));
        }

        [Fact]
        /// <summary>dort drops queued requests older than the limit on upload; fresh ones stay.</summary>
        public void DropOldRequests_PrunedOnUpload()
        {
            CountlyConfig cc = TestHelper.GetConfig();
            cc.SetSDKBehaviorSettings("{\"c\":{\"dort\":1}}");
            cc.DisableSDKBehaviorSettingsUpdates();
            Countly.Instance.Init(cc).Wait();
            Countly.Instance.StoredRequests.Clear();

            long nowMs = (long)(DateTime.UtcNow - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalMilliseconds;
            long oldMs = nowMs - (2L * 60L * 60L * 1000L); // 2h old, limit is 1h
            Countly.Instance.StoredRequests.Enqueue(new StoredRequest("/i?app_key=APP_KEY&timestamp=" + oldMs + "&end_session=1"));
            Countly.Instance.StoredRequests.Enqueue(new StoredRequest("/i?app_key=APP_KEY&timestamp=" + nowMs + "&end_session=1"));

            Countly.Instance.Upload().Wait();

            Assert.Single(Countly.Instance.StoredRequests);
            Assert.Contains("timestamp=" + nowMs, Countly.Instance.StoredRequests.Peek().Request);
        }

        [Fact]
        /// <summary>An incoming blacklist evicts the stored whitelist of the same category (and applies).</summary>
        public void FilterLists_IncomingBlacklistEvictsStoredWhitelist()
        {
            Storage.Instance.SaveToFile<ServerConfigEntity>(
                ModuleServerConfig.serverConfigFilename,
                new ServerConfigEntity { Json = "{\"v\":1,\"t\":1,\"c\":{\"ew\":[\"a\"]}}" }).Wait();
            MockHttpServer server = new MockHttpServer((body) =>
                body.Contains("method=sc") ? "{\"v\":1,\"t\":2,\"c\":{\"eb\":[\"c\"]}}" : null);
            CountlyConfig cc = TestHelper.GetConfig();
            cc.serverUrl = server.Url;
            Countly.Instance.Init(cc).Wait();

            Assert.True(Countly.Instance.moduleServerConfig.IsEventKeyAllowed("b"));  // blacklist mode now
            Assert.False(Countly.Instance.moduleServerConfig.IsEventKeyAllowed("c"));

            ServerConfigEntity stored = Storage.Instance.LoadFromFile<ServerConfigEntity>(ModuleServerConfig.serverConfigFilename).Result;
            Assert.Contains("\"eb\"", stored.Json);
            Assert.DoesNotContain("\"ew\"", stored.Json);
            server.Dispose();
        }

        [Fact]
        /// <summary>Invalid filter values are dropped: non-array lists, negative dort, non-positive upcl.</summary>
        public void Sanitize_DropsInvalidFilterValues()
        {
            CountlyConfig cc = TestHelper.GetConfig();
            cc.SetSDKBehaviorSettings("{\"c\":{\"eb\":\"notarray\",\"esb\":[\"notobject\"],\"dort\":-1,\"upcl\":0}}");
            cc.DisableSDKBehaviorSettingsUpdates();
            Countly.Instance.Init(cc).Wait();

            Assert.True(Countly.Instance.moduleServerConfig.IsEventKeyAllowed("anything"));
            Assert.Equal(0, Countly.Instance.moduleServerConfig.GetDropOldRequestTimeHours());
            Assert.Equal(100, Countly.Instance.moduleServerConfig.GetUserPropertyCacheLimit());
        }

        [Fact]
        /// <summary>A device-ID change triggers an additional SBS fetch.</summary>
        public void ChangeDeviceId_TriggersRefetch()
        {
            int scCalls = 0;
            MockHttpServer server = new MockHttpServer((body) => {
                if (body.Contains("method=sc")) { scCalls++; return "{\"v\":1,\"t\":1,\"c\":{\"lkl\":50}}"; }
                return null;
            });
            CountlyConfig cc = TestHelper.GetConfig();
            cc.serverUrl = server.Url;
            Countly.Instance.Init(cc).Wait();
            Assert.Equal(1, scCalls);

            Countly.Instance.ChangeDeviceId("new_device_id").Wait();
            Assert.Equal(2, scCalls);
            server.Dispose();
        }

        // ---- backoff ----

        private long backoffNowMs = 1000000;

        /// <summary>
        /// A server that takes the given seconds of the test clock to answer each request whose body holds the mark
        /// </summary>
        private MockHttpServer SlowServer(int answerSeconds, Func<string, int> status = null, string mark = "slow=1")
        {
            return new MockHttpServer((body) => {
                if (body.Contains(mark)) {
                    Interlocked.Add(ref backoffNowMs, answerSeconds * 1000L);
                }
                return null;
            }, status);
        }

        /// <summary>
        /// Inits the SDK against the server with the given behavior settings, without the health check request, on the
        /// test clock, and empties the request queue
        /// </summary>
        private void InitForBackoff(MockHttpServer server, string settings, int maxQueueSize = 1000, bool autoSendUserDetails = true)
        {
            CountlyConfig cc = TestHelper.GetConfig();
            cc.serverUrl = server.Url;
            cc.DisableHealthCheck();
            cc.SetMaxRequestQueueSize(maxQueueSize);
            cc.SetSDKBehaviorSettings(settings);
            cc.DisableSDKBehaviorSettingsUpdates();
            cc.autoSendUserDetails = autoSendUserDetails;
            Countly.Instance.requestBackoff.clockMs = () => Interlocked.Read(ref backoffNowMs);
            Countly.Instance.Init(cc).Wait();
            Countly.Instance.StoredRequests.Clear();
        }

        /// <summary>
        /// The current wall-clock time in milliseconds since the Unix epoch, as request timestamps hold it
        /// </summary>
        private static long EpochMs()
        {
            return (long)(DateTime.UtcNow - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalMilliseconds;
        }

        /// <summary>
        /// Puts a request with the given "name" in the queue, marked "slow" when the server should answer it slowly
        /// </summary>
        private static void EnqueueNamed(string name, bool slow, long timestampMs = 0)
        {
            string request = "app_key=" + TestHelper.APP_KEY + "&timestamp=" + (timestampMs == 0 ? EpochMs() : timestampMs) + "&name=" + name + (slow ? "&slow=1" : "");
            Countly.Instance.StoredRequests.Enqueue(new StoredRequest(request));
        }

        /// <summary>
        /// Waits until the condition holds, or 15 seconds have passed
        /// </summary>
        private static void WaitUpTo15Seconds(Func<bool> condition)
        {
            DateTime deadline = DateTime.UtcNow.AddSeconds(15);
            while (!condition() && DateTime.UtcNow < deadline) {
                Thread.Sleep(50);
            }
        }

        /// <summary>
        /// The "name" of every queued request the server received, in order
        /// </summary>
        private static List<string> SentNames(MockHttpServer server)
        {
            return server.Requests.Where(r => r.Params.ContainsKey("name")).Select(r => r.Params["name"]).ToList();
        }

        /// <summary>
        /// Checks that the backoff settings hold their defaults: on, 10 seconds, half of the queue, 24 hours, 60 seconds
        /// </summary>
        private static void AssertBackoffDefaults()
        {
            ModuleServerConfig sc = Countly.Instance.moduleServerConfig;
            Assert.True(sc.GetBackoffEnabled());
            Assert.Equal(10, sc.GetBackoffAcceptedTimeoutSeconds());
            Assert.Equal(0.5, sc.GetBackoffQueuePercentage());
            Assert.Equal(24, sc.GetBackoffRequestAgeHours());
            Assert.Equal(60, sc.GetBackoffDurationSeconds());
        }

        [Fact]
        /// <summary>Without backoff settings the defaults apply: on, 10 seconds, half of the queue, 24 hours, 60 seconds.</summary>
        public void BackoffSettings_Defaults()
        {
            CountlyConfig cc = TestHelper.GetConfig();
            cc.DisableSDKBehaviorSettingsUpdates();
            Countly.Instance.Init(cc).Wait();

            AssertBackoffDefaults();
        }

        [Fact]
        /// <summary>The backoff settings are read from the behavior settings.</summary>
        public void BackoffSettings_Applied()
        {
            CountlyConfig cc = TestHelper.GetConfig();
            cc.SetSDKBehaviorSettings("{\"c\":{\"bom\":false,\"bom_at\":3,\"bom_rqp\":0.25,\"bom_ra\":2,\"bom_d\":5}}");
            cc.DisableSDKBehaviorSettingsUpdates();
            Countly.Instance.Init(cc).Wait();

            ModuleServerConfig sc = Countly.Instance.moduleServerConfig;
            Assert.False(sc.GetBackoffEnabled());
            Assert.Equal(3, sc.GetBackoffAcceptedTimeoutSeconds());
            Assert.Equal(0.25, sc.GetBackoffQueuePercentage());
            Assert.Equal(2, sc.GetBackoffRequestAgeHours());
            Assert.Equal(5, sc.GetBackoffDurationSeconds());
        }

        [Fact]
        /// <summary>A queue share of exactly 1, sent as a whole number, is accepted.</summary>
        public void BackoffSettings_QueueShareOfOne_Accepted()
        {
            CountlyConfig cc = TestHelper.GetConfig();
            cc.SetSDKBehaviorSettings("{\"c\":{\"bom_rqp\":1}}");
            cc.DisableSDKBehaviorSettingsUpdates();
            Countly.Instance.Init(cc).Wait();

            Assert.Equal(1.0, Countly.Instance.moduleServerConfig.GetBackoffQueuePercentage());
        }

        [Theory]
        [InlineData("\"bom\":\"no\",\"bom_at\":0,\"bom_rqp\":0,\"bom_ra\":-2,\"bom_d\":2.5")]
        [InlineData("\"bom\":0,\"bom_at\":\"10\",\"bom_rqp\":1.5,\"bom_ra\":1.5,\"bom_d\":0")]
        [InlineData("\"bom\":null,\"bom_at\":-1,\"bom_rqp\":\"0.5\",\"bom_ra\":0,\"bom_d\":-60")]
        [InlineData("\"bom_rqp\":-0.5")]
        /// <summary>Backoff values of the wrong type or out of range are ignored, so the defaults stay.</summary>
        public void BackoffSettings_InvalidValuesIgnored(string values)
        {
            CountlyConfig cc = TestHelper.GetConfig();
            cc.SetSDKBehaviorSettings("{\"c\":{" + values + "}}");
            cc.DisableSDKBehaviorSettingsUpdates();
            Countly.Instance.Init(cc).Wait();

            AssertBackoffDefaults();
        }

        [Fact]
        /// <summary>
        /// A request answered in exactly the accepted time pauses the queue: sending stops, also when the app asks for
        /// it, and starts again once the backoff duration has passed.
        /// </summary>
        public void Backoff_SlowAnswer_PausesUntilDurationPassed()
        {
            using (MockHttpServer server = SlowServer(10)) {
                InitForBackoff(server, "{\"c\":{}}");
                EnqueueNamed("r1", true);
                EnqueueNamed("r2", false);
                EnqueueNamed("r3", false);

                Countly.Instance.Upload().Wait();
                Assert.Equal(new List<string> { "r1" }, SentNames(server));
                Assert.Equal(2, Countly.Instance.StoredRequests.Count);

                Interlocked.Add(ref backoffNowMs, 59999);
                Countly.Instance.AttemptToSendStoredRequests().Wait();
                Assert.Equal(new List<string> { "r1" }, SentNames(server));

                Interlocked.Add(ref backoffNowMs, 1);
                Countly.Instance.AttemptToSendStoredRequests().Wait();
                Assert.Equal(new List<string> { "r1", "r2", "r3" }, SentNames(server));
                Assert.Empty(Countly.Instance.StoredRequests);
            }
        }

        [Fact]
        /// <summary>After the backoff duration the queue is sent again without any call of the app.</summary>
        public void Backoff_ResumesByItself()
        {
            using (MockHttpServer server = SlowServer(10)) {
                InitForBackoff(server, "{\"c\":{\"bom_d\":1}}");
                EnqueueNamed("r1", true);
                EnqueueNamed("r2", false);

                Countly.Instance.Upload().Wait();
                Assert.Equal(new List<string> { "r1" }, SentNames(server));

                WaitUpTo15Seconds(() => SentNames(server).Count == 2);
                Assert.Equal(new List<string> { "r1", "r2" }, SentNames(server));
            }
        }

        [Fact]
        /// <summary>An answer faster than the accepted time does not pause the queue.</summary>
        public void Backoff_FastAnswer_NoPause()
        {
            using (MockHttpServer server = SlowServer(9)) {
                InitForBackoff(server, "{\"c\":{}}");
                EnqueueNamed("r1", true);
                EnqueueNamed("r2", false);

                Countly.Instance.Upload().Wait();
                Assert.Equal(new List<string> { "r1", "r2" }, SentNames(server));
                Assert.False(Countly.Instance.requestBackoff.IsPaused());
            }
        }

        [Fact]
        /// <summary>
        /// While more requests than the accepted share of the queue size are left, slow answers do not pause; at
        /// exactly that share they do.
        /// </summary>
        public void Backoff_FullerQueue_NoPauseUntilShareReached()
        {
            using (MockHttpServer server = SlowServer(10)) {
                InitForBackoff(server, "{\"c\":{\"bom_rqp\":0.5}}", 4);
                EnqueueNamed("r1", true);
                EnqueueNamed("r2", true);
                EnqueueNamed("r3", true);
                EnqueueNamed("r4", true);

                Countly.Instance.Upload().Wait();
                // after r1 three of four are left, more than half; after r2 two are left, exactly half
                Assert.Equal(new List<string> { "r1", "r2" }, SentNames(server));
                Assert.True(Countly.Instance.requestBackoff.IsPaused());
            }
        }

        [Fact]
        /// <summary>A slow answer to a request older than the accepted age does not pause the queue.</summary>
        public void Backoff_OldRequest_NoPause()
        {
            using (MockHttpServer server = SlowServer(10)) {
                InitForBackoff(server, "{\"c\":{\"bom_ra\":24}}");
                EnqueueNamed("r1", true, EpochMs() - 25L * 60L * 60L * 1000L);
                EnqueueNamed("r2", false);

                Countly.Instance.Upload().Wait();
                Assert.Equal(new List<string> { "r1", "r2" }, SentNames(server));
                Assert.False(Countly.Instance.requestBackoff.IsPaused());
            }
        }

        [Fact]
        /// <summary>A slow request that failed stays in the queue and neither pauses nor counts a backoff.</summary>
        public void Backoff_FailedRequest_NoPause()
        {
            bool fail = true;
            using (MockHttpServer server = SlowServer(10, _ => fail ? 500 : 200)) {
                InitForBackoff(server, "{\"c\":{}}");
                EnqueueNamed("r1", true);

                Assert.False(Countly.Instance.Upload().Result);
                Assert.Single(Countly.Instance.StoredRequests);
                Assert.False(Countly.Instance.requestBackoff.IsPaused());
                Assert.Equal(0, Countly.Instance.moduleHealthCheck.Snapshot().bom);
                Assert.Equal(0, Countly.Instance.moduleHealthCheck.LogCodeCount("w320"));

                // the same slow request succeeding pauses the queue
                fail = false;
                EnqueueNamed("r2", false);
                Countly.Instance.Upload().Wait();
                Assert.Equal(new List<string> { "r1", "r1" }, SentNames(server));
                Assert.True(Countly.Instance.requestBackoff.IsPaused());
                Assert.Equal(1, Countly.Instance.moduleHealthCheck.Snapshot().bom);
            }
        }

        [Fact]
        /// <summary>With "bom" false a slow answer does not pause the queue.</summary>
        public void Backoff_Disabled_NoPause()
        {
            using (MockHttpServer server = SlowServer(10)) {
                InitForBackoff(server, "{\"c\":{\"bom\":false}}");
                EnqueueNamed("r1", true);
                EnqueueNamed("r2", false);

                Countly.Instance.Upload().Wait();
                Assert.Equal(new List<string> { "r1", "r2" }, SentNames(server));
                Assert.Equal(0, Countly.Instance.moduleHealthCheck.Snapshot().bom);
            }
        }

        [Fact]
        /// <summary>
        /// Each backoff counts one, the longest series of backoffs without a request answered in time is kept, and a
        /// backoff counts w320, plus w321 when it follows another one.
        /// </summary>
        public void Backoff_CountedInHealthCheck()
        {
            using (MockHttpServer server = SlowServer(10)) {
                InitForBackoff(server, "{\"c\":{}}");
                EnqueueNamed("a", true);
                EnqueueNamed("b", true);
                EnqueueNamed("c", false);
                EnqueueNamed("d", true);

                Countly.Instance.Upload().Wait();
                Interlocked.Add(ref backoffNowMs, 60000);
                Countly.Instance.Upload().Wait();
                Interlocked.Add(ref backoffNowMs, 60000);
                Countly.Instance.Upload().Wait();

                Assert.Equal(new List<string> { "a", "b", "c", "d" }, SentNames(server));
                HealthSnapshot hc = Countly.Instance.moduleHealthCheck.Snapshot();
                Assert.Equal(3, hc.bom);
                Assert.Equal(2, hc.cbom);
                Assert.Equal(3, Countly.Instance.moduleHealthCheck.LogCodeCount("w320"));
                Assert.Equal(1, Countly.Instance.moduleHealthCheck.LogCodeCount("w321"));
            }
        }

        [Fact]
        /// <summary>A pause after the last request of a run is reported by the health check of the next run.</summary>
        public void Backoff_BeforeTheAppEnds_IsCountedInTheNextRun()
        {
            using (MockHttpServer server = SlowServer(10)) {
                InitForBackoff(server, "{\"c\":{}}");
                EnqueueNamed("r1", true);
                Countly.Instance.Upload().Wait();
                Assert.True(Countly.Instance.requestBackoff.IsPaused());

                Countly.Instance.HaltInternal(false).Wait();
                InitForBackoff(server, "{\"c\":{}}");
                Assert.Equal(1, Countly.Instance.moduleHealthCheck.Snapshot().bom);
            }
        }

        [Fact]
        /// <summary>The largest backoff duration the server can send pauses for the longest time a timer allows instead of failing.</summary>
        public void Backoff_LargestDuration_PausesForTheLongestAllowedTime()
        {
            using (MockHttpServer server = SlowServer(10)) {
                InitForBackoff(server, "{\"c\":{\"bom_d\":2147483647}}");
                EnqueueNamed("r1", true);
                EnqueueNamed("r2", false);

                Assert.False(Countly.Instance.Upload().Result);
                Assert.Equal(new List<string> { "r1" }, SentNames(server));

                Interlocked.Add(ref backoffNowMs, RequestBackoff.MaxTimerMs - 1);
                Assert.True(Countly.Instance.requestBackoff.IsPaused());
                Interlocked.Add(ref backoffNowMs, 1);
                Countly.Instance.Upload().Wait();
                Assert.Equal(new List<string> { "r1", "r2" }, SentNames(server));
            }
        }

        [Fact]
        /// <summary>
        /// While the request queue is paused, events and crashes wait too, and are sent once the pause has ended.
        /// </summary>
        public void Backoff_EventsAndCrashesWaitForThePause()
        {
            using (MockHttpServer server = SlowServer(10)) {
                InitForBackoff(server, "{\"c\":{}}");
                EnqueueNamed("r1", true);
                Countly.Instance.Upload().Wait();
                int sentBefore = server.Requests.Count;

                Countly.RecordEvent("paused_event").Wait();
                Countly.RecordException("paused_crash").Wait();
                Countly.Instance.AttemptToSendStoredRequests().Wait();
                Assert.Equal(sentBefore, server.Requests.Count);
                Assert.Single(Countly.Instance.Events);
                Assert.Single(Countly.Instance.Exceptions);

                Interlocked.Add(ref backoffNowMs, 60000);
                Countly.Instance.Upload().Wait();
                Assert.Contains(server.Requests, r => r.Params.ContainsKey("events") && r.Params["events"].Contains("paused_event"));
                Assert.Contains(server.Requests, r => r.Params.ContainsKey("crash") && r.Params["crash"].Contains("paused_crash"));
                Assert.Empty(Countly.Instance.Events);
                Assert.Empty(Countly.Instance.Exceptions);
            }
        }

        [Theory]
        [InlineData("event")]
        [InlineData("crash")]
        [InlineData("user details")]
        /// <summary>
        /// Events, crashes and user details are sent on their own and not as stored requests. A slow answer to one of
        /// them pauses sending too, and is counted.
        /// </summary>
        public void Backoff_SlowAnswerToOtherData_Pauses(string kind)
        {
            using (MockHttpServer server = SlowServer(10, mark: "slow_data")) {
                InitForBackoff(server, "{\"c\":{}}", autoSendUserDetails: false);
                if (kind == "event") {
                    Countly.RecordEvent("slow_data").Wait();
                } else if (kind == "crash") {
                    Countly.RecordException("slow_data").Wait();
                } else {
                    // the save starts the upload in the background
                    Countly.UserDetails.Name = "slow_data";
                    Countly.UserDetails.Save();
                    WaitUpTo15Seconds(() => Countly.Instance.requestBackoff.IsPaused());
                }
                Assert.Single(server.Requests.Where(r => r.Body.Contains("slow_data")));
                Assert.True(Countly.Instance.requestBackoff.IsPaused());
                Assert.Equal(1, Countly.Instance.moduleHealthCheck.Snapshot().bom);

                int sentBefore = server.Requests.Count;
                Countly.RecordEvent("waiting_event").Wait();
                Assert.Equal(sentBefore, server.Requests.Count);

                Interlocked.Add(ref backoffNowMs, 60000);
                Countly.Instance.Upload().Wait();
                Assert.Single(server.Requests.Where(r => r.Body.Contains("waiting_event")));
            }
        }

        [Theory]
        [InlineData(23, true)]
        [InlineData(25, false)]
        /// <summary>
        /// Sessions stored by an earlier SDK version are sent on their own. A slow answer to one pauses sending when the
        /// session is recent, and not when it is older than the age limit of 24 hours.
        /// </summary>
        public void Backoff_SlowAnswerToStoredSession_PausesWhenRecent(int ageHours, bool pauses)
        {
            using (MockHttpServer server = SlowServer(10)) {
                InitForBackoff(server, "{\"c\":{}}");
                Countly.Instance.Sessions.Add(new BeginSession { Content = "/i?app_key=" + TestHelper.APP_KEY + "&device_id=" + TestHelper.DEVICE_ID + "&begin_session=1&timestamp=" + (EpochMs() - ageHours * 3600000L) + "&slow=1" });

                Countly.Instance.Upload().Wait();
                Assert.Single(server.Requests.Where(r => (r.Path + r.Body).Contains("slow=1")));
                Assert.Empty(Countly.Instance.Sessions);
                Assert.Equal(pauses, Countly.Instance.requestBackoff.IsPaused());
                Assert.Equal(pauses ? 1 : 0, Countly.Instance.moduleHealthCheck.Snapshot().bom);
            }
        }

        [Fact]
        /// <summary>The pause is kept in memory only: after halt and a new init the queue is sent at once.</summary>
        public void Backoff_HaltEndsThePause()
        {
            using (MockHttpServer server = SlowServer(10)) {
                InitForBackoff(server, "{\"c\":{}}");
                EnqueueNamed("r1", true);
                Countly.Instance.Upload().Wait();
                Assert.True(Countly.Instance.requestBackoff.IsPaused());

                Countly.Instance.HaltInternal().Wait();
                Assert.False(Countly.Instance.requestBackoff.IsPaused());

                InitForBackoff(server, "{\"c\":{}}");
                EnqueueNamed("r2", false);
                Countly.Instance.Upload().Wait();
                Assert.Equal(new List<string> { "r1", "r2" }, SentNames(server));
            }
        }

        /// <summary>
        /// The last request the server received whose body holds the mark, after waiting for one
        /// </summary>
        private static MockHttpServer.RequestInfo LastRequestWith(MockHttpServer server, string mark)
        {
            WaitUpTo15Seconds(() => server.Requests.Any(r => r.Body.Contains(mark)));
            return server.Requests.Last(r => r.Body.Contains(mark));
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        /// <summary>
        /// Events, crashes and user details that wait to be sent, because of a pause or because the server is down, keep
        /// the device ID they were recorded with when it changes without merge.
        /// </summary>
        public void ChangeDeviceId_WithoutMerge_WaitingDataKeepsTheOldId(bool paused)
        {
            bool down = false;
            using (MockHttpServer server = SlowServer(10, _ => down ? 503 : 200)) {
                InitForBackoff(server, "{\"c\":{}}", autoSendUserDetails: false);
                EnqueueNamed("r1", paused);
                Countly.Instance.Upload().Wait();
                Assert.Equal(paused, Countly.Instance.requestBackoff.IsPaused());
                down = !paused;

                Countly.RecordEvent("event_of_the_old_user").Wait();
                Countly.RecordException("crash_of_the_old_user").Wait();
                Countly.UserDetails.Name = "name_of_the_old_user";
                Countly.UserDetails.Save();
                WaitUpTo15Seconds(() => !Countly.Instance.uploadInProgress);
                Countly.Instance.ChangeDeviceId("new_user").Wait();
                Countly.RecordEvent("event_of_the_new_user").Wait();

                WaitUpTo15Seconds(() => !Countly.Instance.uploadInProgress);
                down = false;
                Interlocked.Add(ref backoffNowMs, 60000);
                Countly.Instance.Upload().Wait();
                Assert.Equal(TestHelper.DEVICE_ID, LastRequestWith(server, "event_of_the_old_user").Params["device_id"]);
                Assert.Equal(TestHelper.DEVICE_ID, LastRequestWith(server, "crash_of_the_old_user").Params["device_id"]);
                Assert.Equal(TestHelper.DEVICE_ID, LastRequestWith(server, "name_of_the_old_user").Params["device_id"]);
                Assert.Equal("new_user", LastRequestWith(server, "event_of_the_new_user").Params["device_id"]);
            }
        }

        [Fact]
        /// <summary>
        /// With "DisableAutoSendUserDetails" the user details are sent whole on every save, so a device ID change without
        /// merge empties them: the new user gets only what is saved after it.
        /// </summary>
        public void ChangeDeviceId_WithoutMerge_NewUserDoesNotGetTheOldDetails()
        {
            using (MockHttpServer server = new MockHttpServer()) {
                InitForBackoff(server, "{\"c\":{}}", autoSendUserDetails: false);
                Countly.UserDetails.Name = "old_name";
                Countly.UserDetails.Custom.Add("plan", "old_plan");
                Countly.UserDetails.Save();
                Assert.Equal(TestHelper.DEVICE_ID, LastRequestWith(server, "old_name").Params["device_id"]);
                WaitUpTo15Seconds(() => !Countly.Instance.uploadInProgress);

                Countly.Instance.ChangeDeviceId("new_user").Wait();
                WaitUpTo15Seconds(() => !Countly.Instance.uploadInProgress);
                Assert.Null(Countly.UserDetails.Name);
                Countly.UserDetails.Username = "new_username";
                Countly.UserDetails.Save();

                Assert.Equal("{\"username\":\"new_username\"}", LastRequestWith(server, "new_username").Params["user_details"]);
                Assert.All(server.Requests.Where(r => r.Body.Contains("device_id=new_user")), r => Assert.DoesNotContain("old_", r.Body.Replace("old_device_id", "")));
            }
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        /// <summary>
        /// A custom property is sent also when it is added after the user details were emptied, which a send does, or a device
        /// ID change without merge when automatic sending is off.
        /// </summary>
        public void CustomProperty_AddedAfterTheUserDetailsWereEmptied_IsSent(bool autoSendUserDetails)
        {
            using (MockHttpServer server = new MockHttpServer()) {
                InitForBackoff(server, "{\"c\":{}}", autoSendUserDetails: autoSendUserDetails);
                Countly.UserDetails.Custom.Add("plan", "free");
                Countly.UserDetails.Save();
                Countly.Instance.Upload().Wait();
                Assert.Equal("{\"custom\":{\"plan\":\"free\"}}", LastRequestWith(server, "free").Params["user_details"]);
                WaitUpTo15Seconds(() => !Countly.Instance.uploadInProgress);
                if (!autoSendUserDetails) {
                    Countly.Instance.ChangeDeviceId("new_user").Wait();
                }

                Countly.UserDetails.Custom.Add("plan", "gold");
                Countly.UserDetails.Save();
                Countly.Instance.Upload().Wait();
                MockHttpServer.RequestInfo sent = LastRequestWith(server, "gold");
                Assert.Equal("{\"custom\":{\"plan\":\"gold\"}}", sent.Params["user_details"]);
                Assert.Equal(autoSendUserDetails ? TestHelper.DEVICE_ID : "new_user", sent.Params["device_id"]);
            }
        }

        [Theory]
        [InlineData("event")]
        [InlineData("crash")]
        /// <summary>
        /// An event or a crash that is being sent while the device ID changes without merge keeps the old ID when its send
        /// fails and it is sent again.
        /// </summary>
        public void ChangeDeviceId_WithoutMerge_DataBeingSentKeepsTheOldId(string kind)
        {
            int attempts = 0;
            using (ManualResetEvent release = new ManualResetEvent(false))
            using (MockHttpServer server = new MockHttpServer(body => {
                if (body.Contains("held_data") && Interlocked.Increment(ref attempts) == 1) {
                    release.WaitOne(10000);
                }
                return null;
            }, body => body.Contains("held_data") && attempts == 1 ? 503 : 200)) {
                InitForBackoff(server, "{\"c\":{}}");
                var recording = kind == "event" ? Countly.RecordEvent("held_data") : Countly.RecordException("held_data");
                WaitUpTo15Seconds(() => attempts == 1);

                Countly.Instance.ChangeDeviceId("new_user").Wait();
                Countly.Instance.ChangeDeviceId("newest_user").Wait();
                release.Set();
                recording.Wait();
                Countly.Instance.Upload().Wait();

                List<MockHttpServer.RequestInfo> sent = server.Requests.Where(r => r.Body.Contains("held_data")).ToList();
                Assert.Equal(2, sent.Count);
                Assert.All(sent, r => Assert.Equal(TestHelper.DEVICE_ID, r.Params["device_id"]));
                Assert.Empty(Countly.Instance.Events);
                Assert.Empty(Countly.Instance.Exceptions);
                Assert.Empty(Countly.Instance.StoredRequests);
            }
        }

        [Theory]
        [InlineData("event", false)]
        [InlineData("crash", false)]
        [InlineData("event", true)]
        /// <summary>
        /// An event or a crash whose send fails while a device ID or app key change is under way, before the new value is set,
        /// keeps the old ones as well.
        /// </summary>
        public void OwnerChange_SendThatFailsBeforeTheSwitch_KeepsTheOldOwner(string kind, bool changeAppKey)
        {
            bool down = true;
            using (ManualResetEvent release = new ManualResetEvent(false))
            using (MockHttpServer server = new MockHttpServer(body => {
                if (down && body.Contains("held_data")) {
                    release.WaitOne(10000);
                }
                return null;
            }, _ => down ? 503 : 200)) {
                InitForBackoff(server, "{\"c\":{}}");
                Countly.Instance.SessionBegin().Wait();
                Countly.Instance.StoredRequests.Clear();
                var recording = kind == "event" ? Countly.RecordEvent("held_data") : Countly.RecordException("held_data");
                WaitUpTo15Seconds(() => server.Requests.Any(r => r.Body.Contains("held_data")));

                UtilityHelper.LogListenerHook = (line, _) => {
                    if (line.Contains("EndSessionInternal'")) {
                        release.Set();
                        recording.Wait();
                    }
                };
                (changeAppKey ? Countly.Instance.ChangeAppKey("new_app") : Countly.Instance.ChangeDeviceId("new_user")).Wait();
                int failed = server.Requests.Count(r => r.Body.Contains("held_data"));
                down = false;
                Countly.Instance.Upload().Wait();

                List<MockHttpServer.RequestInfo> sent = server.Requests.Where(r => r.Body.Contains("held_data")).ToList();
                Assert.Equal(failed + 1, sent.Count);
                Assert.All(sent, r => Assert.Equal(TestHelper.DEVICE_ID, r.Params["device_id"]));
                Assert.All(sent, r => Assert.Equal(TestHelper.APP_KEY, r.Params["app_key"]));
            }
        }

        [Theory]
        [InlineData("event", false)]
        [InlineData("crash", false)]
        [InlineData("event", true)]
        [InlineData("crash", true)]
        /// <summary>
        /// An event or a crash recorded while a device ID or app key change ends the session keeps the old device ID and app
        /// key, because the change is not done yet.
        /// </summary>
        public void OwnerChange_DataRecordedDuringTheSessionEnd_KeepsTheOldOwner(string kind, bool changeAppKey)
        {
            using (MockHttpServer server = new MockHttpServer()) {
                InitForBackoff(server, "{\"c\":{}}");
                Countly.Instance.SessionBegin().Wait();
                bool recorded = false;
                UtilityHelper.LogListenerHook = (message, level) => {
                    if (!recorded && message.Contains("EndSessionInternal'")) {
                        recorded = true;
                        (kind == "event" ? Countly.RecordEvent("late_data") : Countly.RecordException("late_data")).Wait();
                    }
                };

                (changeAppKey ? Countly.Instance.ChangeAppKey("new_app") : Countly.Instance.ChangeDeviceId("new_user")).Wait();
                Assert.True(recorded);
                Countly.Instance.Upload().Wait();

                MockHttpServer.RequestInfo sent = Assert.Single(server.Requests.Where(r => r.Body.Contains("late_data")));
                Assert.Equal(TestHelper.DEVICE_ID, sent.Params["device_id"]);
                Assert.Equal(TestHelper.APP_KEY, sent.Params["app_key"]);
            }
        }

        [Theory]
        [InlineData(true, false)]
        [InlineData(false, false)]
        [InlineData(true, true)]
        [InlineData(false, true)]
        /// <summary>
        /// User details and custom property modifiers recorded while a device ID or app key change ends the session keep the
        /// old device ID and app key, because the change is not done yet.
        /// </summary>
        public void OwnerChange_UserDetailsRecordedDuringTheSessionEnd_KeepTheOldOwner(bool autoSendUserDetails, bool changeAppKey)
        {
            using (MockHttpServer server = new MockHttpServer()) {
                InitForBackoff(server, "{\"c\":{}}", autoSendUserDetails: autoSendUserDetails);
                Countly.Instance.SessionBegin().Wait();
                bool sessionEnds = false, recorded = false;
                UtilityHelper.LogListenerHook = (message, level) => {
                    sessionEnds = sessionEnds || message.Contains("EndSessionInternal");
                    if (sessionEnds && !recorded && message.Contains("Calling 'Upload'")) {
                        recorded = true;
                        Countly.UserDetails.Name = "name_of_the_old_user";
                        Countly.UserDetails.Save();
                        Countly.UserDetails.IncrementBy("coins", 5);
                    }
                };

                (changeAppKey ? Countly.Instance.ChangeAppKey("new_app") : Countly.Instance.ChangeDeviceId("new_user")).Wait();
                Assert.True(recorded);
                Countly.UserDetails.Save();
                Countly.Instance.Upload().Wait();
                WaitUpTo15Seconds(() => Countly.Instance.StoredRequests.Count == 0 && !Countly.Instance.uploadInProgress);

                Func<string, MockHttpServer.RequestInfo[]> with = mark => server.Requests.Where(r => r.Body.Contains(mark)).ToArray();
                Func<MockHttpServer.RequestInfo, bool> ofTheOldOwner = r => r.Params["device_id"] == TestHelper.DEVICE_ID && r.Params["app_key"] == TestHelper.APP_KEY;
                Assert.Contains(with("name_of_the_old_user"), r => ofTheOldOwner(r));
                Assert.DoesNotContain(with("name_of_the_old_user"), r => r.Params["device_id"] != TestHelper.DEVICE_ID);
                Assert.True(ofTheOldOwner(Assert.Single(with("coins"))));
            }
        }

        [Theory]
        [InlineData("event")]
        [InlineData("crash")]
        [InlineData("user details")]
        /// <summary>
        /// What was recorded before the behavior settings turned tracking off is still sent after a device ID change without
        /// merge, like what waits in the request queue.
        /// </summary>
        public void ChangeDeviceId_WithoutMerge_TrackingTurnedOff_RecordedDataIsSent(string kind)
        {
            string tracking = "true";
            using (MockHttpServer server = new MockHttpServer(
                body => body.Contains("method=sc") ? "{\"v\":1,\"t\":1,\"c\":{\"tracking\":" + tracking + "}}" : null,
                body => body.Contains("waiting_data") && tracking == "true" ? 503 : 200)) {
                CountlyConfig cc = TestHelper.GetConfig();
                cc.serverUrl = server.Url;
                cc.DisableHealthCheck();
                cc.autoSendUserDetails = kind != "user details";
                Countly.Instance.Init(cc).Wait();
                if (kind == "user details") {
                    Countly.UserDetails.Name = "waiting_data";
                    Countly.UserDetails.Save();
                    WaitUpTo15Seconds(() => server.Requests.Any(r => r.Body.Contains("waiting_data")) && !Countly.Instance.uploadInProgress);
                } else {
                    (kind == "event" ? Countly.RecordEvent("waiting_data") : Countly.RecordException("waiting_data")).Wait();
                }

                tracking = "false";
                Countly.Instance.moduleServerConfig.FetchServerConfig().Wait();
                Assert.False(Countly.Instance.moduleServerConfig.GetTrackingEnabled());
                Countly.Instance.ChangeDeviceId("new_user").Wait();
                Countly.Instance.Upload().Wait();

                List<MockHttpServer.RequestInfo> sent = server.Requests.Where(r => r.Body.Contains("waiting_data")).ToList();
                Assert.Equal(2, sent.Count);
                Assert.Equal(TestHelper.DEVICE_ID, sent[1].Params["device_id"]);
            }
        }

        [Fact]
        /// <summary>
        /// While a device ID change without merge moves the waiting events into the request queue, they are in one of the two
        /// files at every moment, and the number of writes does not grow with the number of events.
        /// </summary>
        public void ChangeDeviceId_WithoutMerge_WaitingEventsAreAlwaysStored()
        {
            using (MockHttpServer server = new MockHttpServer(null, _ => 503)) {
                InitForBackoff(server, "{\"c\":{}}");
                Countly.Instance.deferUpload = true;
                for (int i = 0; i < 100; i++) {
                    Countly.RecordEvent("waiting_event").Wait();
                }

                int writes = 0;
                List<int> storedEvents = new List<int>();
                UtilityHelper.LogListenerHook = (line, _) => {
                    if (line.Contains("Calling 'SaveToFile'")) {
                        writes++;
                        storedEvents.Add(StoredEventCount());
                    }
                };
                Countly.Instance.ChangeDeviceId("new_user").Wait();
                UtilityHelper.LogListenerHook = null;

                Assert.Empty(Countly.Instance.Events);
                Assert.Equal(7, Countly.Instance.StoredRequests.Count);
                Assert.Equal(100, StoredEventCount());
                Assert.All(storedEvents, count => Assert.True(count >= 100, count + " events in the files"));
                Assert.InRange(writes, 1, 4);
            }
        }

        /// <summary>
        /// How many events named "waiting_event" the files of the event queue and of the request queue hold together
        /// </summary>
        private static int StoredEventCount()
        {
            List<CountlyEvent> events = Storage.Instance.LoadListFromFile<CountlyEvent>(CountlyBase.eventsFilename).Result ?? new List<CountlyEvent>();
            Queue<StoredRequest> requests = Storage.Instance.LoadQueueFromFile<StoredRequest>(CountlyBase.storedRequestsFilename).Result ?? new Queue<StoredRequest>();
            return events.Count(e => e.Key == "waiting_event") + requests.Sum(r => r.Request.Split(new[] { "waiting_event" }, StringSplitOptions.None).Length - 1);
        }

        [Fact]
        /// <summary>
        /// An upload goes on until everything is sent, also when the app records more meanwhile than each request takes away.
        /// </summary>
        public void Upload_AppRecordsFasterThanTheServerAnswers_SendsEverything()
        {
            Func<string, string> recordMeanwhile = body => {
                int events = body.Contains("name=r1") ? 3 : body.Contains("name=r2") ? 6 : 0;
                for (int i = 0; i < events; i++) {
                    Countly.RecordEvent("recorded_meanwhile").Wait();
                }
                return null;
            };
            using (MockHttpServer server = new MockHttpServer(recordMeanwhile)) {
                InitForBackoff(server, "{\"c\":{}}", autoSendUserDetails: false);
                EnqueueNamed("r1", false);
                EnqueueNamed("r2", false);
                EnqueueNamed("r3", false);
                Countly.Instance.Upload().Wait();

                Assert.Equal(new List<string> { "r1", "r2", "r3" }, SentNames(server));
                Assert.Equal(9, server.Requests.Sum(r => r.Body.Split(new[] { "recorded_meanwhile" }, StringSplitOptions.None).Length - 1));
                Assert.Empty(Countly.Instance.Events);
                Assert.Empty(Countly.Instance.StoredRequests);
            }
        }

        [Fact]
        /// <summary>
        /// An event recorded while another thread uploads is sent by that upload, also when it has already looked at the events
        /// and finds nothing else to send.
        /// </summary>
        public void Upload_EventRecordedAfterItLookedAtTheEvents_IsSent()
        {
            using (MockHttpServer server = new MockHttpServer()) {
                InitForBackoff(server, "{\"c\":{}}");
                bool recorded = false;
                UtilityHelper.LogListenerHook = (line, _) => {
                    if (line.Contains("Calling 'UploadExceptions'") && !recorded) {
                        recorded = true;
                        Countly.Instance.uploadInProgress = true;
                        Countly.RecordEvent("recorded_meanwhile").Wait();
                        Countly.Instance.uploadInProgress = false;
                    }
                };
                Countly.Instance.Upload().Wait();

                Assert.True(recorded);
                Assert.Empty(Countly.Instance.Events);
                Assert.Contains("recorded_meanwhile", Assert.Single(server.Requests).Body);
            }
        }

        [Theory]
        [InlineData("event")]
        [InlineData("user details")]
        /// <summary>
        /// User details saved while a request with the earlier ones is on its way are sent after it, and only once.
        /// </summary>
        public void UserDetails_SavedDuringASend_AreSentAfterIt(string kind)
        {
            bool saved = false;
            Func<string, string> saveDuringFirst = body => {
                if (body.Contains("first_name") && !saved) {
                    saved = true;
                    Countly.UserDetails.Username = "second_name";
                    Countly.UserDetails.Save();
                }
                return null;
            };
            using (MockHttpServer server = new MockHttpServer(saveDuringFirst)) {
                InitForBackoff(server, "{\"c\":{}}", autoSendUserDetails: false);
                Countly.Instance.deferUpload = true;
                Countly.UserDetails.Name = "first_name";
                Countly.UserDetails.Save();
                if (kind == "event") {
                    Countly.RecordEvent("with_details").Wait();
                }
                Countly.Instance.deferUpload = false;

                Countly.Instance.Upload().Wait();
                WaitUpTo15Seconds(() => server.Requests.Any(r => r.Body.Contains("second_name")));

                Assert.Equal(kind == "event", server.Requests.First(r => r.Body.Contains("first_name")).Params.ContainsKey("events"));
                Assert.Single(server.Requests.Where(r => r.Body.Contains("second_name")));
                Assert.False(Countly.UserDetails.isChanged);
            }
        }

        [Fact]
        /// <summary>
        /// User details that are being sent while the device ID changes without merge stay with the old user when their send
        /// fails.
        /// </summary>
        public void UserDetails_BeingSentDuringADeviceIdChange_StayWithTheOldUser()
        {
            int attempts = 0;
            using (ManualResetEvent release = new ManualResetEvent(false))
            using (MockHttpServer server = new MockHttpServer(body => {
                if (body.Contains("held_name") && Interlocked.Increment(ref attempts) == 1) {
                    release.WaitOne(10000);
                }
                return null;
            }, body => body.Contains("held_name") && attempts == 1 ? 503 : 200)) {
                InitForBackoff(server, "{\"c\":{}}", autoSendUserDetails: false);
                Countly.UserDetails.Name = "held_name";
                Countly.UserDetails.Save();
                WaitUpTo15Seconds(() => attempts == 1);

                Countly.Instance.ChangeDeviceId("new_user").Wait();
                release.Set();
                WaitUpTo15Seconds(() => !Countly.Instance.uploadInProgress);
                Countly.Instance.Upload().Wait();

                List<MockHttpServer.RequestInfo> sent = server.Requests.Where(r => r.Body.Contains("held_name")).ToList();
                Assert.Equal(2, sent.Count);
                Assert.All(sent, r => Assert.Equal(TestHelper.DEVICE_ID, r.Params["device_id"]));
                Assert.False(Countly.UserDetails.isChanged);
            }
        }

        [Theory]
        [InlineData(true, false)]
        [InlineData(false, false)]
        [InlineData(true, true)]
        /// <summary>
        /// User details can be read again after a restart of the app, until a device ID change without merge: it empties them
        /// and their file, so that the new user does not get them, whether the app starts again after the change or before it.
        /// </summary>
        public void UserDetails_RestartAndDeviceIdChange_NotSentForTheNewUser(bool sentBeforeTheRestart, bool restartBeforeTheChange)
        {
            bool down = !sentBeforeTheRestart;
            using (MockHttpServer server = new MockHttpServer(null, _ => down ? 503 : 200)) {
                InitForBackoff(server, "{\"c\":{}}");
                Countly.UserDetails.Email = "mail_of_the_old_user";
                Countly.UserDetails.Save();
                Countly.Instance.Upload().Wait();
                if (!restartBeforeTheChange) {
                    Countly.Instance.ChangeDeviceId("new_user").Wait();
                }
                Countly.Instance.HaltInternal(false).Wait();

                down = false;
                CountlyConfig cc = TestHelper.GetConfig();
                cc.serverUrl = server.Url;
                cc.developerProvidedDeviceId = null;
                cc.DisableHealthCheck();
                cc.DisableSDKBehaviorSettingsUpdates();
                Countly.Instance.Init(cc).Wait();
                if (restartBeforeTheChange) {
                    Assert.Equal("mail_of_the_old_user", Countly.UserDetails.Email);
                    Countly.Instance.ChangeDeviceId("new_user").Wait();
                }
                Assert.Null(Countly.UserDetails.Email);
                Countly.RecordEvent("event_of_the_new_user").Wait();
                Countly.Instance.Upload().Wait();

                Assert.Equal("new_user", LastRequestWith(server, "event_of_the_new_user").Params["device_id"]);
                List<MockHttpServer.RequestInfo> sent = server.Requests.Where(r => r.Body.Contains("mail_of_the_old_user")).ToList();
                Assert.NotEmpty(sent);
                Assert.All(sent, r => Assert.Equal(TestHelper.DEVICE_ID, r.Params["device_id"]));
            }
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        /// <summary>
        /// With "DisableAutoSendUserDetails" a device ID change without merge sends the user details again only when the app has
        /// changed them after the last save, and nothing when the app has never set any.
        /// </summary>
        public void ChangeDeviceId_WithoutMerge_UnchangedUserDetailsAreNotSentAgain(bool sentBefore)
        {
            using (MockHttpServer server = new MockHttpServer()) {
                InitForBackoff(server, "{\"c\":{}}", autoSendUserDetails: false);
                if (sentBefore) {
                    Countly.UserDetails.Name = "old_name";
                    Countly.UserDetails.Save();
                    WaitUpTo15Seconds(() => server.Requests.Any(r => r.Body.Contains("old_name")) && !Countly.Instance.uploadInProgress);
                }

                Countly.Instance.ChangeDeviceId("new_user").Wait();
                WaitUpTo15Seconds(() => !Countly.Instance.uploadInProgress);
                Countly.Instance.Upload().Wait();
                Assert.Equal(sentBefore ? 1 : 0, server.Requests.Count(r => r.Params.ContainsKey("user_details")));
            }
        }

        [Fact]
        /// <summary>User details of a request that failed are sent again with the next one.</summary>
        public void UserDetails_OfAFailedRequest_AreSentAgain()
        {
            bool down = true;
            using (MockHttpServer server = new MockHttpServer(null, _ => down ? 503 : 200)) {
                InitForBackoff(server, "{\"c\":{}}", autoSendUserDetails: false);
                Countly.UserDetails.Name = "sent_twice";
                Countly.UserDetails.Save();
                WaitUpTo15Seconds(() => server.Requests.Any(r => r.Body.Contains("sent_twice")) && !Countly.Instance.uploadInProgress);
                Assert.True(Countly.UserDetails.isChanged);

                down = false;
                Countly.Instance.Upload().Wait();
                Assert.Equal(2, server.Requests.Count(r => r.Body.Contains("sent_twice")));
                Assert.False(Countly.UserDetails.isChanged);
            }
        }

        [Fact]
        /// <summary>
        /// With "DisableAutoSendUserDetails" every save sends the user details whole, also when nothing changed, so an app can
        /// give them to another server.
        /// </summary>
        public void ChangeServerUrl_UserDetailsSavedAgain_ReachTheNewServer()
        {
            using (MockHttpServer oldServer = new MockHttpServer())
            using (MockHttpServer newServer = new MockHttpServer()) {
                InitForBackoff(oldServer, "{\"c\":{}}", autoSendUserDetails: false);
                Countly.UserDetails.Name = "known_name";
                Countly.UserDetails.Save();
                WaitUpTo15Seconds(() => oldServer.Requests.Any(r => r.Body.Contains("known_name")) && !Countly.Instance.uploadInProgress);

                Countly.Instance.ChangeServerUrl(newServer.Url).Wait();
                Countly.UserDetails.Save();
                Assert.Equal("{\"name\":\"known_name\"}", LastRequestWith(newServer, "known_name").Params["user_details"]);
            }
        }

        [Theory]
        [InlineData("2147483648")]
        [InlineData("99999999999999999999999999")]
        /// <summary>Whole numbers that are too large are ignored like other invalid values, and the init completes.</summary>
        public void Sanitize_DropsWholeNumbersThatDoNotFit(string value)
        {
            string[] keys = { "rqs", "eqs", "sui", "scui", "lkl", "lvs", "lsv", "lbc", "ltlpt", "ltl", "upcl", "czi", "dort", "bom_at", "bom_rqp", "bom_ra", "bom_d" };
            CountlyConfig defaults = TestHelper.GetConfig();
            CountlyConfig cc = TestHelper.GetConfig();
            cc.SetSDKBehaviorSettings("{\"c\":{" + string.Join(",", keys.Select(key => "\"" + key + "\":" + value).ToArray()) + "}}");
            cc.DisableSDKBehaviorSettingsUpdates();

            Countly.Instance.Init(cc).Wait();

            Assert.NotNull(Countly.Instance.moduleHealthCheck);
            Assert.Equal(keys.Length, Countly.Instance.moduleHealthCheck.LogCodeCount("w121"));
            AssertBackoffDefaults();
            Assert.Equal(0, Countly.Instance.moduleServerConfig.GetDropOldRequestTimeHours());
            Assert.Equal(100, Countly.Instance.moduleServerConfig.GetUserPropertyCacheLimit());
            Assert.Equal(defaults.RequestQueueMaxSize, cc.RequestQueueMaxSize);
            Assert.Equal(defaults.MaxKeyLength, cc.MaxKeyLength);
            Assert.Equal(defaults.sessionUpdateInterval, cc.sessionUpdateInterval);
        }

        [Fact]
        /// <summary>
        /// A content zone interval longer than a timer can hold is cut too: the second content request comes after weeks, not
        /// after a second.
        /// </summary>
        public void ContentZoneInterval_LongerThanATimerCanHold_IsCut()
        {
            using (MockHttpServer server = new MockHttpServer()) {
                InitForBackoff(server, "{\"c\":{\"czi\":2147483647}}");
                Countly.Instance.SetContentDisplay(new EmptyDisplay());
                Countly.Instance.Content().EnterContentZone();
                WaitUpTo15Seconds(() => server.Requests.Any(r => r.Path.StartsWith("/o/sdk/content")));
                Thread.Sleep(2500);
                Assert.Single(server.Requests.Where(r => r.Path.StartsWith("/o/sdk/content")));
            }
        }

        [Fact]
        /// <summary>The largest event queue size of the settings takes no memory by itself, so backend mode can record events.</summary>
        public void BackendMode_LargestEventQueueSize_EventsAreSent()
        {
            using (MockHttpServer server = new MockHttpServer()) {
                CountlyConfig cc = TestHelper.GetConfig();
                cc.serverUrl = server.Url;
                cc.EnableBackendMode();
                cc.SetSDKBehaviorSettings("{\"c\":{\"eqs\":2147483647}}");
                cc.DisableSDKBehaviorSettingsUpdates();
                Countly.Instance.Init(cc).Wait();

                Countly.Instance.BackendMode().RecordEvent("user", TestHelper.APP_KEY, "pooled_event");
                Countly.Instance.AttemptToSendStoredRequests().Wait();
                Assert.Equal("user", LastRequestWith(server, "pooled_event").Params["device_id"]);
            }
        }

        [Fact]
        /// <summary>
        /// Intervals longer than a timer can hold are cut to the longest one it can, so the init and the session start complete.
        /// </summary>
        public void Intervals_LongerThanATimerCanHold_AreCut()
        {
            using (MockHttpServer server = new MockHttpServer()) {
                CountlyConfig cc = TestHelper.GetConfig();
                cc.serverUrl = server.Url;
                cc.SetSDKBehaviorSettings("{\"c\":{\"scui\":2147483647,\"sui\":2147483647}}");
                Countly.Instance.Init(cc).Wait();
                Countly.Instance.SessionBegin().Wait();

                Assert.Equal(2147483647, cc.sessionUpdateInterval);
                Assert.Contains(server.Requests, r => r.Body.Contains("begin_session=1"));
                Assert.Contains(server.Requests, r => r.Body.Contains("hc="));
            }
        }

        /// <summary>
        /// One thread that runs what is posted to it, like the UI thread of an app
        /// </summary>
        private class UiThread : SynchronizationContext, IDisposable
        {
            private readonly BlockingCollection<Action> work = new BlockingCollection<Action>();

            public UiThread()
            {
                Thread thread = new Thread(() => {
                    SetSynchronizationContext(this);
                    foreach (Action action in work.GetConsumingEnumerable()) {
                        action();
                    }
                });
                thread.IsBackground = true;
                thread.Start();
            }

            public override void Post(SendOrPostCallback d, object state)
            {
                work.Add(() => d(state));
            }

            public void Dispose()
            {
                work.CompleteAdding();
            }
        }

        [Fact]
        /// <summary>
        /// A UI thread that is busy for a long time after the server answered at once does not count as a slow answer.
        /// </summary>
        public void Backoff_BusyCallerThread_NoPause()
        {
            using (MockHttpServer server = SlowServer(10))
            using (UiThread uiThread = new UiThread())
            using (ManualResetEvent answered = new ManualResetEvent(false)) {
                InitForBackoff(server, "{\"c\":{}}");
                UtilityHelper.LogListenerHook = (line, _) => {
                    if (line == "{\"result\":\"success\"}") {
                        answered.Set();
                    }
                };

                uiThread.Post(_ => {
                    Countly.RecordEvent("recorded_on_the_ui_thread");
                    answered.WaitOne(15000);
                    Interlocked.Add(ref backoffNowMs, 10000);
                }, null);

                WaitUpTo15Seconds(() => server.Requests.Any(r => r.Body.Contains("recorded_on_the_ui_thread")) && Countly.Instance.Events.Count == 0 && !Countly.Instance.uploadInProgress);
                Assert.Empty(Countly.Instance.Events);
                Assert.False(Countly.Instance.requestBackoff.IsPaused());
                Assert.Equal(0, Countly.Instance.moduleHealthCheck.Snapshot().bom);
            }
        }

        [Theory]
        [InlineData("events", 3)]
        [InlineData("crashes", 2)]
        /// <summary>
        /// Waiting events, 15 per request, and crashes count for the accepted share of the queue as stored requests do:
        /// with a queue size of 4, slow answers do not pause before 2 requests are left.
        /// </summary>
        public void Backoff_WaitingEventsAndCrashes_CountForTheShare(string kind, int sentBeforeThePause)
        {
            using (MockHttpServer server = SlowServer(10, mark: "timestamp=")) {
                InitForBackoff(server, "{\"c\":{\"bom_rqp\":0.5}}", 4);
                Countly.Instance.deferUpload = true;
                for (int i = 0; i < (kind == "events" ? 75 : 4); i++) {
                    if (kind == "events") {
                        Countly.RecordEvent("event_" + i).Wait();
                    } else {
                        Countly.RecordException("crash_" + i).Wait();
                    }
                }
                Countly.Instance.deferUpload = false;
                int sentBefore = server.Requests.Count;

                Countly.Instance.Upload().Wait();

                Assert.Equal(sentBeforeThePause, server.Requests.Count - sentBefore);
                Assert.True(Countly.Instance.requestBackoff.IsPaused());
            }
        }

        [Fact]
        /// <summary>
        /// The calls that record something report it as not sent while it waits for the pause. The slow request that
        /// starts the pause was sent, so its call reports success.
        /// </summary>
        public void Backoff_WaitingData_IsReportedAsNotSent()
        {
            using (MockHttpServer server = SlowServer(10, mark: "slow_event")) {
                InitForBackoff(server, "{\"c\":{}}");

                Assert.True(Countly.RecordEvent("slow_event").Result);
                Assert.True(Countly.Instance.requestBackoff.IsPaused());
                Assert.True(Countly.Instance.Upload().Result);

                Assert.False(Countly.RecordEvent("waiting_event").Result);
                Assert.False(Countly.RecordException("waiting_crash").Result);

                Interlocked.Add(ref backoffNowMs, 60000);
                Assert.True(Countly.Instance.Upload().Result);
            }
        }

        /// <summary>
        /// A content display that shows nothing
        /// </summary>
        private class EmptyDisplay : IContentDisplay
        {
            public ContentScreen GetScreen()
            {
                return new ContentScreen { Width = 800, Height = 600 };
            }

            public void Present(ContentPlacement portrait, ContentPlacement landscape, string url, Action onClosed)
            {
                // the server of these tests has no content
            }
        }

        [Fact]
        /// <summary>
        /// An event that triggers content asks for no content while it waits for the pause, because the server does not
        /// know the event yet.
        /// </summary>
        public void Backoff_ContentTrigger_NoContentRequestWhileItWaits()
        {
            using (MockHttpServer server = SlowServer(10)) {
                InitForBackoff(server, "{\"c\":{\"jte\":[\"purchase\",\"refund\"]}}");
                Countly.Instance.SetContentDisplay(new EmptyDisplay());
                EnqueueNamed("r1", true);
                Countly.Instance.Upload().Wait();

                Countly.RecordEvent("purchase").Wait();
                Thread.Sleep(1500);
                Assert.DoesNotContain(server.Requests, r => r.Path.StartsWith("/o/sdk/content"));

                Interlocked.Add(ref backoffNowMs, 60000);
                Countly.RecordEvent("refund").Wait();
                WaitUpTo15Seconds(() => server.Requests.Any(r => r.Path.StartsWith("/o/sdk/content")));
                Assert.Contains(server.Requests, r => r.Path.StartsWith("/o/sdk/content"));
            }
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        /// <summary>
        /// Backend mode keeps the queue only in memory, so the call an app makes before it ends sends all of it: it ends a
        /// running pause, and slow answers start no new one until the queue is empty. The call takes over the events of the
        /// second user only after a first slow answer or during a pause, as on a busy machine.
        /// </summary>
        public void Backoff_BackendMode_AttemptToSendStoredRequests_SendsTheWholeQueue(bool paused)
        {
            using (MockHttpServer server = SlowServer(10)) {
                Countly.Instance.requestBackoff.clockMs = () => Interlocked.Read(ref backoffNowMs);
                CountlyConfig cc = TestHelper.GetConfig();
                cc.serverUrl = server.Url;
                cc.EnableBackendMode();
                cc.DisableSDKBehaviorSettingsUpdates();
                Countly.Instance.Init(cc).Wait();

                BackendMode backendMode = Countly.Instance.BackendMode();
                Countly.Instance.deferUpload = !paused;
                backendMode.RecordDirectRequest("user", new Dictionary<string, string> { { "name", "r1" }, { "slow", "1" } });
                if (paused) {
                    WaitUpTo15Seconds(() => Countly.Instance.requestBackoff.IsPaused() && !Countly.Instance.uploadInProgress);
                }
                foreach (string name in new[] { "r2", "r3", "r4" }) {
                    backendMode.RecordDirectRequest("user", new Dictionary<string, string> { { "name", name }, { "slow", "1" } });
                }
                backendMode.RecordEvent("user", TestHelper.APP_KEY, "pooled_event");
                backendMode.RecordEvent("second_user", TestHelper.APP_KEY, "pooled_event_of_the_second_user");
                Assert.Equal(paused ? new List<string> { "r1" } : new List<string>(), SentNames(server));
                Countly.Instance.deferUpload = false;

                UtilityHelper.LogListenerHook = (line, _) => {
                    if (line.Contains("ProcessQueue, deviceId:[second_user]")) {
                        WaitUpTo15Seconds(() => Countly.Instance.requestBackoff.IsPaused());
                    }
                };
                Countly.Instance.AttemptToSendStoredRequests().Wait();
                WaitUpTo15Seconds(() => Countly.Instance.StoredRequests.Count == 0 && !Countly.Instance.uploadInProgress);
                Assert.Equal(new List<string> { "r1", "r2", "r3", "r4" }, SentNames(server));
                Assert.Contains(server.Requests, r => r.Body.Contains("pooled_event_of_the_second_user"));
                Assert.False(Countly.Instance.requestBackoff.IsPaused());
                Assert.Equal(1, Countly.Instance.moduleHealthCheck.Snapshot().bom);

                backendMode.RecordDirectRequest("user", new Dictionary<string, string> { { "name", "r5" }, { "slow", "1" } });
                WaitUpTo15Seconds(() => Countly.Instance.requestBackoff.IsPaused());
                Assert.True(Countly.Instance.requestBackoff.IsPaused());
            }
        }

        [Theory]
        [InlineData("false", false)]
        [InlineData("true", true)]
        /// <summary>Settings that turn the backoff off end a running pause and send the queue, others leave the pause.</summary>
        public void Backoff_TurnedOffDuringAPause_EndsIt(string fetchedBom, bool staysPaused)
        {
            string bom = "true";
            using (MockHttpServer server = new MockHttpServer(body => {
                if (body.Contains("method=sc")) { return "{\"v\":1,\"t\":1,\"c\":{\"bom\":" + bom + "}}"; }
                if (body.Contains("slow=1")) { Interlocked.Add(ref backoffNowMs, 10000); }
                return null;
            })) {
                Countly.Instance.requestBackoff.clockMs = () => Interlocked.Read(ref backoffNowMs);
                CountlyConfig cc = TestHelper.GetConfig();
                cc.serverUrl = server.Url;
                Countly.Instance.Init(cc).Wait();
                EnqueueNamed("r1", true);
                EnqueueNamed("r2", false);
                Countly.Instance.Upload().Wait();
                Assert.True(Countly.Instance.requestBackoff.IsPaused());

                bom = fetchedBom;
                Countly.Instance.moduleServerConfig.FetchServerConfig().Wait();
                WaitUpTo15Seconds(() => staysPaused || SentNames(server).Count == 2);
                Assert.Equal(staysPaused, Countly.Instance.requestBackoff.IsPaused());
                Assert.Equal(staysPaused ? new List<string> { "r1" } : new List<string> { "r1", "r2" }, SentNames(server));
            }
        }

        [Theory]
        [InlineData(0)]
        [InlineData(60000)]
        /// <summary>
        /// A pause belongs to the server that answered slowly: a server URL change ends it and sends the queue to the new
        /// server, also when the pause has just run out and its timer has not ended it yet.
        /// </summary>
        public void Backoff_ChangeServerUrl_EndsThePause(long pausedForMs)
        {
            using (MockHttpServer slowServer = SlowServer(10))
            using (MockHttpServer newServer = new MockHttpServer()) {
                InitForBackoff(slowServer, "{\"c\":{}}");
                EnqueueNamed("r1", true);
                EnqueueNamed("r2", false);
                Countly.Instance.Upload().Wait();
                Assert.True(Countly.Instance.requestBackoff.IsPaused());
                Interlocked.Add(ref backoffNowMs, pausedForMs);

                Countly.Instance.ChangeServerUrl(newServer.Url).Wait();
                WaitUpTo15Seconds(() => SentNames(newServer).Count == 1);
                Assert.Equal(new List<string> { "r2" }, SentNames(newServer));
                Assert.Equal(new List<string> { "r1" }, SentNames(slowServer));
                Assert.False(Countly.Instance.requestBackoff.IsPaused());
            }
        }

        [Fact]
        /// <summary>A slow answer of the old server that arrives after a server URL change does not pause the queue.</summary>
        public void Backoff_SlowAnswerOfTheOldServer_AfterChangeServerUrl_NoPause()
        {
            using (ManualResetEvent release = new ManualResetEvent(false))
            using (MockHttpServer oldServer = new MockHttpServer(body => {
                if (body.Contains("name=r1")) {
                    release.WaitOne(10000);
                    Interlocked.Add(ref backoffNowMs, 10000);
                }
                return null;
            }))
            using (MockHttpServer newServer = new MockHttpServer()) {
                InitForBackoff(oldServer, "{\"c\":{}}");
                EnqueueNamed("r1", false);
                EnqueueNamed("r2", false);
                var upload = Countly.Instance.Upload();
                WaitUpTo15Seconds(() => SentNames(oldServer).Count == 1);

                Countly.Instance.ChangeServerUrl(newServer.Url).Wait();
                release.Set();
                upload.Wait();
                Assert.False(Countly.Instance.requestBackoff.IsPaused());
                Assert.Equal(new List<string> { "r2" }, SentNames(newServer));
                Assert.Equal(0, Countly.Instance.moduleHealthCheck.Snapshot().bom);
            }
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        /// <summary>
        /// While the merge request of a device ID change can not be sent, nothing else is sent with the new ID: not the
        /// settings fetch, and not the events recorded meanwhile. The settings are fetched after it.
        /// </summary>
        public void ChangeDeviceId_WithMerge_TheMergeRequestGoesFirst(bool autoSendUserDetails)
        {
            bool down = false;
            using (MockHttpServer server = new MockHttpServer(null, _ => down ? 503 : 200)) {
                CountlyConfig cc = TestHelper.GetConfig();
                cc.serverUrl = server.Url;
                cc.DisableHealthCheck();
                if (!autoSendUserDetails) {
                    cc.DisableAutoSendUserDetails();
                }
                Countly.Instance.Init(cc).Wait();
                down = true;
                Countly.Instance.ChangeDeviceId("known_user", true).Wait();
                Countly.RecordEvent("event_of_the_known_user").Wait();
                int failed = server.Requests.Count;
                Assert.All(server.Requests.Where(r => r.Body.Contains("known_user")), r => Assert.Contains("old_device_id=", r.Body));

                down = false;
                Countly.Instance.Upload().Wait();
                WaitUpTo15Seconds(() => server.Requests.Count(r => (r.Path + r.Body).Contains("method=sc")) == 2);
                List<string> sent = server.Requests.Skip(failed).Select(r => r.Path + r.Body).ToList();
                Assert.Equal(3, sent.Count);
                Assert.Contains("old_device_id=" + TestHelper.DEVICE_ID, sent[0]);
                Assert.Single(sent.Where(r => r.Contains("event_of_the_known_user")));
                Assert.Single(sent.Where(r => r.Contains("method=sc")));
            }
        }

        [Fact]
        /// <summary>
        /// A device ID change with merge while an event is being sent: the merge request goes out before the events that wait,
        /// which already get the new ID.
        /// </summary>
        public void ChangeDeviceId_WithMergeDuringAnUpload_TheMergeRequestGoesFirst()
        {
            using (ManualResetEvent release = new ManualResetEvent(false))
            using (MockHttpServer server = new MockHttpServer(body => {
                if (body.Contains("held_event")) {
                    release.WaitOne(10000);
                }
                return null;
            })) {
                InitForBackoff(server, "{\"c\":{}}");
                var upload = Countly.RecordEvent("held_event");
                WaitUpTo15Seconds(() => server.Requests.Count == 1);
                Countly.RecordEvent("waiting_event").Wait();

                // the first write with the new ID in memory: lets the running upload go on, if nothing holds it back
                UtilityHelper.LogListenerHook = (line, _) => {
                    if (line.Contains("Calling 'SaveToFile'") && !release.WaitOne(0) && Countly.Instance.DeviceData.GetDeviceId().Result.deviceId == "known_user") {
                        release.Set();
                        upload.Wait(500);
                    }
                };
                Countly.Instance.ChangeDeviceId("known_user", true).Wait();
                release.Set();
                upload.Wait();
                WaitUpTo15Seconds(() => server.Requests.Count == 3);

                List<MockHttpServer.RequestInfo> sent = server.Requests.Skip(1).ToList();
                Assert.Equal(2, sent.Count);
                Assert.All(sent, r => Assert.Equal("known_user", r.Params["device_id"]));
                Assert.Equal(TestHelper.DEVICE_ID, sent[0].Params["old_device_id"]);
                Assert.Contains("waiting_event", sent[1].Body);
            }
        }

        [Fact]
        /// <summary>
        /// While the SDK behavior settings turn networking off, a device ID change with merge fetches them right away: the merge
        /// request can only be sent once new settings turn it on.
        /// </summary>
        public void ChangeDeviceId_WithMerge_NetworkingOff_TheSettingsAreFetched()
        {
            string networking = "false";
            using (MockHttpServer server = new MockHttpServer(body => body.Contains("method=sc") ? "{\"v\":1,\"t\":1,\"c\":{\"networking\":" + networking + "}}" : null)) {
                CountlyConfig cc = TestHelper.GetConfig();
                cc.serverUrl = server.Url;
                cc.DisableHealthCheck();
                Countly.Instance.Init(cc).Wait();
                Assert.False(Countly.Instance.moduleServerConfig.GetNetworkingEnabled());

                networking = "true";
                Countly.Instance.ChangeDeviceId("known_user", true).Wait();
                Assert.True(Countly.Instance.moduleServerConfig.GetNetworkingEnabled());
                Countly.Instance.Upload().Wait();
                Assert.Equal("known_user", LastRequestWith(server, "old_device_id").Params["device_id"]);
            }
        }

        [Fact]
        /// <summary>The settings fetch that waits for a merge request does not wait for one the app has removed from the queue.</summary>
        public void ChangeDeviceId_WithMerge_MergeRequestRemoved_TheSettingsAreFetched()
        {
            bool down = false;
            using (MockHttpServer server = new MockHttpServer(null, _ => down ? 503 : 200)) {
                CountlyConfig cc = TestHelper.GetConfig();
                cc.serverUrl = server.Url;
                cc.DisableHealthCheck();
                Countly.Instance.Init(cc).Wait();
                down = true;
                Countly.Instance.ChangeDeviceId("known_user", true).Wait();
                down = false;
                int fetched = server.Requests.Count(r => (r.Path + r.Body).Contains("method=sc"));

                Countly.Instance.FlushQueues();
                Countly.RecordEvent("event_of_the_known_user").Wait();
                WaitUpTo15Seconds(() => server.Requests.Count(r => (r.Path + r.Body).Contains("method=sc")) > fetched);
                Assert.Equal(fetched + 1, server.Requests.Count(r => (r.Path + r.Body).Contains("method=sc")));
            }
        }

        [Fact]
        /// <summary>
        /// A device ID change with merge ends a running pause, and a slow answer starts none before the merge request is sent,
        /// because requests that do not wait for a pause would reach the server with the new ID before it.
        /// </summary>
        public void Backoff_ChangeDeviceIdWithMerge_EndsThePause()
        {
            using (MockHttpServer server = SlowServer(10)) {
                InitForBackoff(server, "{\"c\":{}}");
                EnqueueNamed("r1", true);
                EnqueueNamed("r2", true);
                Countly.Instance.Upload().Wait();
                Assert.True(Countly.Instance.requestBackoff.IsPaused());

                Countly.Instance.ChangeDeviceId("known_user", true).Wait();
                Assert.Equal(new List<string> { "r1", "r2" }, SentNames(server));
                Assert.Equal(3, server.Requests.Count);
                Assert.Equal(TestHelper.DEVICE_ID, server.Requests[2].Params["old_device_id"]);
                Assert.False(Countly.Instance.requestBackoff.IsPaused());

                EnqueueNamed("r3", true);
                Countly.Instance.Upload().Wait();
                Assert.True(Countly.Instance.requestBackoff.IsPaused());
            }
        }

        [Fact]
        /// <summary>A slow answer to the consent request of the init pauses the queue and is counted for the health check.</summary>
        public void Backoff_SlowConsentRequestAtInit_IsCounted()
        {
            using (MockHttpServer server = SlowServer(10, mark: "consent=")) {
                Countly.Instance.requestBackoff.clockMs = () => Interlocked.Read(ref backoffNowMs);
                CountlyConfig cc = TestHelper.GetConfig();
                cc.serverUrl = server.Url;
                cc.consentRequired = true;
                cc.givenConsent = new Dictionary<CountlyBase.ConsentFeatures, bool> { { CountlyBase.ConsentFeatures.Events, true } };
                cc.DisableSDKBehaviorSettingsUpdates();
                cc.DisableHealthCheck();
                Countly.Instance.Init(cc).Wait();

                Assert.True(Countly.Instance.requestBackoff.IsPaused());
                Assert.Equal(1, Countly.Instance.moduleHealthCheck.Snapshot().bom);
                Assert.Equal(1, Countly.Instance.moduleHealthCheck.LogCodeCount("w320"));
            }
        }

        [Fact]
        /// <summary>The start of a pause is logged once, as a warning.</summary>
        public void Backoff_IsLoggedAsAWarning()
        {
            using (MockHttpServer server = SlowServer(10)) {
                InitForBackoff(server, "{\"c\":{}}");
                List<CountlyBase.LogLevel> levels = new List<CountlyBase.LogLevel>();
                UtilityHelper.LogListenerHook = (line, level) => {
                    if (line.Contains("pausing the request queue")) {
                        levels.Add(level);
                    }
                };
                EnqueueNamed("r1", true);
                EnqueueNamed("r2", false);
                Countly.Instance.Upload().Wait();
                Assert.Equal(new List<CountlyBase.LogLevel> { CountlyBase.LogLevel.WARNING }, levels);
            }
        }
    }
}
