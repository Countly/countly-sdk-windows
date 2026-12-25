using System;
using System.Collections.Generic;
using System.IO;
using System.IO.IsolatedStorage;
using System.Text;
using CountlySDK;
using CountlySDK.CountlyCommon;
using CountlySDK.CountlyCommon.Entities;
using CountlySDK.CountlyCommon.Helpers;
using CountlySDK.Entities;
using CountlySDK.Entities.EntityBase;
using CountlySDK.Helpers;
using Newtonsoft.Json;
using Xunit;

namespace CountlyTest_461
{
    /// <summary>
    /// The JSON storage format that applications without dynamic code (Native AOT) use, exercised on a JIT
    /// runtime with private Storage instances. The shared Storage.Instance is left alone so other test classes keep XML.
    /// </summary>
    public class JsonStorageTests : IDisposable
    {
        private static readonly string[] StoredNames = {
            "events.xml", "sessions.xml", "exceptions.xml", "userdetails.xml", "storedRequests.xml", "device.xml", "server_config.xml"
        };

        private readonly string folder = "json-storage-" + Guid.NewGuid().ToString("N");
        private readonly Storage storage;

        /// <summary>
        /// Creates a JSON-format storage in a folder of its own.
        /// </summary>
        public JsonStorageTests()
        {
            storage = new Storage { sdkFolder = folder, useJsonStorage = true };
        }

        /// <summary>
        /// Deletes every file the test may have written, which also proves DeleteFile removes both formats.
        /// </summary>
        public void Dispose()
        {
            foreach (string name in StoredNames) {
                storage.DeleteFile(name).Wait();
                Assert.False(PhysicalFileExists(name), name + " is deleted");
                Assert.False(PhysicalFileExists(Path.ChangeExtension(name, ".json")), name + " is deleted as JSON");
            }
        }

