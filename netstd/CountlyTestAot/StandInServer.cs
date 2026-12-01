using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace CountlyTestAot
{
    /// <summary>
    /// One request the SDK sent, with the query string and form body merged into one parameter map.
    /// </summary>
    internal sealed class CapturedRequest
    {
        public string Path;
        public Dictionary<string, string> Params;

        /// <summary>
        /// Returns the parameter value, or null when the request does not carry it.
        /// </summary>
        public string Get(string key)
        {
            return Params.TryGetValue(key, out string value) ? value : null;
        }
    }

    /// <summary>
    /// An in-process Countly stand-in: answers like a server that accepts every request and records what arrived.
    /// </summary>
    internal sealed class StandInServer : IDisposable
    {
        private readonly HttpListener listener = new HttpListener();
        private readonly List<CapturedRequest> requests = new List<CapturedRequest>();
        private readonly object sync = new object();

        public string Url { get; }

        /// <summary>
        /// Starts listening on a free local port.
        /// </summary>
        public StandInServer()
        {
            Url = "http://127.0.0.1:" + FreePort();
            listener.Prefixes.Add(Url + "/");
            listener.Start();
            Task.Run(Serve);
        }

        /// <summary>
        /// Returns a local port that nothing listens on, for a server URL the SDK cannot reach.
        /// </summary>
        public static int FreePort()
        {
            TcpListener probe = new TcpListener(IPAddress.Loopback, 0);
            probe.Start();
            int port = ((IPEndPoint)probe.LocalEndpoint).Port;
            probe.Stop();
            return port;
        }

        /// <summary>
        /// Returns a copy of every request received so far.
        /// </summary>
        public List<CapturedRequest> Requests()
        {
            lock (sync) {
                return requests.ToList();
            }
        }

        /// <summary>
        /// Waits until a received request matches, and returns it, or null after the timeout.
        /// </summary>
        public CapturedRequest WaitFor(Func<CapturedRequest, bool> match, int timeoutMs = 15000)
        {
            DateTime deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
            while (DateTime.UtcNow < deadline) {
                CapturedRequest found = Requests().FirstOrDefault(match);
                if (found != null) {
                    return found;
                }
                Thread.Sleep(100);
            }
            return null;
        }

        /// <summary>
        /// Accepts requests until the listener stops.
        /// </summary>
        private async Task Serve()
        {
            while (listener.IsListening) {
                HttpListenerContext context;
                try {
                    context = await listener.GetContextAsync();
                } catch (Exception) {
                    return;
                }
                try {
                    Answer(context);
                } catch (Exception ex) {
                    Console.WriteLine("stand-in server: could not answer a request: " + ex.Message);
                }
            }
        }

        /// <summary>
        /// Records one request and writes the answer a Countly server would give for its endpoint.
        /// </summary>
        private void Answer(HttpListenerContext context)
        {
            string body;
            using (StreamReader reader = new StreamReader(context.Request.InputStream, Encoding.UTF8)) {
                body = reader.ReadToEnd();
            }

            Dictionary<string, string> merged = Parse(context.Request.Url.Query.TrimStart('?'));
            foreach (KeyValuePair<string, string> pair in Parse(body)) {
                merged[pair.Key] = pair.Value;
            }

            CapturedRequest captured = new CapturedRequest { Path = context.Request.Url.AbsolutePath, Params = merged };
            lock (sync) {
                requests.Add(captured);
            }

            byte[] answer = Encoding.UTF8.GetBytes(ResponseFor(captured));
            context.Response.StatusCode = 200;
            context.Response.ContentType = "application/json";
            context.Response.ContentLength64 = answer.Length;
            context.Response.OutputStream.Write(answer, 0, answer.Length);
            context.Response.OutputStream.Close();
        }

        /// <summary>
        /// Returns the response body for a request: Remote Config values, a feedback widget list, widget data, or success.
        /// </summary>
        private static string ResponseFor(CapturedRequest request)
        {
            string method = request.Get("method");
            if (method == "rc") {
                return "{\"color\":\"red\",\"limit\":5}";
            }
            if (method == "feedback") {
                return "{\"result\":[{\"_id\":\"aot-widget\",\"type\":\"nps\",\"name\":\"AOT NPS\",\"tg\":[\"aot\"]}]}";
            }
            if (request.Path.StartsWith("/o/surveys/", StringComparison.Ordinal)) {
                return "{\"_id\":\"aot-widget\",\"msg\":{\"mainQuestion\":\"How likely?\"}}";
            }
            return "{\"result\":\"Success\"}";
        }

        /// <summary>
        /// Parses an URL-encoded key=value list.
        /// </summary>
        private static Dictionary<string, string> Parse(string encoded)
        {
            Dictionary<string, string> result = new Dictionary<string, string>();
            if (string.IsNullOrEmpty(encoded)) {
                return result;
            }
            foreach (string part in encoded.Split('&')) {
                int eq = part.IndexOf('=');
                string key = eq < 0 ? part : part.Substring(0, eq);
                string value = eq < 0 ? "" : part.Substring(eq + 1);
                result[WebUtility.UrlDecode(key)] = WebUtility.UrlDecode(value);
            }
            return result;
        }

        /// <summary>
        /// Stops the listener.
        /// </summary>
        public void Dispose()
        {
            listener.Stop();
            listener.Close();
        }
    }
}
