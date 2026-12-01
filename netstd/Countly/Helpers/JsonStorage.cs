using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.Serialization;
using CountlySDK.CountlyCommon.Entities;
using CountlySDK.Entities;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Newtonsoft.Json.Serialization;

namespace CountlySDK.Helpers
{
    /// <summary>
    /// The JSON storage format that is used where the runtime cannot generate code, such as a Native AOT
    /// application. Everywhere else the SDK keeps storing XML.
    /// </summary>
    internal static class JsonStorage
    {
        /// <summary>
        /// Serializer settings for stored SDK state: the members the XML format keeps, strings kept exactly as
        /// stored (no date parsing), and keys starting with "$" kept as data instead of read as metadata.
        /// </summary>
        internal static readonly JsonSerializerSettings Settings = new JsonSerializerSettings {
            ContractResolver = new StorageContractResolver(),
            DateParseHandling = DateParseHandling.None,
            MetadataPropertyHandling = MetadataPropertyHandling.Ignore,
            Converters = { new SessionEventConverter() },
        };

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

        /// <summary>
        /// Writes a value as JSON with the storage settings only, so the host application's
        /// JsonConvert.DefaultSettings never change the stored format.
        /// </summary>
        internal static string Serialize(object value)
        {
            using (StringWriter writer = new StringWriter(CultureInfo.InvariantCulture)) {
                JsonSerializer.Create(Settings).Serialize(writer, value);
                return writer.ToString();
            }
        }

        /// <summary>
        /// Reads one stored value with the storage settings only.
        /// </summary>
        internal static T Deserialize<T>(string json)
        {
            using (JsonTextReader reader = CreateReader(json)) {
                return JsonSerializer.Create(Settings).Deserialize<T>(reader);
            }
        }

        /// <summary>
        /// Reads a stored JSON array item by item, because a Native AOT runtime cannot construct the generic
        /// collection type through reflection. Items that cannot be read are skipped and counted.
        /// </summary>
        internal static List<T> DeserializeItems<T>(string json, out int skipped)
        {
            JsonSerializer serializer = JsonSerializer.Create(Settings);
            JArray array;
            using (JsonTextReader reader = CreateReader(json)) {
                array = JArray.Load(reader);
            }

            List<T> items = new List<T>();
            skipped = 0;
            foreach (JToken token in array) {
                try {
                    items.Add(token.ToObject<T>(serializer));
                } catch (Exception) {
                    skipped++;
                }
            }
            return items;
        }

        /// <summary>
        /// Creates a reader that keeps date-like strings as strings.
        /// </summary>
        private static JsonTextReader CreateReader(string json)
        {
            return new JsonTextReader(new StringReader(json)) { DateParseHandling = DateParseHandling.None };
        }

        /// <summary>
        /// Keeps the members the XML format keeps. A [DataMember] marked [JsonIgnore] to keep it out of request
        /// payloads is still stored when its type is simple, such as the flag for unsent user details.
        /// </summary>
        private sealed class StorageContractResolver : DefaultContractResolver
        {
            /// <summary>
            /// Creates the property and stores simple [DataMember] members even when they are hidden from payloads.
            /// </summary>
            protected override JsonProperty CreateProperty(MemberInfo member, MemberSerialization memberSerialization)
            {
                JsonProperty property = base.CreateProperty(member, memberSerialization);
                bool isDataMember = member.GetCustomAttribute<DataMemberAttribute>() != null;
                Type type = property.PropertyType;
                if (property.Ignored && isDataMember && type != null && (type.IsPrimitive || type == typeof(string))) {
                    property.Ignored = false;
                }
                return property;
            }
        }

        /// <summary>
        /// Stores a session request with its kind, so a stored list of sessions reads back as the same
        /// session types without type names in the file.
        /// </summary>
        private sealed class SessionEventConverter : JsonConverter<SessionEvent>
        {
            /// <summary>
            /// Writes the session kind and its request content.
            /// </summary>
            public override void WriteJson(JsonWriter writer, SessionEvent value, JsonSerializer serializer)
            {
                if (value == null) {
                    writer.WriteNull();
                    return;
                }
                writer.WriteStartObject();
                writer.WritePropertyName("kind");
                writer.WriteValue(KindOf(value));
                writer.WritePropertyName("content");
                writer.WriteValue(value.Content);
                writer.WriteEndObject();
            }

            /// <summary>
            /// Reads a stored session, and rejects a kind the SDK does not know.
            /// </summary>
            public override SessionEvent ReadJson(JsonReader reader, Type objectType, SessionEvent existingValue, bool hasExistingValue, JsonSerializer serializer)
            {
                if (reader.TokenType == JsonToken.Null) {
                    return null;
                }

                JObject stored = JObject.Load(reader);
                SessionEvent session = Create((string)stored["kind"]);
                session.Content = (string)stored["content"];
                return session;
            }

            /// <summary>
            /// Returns the stored name of a session's kind.
            /// </summary>
            private static string KindOf(SessionEvent session)
            {
                if (session is BeginSession) {
                    return "begin";
                }
                if (session is UpdateSession) {
                    return "update";
                }
                if (session is EndSession) {
                    return "end";
                }
                throw new JsonSerializationException("Unknown session type: " + session.GetType().Name);
            }

            /// <summary>
            /// Creates an empty session of the stored kind.
            /// </summary>
            private static SessionEvent Create(string kind)
            {
                switch (kind) {
                    case "begin":
                        return new BeginSession();
                    case "update":
                        return new UpdateSession();
                    case "end":
                        return new EndSession();
                    default:
                        throw new JsonSerializationException("Unknown stored session kind: " + kind);
                }
            }
        }
    }
}
