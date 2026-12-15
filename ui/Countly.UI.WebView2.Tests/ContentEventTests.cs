using System;
using System.Linq;
using System.Threading;
using CountlySDK.Entities;
using Newtonsoft.Json.Linq;
using Xunit;

namespace Countly.UI.WebView2.Tests
{
    /// <summary>
    /// Events a content block asks the SDK to record with its "event" action.
    /// </summary>
    public class ContentEventTests
    {
        /// <summary>
        /// A content block sends how long it was on screen, or how long a survey took, as "dur" in
        /// seconds. The event keeps that duration; an entry without one, or with a negative one, is
        /// recorded without a duration.
        /// </summary>
        [Fact]
        public void RecordContentEvents_KeepsTheDurationTheContentSent()
        {
            using (LocalMockServer server = new LocalMockServer((rawUrl, body) => (rawUrl + body).Contains("method=sc") ? "{}" : null)) {
                CountlySDK.Countly.Halt();
                CountlyConfig cc = new CountlyConfig { serverUrl = server.Url, appKey = "APP_KEY", appVersion = "1.0" };
                CountlySDK.Countly.Instance.Init(cc).Wait();

                CountlySDK.Countly.Instance.Content().RecordContentEvents(
                    "[{\"key\":\"[CLY]_content_interacted\",\"dur\":12,\"segmentation\":{\"dismissed\":1}},"
                    + "{\"key\":\"[CLY]_survey\",\"dur\":7.5,\"sg\":{\"answered\":1}},"
                    + "{\"key\":\"[CLY]_content_shown\",\"segmentation\":{\"a\":1}},"
                    + "{\"key\":\"negative_duration\",\"dur\":-3,\"sg\":{\"b\":1}}]");

                JArray events = WaitForEvents(server, 4, 10);
                CountlySDK.Countly.Halt();

                Assert.Equal(4, events.Count);
                Assert.Equal(12.0, DurationOf(events, "[CLY]_content_interacted"));
                Assert.Equal(7.5, DurationOf(events, "[CLY]_survey"));
                Assert.Null(DurationOf(events, "[CLY]_content_shown"));
                Assert.Null(DurationOf(events, "negative_duration"));
            }
        }

        /// <summary>
        /// The events the mock server received, read from every request that carried an "events"
        /// parameter, once at least the expected number has arrived or the wait is over.
        /// </summary>
        private static JArray WaitForEvents(LocalMockServer server, int expected, int seconds)
        {
            JArray events = new JArray();
            for (int i = 0; i < seconds * 10; i++) {
                events = ReceivedEvents(server);
                if (events.Count >= expected) { break; }
                Thread.Sleep(100);
            }
            return events;
        }

        /// <summary>
        /// All events in the requests the mock server received so far, in the order they arrived.
        /// </summary>
        private static JArray ReceivedEvents(LocalMockServer server)
        {
            JArray all = new JArray();
            lock (server.Requests) {
                foreach (LocalMockServer.Captured r in server.Requests) {
                    string request = (r.RawUrl ?? string.Empty) + "&" + (r.Body ?? string.Empty);
                    foreach (string part in request.Split(new[] { '&', '?' })) {
                        if (!part.StartsWith("events=", StringComparison.Ordinal)) { continue; }
                        foreach (JToken e in JArray.Parse(Uri.UnescapeDataString(part.Substring("events=".Length)))) { all.Add(e); }
                    }
                }
            }
            return all;
        }

        /// <summary>
        /// The "dur" of the received event with the given key, or null when the event has none.
        /// </summary>
        private static double? DurationOf(JArray events, string key)
        {
            JToken dur = events.First(e => (string)e["key"] == key)["dur"];
            return dur == null || dur.Type == JTokenType.Null ? (double?)null : (double)dur;
        }
    }
}
