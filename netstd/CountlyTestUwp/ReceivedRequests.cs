using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace CountlyTestUwp
{
    /// <summary>
    /// Reads what the stand-in server (.github/scripts/countly_stand_in_server.py) received: each request as one
    /// object of its query and form parameters.
    /// </summary>
    internal sealed class ReceivedRequests
    {
        private static readonly HttpClient client = new HttpClient();
        private readonly string listUrl;

        /// <summary>
        /// Reads the requests the stand-in server at the given URL received.
        /// </summary>
        internal ReceivedRequests(string serverUrl)
        {
            listUrl = serverUrl.TrimEnd('/') + "/stand-in/requests";
        }

        /// <summary>
        /// Empties the stand-in server's list, so later checks match only requests sent after this call.
        /// </summary>
        internal async Task Clear()
        {
            HttpResponseMessage response = await client.DeleteAsync(listUrl);
            response.EnsureSuccessStatusCode();
        }

        /// <summary>
        /// Waits until a received request matches and returns it, or null after the timeout.
        /// </summary>
        internal async Task<JObject> WaitFor(Func<JObject, bool> match, int timeoutMs = 15000)
        {
            DateTime deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
            while (true) {
                JObject found = (await Received()).FirstOrDefault(match);
                if (found != null || DateTime.UtcNow >= deadline) {
                    return found;
                }
                await Task.Delay(200);
            }
        }

        /// <summary>
        /// Waits for a request carrying an event with the given key (and view name, when given) and returns the event.
        /// </summary>
        internal async Task<JObject> WaitForEvent(string key, string viewName = null)
        {
            JObject request = await WaitFor(r => FindEvent(r, key, viewName) != null);
            return request == null ? null : FindEvent(request, key, viewName);
        }

        /// <summary>
        /// Returns the parameter value of a received request, or null when the request does not carry it.
        /// </summary>
        internal static string Get(JObject request, string key)
        {
            return (string)request?[key];
        }

        /// <summary>
        /// Parses JSON the SDK sent and keeps date-like strings as they were sent.
        /// </summary>
        internal static JToken Parse(string json)
        {
            using (JsonTextReader reader = new JsonTextReader(new StringReader(json)) { DateParseHandling = DateParseHandling.None }) {
                return JToken.ReadFrom(reader);
            }
        }

        /// <summary>
        /// Returns the event with the given key (and view name, when given) from the events of one request, or null.
        /// </summary>
        internal static JObject FindEvent(JObject request, string key, string viewName)
        {
            string events = Get(request, "events");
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
        /// Returns every request the stand-in server received so far.
        /// </summary>
        private async Task<List<JObject>> Received()
        {
            string json = await client.GetStringAsync(listUrl);
            return ((JArray)Parse(json)).OfType<JObject>().ToList();
        }
    }
}
