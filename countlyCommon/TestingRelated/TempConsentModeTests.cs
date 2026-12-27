using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CountlySDK;
using CountlySDK.CountlyCommon;
using CountlySDK.CountlyCommon.Helpers;
using CountlySDK.Entities;
using CountlySDK.Helpers;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Xunit;
using static CountlySDK.CountlyCommon.CountlyBase;

namespace TestProject_common
{
    /// <summary>
    /// The temporary consent mode: the calls an app makes before the user has answered, and what each answer does with them. The
    /// tests look at the requests a server gets and at every file in the SDK folder.
    /// </summary>
    public class TempConsentModeTests : IDisposable
    {
        private const string NEXT_USER = "next_user";
        private const string KNOWN_USER = "known_user";
        private const string NEW_APP_KEY = "NEW_APP_KEY";
        // texts that only the requests, events, crash reports and user details of 'Visit' hold
        private static readonly string[] VisitTexts = { "begin_session", "Home", "before_decision", "early_error", "Ada" };
        // the parameter that tells what a request is for, and the word the tests use for it; the first one a request has counts
        private static readonly string[][] KindOfParameter = {
            new[] { "hc", "hc" }, new[] { "begin_session", "begin" }, new[] { "end_session", "end" }, new[] { "session_duration", "update" },
            new[] { "old_device_id", "merge" }, new[] { "events", "events" }, new[] { "crash", "crash" }, new[] { "user_details", "user" },
            new[] { "consent", "consent" }, new[] { "location", "location" }, new[] { "city", "location" }
        };

        private readonly MockHttpServer server;
        // lets the server go on with a request that a test holds back
        private readonly ManualResetEvent release = new ManualResetEvent(false);
        // the answer to a settings fetch, and the status of every answer
        private string settings = Settings("\"lkl\":100");
        private int status = 200;
        // called with the body of a request on the thread of the server, which answers after it
        private Action<string> beforeAnswer;
        // how many of the requests at the server the test has already looked at
        private int seen;

        /// <summary>Starts every test with an SDK that is not initialized and with an empty SDK folder</summary>
        public TempConsentModeTests()
        {
            CountlyImpl.SetPCLStorageIfNeeded();
            Reset();
            Countly.Instance.deferUpload = false;
            server = new MockHttpServer(Respond, body => status);
        }

        /// <summary>Stops the SDK and the server</summary>
        public void Dispose()
        {
            Reset();
            server.Dispose();
            release.Dispose();
        }

        [Fact]
        /// <summary>The option is off by default, and its method chains like the others.</summary>
        public void ConfigApi_EnableTempConsentMode_ChainsAndStores()
        {
            CountlyConfig cc = TestHelper.GetConfig();
            Assert.False(cc.tempConsentModeEnabled);

            Assert.Same(cc, cc.EnableTempConsentMode());
            Assert.True(cc.tempConsentModeEnabled);
        }

        [Fact]
        /// <summary>
        /// Without the option, calls before the consent are ignored: only the consent state, the location erase, the settings fetch
        /// and the health check go out. Once the consent is given, the session of the app begins and everything is sent and stored
        /// as always.
        /// </summary>
        public void WithoutTheOption_RequestsAndFilesAreAsBefore()
        {
            Init(tempConsentMode: false);
            Countly.Instance.SessionBegin().Wait();
            Countly.Instance.RecordView("Home").Wait();
            Countly.RecordEvent("before_decision").Wait();
            Countly.RecordException("early_error", "at line 1").Wait();
            Settle();
            Assert.Equal(new[] { "consent", "location" }, Queued());
            Assert.Equal(new[] { "hc", "sc" }, Direct());

            SkipArrived();
            Countly.Instance.SetConsent(EveryFeature(true)).Wait();
            Countly.RecordEvent("with_consent").Wait();
            Settle();
            Assert.Equal(new[] { "consent", "begin", "events" }, Queued());
            Assert.Equal(new[] { "with_consent" }, EventNames());
            Assert.Equal(new[] { "rc" }, Direct());
            AssertConsentState(true);

            status = 503;
            Visit();
            SortedDictionary<string, string> files = StoredFiles();
            Assert.Equal(new[] { "device.xml", "events.xml", "exceptions.xml", "health_check.xml", "server_config.xml", "storedRequests.xml", "userdetails.xml" }, files.Keys);
            Assert.Contains("before_decision", files["events.xml"]);
            Assert.Contains("early_error", files["exceptions.xml"]);
            Assert.Contains("Ada", files["storedRequests.xml"]);
        }

