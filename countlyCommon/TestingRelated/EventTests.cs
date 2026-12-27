using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CountlySDK;
using CountlySDK.CountlyCommon.Helpers;
using CountlySDK.Entities;
using CountlySDK.CountlyCommon.Helpers;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Xunit;
using static CountlySDK.CountlyCommon.CountlyBase;

namespace TestProject_common
{
    public class EventTests : IDisposable
    {

        private readonly string _serverUrl = "https://xyz.com/";
        private readonly string _appKey = "772c091355076ead703f987fee94490";
        /// <summary>
        /// Test setup
        /// </summary>
        public EventTests()
        {
            CountlyImpl.SetPCLStorageIfNeeded();
            Countly.Halt();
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

        private void validateEventData(CountlyEvent countlyEvent, string key, int count, double sum, double dur, Segmentation segmentation = null)
        {
            Assert.Equal(key, countlyEvent.Key);
            Assert.Equal(sum, countlyEvent.Sum);
            Assert.Equal(count, countlyEvent.Count);
            Assert.True(countlyEvent.Duration >= dur);

            if (segmentation != null) {
                Assert.Equal(0, segmentation.CompareTo(countlyEvent.Segmentation));
            } else {
                Assert.Null(countlyEvent.Segmentation);
            }

        }

        /// <summary>
        /// The events that wait, by key, and views by name with " end" for their second event. Each must have an ID.
        /// </summary>
        private static Dictionary<string, CountlyEvent> RecordedEvents()
        {
            Dictionary<string, CountlyEvent> events = new Dictionary<string, CountlyEvent>();
            foreach (CountlyEvent recorded in Countly.Instance.Events) {
                Assert.False(string.IsNullOrEmpty(recorded.Id));
                string name = recorded.Key != "[CLY]_view" ? recorded.Key : recorded.segmentation["name"] + (recorded.segmentation.ContainsKey("visit") ? "" : " end");
                events.Add(name, recorded);
            }
            return events;
        }

        /// <summary>
        /// Checks the IDs an event is linked with, null for one it must not have
        /// </summary>
        private static void AssertLinks(CountlyEvent recorded, string previousEvent, string currentView, string previousView)
        {
            Assert.Equal(previousEvent, recorded.PreviousEventId);
            Assert.Equal(currentView, recorded.CurrentViewId);
            Assert.Equal(previousView, recorded.PreviousViewId);
        }

        [Fact]
        /// <summary>A key of spaces only is ignored, as an empty one is. A count below 1 and a negative duration are not used.</summary>
        public async Task RecordEvent_InvalidValues_AreNotUsed()
        {
            await Countly.Instance.Init(TestHelper.CreateConfig());

            Assert.False(await Countly.RecordEvent("  "));
            await Countly.RecordEvent("event", 0, -1.5, -3, null);

            CountlyEvent recorded = Assert.Single(Countly.Instance.Events);
            Assert.Equal("event", recorded.Key);
            Assert.Equal(1, recorded.Count);
            Assert.Equal(-1.5, recorded.Sum);
            Assert.Null(recorded.Duration);
        }

        [Fact]
        /// <summary>
        /// Every event has an ID and the ID of the current view, an event of the app also the ID of the one before it. Both
        /// events of a view have its ID and the ID of the view before it. A change of the device ID with merge keeps that.
        /// </summary>
        public async Task Events_HaveTheIdsThatLinkThem()
        {
            await Countly.Instance.Init(TestHelper.CreateConfig());
            await Countly.RecordEvent("first");
            await Countly.Instance.RecordView("Home");
            await Countly.RecordEvent("[CLY]_star_rating");
            await Countly.RecordEvent("second");
            await Countly.Instance.ChangeDeviceId("merged-device", true);
            await Countly.Instance.RecordView("Cart");
            await Countly.RecordEvent("third");

            Dictionary<string, CountlyEvent> events = RecordedEvents();
            Assert.Equal(new[] { "first", "Home", "[CLY]_star_rating", "second", "Home end", "Cart", "third" }, events.Keys);
            Assert.Equal(6, events.Values.Select(recorded => recorded.Id).Distinct().Count());
            Assert.Equal(events["Home"].Id, events["Home end"].Id);
            AssertLinks(events["first"], "", "", null);
            AssertLinks(events["Home"], null, null, "");
            AssertLinks(events["[CLY]_star_rating"], null, events["Home"].Id, null);
            AssertLinks(events["second"], events["first"].Id, events["Home"].Id, null);
            AssertLinks(events["Home end"], null, null, "");
            AssertLinks(events["Cart"], null, null, events["Home"].Id);
            AssertLinks(events["third"], events["second"].Id, events["Cart"].Id, null);

            string sent = RequestHelper.Json(Countly.Instance.Events);
            Assert.Contains("\"id\":\"" + events["third"].Id + "\",\"peid\":\"" + events["second"].Id + "\",\"cvid\":\"" + events["Cart"].Id + "\"", sent);
            Assert.Contains("\"id\":\"" + events["Cart"].Id + "\",\"pvid\":\"" + events["Home"].Id + "\"", sent);
            string stored = TestHelper.DCSSerialize(Countly.Instance.Events);
            Assert.Equal(sent, RequestHelper.Json(TestHelper.DCSDeserialize<List<CountlyEvent>>(stored)));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        /// <summary>
        /// What is recorded for a new user or a new app is not linked to what was recorded before.
        /// </summary>
        public async Task Events_OfANewUserOrApp_AreNotLinkedToTheOldOnes(bool changeAppKey)
        {
            await Countly.Instance.Init(TestHelper.CreateConfig());
            await Countly.Instance.RecordView("Home");
            await Countly.RecordEvent("before");

            if (changeAppKey) {
                await Countly.Instance.ChangeAppKey("NEW_APP_KEY");
            } else {
                await Countly.Instance.ChangeDeviceId("new-user", false);
            }
            await Countly.RecordEvent("after");
            await Countly.Instance.RecordView("Cart");

            Dictionary<string, CountlyEvent> events = RecordedEvents();
            Assert.Equal(new[] { "after", "Cart" }, events.Keys);
            AssertLinks(events["after"], "", "", null);
            AssertLinks(events["Cart"], null, null, "");
        }

        [Fact]
        /// <summary>
        /// Events and views are sent with the local hour and weekday of their timestamp, also after a restart.
        /// </summary>
        public async Task Events_HaveTheLocalHourAndWeekday()
        {
            await Countly.Instance.Init(TestHelper.CreateConfig());
            await Countly.RecordEvent("purchase");
            await Countly.Instance.RecordView("Home");

            string sent = RequestHelper.Json(Countly.Instance.Events);
            JArray events = JArray.Parse(sent);
            Assert.Equal(2, events.Count);
            foreach (JToken recorded in events) {
                DateTime localTime = TestHelper.LocalTime((long)recorded["timestamp"]);
                Assert.Equal(localTime.Hour, (int?)recorded["hour"]);
                Assert.Equal((int)localTime.DayOfWeek, (int?)recorded["dow"]);
            }

            string stored = TestHelper.DCSSerialize(Countly.Instance.Events);
            Assert.Equal(sent, RequestHelper.Json(TestHelper.DCSDeserialize<List<CountlyEvent>>(stored)));
        }

        [Fact]
        /// <summary>
        /// It validates the limits key, value and segmentation of an event.
        /// </summary>
        public async Task TestEventLimits()
        {
            CountlyConfig cc = TestHelper.CreateConfig();
            cc.MaxKeyLength = 4;
            cc.MaxValueSize = 6;
            cc.MaxSegmentationValues = 2;

            Countly.Instance.Init(cc).Wait();
            Countly.Instance.SessionBegin().Wait();

            Countly.Instance.deferUpload = true;

            Segmentation segm = new Segmentation();
            segm.Add("key1", "value1");
            segm.Add("key2_00", "value2_00");
            segm.Add("key3_00", "value3");

            bool res = await Countly.RecordEvent("test_event", 1, 23, 5.0, Segmentation: segm);
            Assert.True(res);

            CountlyEvent countlyEvent = Countly.Instance.Events[0];
            validateEventData(countlyEvent, "test", 1, 23, 5, segm);
            Countly.Instance.SessionEnd().Wait();
        }

        [Fact]
        /// <summary>
        /// An emoji counts as two characters, so a length limit can fall inside one. The emoji is left out then, because half of it can not be sent.
        /// One that just fits is kept.
        /// </summary>
        public async Task RecordEvent_LimitInsideAnEmoji_LeavesItOut()
        {
            CountlyEvent chat = await SendWithNextEvent(cc => {
                cc.MaxKeyLength = 5;
                cc.MaxValueSize = 5;
            }, "chat😀s", TestHelper.Segm("mood😀s", "good😀!", "text", "abc😀def"));

            Assert.Equal("chat", chat.Key);
            Assert.Equal(new[] { "mood=good", "text=abc😀" }, chat.Segmentation.segmentation.Select(item => item.Key + "=" + item.Value));
        }

        [Fact]
        /// <summary>
        /// A text can hold half of an emoji already, for example when the app cut it itself. That half is replaced.
        /// </summary>
        public async Task RecordEvent_HalfAnEmoji_IsReplaced()
        {
            CountlyEvent chat = await SendWithNextEvent(null, "chat", TestHelper.Segm("text", "cut\uD83D"));

            Assert.Equal("cut\uFFFD", chat.Segmentation.segmentation[0].Value);
        }

        [Theory]
        [InlineData("")]
        [InlineData("x")]
        /// <summary>
        /// .NET Framework escapes only texts of less than 65,520 characters, so a longer one is escaped in parts. The start moves the ends of the
        /// parts by one character, so that they are inside an emoji once.
        /// </summary>
        public async Task RecordEvent_LongText_IsSent(string start)
        {
            string text = start + new string('x', 29800) + string.Concat(Enumerable.Repeat("😀", 200)) + new string('x', 40000);

            CountlyEvent chat = await SendWithNextEvent(cc => cc.MaxValueSize = 100000, "chat", TestHelper.Segm("text", text));

            Assert.Equal(text, chat.Segmentation.segmentation[0].Value);
        }

        /// <summary>
        /// Records an event and a next one, which the first one may not hold back, and returns the first one as the server got it
        /// </summary>
        private static async Task<CountlyEvent> SendWithNextEvent(Action<CountlyConfig> configure, string key, Segmentation segmentation)
        {
            using (MockHttpServer server = new MockHttpServer()) {
                CountlyConfig cc = TestHelper.GetConfig();
                cc.serverUrl = server.Url;
                configure?.Invoke(cc);
                Countly.Instance.deferUpload = false;
                await Countly.Instance.Init(cc);

                Assert.True(await Countly.RecordEvent(key, 1, segmentation));
                Assert.True(await Countly.RecordEvent("next"));

                List<CountlyEvent> events = server.Requests.Where(request => request.Params.ContainsKey("events"))
                    .SelectMany(request => JsonConvert.DeserializeObject<List<CountlyEvent>>(request.Params["events"])).ToList();
                Assert.Equal(2, events.Count);
                Assert.Equal("next", events[1].Key);
                return events[0];
            }
        }

        [Fact]
        /// <summary>
        /// It validates that segmentation cannot have same keys
        /// </summary>
        public async Task TestEventSameSegmentationKey()
        {
            CountlyConfig cc = TestHelper.CreateConfig();

            Countly.Instance.Init(cc).Wait();
            Countly.Instance.SessionBegin().Wait();

            Countly.Instance.deferUpload = true;

            Segmentation segm = new Segmentation();
            segm.Add("key1", "value1");
            segm.Add("key2", "value2");
            segm.Add("key2", "value3");

            Assert.Equal("key1", segm.segmentation[0].Key);
            Assert.Equal("value1", segm.segmentation[0].Value);
            Assert.Equal("key2", segm.segmentation[1].Key);
            Assert.Equal("value3", segm.segmentation[1].Value);

            Assert.True(segm.segmentation.Count == 2); // not 3 becasue key 2 overridden and segmentation does not permit same keys
            bool res = await Countly.RecordEvent("test_event", 1, 23, 5.0, Segmentation: segm);
            Assert.True(res);

            CountlyEvent countlyEvent = Countly.Instance.Events[0];
            validateEventData(countlyEvent, "test_event", 1, 23, 5, segm);
            Countly.Instance.SessionEnd().Wait();
        }

        /// <summary>
        /// It validates the cancellation of timed events on changing device id without merge.
        ///
        /// todo potentially flakey test
        /// </summary>
        [Fact]
        public async Task TestTimedEventsCancelationOnDeviceIdChange()
        {
            CountlyConfig configuration = new CountlyConfig {
                serverUrl = _serverUrl,
                appKey = _appKey,
            };

            Countly.Instance.Init(configuration).Wait();

            Countly.Instance.StartEvent("test_event");
            Assert.Empty(Countly.Instance.Events);
            Assert.Equal(1, Countly.Instance.TimedEvents.Count);

            Countly.Instance.StartEvent("test_event_1");
            Assert.Empty(Countly.Instance.Events);
            Assert.Equal(2, Countly.Instance.TimedEvents.Count);

            await Countly.Instance.ChangeDeviceId("new_device_id");
            Assert.Empty(Countly.Instance.Events);
            Assert.Equal(0, Countly.Instance.TimedEvents.Count);
        }

        /// <summary>
        /// It validates functionality of 'Timed Events' methods .
        /// </summary>
        [Fact]
        public void TestTimedEventMethods()
        {
            CountlyConfig configuration = new CountlyConfig {
                serverUrl = _serverUrl,
                appKey = _appKey,
            };

            Countly.Instance.Init(configuration).Wait();

            Assert.Empty(Countly.Instance.Events);
            Assert.Equal(0, Countly.Instance.TimedEvents.Count);

            // Start a timed event
            Countly.Instance.StartEvent("test_event");
            Assert.Empty(Countly.Instance.Events);
            Assert.Equal(1, Countly.Instance.TimedEvents.Count);

            // Start an existing timed event
            Countly.Instance.StartEvent("test_event");
            Assert.Empty(Countly.Instance.Events);
            Assert.Equal(1, Countly.Instance.TimedEvents.Count);

            // Start another timed event
            Countly.Instance.StartEvent("test_event_1");
            Assert.Empty(Countly.Instance.Events);
            Assert.Equal(2, Countly.Instance.TimedEvents.Count);

            // Cancel a timed event
            Countly.Instance.CancelEvent("test_event_1");
            Assert.Empty(Countly.Instance.Events);
            Assert.Equal(1, Countly.Instance.TimedEvents.Count);

            // Cancel a not started timed event
            Countly.Instance.CancelEvent("test_event_2");
            Assert.Empty(Countly.Instance.Events);
            Assert.Equal(1, Countly.Instance.TimedEvents.Count);

            // End a canceled timed event
            Countly.Instance.EndEvent("test_event_1").Wait();
            Assert.Empty(Countly.Instance.Events);
            Assert.Equal(1, Countly.Instance.TimedEvents.Count);

            System.Threading.Thread.Sleep(2000);

            // End a timed event
            Countly.Instance.EndEvent("test_event").Wait();
            Assert.Single(Countly.Instance.Events);
            Assert.Equal(0, Countly.Instance.TimedEvents.Count);

            CountlyEvent countlyEvent = Countly.Instance.Events[0];
            validateEventData(countlyEvent, "test_event", 1, 0, 2);
        }


        /// <summary>
        /// It validates functionality of method 'RecordEventAsync'.
        /// </summary>
        [Fact]
        public void TestTimedEventWithSegmentation()
        {
            CountlyConfig configuration = new CountlyConfig {
                serverUrl = _serverUrl,
                appKey = _appKey,
            };

            Countly.Instance.Init(configuration).Wait();

            Assert.Empty(Countly.Instance.Events);
            Assert.Equal(0, Countly.Instance.TimedEvents.Count);

            // Start a timed event
            Countly.Instance.StartEvent("test_event");
            Assert.Empty(Countly.Instance.Events);
            Assert.Equal(1, Countly.Instance.TimedEvents.Count);

            // Start another timed event
            Countly.Instance.StartEvent("test_event_1");
            Assert.Empty(Countly.Instance.Events);
            Assert.Equal(2, Countly.Instance.TimedEvents.Count);

            System.Threading.Thread.Sleep(3000);

            Segmentation segm = new Segmentation();
            segm.Add("key1", "value1");
            segm.Add("key2", "value2");

            // End a timed event
            Countly.Instance.EndEvent("test_event", segm, 5, 10).Wait();
            Assert.Single(Countly.Instance.Events);
            Assert.Equal(1, Countly.Instance.TimedEvents.Count);

            CountlyEvent countlyEvent = Countly.Instance.Events[0];
            validateEventData(countlyEvent, "test_event", 5, 10, 3, segm);
        }

        /// <summary>
        /// It validates the cancellation of timed events on consent removal.
        /// </summary>
        [Fact]
        public void TestTimedEventsCancelationOnConsentRemoval()
        {
            CountlyConfig configuration = new CountlyConfig {
                serverUrl = _serverUrl,
                appKey = _appKey,
                consentRequired = true
            };

            Countly.Instance.Init(configuration).Wait();

            Assert.Empty(Countly.Instance.Events);

            Countly.Instance.StartEvent("test_event");
            Assert.Empty(Countly.Instance.Events);
            Assert.Equal(0, Countly.Instance.TimedEvents.Count);

            //Give 'event' consent
            Countly.Instance.SetConsent(new Dictionary<ConsentFeatures, bool> { { ConsentFeatures.Events, true } }).Wait();

            Countly.Instance.StartEvent("test_event");
            Assert.Empty(Countly.Instance.Events);
            Assert.Equal(1, Countly.Instance.TimedEvents.Count);

            Countly.Instance.StartEvent("test_event_1");
            Assert.Empty(Countly.Instance.Events);
            Assert.Equal(2, Countly.Instance.TimedEvents.Count);

            //remove 'event' consent
            Countly.Instance.SetConsent(new Dictionary<ConsentFeatures, bool> { { ConsentFeatures.Events, false } }).Wait();
            Assert.Empty(Countly.Instance.Events);
            Assert.Equal(0, Countly.Instance.TimedEvents.Count);

            Countly.Instance.StartEvent("test_event");
            Assert.Empty(Countly.Instance.Events);
            Assert.Equal(0, Countly.Instance.TimedEvents.Count);
        }
    }
}
