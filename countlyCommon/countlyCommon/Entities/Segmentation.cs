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

using System;
using System.Collections;
using System.Collections.Generic;
using System.Runtime.Serialization;
using CountlySDK.CountlyCommon;
using CountlySDK.CountlyCommon.Helpers;
using CountlySDK.Helpers;
using Newtonsoft.Json;

namespace CountlySDK
{
    /// <summary>
    /// Holds an array of segmentation values
    /// </summary>
    [DataContractAttribute]
    public class Segmentation : IComparable<Segmentation>
    {
        /// <summary>
        /// Segmenation array
        /// </summary>
        [DataMemberAttribute]
        internal List<SegmentationItem> segmentation { get; set; }

        /// <summary>
        /// Needed for JSON deserialization
        /// </summary>
        public Segmentation()
        {
            segmentation = new List<SegmentationItem>();
        }

        /// <summary>
        /// Add new segmentation value, omits the null keys
        /// overrides the same keys
        /// </summary>
        /// <param name="Key">Segmenation key</param>
        /// <param name="Value">Segmenation value</param>
        public void Add(string Key, string Value)
        {
            Add(Key, Value, false);
        }

        /// <summary>
        /// Add new segmentation value, omits the null keys
        /// overrides the same keys
        /// </summary>
        /// <param name="Key">Segmenation key</param>
        /// <param name="Value">Segmenation value, a whole number</param>
        public void Add(string Key, long Value)
        {
            Add(Key, JsonConvert.ToString(Value), true);
        }

        /// <summary>
        /// Add new segmentation value, omits the null keys
        /// overrides the same keys
        /// </summary>
        /// <param name="Key">Segmenation key</param>
        /// <param name="Value">Segmenation value, a number. One that is not finite is ignored</param>
        public void Add(string Key, double Value)
        {
            if (IsSupported(Value)) {
                Add(Key, JsonConvert.ToString(Value), true);
            } else {
                ReportUnsupportedValue(Key);
            }
        }

        /// <summary>
        /// Add new segmentation value, omits the null keys
        /// overrides the same keys
        /// </summary>
        /// <param name="Key">Segmenation key</param>
        /// <param name="Value">Segmenation value</param>
        public void Add(string Key, bool Value)
        {
            Add(Key, JsonConvert.ToString(Value), true);
        }

        /// <summary>
        /// Add new segmentation value, omits the null keys
        /// overrides the same keys
        /// </summary>
        /// <param name="Key">Segmenation key</param>
        /// <param name="Values">Segmenation value, a list or an array of texts, numbers and booleans. Other items are left out, and
        /// a list that has nothing else is ignored</param>
        public void Add(string Key, IEnumerable Values)
        {
            if (Values == null) {
                return;
            }

            List<string> supported = new List<string>();
            bool hasUnsupported = false;
            foreach (object item in Values) {
                if (IsSupported(item)) {
                    supported.Add(JsonConvert.ToString(item));
                } else {
                    hasUnsupported = true;
                }
            }

            if (hasUnsupported) {
                ReportUnsupportedValue(Key);
            }
            if (supported.Count > 0 || !hasUnsupported) {
                Add(Key, "[" + string.Join(",", supported.ToArray()) + "]", true);
            }
        }

        /// <summary>
        /// Adds a value or replaces the one with the same key, omits the null keys
        /// </summary>
        /// <param name="key">Segmentation key</param>
        /// <param name="value">text, or the JSON of a number, a boolean or a list</param>
        /// <param name="isJson">whether the value is JSON</param>
        internal void Add(string key, string value, bool isJson)
        {
            if (string.IsNullOrEmpty(key)) {
                return;
            }
            // Check if a segmentation item with the same key already exists
            SegmentationItem existingItem = segmentation.Find(item => item.Key == key);
            if (existingItem != null) {
                // Update the value if the key exists
                existingItem.Value = value;
                existingItem.IsJson = isJson;
            } else {
                // Add a new item if the key doesn't exist
                segmentation.Add(new SegmentationItem(key, value, isJson));
            }
        }

        /// <summary>
        /// Whether a value, on its own or as an item of a list, can be sent: text, a finite number or a boolean
        /// </summary>
        private static bool IsSupported(object value)
        {
            if (value is double || value is float) {
                double number = Convert.ToDouble(value);
                return !double.IsNaN(number) && !double.IsInfinity(number);
            }
            return value is string || value is bool || value is int || value is long || value is short || value is byte
                || value is uint || value is ulong || value is ushort || value is sbyte || value is decimal;
        }

        private static void ReportUnsupportedValue(string key)
        {
            UtilityHelper.CountlyLogging("[Segmentation] Add, the value of [" + key + "] has an unsupported type, it is left out. Only texts, finite numbers, booleans and lists of them can be sent.", CountlyBase.LogLevel.WARNING);
            ModuleHealthCheck.Track("w206");
        }

        public int CompareTo(Segmentation other)
        {
            if (!(segmentation == null && other.segmentation == null)) {
                if (segmentation == null) { return -1; }
                if (other.segmentation == null) { return 1; }
                if (!segmentation.Count.Equals(other.segmentation.Count)) { return segmentation.Count.CompareTo(other.segmentation.Count); }

                for (int a = 0; a < segmentation.Count; a++) {
                    if (!segmentation[a].Equals(other.segmentation[a])) { return segmentation[a].CompareTo(other.segmentation[a]); }
                }
            }

            return 0;
        }
    }
}
