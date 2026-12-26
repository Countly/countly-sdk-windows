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
using System.Linq;
using System.Runtime.Serialization;
using CountlySDK.Helpers;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using static CountlySDK.CountlyCommon.CountlyBase;

namespace CountlySDK.Entities
{
    /// <summary>
    /// Holds a dictionary of custom info values
    /// </summary>
    [DataContractAttribute]
    public class CustomInfo : IComparable<CustomInfo>
    {
        internal delegate void CollectionChangedEventHandler();

        /// <summary>
        /// Raised when collection is changed
        /// </summary>
        internal event CollectionChangedEventHandler CollectionChanged;

        [DataMemberAttribute]
        internal List<CustomInfoItem> items { get; set; }

        [JsonIgnore]
        protected object sync = new object();

        /// <summary>
        /// Adds new custom item
        /// </summary>
        /// <param name="Name">item name</param>
        /// <param name="Value">item value</param>
        public void Add(string Name, string Value)
        {
            Add(Name, Value, false);
        }

        /// <summary>
        /// Adds new custom item
        /// </summary>
        /// <param name="Name">item name</param>
        /// <param name="Value">item value, a whole number</param>
        public void Add(string Name, long Value)
        {
            Add(Name, JsonConvert.ToString(Value), true);
        }

        /// <summary>
        /// Adds new custom item
        /// </summary>
        /// <param name="Name">item name</param>
        /// <param name="Value">item value, a number. One that is not finite is ignored</param>
        public void Add(string Name, double Value)
        {
            if (double.IsNaN(Value) || double.IsInfinity(Value)) {
                UtilityHelper.CountlyLogging("[CustomInfo] Add, the value of [" + Name + "] is not a finite number, ignoring", LogLevel.WARNING);
                return;
            }
            Add(Name, JsonConvert.ToString(Value), true);
        }

        /// <summary>
        /// Adds new custom item
        /// </summary>
        /// <param name="Name">item name</param>
        /// <param name="Value">item value</param>
        public void Add(string Name, bool Value)
        {
            Add(Name, JsonConvert.ToString(Value), true);
        }

        /// <summary>
        /// Adds an item or replaces the one with the same name. Text that is null removes the item
        /// </summary>
        /// <param name="name">item name</param>
        /// <param name="value">text, or the JSON of a number or a boolean</param>
        /// <param name="isJson">whether the value is JSON</param>
        internal void Add(string name, string value, bool isJson)
        {
            if (string.IsNullOrEmpty(name)) {
                UtilityHelper.CountlyLogging("[CustomInfo] Add, the item name is null or empty, ignoring", LogLevel.WARNING);
                return;
            }

            if (this[name] != null) {
                Remove(name);
            }

            if (value != null) {
                lock (sync) {
                    items.Add(new CustomInfoItem(name, value) { IsJson = isJson });
                }
            }

            CollectionChanged?.Invoke();
        }

        /// <summary>
        /// Returns a copy of the list of items, without those that an earlier version stored without a name
        /// </summary>
        internal List<CustomInfoItem> CopyItems()
        {
            lock (sync) {
                return items.Where(item => item.Name != null).ToList();
            }
        }

        /// <summary>
        /// Returns the items as the JSON object of a request, null when there are none
        /// </summary>
        internal JObject ToJson()
        {
            List<CustomInfoItem> copy = CopyItems();
            if (copy.Count == 0) {
                return null;
            }

            JObject json = new JObject();
            foreach (CustomInfoItem item in copy) {
                json[item.Name] = item.IsJson ? new JRaw(item.Value) : new JValue(item.Value);
            }
            return json;
        }

        /// <summary>
        /// Removes custom item
        /// </summary>
        /// <param name="Name">item name</param>
        public void Remove(string Name)
        {
            CustomInfoItem customInfoItem;
            lock (sync) {
                customInfoItem = items.FirstOrDefault(c => c.Name == Name);
                if (customInfoItem != null) {
                    items.Remove(customInfoItem);
                }
            }

            if (customInfoItem != null) {
                CollectionChanged?.Invoke();
            }
        }

        /// <summary>
        /// Clears items collection
        /// </summary>
        public void Clear()
        {
            lock (sync) {
                items.Clear();
            }

            CollectionChanged?.Invoke();
        }

        /// <summary>
        /// Gets or sets item value based on provided item name
        /// </summary>
        /// <param name="name">item name</param>
        /// <returns>item value</returns>
        public string this[string name]
        {
            get {
                CustomInfoItem customInfoItem;
                lock (sync) {
                    customInfoItem = items.FirstOrDefault(c => c.Name == name);
                }

                if (customInfoItem != null) {
                    return customInfoItem.Value;
                } else {
                    return null;
                }
            }
            set {
                Add(name, value);
            }
        }

        /// <summary>
        /// Needed for JSON deserialization
        /// </summary>
        public CustomInfo()
        {
            lock (sync) {
                items = new List<CustomInfoItem>();
            }
        }

        /// <summary>
        /// Returns items as key/value dictionary pairs
        /// </summary>
        /// <returns></returns>
        internal Dictionary<string, string> ToDictionary()
        {
            lock (sync) {
                if (items.Count == 0) {
                    return null;
                }
            }

            Dictionary<string, string> dictionary = new Dictionary<string, string>();

            lock (sync) {
                foreach (CustomInfoItem item in items) {
                    //earlier versions could store an item without a name
                    if (item.Name != null) {
                        dictionary[item.Name] = item.Value;
                    }
                }
            }

            return dictionary;
        }

        public int CompareTo(CustomInfo other)
        {
            if (items == null && other.items == null) {
                return 0;
            }

            if (items == null) { return -1; }
            if (other.items == null) { return 1; }

            if (!items.Count.Equals(other.items.Count)) {
                return items.Count.CompareTo(other.items.Count);
            }

            for (int a = 0; a < items.Count; a++) {
                CustomInfoItem cii1 = items[a];
                CustomInfoItem cii2 = other.items[a];

                if (!cii1.Equals(cii2)) {
                    return cii1.CompareTo(cii2);
                }
            }

            return 0;
        }
    }
}
