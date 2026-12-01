using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.Serialization;
using CountlySDK.CountlyCommon.Entities;
using CountlySDK.Entities;

namespace CountlySDK.Helpers
{
    /// <summary>
    /// Decides which format stores the SDK's state. It holds no state of its own, so an application that keeps
    /// the XML format runs only the runtime check below and never loads the JSON storage.
    /// </summary>
    internal static class StorageFormat
    {
        /// <summary>
        /// Returns whether state must be stored as JSON: only where the runtime cannot generate code and
        /// DataContractSerializer cannot read the SDK's collections back, as in a Native AOT application.
        /// </summary>
        internal static bool UseJson()
        {
            return !IsDynamicCodeSupported() && !XmlCollectionsRoundTrip();
        }

        /// <summary>
        /// Returns whether the runtime can generate code. It is false in a Native AOT application, in an
        /// application that sets PublishAot, and on some ahead-of-time compiled mobile runtimes.
        /// </summary>
        internal static bool IsDynamicCodeSupported()
        {
            // RuntimeFeature.IsDynamicCodeSupported is not part of netstandard2.0, so it is read by name. A runtime
            // that cannot answer (no such property, or reflection metadata missing) keeps the XML format.
            try {
                Type runtimeFeature = Type.GetType("System.Runtime.CompilerServices.RuntimeFeature");
                PropertyInfo property = runtimeFeature?.GetProperty("IsDynamicCodeSupported", BindingFlags.Public | BindingFlags.Static);
                object value = property?.GetValue(null);
                return !(value is bool supported) || supported;
            } catch (Exception) {
                return true;
            }
        }

        /// <summary>
        /// Returns whether the XML format reads the SDK's stored collections back. Some runtimes that cannot
        /// generate code read XML correctly, while Native AOT writes collections it cannot read again.
        /// </summary>
        internal static bool XmlCollectionsRoundTrip()
        {
            try {
                List<CountlyEvent> events = new List<CountlyEvent> { new CountlyEvent("probe", 1, null, null, null, 0) };
                Queue<StoredRequest> requests = new Queue<StoredRequest>();
                requests.Enqueue(new StoredRequest("probe"));

                List<CountlyEvent> readEvents = XmlRoundTrip(events);
                Queue<StoredRequest> readRequests = XmlRoundTrip(requests);
                return readEvents != null && readEvents.Count == 1 && readEvents[0].Key == "probe"
                    && readRequests != null && readRequests.Count == 1 && readRequests.Peek().Request == "probe";
            } catch (Exception) {
                return false;
            }
        }

        /// <summary>
        /// Writes a value with DataContractSerializer to memory and reads it back.
        /// </summary>
        private static T XmlRoundTrip<T>(T value) where T : class
        {
            DataContractSerializer serializer = new DataContractSerializer(typeof(T));
            using (MemoryStream stream = new MemoryStream()) {
                serializer.WriteObject(stream, value);
                stream.Position = 0;
                return serializer.ReadObject(stream) as T;
            }
        }
    }
}
