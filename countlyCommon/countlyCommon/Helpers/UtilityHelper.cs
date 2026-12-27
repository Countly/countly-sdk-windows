/*
Copyright (c) 2012, 2013, 2014, 2015, 2016, 2017 Countly

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in
all copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN
THE SOFTWARE.
*/

//#define TRACE
//#define DEBUG

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using CountlySDK.CountlyCommon;
using CountlySDK.Entities;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using static CountlySDK.CountlyCommon.CountlyBase;

namespace CountlySDK.Helpers
{
    internal class UtilityHelper
    {
        // .NET Framework escapes only texts of less than 65,520 characters
        private const int MaxEscapeLength = 30000;

        /// <summary>
        /// Indicates whether the given value is null, empty or consists only of white space characters 
        /// </summary>
        /// <param name="value"></param>
        /// <returns></returns>
        public static bool IsNullOrEmptyOrWhiteSpace(String value)
        {
            if (String.IsNullOrEmpty(value)) {
                return true;
            }

            bool containsOnlyWhitespace = true;

            foreach (char c in value) {
                if (!char.IsWhiteSpace(c)) {
                    containsOnlyWhitespace = false;
                }
            }

            return containsOnlyWhitespace;
        }

        public static String EncodeDataForURL(String data)
        {
            return EscapeText(data, System.Uri.EscapeDataString);
        }

        /// <summary>
        /// Escapes a text of any length and content. The functions of .NET Framework throw for a long text, so it is escaped in parts,
        /// and for half of a character that consists of two, such as an emoji, so that half is replaced
        /// </summary>
        /// <param name="text">the text</param>
        /// <param name="escape">Uri.EscapeDataString or Uri.EscapeUriString</param>
        /// <returns>the escaped text</returns>
        internal static string EscapeText(string text, Func<string, string> escape)
        {
            text = Encoding.UTF8.GetString(Encoding.UTF8.GetBytes(text));
            StringBuilder escaped = new StringBuilder(text.Length * 2);
            int start = 0;

            while (start < text.Length) {
                int length = FittingLength(text, start, MaxEscapeLength);
                escaped.Append(escape(text.Substring(start, length)));
                start += length;
            }

            return escaped.ToString();
        }

        /// <summary>
        /// Cuts a text to a length limit. A character that consists of two, such as an emoji, is kept whole or left out, because half of
        /// it can not be sent
        /// </summary>
        /// <param name="text">the text</param>
        /// <param name="maxLength">the length limit</param>
        /// <returns>the text within the limit</returns>
        internal static string Cut(string text, int maxLength)
        {
            return text.Substring(0, FittingLength(text, 0, maxLength));
        }

        /// <summary>
        /// Counts the characters from the given start that fit into a length limit, without half of a character that consists of two
        /// </summary>
        private static int FittingLength(string text, int start, int maxLength)
        {
            int length = Math.Min(maxLength, text.Length - start);
            return length > 0 && char.IsSurrogatePair(text, start + length - 1) ? length - 1 : length;
        }

        public static String DecodeDataForURL(String data)
        {
            String unescapedString = System.Uri.UnescapeDataString(data);
            return unescapedString;
        }

        // Optional hook invoked for WARNING/ERROR logs (health check counters). Independent of IsLoggingEnabled.
        internal static System.Action<LogLevel> InternalLogHook = null;

        // Optional listener invoked for EVERY log (all levels), independent of IsLoggingEnabled.
        // Receives (raw message, level). Set from config at init; cleared on Halt.
        internal static System.Action<string, LogLevel> LogListenerHook = null;