        /// <summary>
        /// Every type the SDK persists is written as JSON to a ".json" file and reads back with the same values,
        /// including every session kind and the unsent-changes flag of user details.
        /// </summary>
        [Fact]
        public void JsonStorage_RoundTripsEveryStoredType()
        {
            Queue<StoredRequest> requests = new Queue<StoredRequest>();
            requests.Enqueue(new StoredRequest("app_key=a&device_id=d&begin_session=1"));
            requests.Enqueue(new StoredRequest("app_key=a&old_device_id=x", true));
            Assert.True(storage.SaveToFile<Queue<StoredRequest>>("storedRequests.xml", requests).Result);

            Segmentation segmentation = new Segmentation();
            segmentation.Add("source", "test");
            segmentation.Add("level", 3);
            segmentation.Add("dates", new[] { "2024-05-01T10:00:00.10Z" });
            List<CountlyEvent> events = new List<CountlyEvent> {
                new CountlyEvent("with_segmentation", 3, 4.5, 1.5, segmentation, 1700000000000),
                new CountlyEvent("without_segmentation", 1, null, null, null, 1700000000001),
            };
            Assert.True(storage.SaveToFile<List<CountlyEvent>>("events.xml", events).Result);

            List<SessionEvent> sessions = new List<SessionEvent> {
                new BeginSession { Content = "begin_session=1" },
                new UpdateSession { Content = "session_duration=60" },
                new EndSession { Content = "end_session=1" },
            };
            Assert.True(storage.SaveToFile<List<SessionEvent>>("sessions.xml", sessions).Result);

            List<ExceptionEvent> exceptions = new List<ExceptionEvent> { new ExceptionEvent { Name = "error", Error = "stack", OS = "Windows" } };
            Assert.True(storage.SaveToFile<List<ExceptionEvent>>("exceptions.xml", exceptions).Result);

            Assert.True(storage.SaveToFile<DeviceId>("device.xml", new DeviceId("device-1", DeviceBase.DeviceIdMethodInternal.developerSupplied)).Result);

            CountlyUserDetails details = new CountlyUserDetails { Name = "Tester", Email = "tester@example.com" };
            details.Custom.Add("plan", "free");
            details.Custom.Add("age", 30);
            details.isChanged = true;
            Assert.True(storage.SaveToFile<CountlyUserDetails>("userdetails.xml", details).Result);

            Assert.True(storage.SaveToFile<ServerConfigEntity>("server_config.xml", new ServerConfigEntity { Json = "{\"c\":{}}" }).Result);

            Queue<StoredRequest> loadedRequests = storage.LoadQueueFromFile<StoredRequest>("storedRequests.xml").Result;
            Assert.Equal(2, loadedRequests.Count);
            StoredRequest first = loadedRequests.Dequeue();
            StoredRequest second = loadedRequests.Dequeue();
            Assert.Equal("app_key=a&device_id=d&begin_session=1", first.Request);
            Assert.False(first.IdMerge);
            Assert.True(second.IdMerge);

            List<CountlyEvent> loadedEvents = storage.LoadListFromFile<CountlyEvent>("events.xml").Result;
            Assert.Equal(2, loadedEvents.Count);
            Assert.Equal("with_segmentation", loadedEvents[0].Key);
            Assert.Equal(3, loadedEvents[0].Count);
            Assert.Equal(4.5, loadedEvents[0].Sum);
            Assert.Equal(1.5, loadedEvents[0].Duration);
            Assert.Equal(1700000000000, loadedEvents[0].Timestamp);
            Assert.Equal("{\"source\":\"test\",\"level\":3,\"dates\":[\"2024-05-01T10:00:00.10Z\"]}", RequestHelper.Json(loadedEvents[0].segmentation));
            Assert.Equal("without_segmentation", loadedEvents[1].Key);
            Assert.Null(loadedEvents[1].Segmentation);

            List<SessionEvent> loadedSessions = storage.LoadListFromFile<SessionEvent>("sessions.xml").Result;
            Assert.Equal(3, loadedSessions.Count);
            Assert.Equal("begin_session=1", Assert.IsType<BeginSession>(loadedSessions[0]).Content);
            Assert.Equal("session_duration=60", Assert.IsType<UpdateSession>(loadedSessions[1]).Content);
            Assert.Equal("end_session=1", Assert.IsType<EndSession>(loadedSessions[2]).Content);

            ExceptionEvent loadedException = Assert.Single(storage.LoadListFromFile<ExceptionEvent>("exceptions.xml").Result);
            Assert.Equal("error", loadedException.Name);
            Assert.Equal("stack", loadedException.Error);

            DeviceId loadedDevice = storage.LoadFromFile<DeviceId>("device.xml").Result;
            Assert.Equal("device-1", loadedDevice.deviceId);
            Assert.Equal(DeviceBase.DeviceIdMethodInternal.developerSupplied, loadedDevice.deviceIdMethod);

            CountlyUserDetails loadedDetails = storage.LoadFromFile<CountlyUserDetails>("userdetails.xml").Result;
            Assert.Equal("Tester", loadedDetails.Name);
            Assert.Equal("tester@example.com", loadedDetails.Email);
            Assert.Equal("{\"plan\":\"free\",\"age\":30}", loadedDetails.Custom.ToJson().ToString(Formatting.None));
            Assert.True(loadedDetails.isChanged);

            Assert.Equal("{\"c\":{}}", storage.LoadFromFile<ServerConfigEntity>("server_config.xml").Result.Json);

            foreach (string name in StoredNames) {
                Assert.True(PhysicalFileExists(Path.ChangeExtension(name, ".json")), name + " is stored as JSON");
                Assert.False(PhysicalFileExists(name), name + " is not stored as XML");
            }
        }