        [Theory]
        [InlineData("consent is not required")]
        [InlineData("the config gives the consent")]
        [InlineData("the config refuses the consent")]
        [InlineData("the config gives the consent, the first settings require it")]
        [InlineData("the config gives the consent, later settings require it")]
        [InlineData("backend mode")]
        /// <summary>
        /// While no answer of the user is missing, the option changes nothing: the same calls send the same requests and leave the
        /// same files with it and without it.
        /// </summary>
        public void NoAnswerIsMissing_TheOptionChangesNothing(string situation)
        {
            List<string> without = RequestsAndFiles(situation, false);
            List<string> with = RequestsAndFiles(situation, true);

            Assert.NotEmpty(without);
            Assert.Equal(string.Join("\n", without), string.Join("\n", with));
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        /// <summary>Without the option, the calls for all features do the same as "SetConsent" with every feature.</summary>
        public void WithoutTheOption_CallsForAllFeaturesAreNormalConsentChanges(bool give)
        {
            List<string> expected = RequestsOfConsentChange(give, () => Countly.Instance.SetConsent(EveryFeature(give)).Wait());
            List<string> actual = RequestsOfConsentChange(give, () => Decide(give));

            Assert.Contains(expected, request => request.StartsWith("consent"));
            Assert.Equal(expected, actual);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        /// <summary>
        /// Before the answer no request leaves the device, whatever the app calls and whichever timer runs, and the SDK folder
        /// holds only the device ID.
        /// </summary>
        public void Undecided_NothingIsSentAndOnlyTheDeviceIdIsStored(bool autoSendUserDetails)
        {
            Init(cc => cc.autoSendUserDetails = autoSendUserDetails);
            SortedDictionary<string, string> files = StoredFiles();

            Visit();
            Countly.Instance.StartEvent("timed");
            Countly.Instance.EndEvent("timed").Wait();
            Countly.Instance.AddCrashBreadCrumb("breadcrumb");
            Countly.UserDetails.Increment("visits");
            Countly.UserDetails.Save();
            Countly.Instance.SetLocation("1.5,2.5").Wait();
            Countly.Instance.DisableLocation().Wait();
            Countly.Instance.SessionUpdate(5).Wait();
            Countly.Instance.SessionEnd().Wait();
            Countly.Instance.SessionBegin().Wait();
            Countly.Instance.AttemptToSendStoredRequests().Wait();
            RunTimers();
            Settle();

            AssertNothingArrived();
            Assert.Equal(new[] { "device.xml" }, files.Keys);
            Assert.Contains(TestHelper.DEVICE_ID, files["device.xml"]);
            AssertFilesUnchanged(files);
        }

        [Fact]
        /// <summary>
        /// Before the answer the calls return what they return while the settings turn networking off, when the SDK also keeps what
        /// it records.
        /// </summary>
        public void Undecided_CallsReturnTheSameAsWithoutNetworking()
        {
            Init(cc => {
                cc.consentRequired = false;
                cc.SetSDKBehaviorSettings("{\"networking\":false}");
                cc.DisableSDKBehaviorSettingsUpdates();
            }, false);
            List<bool> expected = ReturnValues();

            Reset();
            Init();
            Assert.Equal(expected, ReturnValues());
        }

        [Fact]
        /// <summary>
        /// The features that work with answers of the server wait: until the consent their calls do nothing, also the events of
        /// their widgets, and nothing of it follows later. With the consent the remote config values are downloaded, feedback works,
        /// and the content zone is entered as the settings ask for it.
        /// </summary>
        public void FeaturesThatNeedTheServer_WaitForTheConsent()
        {
            settings = "{\"v\":1,\"t\":1,\"c\":{\"ecz\":true},\"jt\":{\"e\":[\"promo\"]}}";
            Init();
            Countly.Instance.SetContentDisplay(new EmptyDisplay());
            Countly.Instance.RemoteConfig().DownloadKeys().Wait();
            Countly.Instance.RemoteConfig().EnrollIntoABTestsForKeys(new List<string> { "color" }).Wait();
            Assert.Empty(Countly.Instance.Feedback().GetAvailableFeedbackWidgets().Result);
            Countly.Instance.Content().EnterContentZone();
            Countly.RecordEvent("[CLY]_nps").Wait();
            Countly.RecordEvent("[CLY]_star_rating").Wait();
            Countly.RecordEvent("[CLY]_push_action").Wait();
            Countly.RecordEvent("promo").Wait();
            AssertNothingArrived();

            Decide(true);
            Assert.Equal(new[] { "events", "consent" }, Queued());
            Assert.Equal(new[] { "promo" }, EventNames());
            Assert.Equal(new[] { "hc", "rc", "sc" }, Direct());
            Assert.Equal("red", Countly.Instance.RemoteConfig().GetValue("color").Value);

            Countly.Instance.Feedback().GetAvailableFeedbackWidgets().Wait();
            Countly.RecordEvent("promo").Wait();
            Assert.True(WaitFor(() => Direct().Contains("content")), "the content zone is not entered");
            Assert.Contains("feedback", Direct());
        }

        [Fact]
        /// <summary>
        /// Remote config, feedback and content objects that the app took while it had the consent send nothing while the consent of
        /// the next user is missing, and nothing of these calls follows when the next user gives it.
        /// </summary>
        public void FeatureObjectsTheAppKept_SendNothingWhileUndecided()
        {
            Init(cc => cc.givenConsent = EveryFeature(true));
            Countly.Instance.SetContentDisplay(new EmptyDisplay());
            RemoteConfig remoteConfig = Countly.Instance.RemoteConfig();
            Feedback feedback = Countly.Instance.Feedback();
            Content content = Countly.Instance.Content();
            Settle();
            SkipArrived();

            Countly.Instance.ChangeDeviceId(NEXT_USER).Wait();
            remoteConfig.DownloadKeys().Wait();
            remoteConfig.EnrollIntoABTestsForKeys(new List<string> { "color" }).Wait();
            remoteConfig.ExitABTestsForKeys().Wait();
            feedback.GetAvailableFeedbackWidgets().Wait();
            content.PreviewContent("content");
            content.RecordContentEvents("[{\"key\":\"content_closed\"}]");
            Settle();
            AssertNothingArrived();

            Decide(true);
            Assert.Equal(new[] { "consent" }, Queued());
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        /// <summary>
        /// Content that is on its way when the consent becomes undecided, because another user comes or because the settings require
        /// it, is not shown.
        /// </summary>
        public void ContentOnItsWay_IsNotShownWhileUndecided(bool anotherUser)
        {
            Init(cc => {
                cc.consentRequired = anotherUser;
                cc.givenConsent = EveryFeature(true).Where(consent => anotherUser).ToDictionary(consent => consent.Key, consent => consent.Value);
            });
            EmptyDisplay display = new EmptyDisplay();
            Countly.Instance.SetContentDisplay(display);
            Countly.Instance.Content().PreviewContent("content");
            Assert.True(WaitFor(() => display.Shown == 1), "the content is not shown");
            Settle();
            SkipArrived();

            settings = Settings("\"cr\":true");
            using (ManualResetEvent answerSettings = new ManualResetEvent(anotherUser)) {
                beforeAnswer = body => (body.Contains("content_id") ? release : answerSettings).WaitOne(10000);
                var fetch = anotherUser ? null : Countly.Instance.moduleServerConfig.FetchServerConfig();
                Assert.True(anotherUser || WaitFor(() => Direct().Contains("sc")));
                Countly.Instance.Content().PreviewContent("content");
                if (anotherUser) {
                    Assert.True(WaitFor(() => Direct().Contains("content")));
                    Countly.Instance.ChangeDeviceId(NEXT_USER).Wait();
                } else {
                    answerSettings.Set();
                    fetch.Wait();
                }
                release.Set();
                Settle();
            }

            Assert.Contains("content", Direct());
            Assert.Equal(1, display.Shown);
        }

        [Fact]
        /// <summary>A user picture is sent directly, so before the answer it is not sent, and the call says so.</summary>
        public void Undecided_UserPictureIsNotSent()
        {
            Init();

            Assert.False(UploadPicture());
            AssertNothingArrived();
        }

        [Fact]
        /// <summary>
        /// User details leave with a consent only, so before the answer they stay also when they are marked as changed, whether the SDK
        /// sends its queues or moves what waits into the request queue.
        /// </summary>
        public void Undecided_ChangedUserDetailsAreNotSent()
        {
            Init(cc => cc.DisableAutoSendUserDetails());
            Countly.UserDetails.isChanged = true;
            Countly.Instance.AttemptToSendStoredRequests().Wait();
            Countly.Instance.ChangeAppKey(NEW_APP_KEY).Wait();
            Settle();

            AssertNothingArrived();
        }

        [Fact]
        /// <summary>
        /// The health check after the answer leaves out the calls that the app made before it and the log codes of these calls.
        /// The warnings and the log codes that belong to no feature are in it.
        /// </summary>
        public void Undecided_HealthCheckDoesNotCountTheCallsOfTheFeatures()
        {
            Init();
            Visit();
            Countly.Instance.RecordView("").Wait();
            SetConsent(ConsentFeatures.Events, true);
            AssertNothingArrived();

            Decide(true);
            JObject healthCheck = JObject.Parse(Single("hc")["hc"]);
            Assert.Equal("{}", healthCheck["fu"].ToString(Formatting.None));
            Assert.Equal("{\"w402\":1}", healthCheck["lc"].ToString(Formatting.None));
            Assert.Equal(2, (int)healthCheck["wl"]);

            Countly.RecordEvent("after_decision").Wait();
            Assert.Equal(1, Countly.Instance.moduleHealthCheck.UsageCount("events", "record"));
        }

        [Fact]
        /// <summary>
        /// A settings answer that is on its way when the consent becomes undecided is still applied and stored, because it holds
        /// nothing of the user.
        /// </summary>
        public void SettingsAnswerOnItsWay_IsAppliedAndStored()
        {
            Init(cc => cc.givenConsent = EveryFeature(true));
            Settle();
            SkipArrived();
            beforeAnswer = body => release.WaitOne(10000);
            settings = Settings("\"lkl\":33");
            var fetch = Countly.Instance.moduleServerConfig.FetchServerConfig();
            Assert.True(WaitFor(() => Direct().Contains("sc")));

            Countly.Instance.ChangeDeviceId(NEXT_USER).Wait();
            release.Set();
            fetch.Wait();
            Settle();

            Assert.Equal(33, Countly.Instance.Configuration.MaxKeyLength);
            Assert.Contains("33", StoredFiles()["server_config.xml"]);
            Assert.DoesNotContain(Arrived(), request => request.Params["device_id"] == NEXT_USER);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        /// <summary>
        /// The consent sends the visit in the order and with the times it was recorded, the location of the config in its session,
        /// and the state of the consent after it. The settings fetch and then the health check, which waited, are sent once.
        /// </summary>
        public void GiveAllConsents_SendsTheVisitInItsOrderAndWithItsTimes(bool autoSendUserDetails)
        {
            Init(cc => {
                cc.autoSendUserDetails = autoSendUserDetails;
                cc.SetLocation("DE", "Berlin", null, null);
            });
            long from = EpochMs();
            Visit();
            Pause();
            long until = EpochMs();
            Pause();
            AssertNothingArrived();

            Decide(true);
            Assert.Equal(new[] { "begin", "events", "user", "crash", "consent" }, Queued());
            Assert.Equal(new[] { "hc", "rc", "sc" }, Direct());
            List<string> kinds = Arrived().Select(Kind).ToList();
            Assert.True(kinds.IndexOf("sc") < kinds.IndexOf("hc"), "the health check went out before the settings fetch");

            Assert.Equal("DE", Single("begin")["country_code"]);
            Assert.Equal("Berlin", Single("begin")["city"]);
            Assert.Equal(new[] { "view Home", "before_decision" }, EventNames());
            Assert.Equal("{\"name\":\"Ada\"}", Single("user")["user_details"]);
            Assert.Equal("early_error", (string)JObject.Parse(Single("crash")["crash"])["_name"]);
            AssertConsentState(true);

            List<long> times = new List<long> { Time(Single("begin")) };
            times.AddRange(Events(Arrived()).Select(recorded => (long)recorded["timestamp"]));
            times.Add(Time(Single("user")));
            times.Add(Time(Single("crash")));
            Assert.Equal(times.OrderBy(time => time), times);
            Assert.All(times, time => Assert.InRange(time, from, until));
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        /// <summary>
        /// The consent stores the visit before the first request leaves, and with it what the SDK always stores: the health check
        /// counters, and the user details when they are not sent automatically. When the server can not be reached and the app
        /// ends, the next run sends all of it once, with the times it was recorded.
        /// </summary>
        public void GiveAllConsents_StoresTheVisitBeforeItIsSent(bool autoSendUserDetails)
        {
            Init(cc => cc.autoSendUserDetails = autoSendUserDetails);
            Visit();
            Pause();
            long until = EpochMs();
            Pause();
            AssertNothingArrived();
            SortedDictionary<string, string> filesAtFirstRequest = null;
            beforeAnswer = body => filesAtFirstRequest = filesAtFirstRequest ?? StoredFiles();
            status = 503;
            Decide(true);
            Assert.Equal(new[] { "device.xml", "health_check.xml", "storedRequests.xml", "userdetails.xml" }, filesAtFirstRequest.Keys);
            Assert.All(VisitTexts, text => Assert.Contains(text, filesAtFirstRequest["storedRequests.xml"]));
            Assert.Equal(!autoSendUserDetails, filesAtFirstRequest["userdetails.xml"].Contains("Ada"));

            EndApp();
            SkipArrived();
            status = 200;
            Init(cc => {
                cc.autoSendUserDetails = autoSendUserDetails;
                cc.givenConsent = EveryFeature(true);
            });
            Countly.Instance.AttemptToSendStoredRequests().Wait();
            Settle();
            Assert.Equal(new[] { "begin", "events", "user", "crash", "consent", "consent" }, Queued());
            Assert.Equal(new[] { "view Home", "before_decision" }, EventNames());
            Assert.InRange(Time(Single("begin")), 1, until);
            Assert.InRange(Time(Single("crash")), 1, until);
        }

        [Fact]
        /// <summary>
        /// The consent stores what was recorded also when a settings answer that was on its way has turned tracking off meanwhile. The
        /// state of the consent is not queued then, like every new request.
        /// </summary>
        public void GiveAllConsents_AfterTheSettingsTurnedTrackingOff_StoresTheEvent()
        {
            Init(cc => cc.givenConsent = EveryFeature(true));
            Settle();
            SkipArrived();
            settings = Settings("\"tracking\":false");
            beforeAnswer = body => release.WaitOne(10000);
            var fetch = Countly.Instance.moduleServerConfig.FetchServerConfig();
            Assert.True(WaitFor(() => Direct().Contains("sc")));
            Countly.Instance.ChangeDeviceId(NEXT_USER).Wait();
            Countly.RecordEvent("of_next_user").Wait();
            release.Set();
            fetch.Wait();
            AssertNotStored("of_next_user");

            status = 503;
            Decide(true);
            Assert.Contains("of_next_user", StoredFiles()["storedRequests.xml"]);
            AssertNotStored("consent=");
        }

        [Fact]
        /// <summary>
        /// What runs when the user gives the consent goes on: the session does not begin again, and the view and the timed event end
        /// as if the consent had always been there. Giving the consent once more sends nothing.
        /// </summary>
        public void GiveAllConsents_SessionViewAndTimedEventGoOn()
        {
            Init();
            Visit();
            Countly.Instance.StartEvent("timed");
            Pause();
            Decide(true);
            Decide(true);
            Countly.Instance.SessionUpdate(7).Wait();
            Countly.Instance.EndEvent("timed").Wait();
            Countly.Instance.RecordView("Shop").Wait();
            Settle();
            Countly.Instance.SessionEnd().Wait();
            Settle();

            Assert.Equal(new[] { "begin", "user", "crash", "consent", "update", "end" }, Queued().Where(kind => kind != "events"));
            Assert.Equal(new[] { "view Home", "before_decision", "timed", "view Home end", "view Shop", "view Shop end" }, EventNames());
            Assert.InRange((double)Events(Arrived())[2]["dur"], 0.03, 60);
            Assert.Equal(new[] { "hc", "rc", "sc" }, Direct());
        }

        [Fact]
        /// <summary>What is recorded before and after the consent is linked as if the consent had always been there.</summary>
        public void GiveAllConsents_EventsAndViewsStayLinked()
        {
            Init();
            Countly.Instance.RecordView("Home").Wait();
            Countly.RecordEvent("before_decision").Wait();
            Decide(true);
            Countly.RecordEvent("after_decision").Wait();
            Countly.Instance.RecordView("Shop").Wait();
            Settle();

            List<JObject> events = Events(Arrived());
            Assert.Equal(new[] { "view Home", "before_decision", "after_decision", "view Home end", "view Shop" }, events.Select(EventName));
            string home = (string)events[0]["id"];
            Assert.NotEmpty(home);
            Assert.Equal(home, (string)events[3]["id"]);
            Assert.Equal(new[] { null, home, home, null, null }, events.Select(recorded => (string)recorded["cvid"]));
            Assert.Equal(new[] { null, "", (string)events[1]["id"], null, null }, events.Select(recorded => (string)recorded["peid"]));
            Assert.Equal(new[] { "", null, null, "", home }, events.Select(recorded => (string)recorded["pvid"]));
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        /// <summary>The first event and the first view after a refusal, or of the next user, are not linked to the visit that was deleted.</summary>
        public void DeletedVisit_LaterEventsAreNotLinkedToIt(bool anotherUser)
        {
            Init();
            Visit();
            if (anotherUser) {
                Countly.Instance.ChangeDeviceId(NEXT_USER).Wait();
            } else {
                Decide(false);
            }
            Decide(true);
            SkipArrived();

            Countly.RecordEvent("at_the_door").Wait();
            Countly.Instance.RecordView("Shop").Wait();
            Settle();
            List<JObject> events = Events(Arrived());
            Assert.Equal(new[] { "at_the_door", "view Shop" }, events.Select(EventName));
            Assert.Equal("", (string)events[0]["peid"]);
            Assert.Equal("", (string)events[0]["cvid"]);
            Assert.Equal("", (string)events[1]["pvid"]);
        }

        [Fact]
        /// <summary>The events of two sessions before the consent arrive between the begin and the end of their own session.</summary>
        public void GiveAllConsents_EventsStayInTheirSession()
        {
            Init();
            Countly.Instance.SessionBegin().Wait();
            Countly.RecordEvent("in_first_session").Wait();
            Countly.Instance.SessionEnd().Wait();
            Countly.Instance.SessionBegin().Wait();
            Countly.RecordEvent("in_second_session").Wait();

            Decide(true);
            Assert.Equal(new[] { "begin", "events", "end", "begin", "events", "consent" }, Queued());
            Assert.Equal(new[] { "in_first_session", "in_second_session" }, EventNames());
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        /// <summary>
        /// The refusal deletes the visit. Only the state of the consent, the location erase, the settings fetch and the health check
        /// are sent, each once, and the calls after it record nothing.
        /// </summary>
        public void RemoveAllConsents_OnlyTheRefusalIsSent(bool autoSendUserDetails)
        {
            Init(cc => cc.autoSendUserDetails = autoSendUserDetails);
            Visit();
            Countly.UserDetails.Email = "ada@example.com";
            Countly.UserDetails.Increment("visits");
            Decide(false);
            Assert.Equal(new[] { "consent", "location" }, Queued().OrderBy(kind => kind));
            Assert.Equal(new[] { "hc", "sc" }, Direct());
            AssertConsentState(false);
            Assert.Equal("", Single("location")["location"]);

            SkipArrived();
            Countly.RecordEvent("after_refusal").Wait();
            Countly.Instance.RecordView("Shop").Wait();
            Countly.RecordException("late_error").Wait();
            Countly.Instance.SetLocation("1.5,2.5").Wait();
            Countly.Instance.SessionUpdate(5).Wait();
            Countly.Instance.SessionEnd().Wait();
            Countly.Instance.SessionBegin().Wait();
            RunTimers();
            Settle();
            Assert.Empty(Queued());
            AssertNotStored(VisitTexts);
            AssertNotStored("ada@example.com", "visits", "after_refusal", "Shop", "late_error");
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        /// <summary>User details and a user picture that the app sets after a refusal are neither sent nor stored.</summary>
        public void RemoveAllConsents_LaterUserDetailsAreIgnored(bool autoSendUserDetails)
        {
            Init(cc => cc.autoSendUserDetails = autoSendUserDetails);
            Decide(false);
            AssertConsentState(false);
            SkipArrived();

            Countly.UserDetails.Name = "Ada";
            Countly.UserDetails.Save();
            UploadPicture();
            Countly.Instance.SessionBegin().Wait();
            Settle();

            AssertNothingArrived();
            AssertNotStored("Ada");
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        /// <summary>
        /// A breadcrumb that the app adds after a refusal is ignored: it is not in a later crash report, neither when the same user
        /// gives the consent after all nor when another user comes and gives it.
        /// </summary>
        public void RemoveAllConsents_LaterBreadcrumbsAreIgnored(bool anotherUser)
        {
            Init();
            Decide(false);
            Countly.Instance.AddCrashBreadCrumb("breadcrumb_after_refusal");
            if (anotherUser) {
                Countly.Instance.ChangeDeviceId(NEXT_USER).Wait();
            }
            SkipArrived();
            Decide(true);
            Countly.Instance.AddCrashBreadCrumb("breadcrumb_with_consent");
            Countly.RecordException("later_error").Wait();
            Settle();

            Assert.Equal("breadcrumb_with_consent", (string)JObject.Parse(Single("crash")["crash"])["_logs"]);
        }

        /// <summary>The calls that record, each with a line that the SDK logs after it has looked at the consent</summary>
        public static IEnumerable<object[]> CallsToInterrupt
        {
            get {
                yield return new object[] { "session begin", "[CountlyUserDetailsBase] Save," };
                yield return new object[] { "session update", "[CountlyUserDetailsBase] Save," };
                yield return new object[] { "session end", "[CountlyUserDetailsBase] Save," };
                yield return new object[] { "view", "RecordView : Max allowed key length" };
                yield return new object[] { "view", "Calling 'RecordEventInternal'" };
                yield return new object[] { "end of a view", "Calling 'RecordEventInternal'" };
                yield return new object[] { "event", "Event Count must be positive" };
                yield return new object[] { "end of a timed event", "RecordEvent : Max allowed key length" };
                yield return new object[] { "crash", "[UtilityHelper] TrimKey" };
                yield return new object[] { "user details", "[CountlyUserDetailsBase] Clear" };
                yield return new object[] { "user property modifier", "[UtilityHelper] TrimKey" };
                yield return new object[] { "breadcrumb", "Max allowed breadcrumb length" };
            }
        }

        [Theory]
        [MemberData(nameof(CallsToInterrupt))]
        /// <summary>
        /// A refusal in the middle of a call that records counts for this call too, as when it comes from another thread: what the
        /// call was about to record is neither sent nor stored, also not after a later consent.
        /// </summary>
        public void RemoveAllConsents_WhileACallRuns_NothingOfTheCallIsSent(string call, string lineInTheMiddle)
        {
            Init();
            CallAndInterrupt(call, lineInTheMiddle, () => Countly.Instance.RemoveAllConsents().Wait());
            Countly.Instance.AttemptToSendStoredRequests().Wait();
            Settle();
            Assert.Equal(new[] { "consent", "location" }, Queued().OrderBy(kind => kind));
            AssertNotStored("begin_session", "session_duration", "timestamp=", "<Timestamp>", "xxx");

            SkipArrived();
            Decide(true);
            Countly.Instance.RecordView("Shop").Wait();
            Countly.RecordException("later_error").Wait();
            Settle();
            string[] begin = call == "session end" ? new string[0] : new[] { "begin" };
            Assert.Equal(new[] { "consent" }.Concat(begin).Concat(new[] { "events", "crash" }), Queued());
            Assert.Equal(new[] { "view Shop" }, EventNames());
            Assert.DoesNotContain(Arrived(), request => request.Body.Contains("xxx"));
        }

        [Theory]
        [MemberData(nameof(CallsToInterrupt))]
        /// <summary>
        /// When another user comes in the middle of a call that records, what the call was about to record belongs to the user before
        /// and is deleted too. Only the session, the view and the event of the next user are sent, and they are not linked to that call.
        /// </summary>
        public void ChangeDeviceId_WithoutMerge_WhileACallRuns_NothingOfTheCallIsSent(string call, string lineInTheMiddle)
        {
            Init();
            CallAndInterrupt(call, lineInTheMiddle, () => Countly.Instance.ChangeDeviceId(NEXT_USER).Wait());
            Countly.Instance.RecordView("Shop").Wait();
            Countly.RecordEvent("later_event").Wait();
            Countly.RecordException("later_error").Wait();
            Settle();
            AssertNothingArrived();

            Decide(true);
            string[] begin = call == "session end" ? new string[0] : new[] { "begin" };
            Assert.Equal(begin.Concat(new[] { "events", "crash", "consent" }), Queued());
            List<JObject> events = Events(Arrived());
            Assert.Equal(new[] { "view Shop", "later_event" }, events.Select(EventName));
            Assert.Equal("", (string)events[0]["pvid"]);
            Assert.Equal("", (string)events[1]["peid"]);
            Assert.DoesNotContain(Arrived(), request => request.Body.Contains("xxx"));
            Assert.All(Arrived(), request => Assert.Equal(NEXT_USER, request.Params["device_id"]));
        }

        [Theory]
        [MemberData(nameof(CallsToInterrupt))]
        /// <summary>
        /// The same holds when the user before has given the consent: the next user gets nothing of what the call was about to record,
        /// neither before the answer nor after it.
        /// </summary>
        public void ChangeDeviceId_WithoutMerge_AfterTheConsent_WhileACallRuns_TheNextUserGetsNothingOfTheCall(string call, string lineInTheMiddle)
        {
            Init(cc => cc.givenConsent = EveryFeature(true));
            CallAndInterrupt(call, lineInTheMiddle, () => Countly.Instance.ChangeDeviceId(NEXT_USER).Wait());
            Countly.Instance.RecordView("Shop").Wait();
            Countly.RecordException("later_error").Wait();
            Settle();
            Assert.All(Arrived(), request => Assert.Equal(TestHelper.DEVICE_ID, request.Params["device_id"]));

            SkipArrived();
            Decide(true);
            string[] begin = call == "session end" ? new string[0] : new[] { "begin" };
            Assert.Equal(begin.Concat(new[] { "events", "crash", "consent" }), Queued());
            Assert.Equal(new[] { "view Shop" }, EventNames());
            Assert.DoesNotContain(Arrived(), request => request.Body.Contains("xxx"));
            Assert.All(Arrived(), request => Assert.Equal(NEXT_USER, request.Params["device_id"]));
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        /// <summary>
        /// The device ID changes before the visit does. So a call on another thread that finds the new visit, and records for the next
        /// user, can not build its request with the device ID of the user before.
        /// </summary>
        public void ChangeDeviceId_WithoutMerge_TheVisitChangesAfterTheDeviceId(bool consentGiven)
        {
            Init(cc => cc.givenConsent = consentGiven ? EveryFeature(true) : null);
            int visitBefore = Countly.Instance.currentVisit;
            int? visitWithTheNewId = null;
            UtilityHelper.LogListenerHook = delegate {
                // the first line that is logged with the new device ID is the one of storing it
                if (visitWithTheNewId == null && Countly.Instance.DeviceData.GetDeviceId().Result.deviceId == NEXT_USER) {
                    visitWithTheNewId = Countly.Instance.currentVisit;
                }
            };
            Countly.Instance.ChangeDeviceId(NEXT_USER).Wait();

            Assert.Equal(visitBefore, visitWithTheNewId);
            Assert.NotEqual(visitBefore, Countly.Instance.currentVisit);
        }

        [Theory]
        [InlineData(false, "Calling 'DeleteFile'")]
        [InlineData(true, "[CountlyUserDetailsBase] Clear")]
        /// <summary>
        /// What the app records in the middle of a device ID change without merge belongs to the user before, with a consent of that
        /// user or without one. So the next user gets neither the end of that view, the breadcrumb nor the custom property modifier.
        /// </summary>
        public void ChangeDeviceId_WithoutMerge_RecordedMeanwhile_IsNotOfTheNextUser(bool consentGiven, string lineInTheMiddle)
        {
            Init(cc => cc.givenConsent = consentGiven ? EveryFeature(true) : null);
            bool recorded = false;
            UtilityHelper.LogListenerHook = (line, _) => {
                if (!recorded && line.Contains(lineInTheMiddle)) {
                    recorded = true;
                    Countly.Instance.RecordView("Home").Wait();
                    Countly.Instance.AddCrashBreadCrumb("breadcrumb");
                    Countly.UserDetails.Increment("visits");
                }
            };
            Countly.Instance.ChangeDeviceId(NEXT_USER).Wait();
            Assert.True(recorded);
            Settle();
            SkipArrived();

            Countly.Instance.RecordView("Shop").Wait();
            Countly.RecordException("later_error").Wait();
            Countly.UserDetails.Name = "Bob";
            Countly.UserDetails.Save();
            Decide(true);
            Assert.Equal(new[] { "view Shop" }, EventNames());
            Assert.Equal("", (string)JObject.Parse(Single("crash")["crash"])["_logs"]);
            Assert.Equal("{\"name\":\"Bob\"}", Single("user")["user_details"]);
        }

        [Theory]
        [InlineData("user")]
        [InlineData("events")]
        [InlineData("begin")]
        /// <summary>
        /// Another user can come, and set a name, right when the SDK builds a request with the user details of the user before: their
        /// own one, or one that takes them along, with events or with a session that an older version of the SDK has stored. This
        /// name does not leave with it, but only after the answer.
        /// </summary>
        public void ChangeDeviceId_WithoutMerge_WhileUserDetailsAreSent_TheOnesOfTheNextUserStay(string kind)
        {
            Init(cc => {
                cc.givenConsent = EveryFeature(true);
                cc.DisableAutoSendUserDetails();
            });
            Settle();
            SkipArrived();
            Countly.Instance.deferUpload = true;
            if (kind == "events") {
                Countly.RecordEvent("waits").Wait();
            } else if (kind == "begin") {
                Countly.Instance.Sessions.Add(TestHelper.CreateBeginSession(0, 0, new TimeHelper().GetUniqueInstant()));
            }
            Countly.UserDetails.Name = "Ada";
            Countly.UserDetails.Save();
            Countly.Instance.deferUpload = false;
            SendWhileAnotherUserComes(() => Countly.Instance.AttemptToSendStoredRequests().Wait());
            List<MockHttpServer.RequestInfo> withUserDetails = Arrived().Where(request => request.Params.ContainsKey("user_details")).ToList();
            Assert.Equal(kind, Kind(withUserDetails[0]));
            Assert.All(withUserDetails, request => Assert.Equal("{\"name\":\"Ada\"}", request.Params["user_details"]));
            Assert.DoesNotContain(Arrived(), request => request.Params["device_id"] == NEXT_USER);

            SkipArrived();
            Decide(true);
            Assert.Equal("{\"name\":\"Bob\"}", Single("user")["user_details"]);
            Assert.Equal(NEXT_USER, Single("user")["device_id"]);
        }

        [Fact]
        /// <summary>
        /// Another user can come right when the SDK builds the request with a picture of the user before. The picture stays with its
        /// user, and nothing leaves for the next user before the answer.
        /// </summary>
        public void ChangeDeviceId_WithoutMerge_WhileAUserPictureIsSent_ItStaysWithItsUser()
        {
            Init(cc => {
                cc.givenConsent = EveryFeature(true);
                cc.DisableAutoSendUserDetails();
            });
            Settle();
            SkipArrived();
            Countly.Instance.deferUpload = true;
            Countly.UserDetails.Name = "Ada";
            Countly.UserDetails.Save();
            SendWhileAnotherUserComes(() => Assert.True(UploadPicture()));

            Assert.Equal(TestHelper.DEVICE_ID, Single("user")["device_id"]);
            Assert.DoesNotContain(Arrived(), request => request.Params["device_id"] == NEXT_USER);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        /// <summary>
        /// A refusal from another thread while the user details are cut to the limits and stored deletes them all the same: no file
        /// holds them, and the next run, which has the consent, does not send them.
        /// </summary>
        public void RemoveAllConsents_WhileAnotherThreadStoresUserDetails_TheyAreDeleted(bool autoSendUserDetails)
        {
            Init(cc => cc.autoSendUserDetails = autoSendUserDetails);
            Countly.UserDetails.Name = new string('x', 300);
            Task refusal = null;
            UtilityHelper.LogListenerHook = (line, _) => {
                if (refusal == null && line.Contains("TrimValue : Max allowed 'Name'")) {
                    refusal = Task.Run(() => Countly.Instance.RemoveAllConsents().Wait());
                    // it ends within this time, or it has to wait until the user details are stored
                    refusal.Wait(500);
                }
            };
            Countly.UserDetails.Save();
            refusal.Wait();
            Settle();
            AssertNotStored("xxx");

            EndApp();
            SkipArrived();
            Init(cc => {
                cc.autoSendUserDetails = autoSendUserDetails;
                cc.givenConsent = EveryFeature(true);
            });
            Countly.Instance.SessionBegin().Wait();
            Settle();
            Assert.Equal(new[] { "consent", "begin" }, Queued());
        }

        [Fact]
        /// <summary>User details that one thread records while another one is about to delete them for the refusal are neither sent nor stored.</summary>
        public void RemoveAllConsents_WhileAnotherThreadSavesUserDetails_TheyAreNotSent()
        {
            Init();
            Countly.UserDetails.Name = "Ada";
            Task refusal = null;
            using (ManualResetEvent refused = new ManualResetEvent(false))
            using (ManualResetEvent saved = new ManualResetEvent(false)) {
                UtilityHelper.LogListenerHook = (line, _) => {
                    if (refusal == null && line.Contains("OnUserDetailsChanged, autoSendUserDetails")) {
                        refusal = Task.Run(() => Countly.Instance.RemoveAllConsents().Wait());
                        Assert.True(refused.WaitOne(10000));
                    } else if (refusal != null && !refused.WaitOne(0) && line.Contains("[CountlyBase] DropUserDetails")) {
                        refused.Set();
                        Assert.True(saved.WaitOne(10000));
                    }
                };
                Countly.UserDetails.Save();
                saved.Set();
                refusal.Wait();
            }
            Settle();

            Assert.Equal(new[] { "consent", "location" }, Queued().OrderBy(kind => kind));
            AssertNotStored("Ada");
        }

        [Fact]
        /// <summary>
        /// The user can still give the consent after a refusal: a session begins then, and nothing from before the refusal comes
        /// back, neither the running view, a timed event, a breadcrumb nor a change of the user details that was not saved.
        /// </summary>
        public void RemoveAllConsents_LaterConsent_BeginsWithoutTheRefusedVisit()
        {
            Init();
            Visit();
            Countly.Instance.StartEvent("timed");
            Countly.Instance.AddCrashBreadCrumb("refused_breadcrumb");
            Countly.UserDetails.Email = "ada@example.com";
            Countly.UserDetails.Increment("visits");
            Decide(false);
            AssertConsentState(false);
            SkipArrived();
            Pause();
            long refused = EpochMs();

            Decide(true);
            Countly.Instance.EndEvent("timed").Wait();
            Countly.Instance.RecordView("Shop").Wait();
            Countly.RecordException("new_error").Wait();
            Countly.UserDetails.Save();
            Countly.Instance.SessionEnd().Wait();
            Settle();

            Assert.Equal(new[] { "consent", "begin", "events", "crash", "events", "end" }, Queued());
            Assert.Equal(new[] { "rc" }, Direct());
            AssertConsentState(true);
            Assert.InRange(Time(Single("begin")), refused, EpochMs());
            Assert.Equal(new[] { "view Shop", "view Shop end" }, EventNames());
            Assert.Equal("1", (string)Events(Arrived())[0]["segmentation"]["start"]);
            Assert.DoesNotContain("refused_breadcrumb", Single("crash")["crash"]);
        }

        [Fact]
        /// <summary>
        /// An event from before a refusal does not fetch content either, when the user gives the consent before the settings arrive that
        /// name the event as a trigger.
        /// </summary>
        public void RemoveAllConsents_LaterConsent_RefusedEventTriggersNoContent()
        {
            settings = Settings("\"jte\":[\"promo\"]");
            Init();
            Countly.Instance.SetContentDisplay(new EmptyDisplay());
            Countly.RecordEvent("promo").Wait();
            beforeAnswer = body => {
                if (body.Contains("method=sc")) {
                    release.WaitOne(10000);
                }
            };
            var refusal = Countly.Instance.RemoveAllConsents();
            Assert.True(WaitFor(() => Direct().Contains("sc")));
            var consent = Countly.Instance.GiveAllConsents();
            release.Set();
            refusal.Wait();
            consent.Wait();
            Settle();

            Assert.Equal(new[] { "consent", "location", "consent" }, Queued());
            Assert.DoesNotContain("content", Direct());
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        /// <summary>
        /// The state of the consent, and the location erase of a refusal, are stored in one step with the answer. So they are sent for
        /// the user who answered also when another user comes right after it, whose consent is undecided.
        /// </summary>
        public void Answer_AnotherUserComesAtOnce_IsSentForTheUserWhoAnswered(bool give)
        {
            Init();
            string stored = null;
            UtilityHelper.LogListenerHook = (line, _) => {
                if (stored == null && line.Contains("[CountlyBase] AnswerConsent, the consent is")) {
                    stored = StoredFiles()["storedRequests.xml"];
                    Countly.Instance.ChangeDeviceId(NEXT_USER).Wait();
                }
            };
            Decide(give);
            Assert.Contains("consent=", stored);
            Assert.Equal(!give, stored.Contains("location="));
            Assert.Equal(give ? new[] { "consent" } : new[] { "consent", "location" }, Queued());
            AssertConsentState(give);
            Assert.All(Arrived(), request => Assert.Equal(TestHelper.DEVICE_ID, request.Params["device_id"]));

            SkipArrived();
            Decide(!give);
            AssertConsentState(!give);
            Assert.Equal(NEXT_USER, Single("consent")["device_id"]);
        }

        [Fact]
        /// <summary>
        /// After the consent, the call that removes it is the normal consent change: the view and the session end, the location is
        /// erased and recording stops.
        /// </summary>
        public void RemoveAllConsents_AfterTheConsent_IsTheNormalConsentChange()
        {
            Init();
            Visit();
            Decide(true);
            AssertConsentState(true);
            SkipArrived();

            Decide(false);
            Countly.RecordEvent("after_removal").Wait();
            Settle();
            Assert.Equal(new[] { "events", "consent", "end", "location" }, Queued());
            Assert.Equal(new[] { "view Home end" }, EventNames());
            AssertConsentState(false);
            Assert.Empty(Direct());
        }

        [Fact]
        /// <summary>
        /// When the app ends without an answer the visit is lost. The next run keeps the device ID and finds nothing to send, also
        /// when it has the consent.
        /// </summary>
        public void AppEndsWithoutAnAnswer_TheVisitIsLost()
        {
            Init(cc => cc.developerProvidedDeviceId = null);
            string deviceId = Countly.GetDeviceId().Result;
            Visit();
            EndApp();
            Assert.Equal(new[] { "device.xml" }, StoredFiles().Keys);

            Init(cc => {
                cc.developerProvidedDeviceId = null;
                cc.givenConsent = EveryFeature(true);
            });
            Countly.Instance.AttemptToSendStoredRequests().Wait();
            Settle();
            Assert.Equal(new[] { "consent" }, Queued());
            Assert.All(Arrived(), request => Assert.Equal(deviceId, request.Params["device_id"]));
        }

        [Theory]
        [InlineData(true, false)]
        [InlineData(false, false)]
        [InlineData(true, true)]
        [InlineData(false, true)]
        /// <summary>
        /// What an earlier run recorded with the consent is sent once, before the answer of the user and also after a refusal.
        /// Nothing of the undecided run goes with it.
        /// </summary>
        public void EarlierRunWithConsent_ItsDataIsSent(bool autoSendUserDetails, bool refuse)
        {
            RunWithConsentOffline(autoSendUserDetails);
            Init(cc => cc.autoSendUserDetails = autoSendUserDetails);
            Countly.Instance.SessionBegin().Wait();
            Countly.RecordEvent("undecided_event").Wait();
            Countly.UserDetails.Username = "undecided_name";
            Countly.UserDetails.Save();
            Countly.RecordException("undecided_error").Wait();
            Settle();
            if (refuse) {
                Decide(false);
            }
            SkipArrived();
            status = 200;
            Countly.Instance.AttemptToSendStoredRequests().Wait();
            Settle();

            string[] refusal = refuse ? new[] { "consent", "location" } : new string[0];
            Assert.Equal(new[] { "begin", "consent", "crash", "events", "user" }.Concat(refusal).OrderBy(kind => kind), Queued().OrderBy(kind => kind));
            Assert.Empty(Direct());
            Assert.Equal(new[] { "view Home", "before_decision" }, EventNames());
            Assert.Equal("{\"name\":\"Ada\"}", Single("user")["user_details"]);
            Assert.Equal("early_error", (string)JObject.Parse(Single("crash")["crash"])["_name"]);
            Assert.DoesNotContain(Arrived(), request => request.Body.Contains("undecided"));
            AssertNotStored("undecided", "begin_session", "Home", "before_decision", "early_error");
            if (refuse) {
                AssertNotStored("Ada");
            }
        }

        [Fact]
        /// <summary>
        /// The user details that a run with the consent could not send are sent once, however many runs without an answer follow, and
        /// the app still finds them.
        /// </summary>
        public void EarlierRunWithConsent_ItsUserDetailsAreSentOnce()
        {
            RunWithConsentOffline(false);
            for (int run = 0; run < 3; run++) {
                Init(cc => cc.DisableAutoSendUserDetails());
                Assert.Equal("Ada", Countly.UserDetails.Name);
                EndApp();
            }
            SkipArrived();
            status = 200;
            Init(cc => cc.DisableAutoSendUserDetails());
            Countly.Instance.AttemptToSendStoredRequests().Wait();
            Settle();

            Assert.Equal("{\"name\":\"Ada\"}", Single("user")["user_details"]);
        }

        [Fact]
        /// <summary>
        /// User details that the app sets before the init belong to this run: they wait for the answer, and the ones that an earlier run
        /// could not send go out without them.
        /// </summary>
        public void UserDetailsBeforeInit_WaitForTheAnswer()
        {
            RunWithConsentOffline(false);
            SkipArrived();
            status = 200;
            Countly.UserDetails.Email = "ada@example.com";
            Init(cc => cc.DisableAutoSendUserDetails());
            Countly.Instance.AttemptToSendStoredRequests().Wait();
            Settle();
            Assert.Equal("{\"name\":\"Ada\"}", Single("user")["user_details"]);

            SkipArrived();
            Countly.UserDetails.Save();
            Settle();
            AssertNothingArrived();
            Decide(true);
            Assert.Equal("{\"name\":\"Ada\",\"email\":\"ada@example.com\"}", Single("user")["user_details"]);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        /// <summary>
        /// Events, crash reports and user details that an earlier run could not send keep the device ID they were recorded with when
        /// it changes before the answer.
        /// </summary>
        public void EarlierRunWithConsent_ItsDataKeepsTheDeviceId(bool merge)
        {
            RunWithConsentOffline(false);
            Init(cc => cc.DisableAutoSendUserDetails());
            Countly.Instance.ChangeDeviceId(NEXT_USER, merge).Wait();
            Countly.RecordEvent("undecided_event").Wait();
            SkipArrived();
            status = 200;
            Countly.Instance.AttemptToSendStoredRequests().Wait();
            Settle();

            Assert.Equal(new[] { "begin", "consent", "crash", "events", "user" }, Queued().OrderBy(kind => kind));
            Assert.All(Arrived(), request => Assert.Equal(TestHelper.DEVICE_ID, request.Params["device_id"]));
        }

        [Fact]
        /// <summary>
        /// A session that an older version of the SDK has stored is sent before the answer, without the user details the app has
        /// set since.
        /// </summary>
        public void SessionOfAnOlderVersion_IsSentWithoutTheUserDetails()
        {
            Storage.Instance.SaveToFile<List<SessionEvent>>(Countly.sessionsFilename, new List<SessionEvent> { TestHelper.CreateBeginSession(0, 0, new TimeHelper().GetUniqueInstant()) }).Wait();
            status = 503;
            Init(cc => cc.DisableAutoSendUserDetails());
            Countly.UserDetails.Name = "Ada";
            Countly.UserDetails.Save();
            Settle();
            SkipArrived();
            status = 200;
            Countly.Instance.AttemptToSendStoredRequests().Wait();
            Settle();

            Assert.DoesNotContain(server.Requests, request => request.Body.Contains("Ada"));
            Assert.Equal(new[] { "begin" }, Queued());
        }

        [Fact]
        /// <summary>
        /// The remaining request count of a request that is sent before the answer counts the stored requests only, so the server
        /// does not learn how much waits in memory.
        /// </summary>
        public void RemainingRequestCount_LeavesOutWhatWaitsInMemory()
        {
            status = 503;
            Init(cc => cc.givenConsent = EveryFeature(true));
            Countly.UserDetails.Name = "Ada";
            Countly.UserDetails.Save();
            Countly.Instance.SetLocation(null, null, null, "Berlin").Wait();
            Settle();
            EndApp();

            Init();
            Visit();
            for (int i = 0; i < 40; i++) {
                Countly.RecordEvent("undecided_event").Wait();
            }
            SkipArrived();
            status = 200;
            Countly.Instance.AttemptToSendStoredRequests().Wait();
            Settle();

            Assert.Equal(new[] { "consent", "user", "location" }, Queued());
            Assert.Equal(new[] { "2", "1", "0" }, Arrived().Select(request => request.Params["rr"]));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        /// <summary>
        /// Before the answer not more requests wait in memory than the request queue may hold, by the settings or else by the
        /// config. The oldest ones are dropped, and the health check counts each of them.
        /// </summary>
        public void MoreRequestsThanTheLimit_TheNewestStay(bool limitOfTheSettings)
        {
            Init(cc => {
                cc.SetMaxRequestQueueSize(limitOfTheSettings ? 8 : 5);
                if (limitOfTheSettings) {
                    cc.SetSDKBehaviorSettings("{\"rqs\":5}");
                }
            });
            for (int i = 1; i <= 12; i++) {
                Countly.Instance.SetLocation(null, null, null, "city_" + i).Wait();
            }
            AssertNothingArrived();

            Decide(true);
            Assert.Equal(new[] { "city_8", "city_9", "city_10", "city_11", "city_12" }, Arrived().Where(request => request.Params.ContainsKey("city")).Select(request => request.Params["city"]));
            Assert.Equal(7, CountOfLogCode("w310"));
        }

        [Fact]
        /// <summary>
        /// The limit holds for an app that only records events too: 15 of them fit into one request, so with a limit of 2 requests
        /// not more than 30 events wait, the newest ones.
        /// </summary>
        public void MoreEventsThanTheLimit_TheNewestStay()
        {
            Init(cc => cc.SetMaxRequestQueueSize(2));
            for (int i = 1; i <= 100; i++) {
                Countly.RecordEvent("event_" + i).Wait();
            }
            AssertNothingArrived();

            Decide(true);
            List<string> names = EventNames();
            Assert.InRange(names.Count, 1, 30);
            Assert.Equal(Enumerable.Range(101 - names.Count, names.Count).Select(i => "event_" + i), names);
            Assert.Equal(7 - Queued().Count(kind => kind == "events"), CountOfLogCode("w310"));
        }

        [Theory]
        [InlineData(0)]
        [InlineData(-1)]
        /// <summary>With a limit below 1 the newest request stays, and the calls of the app work.</summary>
        public void RequestQueueSizeBelowOne_TheNewestRequestStays(int limit)
        {
            Init(cc => cc.SetMaxRequestQueueSize(limit));
            Countly.Instance.SetLocation(null, null, null, "city_1").Wait();
            Countly.Instance.SetLocation(null, null, null, "city_2").Wait();

            Decide(true);
            Assert.Equal("city_2", Single("location")["city"]);
        }

        [Theory]
        [InlineData("one feature given")]
        [InlineData("one feature removed")]
        [InlineData("every feature, one of them with another value")]
        /// <summary>
        /// Before the answer a call for some features, or with different values for the features, is ignored with a warning, so
        /// the consent stays undecided.
        /// </summary>
        public void SetConsent_NotTheSameForEveryFeature_IsIgnoredWithAWarning(string call)
        {
            List<string> warnings = new List<string>();
            Init(cc => cc.SetLogListener((message, level) => {
                if (level == LogLevel.WARNING) {
                    warnings.Add(message);
                }
            }));
            Visit();
            Dictionary<ConsentFeatures, bool> consents = new Dictionary<ConsentFeatures, bool> { { ConsentFeatures.Events, call.Contains("given") } };
            if (call.Contains("every feature")) {
                consents = EveryFeature(true);
                consents[ConsentFeatures.Location] = false;
            }

            Countly.Instance.SetConsent(consents).Wait();
            Settle();
            AssertNothingArrived();
            Assert.Single(warnings);

            Decide(true);
            Assert.Equal(new[] { "begin", "events", "user", "crash", "consent" }, Queued());
            AssertConsentState(true);
            Assert.Equal(1, CountOfLogCode("w402"));
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        /// <summary>A call that gives or refuses every feature by name is an answer for all features.</summary>
        public void SetConsent_TheSameForEveryFeature_IsAnAnswer(bool give)
        {
            Init();
            Visit();
            AssertNothingArrived();

            Countly.Instance.SetConsent(EveryFeature(give)).Wait();
            Settle();
            Assert.Equal(give ? new[] { "begin", "consent", "crash", "events", "user" } : new[] { "consent", "location" }, Queued().OrderBy(kind => kind));
            AssertConsentState(give);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        /// <summary>Also after the answer a call for some features is ignored with a warning.</summary>
        public void SetConsent_SomeFeaturesAfterTheAnswer_IsIgnoredWithAWarning(bool given)
        {
            Init();
            Decide(given);
            AssertConsentState(given);
            SkipArrived();

            SetConsent(ConsentFeatures.Events, !given);
            Countly.RecordEvent("after_decision").Wait();
            Settle();

            Assert.Equal(given ? new[] { "events" } : new string[0], Queued());
            Assert.Equal(1, Countly.Instance.moduleHealthCheck.LogCodeCount("w402"));
        }

        [Fact]
        /// <summary>A consent for some features in the config is ignored with a warning, so the consent is undecided.</summary>
        public void ConfigConsent_ForSomeFeatures_IsIgnoredWithAWarning()
        {
            Init(cc => cc.givenConsent = new Dictionary<ConsentFeatures, bool> { { ConsentFeatures.Sessions, true }, { ConsentFeatures.Events, true } });
            Visit();
            AssertNothingArrived();
            Assert.Equal(new[] { "device.xml" }, StoredFiles().Keys);

            Decide(true);
            Assert.Equal(new[] { "begin", "events", "user", "crash", "consent" }, Queued());
            AssertConsentState(true);
            Assert.Equal(1, CountOfLogCode("w402"));
        }

        [Fact]
        /// <summary>An event that is recorded while the init still runs, as another thread can do, waits for the answer too.</summary>
        public void EventDuringInit_WaitsForTheAnswer()
        {
            InitAndMeanwhile(() => Countly.RecordEvent("during_init").Wait());
            AssertNothingArrived();
            Assert.Equal(new[] { "device.xml" }, StoredFiles().Keys);

            Decide(true);
            Assert.Equal(new[] { "during_init" }, EventNames());
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        /// <summary>
        /// An answer that comes while the init still runs, as another thread can give it, counts for what was recorded before it, and
        /// what an earlier run has stored is not lost.
        /// </summary>
        public void AnswerDuringInit_CountsAndLosesNothing(bool give)
        {
            RunWithConsentOffline(true);
            SkipArrived();
            status = 200;
            InitAndMeanwhile(() => {
                Countly.RecordEvent("during_init").Wait();
                Answer(give);
            });
            Countly.RecordEvent("after_init").Wait();
            Settle();

            Assert.Equal(new[] { "view Home", "before_decision" }.Concat(give ? new[] { "during_init", "after_init" } : new string[0]), EventNames());
            Assert.All(new[] { "begin", "crash", "user" }, kind => Assert.Contains(kind, Queued()));
            JObject state = JObject.Parse(Arrived().Last(request => Kind(request) == "consent").Params["consent"]);
            Assert.All(state.Properties(), feature => Assert.Equal(give, (bool)feature.Value));
        }

        [Fact]
        /// <summary>
        /// An answer that comes while the init runs belongs to the user of this run. The config object of the app does not keep it, so
        /// after another init with the same object the consent is undecided again.
        /// </summary>
        public void AnswerDuringInit_DoesNotCountAfterAnotherInitWithTheSameConfig()
        {
            CountlyConfig config = null;
            InitAndMeanwhile(() => Answer(true), cc => config = cc);
            Settle();
            AssertConsentState(true);

            Reset();
            SkipArrived();
            Countly.Instance.Init(config).Wait();
            Visit();
            Settle();
            AssertNothingArrived();
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        /// <summary>
        /// Settings that an earlier run has stored, or that the app provides, can require the consent. This counts from the first
        /// moment of the init: an event that another thread records during it waits for the answer too.
        /// </summary>
        public void ConsentRequiredByTheSettingsAtInit_EventDuringInit_WaitsForTheAnswer(bool stored)
        {
            if (stored) {
                RunThatStoresTheRequirement();
            }
            InitAndMeanwhile(() => Countly.RecordEvent("during_init").Wait(), cc => {
                cc.consentRequired = false;
                if (!stored) {
                    cc.SetSDKBehaviorSettings("{\"cr\":true}");
                }
            });
            Visit();
            Settle();
            AssertNothingArrived();
            AssertNotStored("during_init");
            AssertNotStored(VisitTexts);

            Decide(true);
            Assert.Equal(new[] { "during_init", "view Home", "before_decision" }, EventNames());
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        /// <summary>An answer during the init counts also when only the settings that an earlier run has stored require the consent.</summary>
        public void ConsentRequiredByTheSettingsAtInit_AnswerDuringInit_Counts(bool give)
        {
            RunThatStoresTheRequirement();
            InitAndMeanwhile(() => Answer(give), cc => cc.consentRequired = false);
            Countly.RecordEvent("after_init").Wait();
            Settle();

            AssertConsentState(give);
            Assert.Equal(give ? new[] { "after_init" } : new string[0], EventNames());
        }

        [Fact]
        /// <summary>A call before init is no answer, so the consent is undecided after it.</summary>
        public void AnswerBeforeInit_DoesNotCount()
        {
            Countly.Instance.GiveAllConsents().Wait();
            Countly.Instance.RemoveAllConsents().Wait();
            Init();
            Visit();
            AssertNothingArrived();

            Decide(true);
            Assert.Equal(new[] { "begin", "events", "user", "crash", "consent" }, Queued());
        }

        [Fact]
        /// <summary>
        /// A device ID change with merge keeps the user, so the visit stays and the merge request waits behind it. With the consent
        /// it is the first request with the new device ID, and the settings are fetched once.
        /// </summary>
        public void ChangeDeviceId_WithMerge_TheVisitStays()
        {
            Init();
            Visit();
            Countly.Instance.ChangeDeviceId(KNOWN_USER, true).Wait();
            Countly.RecordEvent("after_merge").Wait();
            Settle();
            AssertNothingArrived();
            Assert.Equal(new[] { "device.xml" }, StoredFiles().Keys);
            Assert.Contains(KNOWN_USER, StoredFiles()["device.xml"]);

            Decide(true);
            Assert.Equal(new[] { "begin", "events", "user", "crash", "merge", "events", "consent" }, Queued());
            Assert.Equal(new[] { "hc", "rc", "sc" }, Direct());
            Assert.Equal(new[] { "view Home", "before_decision", "after_merge" }, EventNames());
            Assert.Equal(TestHelper.DEVICE_ID, Single("merge")["old_device_id"]);
            Assert.All(Arrived().Take(4), request => Assert.Equal(TestHelper.DEVICE_ID, request.Params["device_id"]));
            Assert.Equal("merge", Kind(Arrived()[4]));
            Assert.All(Arrived().Skip(4), request => Assert.Equal(KNOWN_USER, request.Params["device_id"]));
        }

        [Fact]
        /// <summary>A refusal after a device ID change with merge deletes the merge request with the visit.</summary>
        public void ChangeDeviceId_WithMerge_ARefusalDeletesTheMergeRequestToo()
        {
            Init();
            Visit();
            Countly.Instance.ChangeDeviceId(KNOWN_USER, true).Wait();
            Settle();
            AssertNothingArrived();

            Decide(false);
            Assert.Equal(new[] { "consent", "location" }, Queued().OrderBy(kind => kind));
            Assert.Equal(new[] { "hc", "sc" }, Direct());
            Assert.All(Arrived(), request => Assert.Equal(KNOWN_USER, request.Params["device_id"]));
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        /// <summary>After the answer, a device ID change with merge keeps the user, so the answer stays.</summary>
        public void ChangeDeviceId_WithMerge_AfterTheAnswer_TheAnswerStays(bool given)
        {
            Init();
            Decide(given);
            AssertConsentState(given);
            SkipArrived();

            Countly.Instance.ChangeDeviceId(KNOWN_USER, true).Wait();
            Countly.RecordEvent("after_merge").Wait();
            Settle();

            Assert.Equal(given ? new[] { "merge", "events" } : new[] { "merge" }, Queued());
            Assert.Equal(new[] { "sc" }, Direct());
        }

        [Fact]
        /// <summary>
        /// A device ID change without merge brings another user: the visit is deleted, a session begins for the next user, whose
        /// consent is undecided too, and nothing of the visit goes out under any device ID. Its event that triggers content does
        /// not fetch content for the next user either.
        /// </summary>
        public void ChangeDeviceId_WithoutMerge_TheVisitIsDeleted()
        {
            settings = Settings("\"jte\":[\"before_decision\"]");
            Init();
            Countly.Instance.SetContentDisplay(new EmptyDisplay());
            Visit();
            Countly.Instance.StartEvent("timed");
            Countly.Instance.AddCrashBreadCrumb("breadcrumb_of_the_visit");
            Countly.UserDetails.Email = "ada@example.com";
            Countly.Instance.ChangeDeviceId(NEXT_USER).Wait();
            Countly.Instance.EndEvent("timed").Wait();
            Countly.RecordEvent("of_next_user").Wait();
            Countly.RecordException("error_of_next_user").Wait();
            Settle();
            AssertNothingArrived();
            Assert.Equal(new[] { "device.xml" }, StoredFiles().Keys);

            Decide(true);
            Assert.Equal(new[] { "begin", "events", "crash", "consent" }, Queued());
            Assert.Equal(new[] { "hc", "rc", "sc" }, Direct());
            Assert.Equal(0, CountOfLogCode("w402"));
            Assert.Equal(new[] { "of_next_user" }, EventNames());
            Assert.DoesNotContain("breadcrumb_of_the_visit", Single("crash")["crash"]);
            Assert.All(Arrived(), request => Assert.Equal(NEXT_USER, request.Params["device_id"]));
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        /// <summary>
        /// The user details that an earlier run has stored are not sent for the next user, also after another start of the app, when the
        /// device ID changes without merge before the answer.
        /// </summary>
        public void ChangeDeviceId_WithoutMerge_StoredUserDetailsAreDeleted(bool autoSendUserDetails)
        {
            Init(cc => {
                cc.autoSendUserDetails = autoSendUserDetails;
                cc.givenConsent = EveryFeature(true);
            });
            Countly.UserDetails.Name = "Ada";
            Countly.UserDetails.Save();
            Countly.Instance.AttemptToSendStoredRequests().Wait();
            Settle();
            Assert.Contains("Ada", StoredFiles()["userdetails.xml"]);
            EndApp();

            Init(cc => cc.autoSendUserDetails = autoSendUserDetails);
            Countly.Instance.ChangeDeviceId(NEXT_USER).Wait();
            AssertNotStored("Ada");
            EndApp();
            SkipArrived();

            Init(cc => {
                cc.autoSendUserDetails = autoSendUserDetails;
                cc.givenConsent = EveryFeature(true);
            });
            Countly.Instance.SessionBegin().Wait();
            Settle();
            Assert.Equal(new[] { "consent", "begin" }, Queued());
            Assert.All(Arrived(), request => Assert.Equal(NEXT_USER, request.Params["device_id"]));
        }

        [Fact]
        /// <summary>
        /// After a device ID change without merge the consent of the config does not count for the next user. What the user before
        /// recorded with it, the ends of the view and the session included, is stored and sent under the old device ID. The settings
        /// fetch for the next user waits, and the health check of the run is not sent again.
        /// </summary>
        public void ChangeDeviceId_WithoutMerge_AfterTheConsent_NextUserIsUndecided()
        {
            Init(cc => cc.givenConsent = EveryFeature(true));
            Settle();
            status = 503;
            Visit();
            Countly.Instance.ChangeDeviceId(NEXT_USER).Wait();
            Settle();
            SortedDictionary<string, string> files = StoredFiles();
            Countly.RecordEvent("of_next_user").Wait();
            Countly.UserDetails.Name = "Bob";
            Countly.UserDetails.Save();
            Countly.RecordException("error_of_next_user").Wait();
            Countly.Instance.SessionUpdate(5).Wait();
            RunTimers();
            Settle();
            AssertFilesUnchanged(files);

            SkipArrived();
            status = 200;
            Countly.Instance.AttemptToSendStoredRequests().Wait();
            Settle();
            Assert.Equal(new[] { "begin", "crash", "end", "events", "user" }, Queued().OrderBy(kind => kind));
            Assert.Equal(new[] { "view Home", "before_decision", "view Home end" }, EventNames());
            Assert.All(Arrived(), request => Assert.Equal(TestHelper.DEVICE_ID, request.Params["device_id"]));

            SkipArrived();
            Decide(false);
            Assert.Equal(new[] { "consent", "location" }, Queued().OrderBy(kind => kind));
            Assert.Equal(new[] { "sc" }, Direct());
            Assert.All(Arrived(), request => Assert.Equal(NEXT_USER, request.Params["device_id"]));
        }

        [Fact]
        /// <summary>A refusal does not count for the next user either: the SDK records again and waits for an answer.</summary>
        public void ChangeDeviceId_WithoutMerge_AfterARefusal_NextUserIsUndecided()
        {
            Init();
            Visit();
            Decide(false);
            AssertConsentState(false);
            SkipArrived();

            Countly.Instance.ChangeDeviceId(NEXT_USER).Wait();
            Countly.RecordEvent("of_next_user").Wait();
            Settle();
            AssertNothingArrived();
            AssertNotStored("of_next_user");

            Decide(true);
            Assert.Equal(new[] { "begin", "events", "consent" }, Queued());
            Assert.Equal(new[] { "of_next_user" }, EventNames());
            Assert.Equal(new[] { "rc", "sc" }, Direct());
            Assert.All(Arrived(), request => Assert.Equal(NEXT_USER, request.Params["device_id"]));
        }

        [Fact]
        /// <summary>The user details are deleted when the consent is removed again, and the next user does not get them.</summary>
        public void ChangeDeviceId_WithoutMerge_AfterTheConsentWasRemoved_UserDetailsAreDeleted()
        {
            Init(cc => cc.DisableAutoSendUserDetails());
            Decide(true);
            Countly.UserDetails.Name = "Ada";
            Countly.UserDetails.Save();
            Decide(false);
            AssertNotStored("Ada");

            Countly.Instance.ChangeDeviceId(NEXT_USER).Wait();
            Settle();
            AssertNotStored("Ada");
            Assert.Null(Countly.UserDetails.Name);
        }

        [Fact]
        /// <summary>
        /// The consent of the config counts for the first user only. When the device ID has changed without merge before the settings
        /// require the consent, it is undecided for the next user.
        /// </summary>
        public void ChangeDeviceId_WithoutMerge_BeforeTheConsentIsRequired_NextUserIsUndecided()
        {
            Init(cc => {
                cc.consentRequired = false;
                cc.givenConsent = EveryFeature(true);
            });
            Countly.Instance.ChangeDeviceId(NEXT_USER).Wait();
            settings = Settings("\"cr\":true");
            Countly.Instance.moduleServerConfig.FetchServerConfig().Wait();
            Settle();
            SkipArrived();
            Countly.RecordEvent("of_next_user").Wait();
            Settle();
            AssertNothingArrived();

            Decide(true);
            Assert.Equal(new[] { "events", "consent" }, Queued());
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        /// <summary>
        /// When later settings require the consent, the one that the config gives or refuses goes on to count for its user, but not for
        /// the next one: nothing leaves for the next user before the answer, also not when no new settings arrive.
        /// </summary>
        public void ChangeDeviceId_WithoutMerge_AfterLaterSettingsRequireTheConsent_NextUserIsUndecided(bool givenByTheConfig)
        {
            Init(cc => {
                cc.consentRequired = false;
                cc.givenConsent = EveryFeature(givenByTheConfig);
            });
            settings = Settings("\"cr\":true");
            Countly.Instance.moduleServerConfig.FetchServerConfig().Wait();
            Countly.Instance.SessionBegin().Wait();
            Settle();
            Assert.Contains("begin", Queued());

            settings = "no settings";
            Countly.Instance.ChangeDeviceId(NEXT_USER).Wait();
            Countly.RecordEvent("of_next_user").Wait();
            Settle();
            Assert.All(Arrived(), request => Assert.Equal(TestHelper.DEVICE_ID, request.Params["device_id"]));
            AssertNotStored("of_next_user");

            SkipArrived();
            Decide(true);
            Assert.Equal(new[] { "begin", "events", "consent" }, Queued());
        }

        [Theory]
        [InlineData("event")]
        [InlineData("crash")]
        /// <summary>
        /// An event or a crash report with the consent that is on its way when the next user becomes undecided stays with its user:
        /// when its send fails it is stored and sent again, also after a refusal of the next user.
        /// </summary>
        public void ChangeDeviceId_WithoutMerge_DataOnItsWayStaysWithItsUser(string kind)
        {
            Init(cc => {
                cc.givenConsent = EveryFeature(true);
                cc.remoteConfigAutomaticDownloadTriggers = false;
                cc.DisableSDKBehaviorSettingsUpdates();
                cc.DisableHealthCheck();
            });
            beforeAnswer = body => {
                release.WaitOne(10000);
                status = 503;
            };
            var recording = kind == "event" ? Countly.RecordEvent("on_its_way") : Countly.RecordException("on_its_way");
            Assert.True(WaitFor(() => Arrived().Any(request => request.Body.Contains("on_its_way"))));
            Countly.Instance.ChangeDeviceId(NEXT_USER).Wait();
            Countly.RecordEvent("of_next_user").Wait();
            release.Set();
            recording.Wait();
            Settle();
            Assert.Contains("on_its_way", StoredFiles()["storedRequests.xml"]);
            AssertNotStored("of_next_user");

            beforeAnswer = null;
            status = 200;
            SkipArrived();
            Decide(false);
            string dataKind = kind == "event" ? "events" : "crash";
            Assert.Equal(new[] { "consent", "location", dataKind }.OrderBy(name => name), Queued().OrderBy(name => name));
            Assert.Equal(TestHelper.DEVICE_ID, Single(dataKind)["device_id"]);
            Assert.DoesNotContain(server.Requests, request => request.Body.Contains("of_next_user"));
        }

        [Fact]
        /// <summary>
        /// When only the first settings answer requires the consent, it is undecided from then on: what was recorded before is sent as
        /// usual, the visit after it waits, and so does the health check. Content that the same settings ask for is not fetched.
        /// </summary>
        public void ConsentRequiredByTheFirstSettings_IsUndecided()
        {
            settings = Settings("\"cr\":true,\"ecz\":true");
            beforeAnswer = body => {
                if (body.Contains("method=sc")) {
                    Countly.Instance.deferUpload = true;
                    Countly.RecordEvent("before_requirement").Wait();
                    Countly.Instance.deferUpload = false;
                }
            };
            Init(cc => cc.consentRequired = false);
            Countly.Instance.SetContentDisplay(new EmptyDisplay());
            Visit();
            Settle();
            Assert.Equal(new[] { "events" }, Queued());
            Assert.Equal(new[] { "before_requirement" }, EventNames());
            Assert.Equal(new[] { "rc", "sc" }, Direct());
            AssertNotStored(VisitTexts);

            SkipArrived();
            Decide(true);
            Assert.Equal(new[] { "begin", "events", "user", "crash", "consent" }, Queued());
            Assert.Equal(new[] { "hc", "rc" }, Direct());
        }

        [Fact]
        /// <summary>
        /// The settings that require the consent can name events that trigger content too. They do not while the consent is undecided, and
        /// they do after the consent.
        /// </summary>
        public void ConsentRequiredByTheFirstSettings_ContentTriggersWorkAfterTheConsent()
        {
            settings = Settings("\"cr\":true,\"jte\":[\"promo\"]");
            Init(cc => cc.consentRequired = false);
            Countly.Instance.SetContentDisplay(new EmptyDisplay());
            Countly.RecordEvent("promo").Wait();
            Decide(true);
            Assert.DoesNotContain("content", Direct());

            Countly.RecordEvent("promo").Wait();
            Assert.True(WaitFor(() => Direct().Contains("content")), "the event does not trigger content");
        }

        [Fact]
        /// <summary>
        /// Another user can come and give the consent while the SDK still applies the settings that require it. This consent stays.
        /// </summary>
        public void ConsentRequiredByLaterSettings_AnotherUserAnswersMeanwhile_TheAnswerStays()
        {
            Init(cc => cc.consentRequired = false);
            Settle();
            Countly.UserDetails.Name = "Ada";
            settings = Settings("\"cr\":true");
            bool answered = false;
            UtilityHelper.LogListenerHook = (line, _) => {
                // the settings are read, and the user details that the app has not saved yet are queued
                if (!answered && Countly.Instance.Configuration.consentRequired && line.Contains("[CountlyUserDetailsBase] Save,")) {
                    answered = true;
                    Countly.Instance.ChangeDeviceId(NEXT_USER).Wait();
                    Answer(true);
                }
            };
            Countly.Instance.moduleServerConfig.FetchServerConfig().Wait();
            Assert.True(answered);
            Countly.RecordEvent("of_next_user").Wait();
            Settle();

            Assert.Equal(new[] { "of_next_user" }, EventNames());
            AssertConsentState(true);
        }

        [Theory]
        [InlineData("the app has left it", false)]
        [InlineData("the user before removed the consent", true)]
        [InlineData("the app entered it before the answer", true)]
        /// <summary>
        /// The consent of the next user enters the content zone again when the settings ask for it, unless the app has left the zone.
        /// That the SDK leaves the zone, because the consent is missing, does not count as this.
        /// </summary>
        public void GiveAllConsents_ContentZoneThatTheAppHasLeft_IsNotEnteredAgain(string situation, bool entered)
        {
            settings = "{\"v\":1,\"t\":1,\"c\":{\"ecz\":true},\"jt\":{\"e\":[\"promo\"]}}";
            Init(cc => cc.givenConsent = EveryFeature(true));
            Countly.Instance.SetContentDisplay(new EmptyDisplay());
            Content content = Countly.Instance.Content();
            if (situation.Contains("has left")) {
                content.ExitContentZone();
            } else if (situation.Contains("removed")) {
                Decide(false);
            }
            Countly.Instance.ChangeDeviceId(NEXT_USER).Wait();
            if (situation.Contains("before the answer")) {
                content.EnterContentZone();
                // until the first content would be fetched, 4 seconds after the zone is entered
                Thread.Sleep(4500);
            }
            Decide(true);
            SkipArrived();

            // a trigger fetches content only while the content zone is entered
            Countly.RecordEvent("promo").Wait();
            Settle();
            Assert.Equal(new[] { "events" }, Queued());
            Assert.Equal(entered ? new[] { "content" } : new string[0], Direct().Distinct());
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        /// <summary>
        /// When a later settings answer requires the consent, it is undecided from then on, also when the app gave it while it was not
        /// required. What was recorded before is sent as usual. The session goes on, and nothing tells the server about a refusal.
        /// After the answer of the user nothing is fetched again that was not held back.
        /// </summary>
        public void ConsentRequiredByLaterSettings_IsUndecided(bool give)
        {
            Init(cc => cc.consentRequired = false);
            Countly.Instance.GiveAllConsents().Wait();
            Visit();
            Settle();
            Assert.Equal(new[] { "hc", "rc", "sc" }, Direct());
            Countly.Instance.deferUpload = true;
            Countly.RecordEvent("before_requirement").Wait();
            Countly.UserDetails.Email = "ada@example.com";
            Countly.Instance.deferUpload = false;
            SkipArrived();
            settings = Settings("\"cr\":true");
            Countly.Instance.moduleServerConfig.FetchServerConfig().Wait();

            Countly.RecordEvent("undecided_event").Wait();
            Countly.Instance.SessionUpdate(5).Wait();
            Countly.RecordException("undecided_error").Wait();
            Countly.Instance.RemoteConfig().DownloadKeys().Wait();
            Settle();
            Assert.Equal(new[] { "events", "user" }, Queued().OrderBy(kind => kind));
            Assert.Equal(new[] { "before_requirement" }, EventNames());
            Assert.Equal("{\"email\":\"ada@example.com\"}", Single("user")["user_details"]);
            Assert.Equal(new[] { "sc" }, Direct());
            AssertNotStored("undecided_event", "session_duration", "undecided_error");

            SkipArrived();
            Decide(give);
            Countly.Instance.SessionEnd().Wait();
            Settle();
            if (give) {
                Assert.Equal(new[] { "events", "update", "crash", "consent", "events", "end" }, Queued());
                Assert.Equal(new[] { "undecided_event", "view Home end" }, EventNames());
                Assert.Equal(new[] { "rc" }, Direct());
            } else {
                Assert.Equal(new[] { "consent", "location" }, Queued().OrderBy(kind => kind));
                Assert.Empty(Direct());
            }
        }

        [Fact]
        /// <summary>
        /// An event that was not sent yet when the settings require the consent keeps the device ID it was recorded with, when the ID
        /// changes with merge before the answer.
        /// </summary>
        public void ConsentRequiredByLaterSettings_EarlierEventKeepsTheDeviceId()
        {
            Init(cc => cc.consentRequired = false);
            Settle();
            Countly.Instance.deferUpload = true;
            Countly.RecordEvent("before_requirement").Wait();
            settings = Settings("\"cr\":true");
            Countly.Instance.moduleServerConfig.FetchServerConfig().Wait();
            Countly.Instance.ChangeDeviceId(KNOWN_USER, true).Wait();
            Countly.Instance.deferUpload = false;
            SkipArrived();
            Countly.Instance.AttemptToSendStoredRequests().Wait();
            Settle();

            Assert.Equal(new[] { "events" }, Queued());
            Assert.Equal(TestHelper.DEVICE_ID, Single("events")["device_id"]);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        /// <summary>
        /// An event that is on its way when a settings answer requires the consent was recorded before. It arrives once, also when
        /// its first send fails, and what follows it waits for the answer of the user.
        /// </summary>
        public void ConsentRequiredByLaterSettings_EventOnItsWayArrivesOnce(bool firstSendFails)
        {
            Init(cc => {
                cc.consentRequired = false;
                cc.remoteConfigAutomaticDownloadTriggers = false;
            });
            SkipArrived();
            settings = Settings("\"cr\":true");
            using (ManualResetEvent answerSettings = new ManualResetEvent(false)) {
                beforeAnswer = body => {
                    bool isEvent = body.Contains("on_its_way");
                    (isEvent ? release : answerSettings).WaitOne(10000);
                    status = isEvent && firstSendFails ? 503 : 200;
                };
                var fetch = Countly.Instance.moduleServerConfig.FetchServerConfig();
                Assert.True(WaitFor(() => Direct().Contains("sc")));
                var recording = Countly.RecordEvent("on_its_way");
                answerSettings.Set();
                fetch.Wait();
                Countly.RecordEvent("undecided_event").Wait();
                release.Set();
                recording.Wait();
                Settle();
                beforeAnswer = null;
            }
            Assert.Equal(new[] { "on_its_way" }, EventNames());

            SkipArrived();
            status = 200;
            Countly.Instance.AttemptToSendStoredRequests().Wait();
            Settle();
            Assert.Equal(firstSendFails ? new[] { "on_its_way" } : new string[0], EventNames());
            AssertNotStored("on_its_way", "undecided_event");
        }

        [Fact]
        /// <summary>A crash that ends the app before the answer leaves no file, and the next run has nothing to send for it.</summary>
        public void UnhandledException_AppEnds_LeavesNothing()
        {
            Init();
            Visit();
            Countly.RecordException("fatal_error", "at line 1", null, true).Wait();
            AssertNothingArrived();
            Assert.Equal(new[] { "device.xml" }, StoredFiles().Keys);

            EndApp();
            Init(cc => cc.givenConsent = EveryFeature(true));
            Countly.Instance.AttemptToSendStoredRequests().Wait();
            Settle();
            Assert.Equal(new[] { "consent" }, Queued());
        }

        [Fact]
        /// <summary>When the app goes on after a crash report, the consent sends it with the time of the crash.</summary>
        public void UnhandledException_AppGoesOn_IsSentWithTheConsent()
        {
            Init();
            Countly.RecordException("fatal_error", "at line 1", null, true).Wait();
            Pause();
            long until = EpochMs();
            Pause();
            AssertNothingArrived();

            Decide(true);
            JObject crash = JObject.Parse(Single("crash")["crash"]);
            Assert.Equal("fatal_error", (string)crash["_name"]);
            Assert.False((bool)crash["_nonfatal"]);
            Assert.InRange(Time(Single("crash")), 1, until);
        }

        [Fact]
        /// <summary>"FlushQueues" before the answer deletes what waits in memory too. The consent stays undecided.</summary>
        public void FlushQueues_DeletesWhatWaitsInMemory()
        {
            Init();
            Visit();
            Countly.RecordEvent("before_flush").Wait();
            Countly.Instance.FlushQueues();
            Countly.RecordEvent("after_flush").Wait();
            Settle();
            AssertNothingArrived();

            Decide(true);
            Assert.Equal(new[] { "events", "consent" }, Queued());
            Assert.Equal(new[] { "after_flush" }, EventNames());
        }

        [Fact]
        /// <summary>
        /// An app key change before the answer sends nothing. With the consent the visit, the end of its session included, goes out
        /// with the old app key and the session after it with the new one. The settings and the health check are for the new app.
        /// </summary>
        public void ChangeAppKey_TheVisitKeepsItsAppKey()
        {
            Init();
            Visit();
            Countly.Instance.ChangeAppKey(NEW_APP_KEY).Wait();
            Settle();
            AssertNothingArrived();
            Assert.Equal(new[] { "device.xml" }, StoredFiles().Keys);

            Decide(true);
            List<string> ofTheOldApp = Arrived().Where(request => request.Params["app_key"] == TestHelper.APP_KEY).Select(Kind).ToList();
            Assert.Equal(new[] { "begin", "events", "user", "crash", "events", "end" }, ofTheOldApp);
            Assert.Equal(ofTheOldApp.Concat(new[] { "begin", "consent" }), Queued());
            Assert.Equal(new[] { "view Home", "before_decision", "view Home end" }, EventNames());
            Assert.Equal(new[] { "hc", "rc", "sc" }, Direct());
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        /// <summary>
        /// The calls that replace the app keys in the queue, or remove the requests of other app keys from it, do the same with what
        /// waits in memory.
        /// </summary>
        public void AppKeyCallsForTheQueue_CoverWhatWaitsInMemory(bool replace)
        {
            Init();
            Countly.RecordEvent("of_the_old_app").Wait();
            Countly.Instance.ChangeAppKey(NEW_APP_KEY).Wait();
            Countly.RecordEvent("of_the_new_app").Wait();
            if (replace) {
                Countly.Instance.ReplaceAllAppKeysInQueueWithCurrentAppKey();
            } else {
                Countly.Instance.RemoveDifferentAppKeysFromQueue();
            }
            Settle();
            AssertNothingArrived();

            Decide(true);
            Assert.Equal(replace ? new[] { "of_the_old_app", "of_the_new_app" } : new[] { "of_the_new_app" }, EventNames());
            Assert.All(Arrived(), request => Assert.Equal(NEW_APP_KEY, request.Params["app_key"]));
        }

        [Fact]
        /// <summary>
        /// A server URL change before the answer sends nothing to either server. With the consent everything goes to the new one, and
        /// the settings fetch and the health check are sent once.
        /// </summary>
        public void ChangeServerUrl_TheVisitGoesToTheNewServer()
        {
            using (MockHttpServer oldServer = new MockHttpServer(Respond)) {
                Init(cc => cc.serverUrl = oldServer.Url);
                Visit();
                Countly.Instance.ChangeServerUrl(server.Url).Wait();
                Settle();
                AssertNothingArrived();

                Decide(true);
                Assert.Equal(new[] { "begin", "events", "user", "crash", "consent" }, Queued());
                Assert.Equal(new[] { "hc", "rc", "sc" }, Direct());
                Assert.Empty(oldServer.Requests);
            }
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        /// <summary>
        /// The user gives the consent while a request of an earlier run is on its way: that one and everything recorded before the
        /// consent arrive once, in order. A merge request among it is still the first request with the new device ID.
        /// </summary>
        public void GiveAllConsents_DuringAnUpload_EverythingArrivesOnce(bool merge)
        {
            status = 503;
            Init(cc => cc.givenConsent = EveryFeature(true));
            Countly.Instance.SetLocation(null, null, null, "Berlin").Wait();
            Settle();
            EndApp();
            SkipArrived();
            status = 200;
            beforeAnswer = body => {
                if (body.Contains("Berlin")) {
                    release.WaitOne(10000);
                }
            };

            Init();
            var upload = Countly.Instance.AttemptToSendStoredRequests();
            Assert.True(WaitFor(() => Queued().Contains("location")));
            Visit();
            if (merge) {
                Countly.Instance.ChangeDeviceId(KNOWN_USER, true).Wait();
            }
            var decision = Countly.Instance.GiveAllConsents();
            release.Set();
            upload.Wait();
            decision.Wait();
            Settle();

            string[] mergeRequest = merge ? new[] { "merge" } : new string[0];
            Assert.Equal(new[] { "consent", "location", "begin", "events", "user", "crash" }.Concat(mergeRequest).Concat(new[] { "consent" }), Queued());
            Assert.Equal(new[] { "hc", "rc", "sc" }, Direct());
            Assert.Equal(mergeRequest, Arrived().Where(request => request.Params["device_id"] == KNOWN_USER).Take(1).Select(Kind));
        }

        [Fact]
        /// <summary>
        /// A merge request that the consent stores ends the pause of the request queue after a slow answer, as a device ID change with
        /// merge always does, so that no other request with the new device ID overtakes it.
        /// </summary>
        public void GiveAllConsents_DuringAPauseOfTheQueue_AMergeRequestEndsThePause()
        {
            status = 503;
            Init(cc => cc.givenConsent = EveryFeature(true));
            Settle();
            EndApp();
            status = 200;
            Init(cc => cc.SetSDKBehaviorSettings("{\"bom_at\":1}"));
            beforeAnswer = body => Thread.Sleep(1100);
            Countly.Instance.AttemptToSendStoredRequests().Wait();
            beforeAnswer = null;
            Visit();
            Countly.Instance.ChangeDeviceId(KNOWN_USER, true).Wait();
            Assert.True(Countly.Instance.requestBackoff.IsPaused());
            SkipArrived();

            Decide(true);
            Assert.Equal(new[] { "begin", "events", "user", "crash", "merge", "consent" }, Queued());
            Assert.Equal(new[] { "hc", "rc", "sc" }, Direct());
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        /// <summary>
        /// A merge request that the server does not take holds back the settings, the health check and the remote config download of
        /// the run that made it, until it is sent. After the consent of a later run they are sent, as at every start of the app.
        /// </summary>
        public void GiveAllConsents_BehindAMergeRequestTheServerRefuses(bool ofAnEarlierRun)
        {
            Init(cc => {
                cc.givenConsent = EveryFeature(true);
                cc.DisableHealthCheck();
            });
            beforeAnswer = body => status = body.Contains("old_device_id") ? 503 : 200;
            Countly.Instance.ChangeDeviceId(KNOWN_USER, true).Wait();
            if (ofAnEarlierRun) {
                EndApp();
                Init();
            } else {
                Countly.Instance.ChangeDeviceId(NEXT_USER).Wait();
            }
            Settle();
            SkipArrived();

            Decide(true);
            Assert.Equal(new[] { "merge" }, Queued().Distinct());
            Assert.Equal(ofAnEarlierRun ? new[] { "hc", "rc", "sc" } : new string[0], Direct());

            SkipArrived();
            beforeAnswer = null;
            status = 200;
            Countly.Instance.AttemptToSendStoredRequests().Wait();
            Settle();
            Assert.Equal(new[] { "merge", "consent" }, Queued());
            Assert.Equal(ofAnEarlierRun ? new string[0] : new[] { "rc", "sc" }, Direct());
        }

        [Fact]
        /// <summary>
        /// While the settings turn networking off, the consent only stores the visit. The settings are fetched then, although a merge
        /// request waits, because only new settings let it go.
        /// </summary>
        public void GiveAllConsents_WithoutNetworking_TheSettingsAreFetched()
        {
            settings = Settings("\"networking\":true");
            Init(cc => cc.SetSDKBehaviorSettings("{\"networking\":false}"));
            Visit();
            Countly.Instance.ChangeDeviceId(KNOWN_USER, true).Wait();
            AssertNothingArrived();

            Decide(true);
            Assert.Empty(Queued());
            Assert.Contains("sc", Direct());
            Countly.Instance.AttemptToSendStoredRequests().Wait();
            Settle();
            Assert.Equal(new[] { "begin", "events", "user", "crash", "merge", "consent" }, Queued());
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        /// <summary>
        /// Events that several threads record while the user answers arrive once each when the user gives the consent, and never
        /// when the user refuses it.
        /// </summary>
        public void Answer_WhileOtherThreadsRecord_LosesAndRepeatsNothing(bool give)
        {
            Init(cc => cc.remoteConfigAutomaticDownloadTriggers = false);
            int recorded = 0;
            Task[] threads = Enumerable.Range(0, 4).Select(thread => Task.Run(() => {
                for (int i = 0; i < 25; i++) {
                    Countly.RecordEvent("event_" + thread + "_" + i).Wait();
                    Interlocked.Increment(ref recorded);
                }
            })).ToArray();
            Assert.True(WaitFor(() => recorded > 30));
            Decide(give);
            Task.WaitAll(threads);
            Countly.Instance.AttemptToSendStoredRequests().Wait();
            Settle();

            AssertConsentState(give);
            IEnumerable<string> expected = Enumerable.Range(0, 4).SelectMany(thread => Enumerable.Range(0, 25).Select(i => "event_" + thread + "_" + i));
            Assert.Equal(give ? expected.OrderBy(name => name) : Enumerable.Empty<string>(), EventNames().OrderBy(name => name));
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        /// <summary>
        /// While other threads record without a pause, the refusal or the next user can come at any moment of a call. In no round does
        /// a request leave with what was recorded before a refusal, or for the user before.
        /// </summary>
        public void OtherThreadsRecordWithoutAPause_NothingOfTheDeletedVisitIsSent(bool refuse)
        {
            for (int round = 0; round < (refuse ? 20 : 60); round++) {
                Reset();
                Init(cc => {
                    cc.remoteConfigAutomaticDownloadTriggers = false;
                    // two threads that begin and end sessions can leave an update timer behind, which must not tick in a later test
                    cc.sessionUpdateInterval = int.MaxValue;
                });
                bool stop = false;
                Task[] threads = Enumerable.Range(0, 4).Select(thread => Task.Run(() => {
                    while (!Volatile.Read(ref stop)) {
                        if (!refuse || thread == 0) {
                            Countly.Instance.SetLocation(null, null, null, "city");
                            Countly.Instance.DisableLocation();
                        } else if (thread < 3) {
                            Countly.Instance.SessionBegin();
                            Countly.Instance.SessionEnd();
                        } else {
                            Countly.RecordEvent("event");
                        }
                    }
                })).ToArray();
                Thread.Sleep(5);
                int testThread = Thread.CurrentThread.ManagedThreadId;
                UtilityHelper.LogListenerHook = (line, _) => {
                    // the first file that is written is the one with the new device ID: the calls that run then are the last ones
                    if (Thread.CurrentThread.ManagedThreadId == testThread && line.Contains("Calling 'SaveToFile'")) {
                        Volatile.Write(ref stop, true);
                    }
                };
                if (refuse) {
                    Countly.Instance.RemoveAllConsents().Wait();
                } else {
                    Countly.Instance.ChangeDeviceId(NEXT_USER).Wait();
                }
                Volatile.Write(ref stop, true);
                Task.WaitAll(threads);
                if (!refuse) {
                    Countly.Instance.GiveAllConsents().Wait();
                }
                Countly.Instance.AttemptToSendStoredRequests().Wait();
            }
            Settle();

            Assert.NotEmpty(Queued());
            if (refuse) {
                Assert.DoesNotContain(Queued(), kind => kind != "consent" && kind != "location");
                Assert.DoesNotContain(Arrived(), request => request.Params.ContainsKey("city"));
                // the ones of the refusals only
                Assert.Equal(20, Queued().Count(kind => kind == "location"));
            } else {
                Assert.All(Arrived(), request => Assert.Equal(NEXT_USER, request.Params["device_id"]));
            }
        }

        /// <summary>
        /// The visit of a new user: a session with a view, an event, a change of the user details and a handled exception
        /// </summary>
        private static void Visit()
        {
            Countly.Instance.SessionBegin().Wait();
            Countly.Instance.RecordView("Home").Wait();
            Countly.RecordEvent("before_decision").Wait();
            Countly.UserDetails.Name = "Ada";
            Countly.UserDetails.Save();
            Countly.RecordException("early_error", "at line 1").Wait();
        }

        /// <summary>
        /// Makes a call that records, during a session, and runs the action when the SDK logs the given line in the middle of it
        /// </summary>
        private static void CallAndInterrupt(string call, string lineInTheMiddle, Action interrupt)
        {
            string tooLong = new string('x', 300);
            if (call != "session begin") {
                Countly.Instance.SessionBegin().Wait();
            }
            if (call == "end of a view") {
                Countly.Instance.RecordView(tooLong).Wait();
            }
            if (call == "end of a timed event") {
                Countly.Instance.StartEvent(tooLong);
            }
            bool interrupted = false;
            UtilityHelper.LogListenerHook = (line, _) => {
                if (!interrupted && line.Contains(lineInTheMiddle)) {
                    interrupted = true;
                    interrupt();
                }
            };
            switch (call) {
                case "session begin": Countly.Instance.SessionBegin().Wait(); break;
                case "session update": Countly.Instance.SessionUpdate(5).Wait(); break;
                case "session end": Countly.Instance.SessionEnd().Wait(); break;
                case "view": Countly.Instance.RecordView(tooLong).Wait(); break;
                case "end of a view": Countly.Instance.RecordView(tooLong).Wait(); break;
                // not through the call for the app, which corrects a count of 0 before the line
                case "event": Countly.Instance.RecordEventWithTrigger("interrupted_event", 0, null, null, null, null).Wait(); break;
                case "end of a timed event": Countly.Instance.EndEvent(tooLong).Wait(); break;
                case "crash": Countly.RecordException(tooLong).Wait(); break;
                case "breadcrumb": Countly.Instance.AddCrashBreadCrumb(tooLong); break;
                case "user property modifier": Countly.UserDetails.Increment(tooLong); break;
                case "user details":
                    Countly.UserDetails.Name = tooLong;
                    Countly.UserDetails.Save();
                    break;
                default: throw new ArgumentException(call);
            }
            Assert.True(interrupted);
        }

        /// <summary>
        /// Makes a call that sends changed user details. Right when they become the text of a request, another user comes on another
        /// thread and sets a name.
        /// </summary>
        private void SendWhileAnotherUserComes(Action send)
        {
            Task nextUser = null;
            bool started = false;
            UserDetailsHook hook = new UserDetailsHook(() => {
                if (!started) {
                    started = true;
                    nextUser = Task.Run(() => {
                        Countly.Instance.ChangeDeviceId(NEXT_USER).Wait();
                        Countly.UserDetails.Name = "Bob";
                        Countly.UserDetails.Save();
                    });
                    // it ends within this time, or it has to wait until the request is built
                    nextUser.Wait(500);
                }
            });
            RequestHelper.JsonSettings.Converters.Add(hook);
            try {
                send();
                nextUser.Wait();
                Settle();
            } finally {
                RequestHelper.JsonSettings.Converters.Remove(hook);
            }
        }

        /// <summary>
        /// A run of the app with the consent, a visit and a server that takes nothing; the server stays like that after it
        /// </summary>
        private void RunWithConsentOffline(bool autoSendUserDetails)
        {
            status = 503;
            Init(cc => {
                cc.autoSendUserDetails = autoSendUserDetails;
                cc.givenConsent = EveryFeature(true);
            });
            Visit();
            Settle();
            EndApp();
        }

        /// <summary>
        /// A run of the app that does not require the consent itself, until the settings do: they are stored for the next run
        /// </summary>
        private void RunThatStoresTheRequirement()
        {
            settings = Settings("\"cr\":true");
            Init(cc => cc.consentRequired = false);
            Settle();
            EndApp();
            SkipArrived();
        }

        /// <summary>Gives or removes the consent for all features</summary>
        private static void Answer(bool give)
        {
            (give ? Countly.Instance.GiveAllConsents() : Countly.Instance.RemoveAllConsents()).Wait();
        }

        /// <summary>Gives or removes the consent for all features and waits until the SDK has sent what follows from it</summary>
        private void Decide(bool give)
        {
            Answer(give);
            Settle();
        }

        /// <summary>Gives or removes the consent for one feature</summary>
        private static void SetConsent(ConsentFeatures feature, bool give)
        {
            Countly.Instance.SetConsent(new Dictionary<ConsentFeatures, bool> { { feature, give } }).Wait();
        }

        /// <summary>Uploads a user picture and returns what the call returns</summary>
        private static bool UploadPicture()
        {
            return Countly.UserDetails.UploadUserPicture(new MemoryStream(new byte[] { 1, 2, 3 })).Result;
        }

        /// <summary>Runs what the timers of the session updates and of the settings run, on another thread like them</summary>
        private static void RunTimers()
        {
            Task.Run(() => {
                Countly.Instance.UpdateSessionInternal().Wait();
                Countly.Instance.moduleServerConfig.FetchServerConfig().Wait();
            }).Wait();
        }

        /// <summary>What the calls that tell whether something was sent return, one after the other</summary>
        private static List<bool> ReturnValues()
        {
            return new List<bool> {
                Countly.RecordEvent("event").Result,
                Countly.Instance.RecordView("Home").Result,
                Countly.RecordException("handled").Result,
                Countly.RecordException("unhandled", "at line 1", null, true).Result,
                Countly.Instance.SetLocation("1.5,2.5").Result,
                Countly.Instance.DisableLocation().Result
            };
        }

        /// <summary>
        /// Uses the SDK in the given situation from init to the end of a session, and returns the requests that arrived and the files
        /// that are left
        /// </summary>
        private List<string> RequestsAndFiles(string situation, bool tempConsentMode)
        {
            Reset();
            SkipArrived();
            settings = Settings(situation.Contains("first settings") ? "\"cr\":true" : "\"lkl\":100");
            Init(cc => {
                cc.consentRequired = !situation.Contains("not required") && !situation.Contains("settings require");
                if (situation.Contains("the config")) {
                    cc.givenConsent = EveryFeature(!situation.Contains("refuses"));
                }
                if (situation == "backend mode") {
                    cc.EnableBackendMode();
                }
            }, tempConsentMode);
            if (situation.Contains("later settings")) {
                settings = Settings("\"cr\":true");
                Countly.Instance.moduleServerConfig.FetchServerConfig().Wait();
            }

            if (situation == "backend mode") {
                Decide(true);
                Decide(false);
                Countly.Instance.BackendMode().RecordEvent("backend_user", TestHelper.APP_KEY, "backend_event");
                Countly.Instance.AttemptToSendStoredRequests().Wait();
                Settle();
                Countly.Instance.BackendMode().BeginSession("backend_user");
            } else if (situation.Contains("refuses")) {
                Countly.Instance.SessionBegin().Wait();
                Countly.RecordEvent("before_decision").Wait();
            } else {
                if (situation.Contains("not required")) {
                    SetConsent(ConsentFeatures.Events, false);
                }
                Visit();
                Settle();
                Countly.Instance.SessionEnd().Wait();
                if (situation.Contains("not required")) {
                    Settle();
                    Countly.Instance.ChangeDeviceId(NEXT_USER).Wait();
                }
            }
            Settle();
            return Arrived().Select(Describe).Concat(StoredFiles().Select(file => file.Key + ": " + file.Value)).ToList();
        }

        /// <summary>The requests that follow when the consent changes during a session, without the option</summary>
        private List<string> RequestsOfConsentChange(bool give, Action change)
        {
            Reset();
            Init(cc => cc.givenConsent = give ? null : EveryFeature(true), false);
            Countly.Instance.SessionBegin().Wait();
            Settle();
            SkipArrived();
            change();
            Settle();
            return Arrived().Select(Describe).ToList();
        }

        /// <summary>
        /// Inits the SDK with the temporary consent mode, while consent is required and none is given, and with automatic remote
        /// config downloads
        /// </summary>
        private void Init(Action<CountlyConfig> configure = null, bool tempConsentMode = true)
        {
            CountlyConfig cc = TestHelper.GetConfig();
            cc.serverUrl = server.Url;
            cc.consentRequired = true;
            cc.EnableRemoteConfigAutomaticTriggers();
            if (tempConsentMode) {
                cc.EnableTempConsentMode();
            }
            configure?.Invoke(cc);
            Countly.Instance.Init(cc).Wait();
        }

        /// <summary>
        /// Inits the SDK like 'Init', and runs the action once while the init still loads the stored data, as another thread can do
        /// </summary>
        private void InitAndMeanwhile(Action action, Action<CountlyConfig> configure = null)
        {
            bool done = false;
            Init(cc => {
                configure?.Invoke(cc);
                cc.SetLogListener(delegate {
                    if (!done && Countly.Instance.IsInitialized()) {
                        done = true;
                        action();
                    }
                });
            });
            Assert.True(done);
        }

        /// <summary>Ends the app: what the SDK holds in memory is gone, its files stay</summary>
        private static void EndApp()
        {
            Countly.Instance.HaltInternal(false).Wait();
        }

        /// <summary>Stops the SDK and empties the SDK folder</summary>
        private static void Reset()
        {
            Countly.Instance.HaltInternal().Wait();
            foreach (string name in StoredFiles().Keys) {
                File.Delete(Path.Combine(SdkFolder(), name));
            }
        }

        /// <summary>The same consent for every feature the SDK has</summary>
        private static Dictionary<ConsentFeatures, bool> EveryFeature(bool given)
        {
            return Enum.GetValues(typeof(ConsentFeatures)).Cast<ConsentFeatures>().ToDictionary(feature => feature, feature => given);
        }

        /// <summary>A settings answer with the given keys</summary>
        private static string Settings(string keys)
        {
            return "{\"v\":1,\"t\":1,\"c\":{" + keys + "}}";
        }

        /// <summary>What the server answers to a request</summary>
        private string Respond(string body)
        {
            beforeAnswer?.Invoke(body);
            if (body.Contains("method=sc")) {
                return settings;
            }
            if (body.Contains("method=queue")) {
                return "{\"html\":\"https://content.example\",\"geo\":{\"l\":{\"w\":10,\"h\":10}}}";
            }
            return body.Contains("method=rc") ? "{\"color\":\"red\"}" : null;
        }

        /// <summary>Leaves the requests that arrived so far out of the later checks</summary>
        private void SkipArrived()
        {
            seen = server.Requests.Count;
        }

        /// <summary>The requests that arrived since 'SkipArrived', in order</summary>
        private List<MockHttpServer.RequestInfo> Arrived()
        {
            return server.Requests.Skip(seen).ToList();
        }

        /// <summary>The kinds of the arrived requests from the request queue, in order; only these have a remaining request count</summary>
        private List<string> Queued()
        {
            return Arrived().Where(request => request.Params.ContainsKey("rr")).Select(Kind).ToList();
        }

        /// <summary>The kinds of the arrived requests that did not come from the request queue, sorted</summary>
        private List<string> Direct()
        {
            return Arrived().Where(request => !request.Params.ContainsKey("rr")).Select(Kind).OrderBy(kind => kind).ToList();
        }

        /// <summary>The parameters of the only arrived request of the given kind</summary>
        private Dictionary<string, string> Single(string kind)
        {
            List<MockHttpServer.RequestInfo> found = Arrived().Where(request => Kind(request) == kind).ToList();
            Assert.True(found.Count == 1, "one [" + kind + "] request should have arrived, but the server got [" + string.Join(", ", Arrived().Select(Kind)) + "]");
            return found[0].Params;
        }

        /// <summary>The names of the arrived events, in order</summary>
        private List<string> EventNames()
        {
            return Events(Arrived()).Select(EventName).ToList();
        }

        /// <summary>How often the arrived health check counts the log code</summary>
        private int CountOfLogCode(string code)
        {
            return (int?)JObject.Parse(Single("hc")["hc"])["lc"][code] ?? 0;
        }

        /// <summary>What a request is for, in one word</summary>
        private static string Kind(MockHttpServer.RequestInfo request)
        {
            if (request.Path.StartsWith("/o/sdk/content")) {
                return "content";
            }
            if (request.Params.ContainsKey("method")) {
                return request.Params["method"];
            }
            string[] kind = KindOfParameter.FirstOrDefault(parameter => request.Params.ContainsKey(parameter[0]));
            return kind == null ? request.Body : kind[1];
        }

        /// <summary>The kind of a request, its user and app, and what it says about them without the times</summary>
        private static string Describe(MockHttpServer.RequestInfo request)
        {
            string kind = Kind(request);
            string content = "";
            if (kind == "events") {
                content = string.Join(", ", Events(new[] { request }).Select(EventName));
            } else if (kind == "crash") {
                content = (string)JObject.Parse(request.Params["crash"])["_name"];
            } else if (kind == "hc" || kind == "user" || kind == "consent") {
                content = request.Params[KindOfParameter.First(parameter => parameter[1] == kind)[0]];
            }
            return kind + " " + request.Params["device_id"] + " " + request.Params["app_key"] + " " + content;
        }

        /// <summary>The events of the requests, in order</summary>
        private static List<JObject> Events(IEnumerable<MockHttpServer.RequestInfo> requests)
        {
            return requests.Where(request => request.Params.ContainsKey("events")).SelectMany(request => JArray.Parse(request.Params["events"])).Cast<JObject>().ToList();
        }

        /// <summary>The key of an event, for a view event its name and whether it is the end of the view</summary>
        private static string EventName(JObject recorded)
        {
            string key = (string)recorded["key"];
            return key == "[CLY]_view" ? "view " + recorded["segmentation"]["name"] + (recorded["segmentation"]["visit"] == null ? " end" : "") : key;
        }

        /// <summary>When a request was built, by its own timestamp</summary>
        private static long Time(Dictionary<string, string> parameters)
        {
            return long.Parse(parameters["timestamp"]);
        }

        /// <summary>The current time in milliseconds since the Unix epoch</summary>
        private static long EpochMs()
        {
            return (long)(DateTime.UtcNow - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalMilliseconds;
        }

        /// <summary>Lets some time pass, so that the times before it and after it can be told apart</summary>
        private static void Pause()
        {
            Thread.Sleep(60);
        }

        /// <summary>Waits up to 10 seconds until the condition holds, and tells whether it does</summary>
        private static bool WaitFor(Func<bool> condition)
        {
            DateTime deadline = DateTime.UtcNow.AddSeconds(10);
            while (!condition() && DateTime.UtcNow < deadline) {
                Thread.Sleep(10);
            }
            return condition();
        }

        /// <summary>Waits until the SDK sends nothing any more: no upload is at work, and no request arrived for 200 milliseconds</summary>
        private void Settle()
        {
            DateTime deadline = DateTime.UtcNow.AddSeconds(30);
            DateTime quietSince = DateTime.UtcNow;
            int count = server.Requests.Count;
            while (DateTime.UtcNow - quietSince < TimeSpan.FromMilliseconds(200)) {
                Assert.True(DateTime.UtcNow < deadline, "the SDK still sends after 30 seconds");
                Thread.Sleep(10);
                if (Countly.Instance.uploadInProgress || server.Requests.Count != count) {
                    count = server.Requests.Count;
                    quietSince = DateTime.UtcNow;
                }
            }
        }

        /// <summary>The folder the SDK keeps its files in</summary>
        private static string SdkFolder()
        {
            return Storage.Instance.GetFolderPath(Storage.Instance.sdkFolder).Result;
        }

        /// <summary>Every file in the SDK folder with its content</summary>
        private static SortedDictionary<string, string> StoredFiles()
        {
            SortedDictionary<string, string> files = new SortedDictionary<string, string>(StringComparer.Ordinal);
            DirectoryInfo folder = new DirectoryInfo(SdkFolder());
            if (folder.Exists) {
                foreach (FileInfo file in folder.GetFiles("*", SearchOption.AllDirectories)) {
                    using (StreamReader reader = new StreamReader(file.Open(FileMode.Open, FileAccess.Read, FileShare.ReadWrite))) {
                        files[file.Name] = reader.ReadToEnd();
                    }
                }
            }
            return files;
        }

        /// <summary>Checks that no request has arrived since 'SkipArrived'</summary>
        private void AssertNothingArrived()
        {
            Assert.Equal(new List<string>(), Arrived().Select(Describe).ToList());
        }

        /// <summary>Checks that the SDK folder still holds the same files with the same content</summary>
        private static void AssertFilesUnchanged(SortedDictionary<string, string> files)
        {
            SortedDictionary<string, string> now = StoredFiles();
            Assert.Equal(files.Keys, now.Keys);
            Assert.All(files.Keys, name => Assert.True(files[name] == now[name], name + " has changed, it holds now " + now[name]));
        }

        /// <summary>Checks that no file in the SDK folder holds any of the texts</summary>
        private static void AssertNotStored(params string[] texts)
        {
            foreach (KeyValuePair<string, string> file in StoredFiles()) {
                Assert.All(texts, text => Assert.False(file.Value.Contains(text), file.Key + " holds " + text));
            }
        }

        /// <summary>Checks that one consent request arrived, with the given value for every feature the SDK has</summary>
        private void AssertConsentState(bool given)
        {
            JObject state = JObject.Parse(Single("consent")["consent"]);
            Assert.Equal(EveryFeature(given).Count, state.Count);
            Assert.All(state.Properties(), feature => Assert.Equal(given, (bool)feature.Value));
        }

        /// <summary>Runs an action each time user details become the text of a request. It converts nothing itself.</summary>
        private class UserDetailsHook : JsonConverter
        {
            private readonly Action action;

            public UserDetailsHook(Action action)
            {
                this.action = action;
            }

            public override bool CanConvert(Type objectType)
            {
                if (objectType == typeof(CountlyUserDetails)) {
                    action();
                }
                return false;
            }

            public override object ReadJson(JsonReader reader, Type objectType, object existingValue, JsonSerializer serializer)
            {
                throw new NotSupportedException(string.Concat(reader, objectType, existingValue, serializer));
            }

            public override void WriteJson(JsonWriter writer, object value, JsonSerializer serializer)
            {
                throw new NotSupportedException(string.Concat(writer, value, serializer));
            }
        }

        /// <summary>A content display that shows nothing: it counts the content and closes it at once</summary>
        private class EmptyDisplay : IContentDisplay
        {
            public volatile int Shown;

            public ContentScreen GetScreen()
            {
                return new ContentScreen { Width = 800, Height = 600 };
            }

            public void Present(ContentPlacement portrait, ContentPlacement landscape, string url, Action onClosed)
            {
                Assert.NotNull(portrait ?? landscape);
                Assert.NotEmpty(url);
                Shown++;
                onClosed();
            }
        }
    }
}