        public static void CountlyLogging(String msg, LogLevel level = LogLevel.DEBUG)
        {
            if (level == LogLevel.WARNING || level == LogLevel.ERROR) {
                System.Action<LogLevel> hook = InternalLogHook;
                if (hook != null) {
                    hook.Invoke(level);
                } else {
                    ModuleHealthCheck.CountBeforeModule(level);
                }
            }

            // Log listener: fires for every log, independent of the console flag.
            // Snapshot to a local so a concurrent Halt (which nulls the hook) can't cause a NRE
            // between the null-check and the invoke.
            System.Action<string, LogLevel> listener = LogListenerHook;
            if (listener != null) {
                try {
                    listener.Invoke(msg, level);
                } catch (Exception ex) {
                    // A faulty listener must never break the SDK. Only surface the failure when
                    // console logging is on, so a broken listener stays silent in the release
                    // scenario this feature exists for (flag off => no console output).
                    if (Countly.IsLoggingEnabled) {
                        System.Diagnostics.Debug.WriteLine("[UtilityHelper] CountlyLogging: log listener threw: " + ex);
                    }
                }
            }

            if (Countly.IsLoggingEnabled) {
                StringBuilder fullMessage = new StringBuilder(msg.Length + 10);

                if (level == LogLevel.VERBOSE) {
                    fullMessage.Append("[VERBOSE] ");
                } else if (level == LogLevel.DEBUG) {
                    fullMessage.Append("[DEBUG] ");
                } else if (level == LogLevel.INFO) {
                    fullMessage.Append("[INFO] ");
                } else if (level == LogLevel.WARNING) {
                    fullMessage.Append("[WARNING] ");
                } else if (level == LogLevel.ERROR) {
                    fullMessage.Append("[ERROR] ");
                } else {
                    fullMessage.Append("[OTHER] ");
                }

                fullMessage.Append(msg);
                System.Diagnostics.Debug.WriteLine(fullMessage.ToString());
            }
        }

        public static int CompareQueues<T>(Queue<T> first, Queue<T> second) where T : IComparable<T>
        {
            if (first == null && second == null) {
                return 0;
            }
            if (first == null) { return -1; }
            if (second == null) { return 1; }

            List<T> firstA = new List<T>(first.ToArray());
            List<T> secondA = new List<T>(second.ToArray());
            return CompareLists(firstA, secondA);
        }

        public static int CompareLists<T>(List<T> first, List<T> second) where T : IComparable<T>
        {
            if (first == null && second == null) {
                return 0;
            }
            if (first == null) { return -1; }
            if (second == null) { return 1; }

            if (first.Count > second.Count) { return 1; }
            if (first.Count < second.Count) { return -1; }

            for (int a = 0; a < first.Count; a++) {
                if (!first[a].Equals(second[a])) {
                    return first[a].CompareTo(second[a]);
                }
            }

            return 0;
        }


        /// <summary>
        /// Create a stream from given string
        /// Used when sending data to server
        /// </summary>
        /// <param name="s"></param>
        /// <returns></returns>
        public static Stream GenerateStreamFromString(string streamData)
        {
            var stream = new MemoryStream();
            var writer = new StreamWriter(stream);
            writer.Write(streamData);
            writer.Flush();
            stream.Position = 0;
            return stream;
        }

        /// <summary>
        /// Cuts a key that is longer than the key length limit, with a warning and a health check log code
        /// </summary>
        /// <param name="k">the key</param>
        /// <param name="maxKeyLength">the key length limit</param>
        /// <param name="area">feature area of the calling method for the log code, null for none</param>
        /// <param name="code">log code of the cut, "w201" by default; null cuts with a debug log only, for values that were already checked</param>
        /// <returns>the key, cut to the limit</returns>
        internal static string TrimKey(string k, int maxKeyLength, string area = null, string code = "w201")
        {
            if (k != null && k.Length > maxKeyLength) {
                UtilityHelper.CountlyLogging("[UtilityHelper] TrimKey : Max allowed key length is " + maxKeyLength + ". " + k + " will be truncated.", code == null ? LogLevel.DEBUG : LogLevel.WARNING);
                if (code != null) {
                    ModuleHealthCheck.Track(code, area);
                }
                k = Cut(k, maxKeyLength);
            }

            return k;
        }

        internal static string[] TrimValues(string[] values, int maxValueSize)
        {
            for (int i = 0; i < values.Length; ++i) {
                if (values[i].Length > maxValueSize) {
                    UtilityHelper.CountlyLogging("[UtilityHelper] TrimValues : Max allowed value length is " + maxValueSize + ". " + values[i] + " will be truncated.");
                    values[i] = Cut(values[i], maxValueSize);
                }
            }


            return values;
        }

        internal static string TrimUrl(string v, int maxLength)
        {
            if (v != null && v.Length > maxLength) {
                UtilityHelper.CountlyLogging("[UtilityHelper] TrimUrl : Max allowed length of 'PictureUrl' is " + maxLength + ".", LogLevel.WARNING);
                ModuleHealthCheck.Track("w202");
                v = Cut(v, maxLength);
            }

            return v;
        }