        /// <summary>
        /// Stored text reads back exactly: date-like strings are not reformatted, keys that start with "$" are
        /// data and not JSON metadata, and the host application's JsonConvert.DefaultSettings change nothing.
        /// </summary>
        [Fact]
        public void JsonStorage_KeepsStoredTextExactly()
        {
            Func<JsonSerializerSettings> hostDefaults = JsonConvert.DefaultSettings;
            JsonConvert.DefaultSettings = () => new JsonSerializerSettings {
                PreserveReferencesHandling = PreserveReferencesHandling.All,
                TypeNameHandling = TypeNameHandling.All,
                DateFormatString = "yyyy",
            };
            try {
                Segmentation segmentation = new Segmentation();
                segmentation.Add("$id", "kept-id");
                segmentation.Add("purchased_at", "2024-05-01T10:00:00.1234567Z");
                List<CountlyEvent> events = new List<CountlyEvent> { new CountlyEvent("purchase", 1, null, null, segmentation, 1700000000000) };
                Assert.True(storage.SaveToFile<List<CountlyEvent>>("events.xml", events).Result);

                List<ExceptionEvent> exceptions = new List<ExceptionEvent> {
                    new ExceptionEvent { Name = "error", Custom = new Dictionary<string, string> { { "$type", "kept-type" }, { "build_time", "2024-01-15T10:30:00+05:00" } } }
                };
                Assert.True(storage.SaveToFile<List<ExceptionEvent>>("exceptions.xml", exceptions).Result);

                CountlyUserDetails details = new CountlyUserDetails { Name = "Tester" };
                details.Custom.Add("$ref", "kept-ref");
                details.Custom.Add("signed_up", "2023-12-31T23:59:59Z");
                Assert.True(storage.SaveToFile<CountlyUserDetails>("userdetails.xml", details).Result);

                CountlyEvent loadedEvent = Assert.Single(storage.LoadListFromFile<CountlyEvent>("events.xml").Result);
                Assert.Equal("kept-id", (string)loadedEvent.segmentation["$id"]);
                Assert.Equal("2024-05-01T10:00:00.1234567Z", (string)loadedEvent.segmentation["purchased_at"]);

                ExceptionEvent loadedException = Assert.Single(storage.LoadListFromFile<ExceptionEvent>("exceptions.xml").Result);
                Assert.Equal("kept-type", loadedException.Custom["$type"]);
                Assert.Equal("2024-01-15T10:30:00+05:00", loadedException.Custom["build_time"]);

                CountlyUserDetails loadedDetails = storage.LoadFromFile<CountlyUserDetails>("userdetails.xml").Result;
                Assert.Equal("kept-ref", loadedDetails.Custom["$ref"]);
                Assert.Equal("2023-12-31T23:59:59Z", loadedDetails.Custom["signed_up"]);
            } finally {
                JsonConvert.DefaultSettings = hostDefaults;
            }
        }

        /// <summary>
        /// A JSON-format storage moves the XML files an earlier SDK version wrote to JSON on the first load,
        /// so an upgraded application keeps its device ID, queued requests, events, sessions and user details.
        /// </summary>
        [Fact]
        public void JsonStorage_MovesEarlierXmlFilesToJson()
        {
            Storage earlierVersion = new Storage { sdkFolder = folder, useJsonStorage = false };

            Queue<StoredRequest> requests = new Queue<StoredRequest>();
            requests.Enqueue(new StoredRequest("app_key=a&begin_session=1"));
            Assert.True(earlierVersion.SaveToFile<Queue<StoredRequest>>("storedRequests.xml", requests).Result);
            List<CountlyEvent> events = new List<CountlyEvent> { new CountlyEvent("queued_event", 2, null, null, null, 1700000000000) };
            Assert.True(earlierVersion.SaveToFile<List<CountlyEvent>>("events.xml", events).Result);
            List<SessionEvent> sessions = new List<SessionEvent> { new EndSession { Content = "end_session=1" } };
            Assert.True(earlierVersion.SaveToFile<List<SessionEvent>>("sessions.xml", sessions).Result);
            Assert.True(earlierVersion.SaveToFile<DeviceId>("device.xml", new DeviceId("device-from-xml", DeviceBase.DeviceIdMethodInternal.windowsGUID)).Result);
            Assert.True(earlierVersion.SaveToFile<CountlyUserDetails>("userdetails.xml", new CountlyUserDetails { Name = "From XML" }).Result);

            Assert.Equal("app_key=a&begin_session=1", Assert.Single(storage.LoadQueueFromFile<StoredRequest>("storedRequests.xml").Result).Request);
            Assert.Equal("queued_event", Assert.Single(storage.LoadListFromFile<CountlyEvent>("events.xml").Result).Key);
            Assert.Equal("end_session=1", Assert.IsType<EndSession>(Assert.Single(storage.LoadListFromFile<SessionEvent>("sessions.xml").Result)).Content);
            Assert.Equal("device-from-xml", storage.LoadFromFile<DeviceId>("device.xml").Result.deviceId);
            Assert.Equal("From XML", storage.LoadFromFile<CountlyUserDetails>("userdetails.xml").Result.Name);

            foreach (string name in new[] { "storedRequests.xml", "events.xml", "sessions.xml", "device.xml", "userdetails.xml" }) {
                Assert.True(PhysicalFileExists(Path.ChangeExtension(name, ".json")), name + " is moved to JSON");
                Assert.False(PhysicalFileExists(name), name + " is removed after the move");
            }

            Assert.Equal("device-from-xml", storage.LoadFromFile<DeviceId>("device.xml").Result.deviceId);
        }

