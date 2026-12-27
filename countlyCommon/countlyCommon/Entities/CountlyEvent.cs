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
using System.Collections.Generic;
using System.Runtime.Serialization;
using CountlySDK.Helpers;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Newtonsoft.Json.Serialization;

namespace CountlySDK.Entities
{
    /// <summary>
    /// This class holds the data for a single Count.ly custom event instance.
    /// </summary>
    [DataContractAttribute]
    internal class CountlyEvent : IComparable<CountlyEvent>
    {
        /// <summary>
        /// Key attribute, must be non-empty
        /// </summary>
        [DataMemberAttribute]
        [JsonProperty("key")]
        public string Key { get; set; }

        /// <summary>
        /// Count parameter, must me positive number
        /// </summary>
        [DataMemberAttribute]
        [JsonProperty("count")]
        public int Count { get; set; }

        /// <summary>
        /// Sum parameter, can be null
        /// </summary>
        [DataMemberAttribute]
        [JsonProperty("sum")]
        public double? Sum { get; set; }

        /// <summary>
        /// Duration of event, can be null
        /// </summary>
        [DataMemberAttribute]
        [JsonProperty("dur")]
        public double? Duration { get; set; }

        /// <summary>
        /// Timestamp of event, can be null
        /// </summary>
        [DataMemberAttribute]
        [JsonProperty("timestamp")]
        public long? Timestamp { get; set; }

        /// <summary>
        /// Local hour of the timestamp, null for an event that an older version stored
        /// </summary>
        [DataMemberAttribute]
        [JsonProperty("hour")]
        public int? Hour { get; set; }

        /// <summary>
        /// Local weekday of the timestamp, 0 is Sunday, null for an event that an older version stored
        /// </summary>
        [DataMemberAttribute]
        [JsonProperty("dow")]
        public int? Dow { get; set; }

        /// <summary>
        /// ID of the event. Both events of a view have the ID of the view. Null for an event that an older version stored
        /// </summary>
        [DataMemberAttribute]
        [JsonProperty("id")]
        public string Id { get; set; }

        /// <summary>
        /// ID of the event the app recorded before, empty for the first one, null for an event of the SDK
        /// </summary>
        [DataMemberAttribute]
        [JsonProperty("peid")]
        public string PreviousEventId { get; set; }

        /// <summary>
        /// ID of the view that was the current one, empty before the first view, null for a view
        /// </summary>
        [DataMemberAttribute]
        [JsonProperty("cvid")]
        public string CurrentViewId { get; set; }

        /// <summary>
        /// ID of the view before this one, empty for the first view, null for an event that is no view
        /// </summary>
        [DataMemberAttribute]
        [JsonProperty("pvid")]
        public string PreviousViewId { get; set; }

        /// <summary>
        /// Segmentation parameter
        /// </summary>        
        [DataMemberAttribute]
        [JsonIgnore]
        public Segmentation Segmentation { get; internal set; }

        /// <summary>
        /// Segmentation json-ready object
        /// </summary>        
        [JsonProperty("segmentation")]
        public JObject segmentation
        {
            get {
                if (Segmentation == null) {
                    return null;
                }

                JObject json = new JObject();
                foreach (SegmentationItem item in Segmentation.segmentation) {
                    json[item.Key] = item.IsJson ? new JRaw(item.Value) : new JValue(item.Value);
                }
                return json;
            }

            //needed for deserialization
            private set {
                if (value == null) {
                    Segmentation = null;
                    return;
                }

                Segmentation = new Segmentation();
                foreach (JProperty property in value.Properties()) {
                    bool isText = property.Value.Type == JTokenType.String || property.Value.Type == JTokenType.Null;
                    Segmentation.Add(property.Name, isText ? (string)property.Value : property.Value.ToString(Formatting.None), !isText);
                }
            }
        }

        /// <summary>
        /// Needed for JSON deserialization
        /// </summary>
        [JsonConstructor]
        private CountlyEvent()
        { }

        /// <summary>
        /// Create Countly event with provided values
        /// </summary>
        /// <param name="Key">Key attribute, must be non-empty</param>
        /// <param name="Count">Count parameter, must me positive number</param>
        /// <param name="Sum">Sum parameter, can be null</param>
        /// <param name="Segmentation">Segmentation parameter</param>
        public CountlyEvent(string Key, int Count, double? Sum, double? Duration, Segmentation Segmentation, long? timestamp)
        {
            if (UtilityHelper.IsNullOrEmptyOrWhiteSpace(Key)) {
                UtilityHelper.CountlyLogging("Event Key must be non-empty string");
                return;
            }

            if (Count <= 0) {
                UtilityHelper.CountlyLogging("Event Count must be positive number");
                return;
            }

            this.Key = Key;
            this.Count = Count;
            this.Sum = Sum;
            this.Segmentation = Segmentation;
            this.Duration = Duration;
            this.Timestamp = timestamp;
            if (timestamp.HasValue && timestamp.Value <= TimeHelper.TimeInstant.MaxTimestamp) {
                TimeHelper.TimeInstant instant = TimeHelper.TimeInstant.Get(timestamp.Value);
                Hour = instant.Hour;
                Dow = instant.Dow;
            }
        }

        public int CompareTo(CountlyEvent other)
        {
            if (!(Key == null && other.Key == null)) {
                if (Key == null) { return -1; }
                if (other.Key == null) { return 1; }
                if (!Key.Equals(other.Key)) { return string.Compare(Key, other.Key, StringComparison.CurrentCulture); }
            }

            if (!Count.Equals(other.Count)) { return Count.CompareTo(other.Count); }

            if (!(Sum == null && other.Sum == null)) {
                if (Sum == null) { return -1; }
                if (other.Sum == null) { return 1; }
                if (!Sum.Equals(other.Sum)) { return Sum.Value.CompareTo(other.Sum.Value); }
            }

            if (!(Duration == null && other.Duration == null)) {
                if (Duration == null) { return -1; }
                if (other.Duration == null) { return 1; }
                if (!Duration.Equals(other.Duration)) { return Duration.Value.CompareTo(other.Duration.Value); }
            }

            if (!(Segmentation == null && other.Segmentation == null)) {
                if (Segmentation == null) { return -1; }
                if (other.Segmentation == null) { return 1; }
                List<SegmentationItem> otherItems = other.Segmentation.segmentation;
                if (!Segmentation.segmentation.Count.Equals(otherItems.Count)) { return Segmentation.segmentation.Count.CompareTo(otherItems.Count); }

                foreach (SegmentationItem item in Segmentation.segmentation) {
                    SegmentationItem otherItem = otherItems.Find(candidate => candidate.Key == item.Key);
                    if (otherItem == null) { return -1; }
                    if (item.CompareTo(otherItem) != 0) { return item.CompareTo(otherItem); }
                }
            }

            if (!(Timestamp == null && other.Timestamp == null)) {
                if (Timestamp == null) { return -1; }
                if (other.Timestamp == null) { return 1; }
                if (!Timestamp.Equals(other.Timestamp)) { return Timestamp.Value.CompareTo(other.Timestamp.Value); }
            }

            return 0;
        }
    }
}