        /// <summary>
        /// Cuts a value that is longer than the value size limit, with a warning and the health check log code w202
        /// </summary>
        /// <param name="fieldName">name of the value, for the log</param>
        /// <param name="v">the value</param>
        /// <param name="maxValueSize">the value size limit</param>
        /// <param name="area">feature area of the calling method for the log code, null for none</param>
        /// <returns>the value, cut to the limit</returns>
        internal static string TrimValue(string fieldName, string v, int maxValueSize, string area = null)
        {
            if (v != null && v.Length > maxValueSize) {
                UtilityHelper.CountlyLogging("[UtilityHelper] TrimValue : Max allowed '" + fieldName + "' length is " + maxValueSize + ". " + v + " will be truncated.", LogLevel.WARNING);
                ModuleHealthCheck.Track("w202", area);
                v = Cut(v, maxValueSize);
            }

            return v;
        }

        /// <summary>
        /// Drops the segments over the segmentation limit, with a warning and the health check log code w203
        /// </summary>
        /// <param name="segments">the segments, can be null</param>
        /// <param name="maxSegmentationValues">the segmentation limit</param>
        /// <param name="area">feature area of the calling method for the log code, null for none</param>
        /// <returns>the segments within the limit</returns>
        internal static Dictionary<string, string> RemoveExtraSegments(Dictionary<string, string> segments, int maxSegmentationValues, string area = null)
        {

            if (segments == null || segments.Count <= maxSegmentationValues) {
                return segments;
            }

            UtilityHelper.CountlyLogging("[UtilityHelper] RemoveExtraSegments : Max allowed segment count is " + maxSegmentationValues + ", the extra segments are dropped.", LogLevel.WARNING);
            ModuleHealthCheck.Track("w203", area);

            int i = 0;
            List<string> toRemove = new List<string>();
            foreach (KeyValuePair<string, string> item in segments) {
                if (++i > maxSegmentationValues) {
                    toRemove.Add(item.Key);
                }
            }

            foreach (string k in toRemove) {
                segments.Remove(k);
            }

            return segments;
        }

        /// <summary>
        /// Drops the segments over the segmentation limit, with a warning and the health check log code w203
        /// </summary>
        /// <param name="segments">the segmentation, can be null</param>
        /// <param name="maxSegmentationValues">the segmentation limit</param>
        /// <param name="area">feature area of the calling method for the log code, null for none</param>
        /// <returns>the segmentation within the limit</returns>
        internal static Segmentation RemoveExtraSegments(Segmentation segments, int maxSegmentationValues, string area = null)
        {

            if (segments == null || segments.segmentation.Count <= maxSegmentationValues) {
                return segments;
            }

            UtilityHelper.CountlyLogging("[UtilityHelper] RemoveExtraSegments : Max allowed segment count is " + maxSegmentationValues + ", the extra segments are dropped.", LogLevel.WARNING);
            ModuleHealthCheck.Track("w203", area);

            while (segments.segmentation.Count > maxSegmentationValues) {
                segments.segmentation.RemoveAt(maxSegmentationValues);
            }

            return segments;
        }

        /// <summary>
        /// Cuts the keys and values of a segmentation to their limits, see TrimKey and TrimValue
        /// </summary>
        /// <param name="segments">the segmentation, can be null</param>
        /// <param name="maxKeyLength">the key length limit</param>
        /// <param name="maxValueSize">the value size limit</param>
        /// <param name="area">feature area of the calling method for the log codes, null for none</param>
        /// <returns>a new segmentation within the limits</returns>
        internal static Segmentation FixSegmentKeysAndValues(Segmentation segments, int maxKeyLength, int maxValueSize, string area = null)
        {
            if (segments == null || segments.segmentation.Count == 0) {
                return segments;
            }

            Segmentation segmentation = new Segmentation();
            foreach (SegmentationItem item in segments.segmentation) {
                string k = item.Key;
                string v = item.Value;

                if (item.Key == null || item.Value == null) {
                    continue;
                }

                k = TrimKey(k, maxKeyLength, area);
                v = item.IsJson ? TrimTextInList(k, v, maxValueSize, area) : TrimValue(k, v, maxValueSize, area);

                segmentation.Add(k, v, item.IsJson);
            }

            return segmentation;
        }