        /// <summary>
        /// A device ID stored in the oldest format, a plain XML string, is also moved to JSON.
        /// </summary>
        [Fact]
        public void JsonStorage_MovesOldestStringDeviceId()
        {
            Storage earlierVersion = new Storage { sdkFolder = folder, useJsonStorage = false };
            Assert.True(earlierVersion.SaveToFile<string>("device.xml", "device-as-string").Result);

            Assert.Null(storage.LoadFromFile<DeviceId>("device.xml").Result);
            Assert.Equal("device-as-string", storage.LoadFromFile<string>("device.xml").Result);
            Assert.True(PhysicalFileExists("device.json"));
            Assert.False(PhysicalFileExists("device.xml"));
        }

        /// <summary>
        /// A storage created on a JIT runtime keeps the XML format, so existing applications read the files
        /// earlier SDK versions wrote.
        /// </summary>
        [Fact]
        public void XmlStorage_StaysTheFormatOnJit()
        {
            Storage xmlStorage = new Storage { sdkFolder = folder };
            Assert.False(xmlStorage.useJsonStorage);

            List<CountlyEvent> events = new List<CountlyEvent> { new CountlyEvent("xml_event", 2, null, null, null, 1700000000000) };
            Assert.True(xmlStorage.SaveToFile<List<CountlyEvent>>("events.xml", events).Result);

            Assert.True(PhysicalFileExists("events.xml"));
            Assert.False(PhysicalFileExists("events.json"));
            CountlyEvent loaded = Assert.Single(xmlStorage.LoadListFromFile<CountlyEvent>("events.xml").Result);
            Assert.Equal("xml_event", loaded.Key);
            Assert.Equal(2, loaded.Count);

            Queue<StoredRequest> requests = new Queue<StoredRequest>();
            requests.Enqueue(new StoredRequest("app_key=a"));
            Assert.True(xmlStorage.SaveToFile<Queue<StoredRequest>>("storedRequests.xml", requests).Result);
            Assert.Equal("app_key=a", Assert.Single(xmlStorage.LoadQueueFromFile<StoredRequest>("storedRequests.xml").Result).Request);
        }

        /// <summary>
        /// An unreadable item is skipped without losing the rest of the list, an unknown session kind or a type
        /// name in the file is never instantiated, and a damaged, empty or missing file reads as null.
        /// </summary>
        [Fact]
        public void JsonStorage_SkipsUnreadableItemsAndUnknownKinds()
        {
            WriteRaw("events.json", "[{\"key\":\"first\",\"count\":1},{\"key\":\"broken\",\"count\":\"not a number\"},{\"key\":\"third\",\"count\":3}]");
            List<CountlyEvent> events = storage.LoadListFromFile<CountlyEvent>("events.xml").Result;
            Assert.Equal(2, events.Count);
            Assert.Equal("first", events[0].Key);
            Assert.Equal("third", events[1].Key);

            WriteRaw("sessions.json", "[{\"$type\":\"System.IO.DirectoryInfo, System.IO.FileSystem\",\"OriginalPath\":\".\"},"
                + "{\"kind\":\"unknown\",\"content\":\"dropped\"},{\"kind\":\"end\",\"content\":\"kept\"}]");
            List<SessionEvent> sessions = storage.LoadListFromFile<SessionEvent>("sessions.xml").Result;
            Assert.Equal("kept", Assert.IsType<EndSession>(Assert.Single(sessions)).Content);

            WriteRaw("storedRequests.json", "this is not JSON");
            Assert.Null(storage.LoadQueueFromFile<StoredRequest>("storedRequests.xml").Result);

            WriteRaw("device.json", "  ");
            Assert.Null(storage.LoadFromFile<DeviceId>("device.xml").Result);

            Assert.Null(storage.LoadListFromFile<ExceptionEvent>("exceptions.xml").Result);
            Assert.Null(storage.LoadFromFile<CountlyUserDetails>("userdetails.xml").Result);
        }

        /// <summary>
        /// Returns whether the file exists in the test's storage folder under exactly this name.
        /// </summary>
        private bool PhysicalFileExists(string name)
        {
            return storage.isolatedStorage.FileExists(Path.Combine(folder, name));
        }

        /// <summary>
        /// Writes text to a file of the test's storage folder, bypassing the SDK.
        /// </summary>
        private void WriteRaw(string name, string content)
        {
            IsolatedStorageFile store = storage.isolatedStorage;
            if (!store.DirectoryExists(folder)) {
                store.CreateDirectory(folder);
            }
            using (IsolatedStorageFileStream file = store.OpenFile(Path.Combine(folder, name), FileMode.Create, FileAccess.Write)) {
                byte[] bytes = Encoding.UTF8.GetBytes(content);
                file.Write(bytes, 0, bytes.Length);
            }
        }
    }
}