        /// <summary>
        /// Cuts each text in a list to the limit for values
        /// </summary>
        /// <param name="k">key of the list</param>
        /// <param name="json">JSON of a list, a number or a boolean, of which only a list changes</param>
        /// <param name="maxValueSize">maximum length of a text</param>
        /// <param name="area">health check feature area for the log code</param>
        /// <returns>the JSON with the cut texts</returns>
        private static string TrimTextInList(string k, string json, int maxValueSize, string area)
        {
            if (!json.StartsWith("[", StringComparison.Ordinal)) {
                return json;
            }

            // date-like texts have to stay as they are
            using (JsonTextReader reader = new JsonTextReader(new StringReader(json)) { DateParseHandling = DateParseHandling.None }) {
                JArray list = JArray.Load(reader);
                foreach (JToken item in list.Where(item => item.Type == JTokenType.String).ToList()) {
                    item.Replace(TrimValue(k, (string)item, maxValueSize, area));
                }
                return list.ToString(Formatting.None);
            }
        }

        /// <summary>
        /// Copies custom user properties within the length limits for names and text values
        /// </summary>
        /// <param name="properties">the custom user properties</param>
        /// <param name="maxKeyLength">maximum length of a name</param>
        /// <param name="maxValueSize">maximum length of a text value</param>
        /// <returns>a new object</returns>
        internal static CustomInfo FixSegmentKeysAndValues(CustomInfo properties, int maxKeyLength, int maxValueSize)
        {
            CustomInfo result = new CustomInfo();
            foreach (CustomInfoItem item in properties.CopyItems()) {
                string name = TrimKey(item.Name, maxKeyLength);
                result.Add(name, item.IsJson ? item.Value : TrimValue(name, item.Value, maxValueSize), item.IsJson);
            }

            return result;
        }

        /// <summary>
        /// Cuts the keys and values of segments to their limits, see TrimKey and TrimValue
        /// </summary>
        /// <param name="segments">the segments, can be null</param>
        /// <param name="maxKeyLength">the key length limit</param>
        /// <param name="maxValueSize">the value size limit</param>
        /// <param name="area">feature area of the calling method for the log codes, null for none</param>
        /// <returns>new segments within the limits</returns>
        internal static Dictionary<string, string> FixSegmentKeysAndValues(Dictionary<string, string> segments, int maxKeyLength, int maxValueSize, string area = null)
        {
            if (segments == null || segments.Count == 0) {
                return segments;
            }

            Dictionary<string, string> segmentation = new Dictionary<string, string>();
            foreach (KeyValuePair<string, string> item in segments) {
                string k = item.Key;
                string v = item.Value;

                if (k == null || v == null) {
                    continue;
                }

                k = TrimKey(k, maxKeyLength, area);
                v = TrimValue(k, v, maxValueSize, area);

                segmentation.Add(k, v);
            }

            return segmentation;
        }

        /// <summary>
        /// Cuts a stack trace to the line count and line length limits, with a warning and the health check log code w205
        /// </summary>
        /// <param name="stackTrace">the stack trace, can be null</param>
        /// <param name="maxStackTraceLinesPerThread">the line count limit</param>
        /// <param name="maxStackTraceLineLength">the line length limit</param>
        /// <param name="area">feature area of the calling method for the log code, null for none</param>
        /// <returns>the stack trace within the limits, null when none was given</returns>
        internal static string ManipulateStackTrace(string stackTrace, int maxStackTraceLinesPerThread, int maxStackTraceLineLength, string area = null)
        {
            string result = null;
            if (!string.IsNullOrEmpty(stackTrace)) {
                string[] lines = stackTrace.Split('\n');
                bool cut = false;

                int limit = lines.Length;

                if (limit > maxStackTraceLinesPerThread) {
                    limit = maxStackTraceLinesPerThread;
                    cut = true;
                }

                for (int i = 0; i < limit; ++i) {
                    string line = lines[i];

                    if (line.Length > maxStackTraceLineLength) {
                        line = Cut(line, maxStackTraceLineLength);
                        cut = true;
                    }

                    if (i + 1 != limit) {
                        line += '\n';
                    }

                    result += line;
                }

                if (cut) {
                    UtilityHelper.CountlyLogging("[UtilityHelper] ManipulateStackTrace : The stack trace is longer than " + maxStackTraceLinesPerThread + " lines of " + maxStackTraceLineLength + " characters, it is cut.", LogLevel.WARNING);
                    ModuleHealthCheck.Track("w205", area);
                }
            }

            return result;
        }
    }
}
