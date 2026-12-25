using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.Serialization;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.UI.WebControls;
using CountlySDK;
using CountlySDK.CountlyCommon;
using CountlySDK.CountlyCommon.Entities;
using CountlySDK.Entities;
using CountlySDK.Entities.EntityBase;
using CountlySDK.Helpers;
using Newtonsoft.Json;
using Xunit;
using static CountlySDK.CountlyCommon.CountlyBase;
using static CountlySDK.Helpers.TimeHelper;

namespace TestProject_common
{
    internal class TestHelper
    {
        public const String testDataLocation = "..\\..\\..\\..\\countlyCommon\\TestingRelated\\TestContent";

        //list of generic string values
        public static String[] v = new string[] { "123", "234", "345", "a", "b", "c", "d", "e", "f", "t", "u", "p", "s", "g", "1t", "1u", "1p", "12s", "12g", "12t", "1u2", "12p", "122", "12g" };
        public static int[] iv = new int[] { 12, 23, 34, 45, 56, 67, 52, 23, 76, 975, 3345 };
        public static bool[] bv = new bool[] { true, false };
        public static long[] lv = new long[] { 23, 345, 543, 76, 87, 3245, 3543, 9780, 43534, 123, 5634 };
        public static double[] dv = new double[] { 123.43, 456.43, 678.543, 456.23, 765.34, 3.232323, 7.5345435, 878.5452, 98.00496, 35.15766 };

        public static string[] locales = new string[] { "pt-BR", "en-US", "nl-NL", "fr-CA", "de-DE", "th-TH", "ja-JP" };

        public static string APP_KEY = "APP_KEY";
        public static string SERVER_URL = "https://domin.com";
        public static string APP_VERSION = "1.0";
        public static string DEVICE_ID = "TEST_DEVICE_ID";
        public static string SDK_VERSION = "26.12.0";


        public static BeginSession CreateBeginSession(int indexData, int indexMetrics, TimeInstant timeInstant)
        {
            Metrics m = CreateMetrics(indexMetrics);
            DeviceId dId = new DeviceId(v[indexData + 1], DeviceBase.DeviceIdMethodInternal.developerSupplied);
            BeginSession bs = new BeginSession(v[indexData + 0], dId, v[indexData + 2], m, v[indexData + 3], timeInstant);
            return bs;
        }

        public static EndSession CreateEndSession(int index, TimeInstant timeInstant)
        {
            DeviceId dId = new DeviceId(v[index + 1], DeviceBase.DeviceIdMethodInternal.developerSupplied);
            EndSession es = new EndSession(v[index + 0], dId, v[index + 2], v[index + 3], timeInstant);
            return es;
        }

        public static UpdateSession CreateUpdateSession(int indexData, int indexDuration, TimeInstant timeInstant)
        {
            DeviceId dId = new DeviceId(v[indexData + 1], DeviceBase.DeviceIdMethodInternal.developerSupplied);
            UpdateSession us = new UpdateSession(v[indexData + 0], dId, iv[indexDuration], v[indexData + 2], v[indexData + 3], timeInstant);
            return us;
        }

        public static CustomInfoItem CreateCustomInfoItem(int index)
        {
            CustomInfoItem cii = new CustomInfoItem(v[index], v[index + 1]);
            return cii;
        }

        public static CustomInfo CreateCustomInfo(int index)
        {
            CustomInfo ci = new CustomInfo();
            ci.Add(v[index + 0], v[index + 1]);
            ci.Add(v[index + 2], v[index + 3]);
            return ci;
        }

        public static CountlyUserDetails CreateCountlyUserDetails(int indexData, int indexCustomInfo)
        {
            CountlyUserDetails cud = new CountlyUserDetails();
            PopulateCountlyUserDetails(cud, indexData, indexCustomInfo);

            return cud;
        }

        public static void PopulateCountlyUserDetails(CountlyUserDetails cud, int indexData, int indexCustomInfo)
        {
            cud.BirthYear = iv[indexData];
            cud.Custom.Add(v[indexData + 0], v[indexData + 1]);
            cud.Custom.Add(v[indexData + 2], v[indexData + 3]);
            cud.Email = v[indexData + 4];
            cud.Gender = v[indexData + 5];
            cud.Username = v[indexData + 6];
            cud.Phone = v[indexData + 7];
            cud.Organization = v[indexData + 8];
            cud.Name = v[indexData + 9];
            cud.Picture = v[indexData + 10];

            CustomInfo cui = CreateCustomInfo(indexCustomInfo);
            cud.Custom = cui;
        }

        public static DeviceId CreateDeviceId(int index, int indexIdMethod)
        {
            DeviceBase.DeviceIdMethodInternal method;
            indexIdMethod = indexIdMethod % 6;
            switch (indexIdMethod) {
                case 0:
                    method = DeviceBase.DeviceIdMethodInternal.none;
                    break;
                case 1:
                    method = DeviceBase.DeviceIdMethodInternal.cpuId;
                    break;
                case 2:
                    method = DeviceBase.DeviceIdMethodInternal.windowsGUID;
                    break;
                case 3:
                    method = DeviceBase.DeviceIdMethodInternal.winHardwareToken;
                    break;
                case 4:
                    method = DeviceBase.DeviceIdMethodInternal.multipleWindowsFields;
                    break;
                case 5:
                    method = DeviceBase.DeviceIdMethodInternal.developerSupplied;
                    break;
                default:
                    method = DeviceBase.DeviceIdMethodInternal.none;
                    break;
            }

            DeviceId did = new DeviceId(v[index], method);
            return did;
        }

        public static ExceptionEvent CreateExceptionEvent(int index)
        {
            TimeSpan ts = new TimeSpan(iv[index], iv[index + 1], iv[index + 2], iv[index + 3]);
            ExceptionEvent ee = new ExceptionEvent();
            ee.AppVersion = v[index];

            Dictionary<String, String> cust = new Dictionary<string, string>();
            cust.Add(v[index + 1], v[index + 2]);
            cust.Add(v[index + 3], v[index + 4]);

            ee.Custom = cust;
            ee.Device = v[index + 5];
            ee.Error = v[index + 6];
            ee.Logs = v[index + 7];
            ee.Manufacture = v[index + 8];
            ee.Name = v[index + 9];
            ee.NonFatal = bv[index % 2];
            ee.Online = bv[(index + 1) % 2];
            ee.Orientation = v[index + 10];
            ee.OS = v[index + 11];
            ee.OSVersion = v[index + 12];
            ee.RamCurrent = lv[index];
            ee.RamTotal = lv[index + 1];
            ee.Resolution = v[index + 13];
            ee.Run = lv[index + 2];

            return ee;
        }

        public static Metrics CreateMetrics(int index)
        {
            String locale = locales[index % locales.Length];
            Metrics m = new Metrics(v[index], v[index + 1], v[index + 2], v[index + 3], v[index + 4], v[index + 5], locale);//todo, fix locale

            return m;
        }

        public static SegmentationItem CreateSegmentationItem(int index)
        {
            SegmentationItem si = new SegmentationItem(v[index], v[index + 1]);
            return si;
        }

        public static Segmentation CreateSegmentation(int index)
        {
            Segmentation se = new Segmentation();
            se.Add(v[index], v[index + 1]);
            se.Add(v[index + 2], v[index + 3]);
            return se;
        }

        public static CountlyEvent CreateCountlyEvent(int index)
        {
            Segmentation se = CreateSegmentation(index);
            CountlyEvent ce = new CountlyEvent(v[index], iv[index], dv[index], dv[index + 1], se, 234343);

            Dictionary<String, String> cust = new Dictionary<string, string>();
            cust.Add(v[index + 1], v[index + 2]);
            cust.Add(v[index + 3], v[index + 4]);

            return ce;
        }

        public static StoredRequest CreateStoredRequest(int index)
        {
            StoredRequest br = new StoredRequest(v[index]);
            return br;
        }

        public static List<CountlyEvent> CreateListEvents(int count)
        {
            List<CountlyEvent> eventList = new List<CountlyEvent>();

            for (int a = 0; a < count; a++) {
                CountlyEvent ce = TestHelper.CreateCountlyEvent(a % 5);
                eventList.Add(ce);
            }

            return eventList;
        }

        public static List<ExceptionEvent> CreateListExceptions(int count)
        {
            List<ExceptionEvent> exceptionList = new List<ExceptionEvent>();

            for (int a = 0; a < count; a++) {
                ExceptionEvent ce = TestHelper.CreateExceptionEvent(a % 5);
                exceptionList.Add(ce);
            }

            return exceptionList;
        }

        public static List<SessionEvent> CreateListSessions(int count)
        {
            TimeHelper timeHelper = new TimeHelper();
            List<SessionEvent> sessionList = new List<SessionEvent>();

            for (int a = 0; a < count; a++) {
                SessionEvent se;
                switch (a % 3) {
                    case 0:
                        se = TestHelper.CreateBeginSession(a % 5, a % 4, timeHelper.GetUniqueInstant());
                        break;
                    case 1:
                        se = TestHelper.CreateEndSession(a % 5, timeHelper.GetUniqueInstant());
                        break;
                    case 2:
                    default:
                        se = TestHelper.CreateUpdateSession(a % 5, a % 6, timeHelper.GetUniqueInstant());
                        break;
                }

                sessionList.Add(se);
            }

            return sessionList;
        }

        public static Queue<StoredRequest> CreateQueueStoredRequests(int count)
        {
            Queue<StoredRequest> srQueue = new Queue<StoredRequest>();

            for (int a = 0; a < count; a++) {
                StoredRequest sr = CreateStoredRequest(a % 10);
                srQueue.Enqueue(sr);
            }

            return srQueue;
        }

        public static async Task<T> StorageSerDes<T>(T obj, String filename) where T : class
        {
            await Storage.Instance.DeleteFile(filename);
            T res1 = await Storage.Instance.LoadFromFile<T>(filename);
            Assert.Null(res1);

            await Storage.Instance.SaveToFile<T>(filename, obj);

            return await Storage.Instance.LoadFromFile<T>(filename);
        }

        public static async void StorageSerDesComp<T>(T obj, String filename) where T : class
        {
            T res = await StorageSerDes<T>(obj, filename);

            Assert.Equal(obj, res);
        }

        public static async void StorageSerDesCompList<T>(List<T> obj, String filename) where T : IComparable<T>
        {
            List<T> res = await StorageSerDes<List<T>>(obj, filename);

            Assert.Equal(0, UtilityHelper.CompareLists<T>(obj, res));
        }

        public static async void StorageSerDesCompQueue<T>(Queue<T> obj, String filename) where T : IComparable<T>
        {
            Queue<T> res = await StorageSerDes<Queue<T>>(obj, filename);

            Assert.Equal(0, UtilityHelper.CompareQueues<T>(obj, res));
        }

        /// <summary>
        /// Uploads until the SDK has nothing queued, and fails the test when the server takes longer than 30 seconds to
        /// accept it all.
        /// </summary>
        /// <returns>a task that completes when every queue is empty</returns>
        public static async Task ValidateDataPointUpload()
        {
            if (Countly.Instance.deferUpload) {
                return;
            }

            DateTime deadline = DateTime.UtcNow.AddSeconds(30);
            while (Countly.Instance.Events.Count > 0 ||
                Countly.Instance.Exceptions.Count > 0 ||
                Countly.Instance.Sessions.Count > 0 ||
                Countly.Instance.StoredRequests.Count > 0 ||
                Countly.UserDetails.isChanged ||
                Countly.Instance.uploadInProgress) {
                Assert.True(DateTime.UtcNow < deadline, "The SDK could not upload its queued data to " + ServerInfo.serverURL + " within 30 seconds.");
                Thread.Sleep(100);
                if (!Countly.Instance.uploadInProgress) {
                    await Countly.Instance.Upload();
                }
            }
        }

        public static async void CleanDataFiles()
        {
            CountlyImpl.SetPCLStorageIfNeeded();

            Storage.Instance.DeleteFile(Countly.eventsFilename).Wait();
            Storage.Instance.DeleteFile(Countly.exceptionsFilename).Wait();
            Storage.Instance.DeleteFile(Countly.sessionsFilename).Wait();
            Storage.Instance.DeleteFile(Countly.unhandledExceptionFilename).Wait();
            Storage.Instance.DeleteFile(Countly.userDetailsFilename).Wait();
            Storage.Instance.DeleteFile(Countly.storedRequestsFilename).Wait();
            Storage.Instance.DeleteFile(Device.deviceFilename).Wait();
            Storage.Instance.DeleteFile(ModuleServerConfig.serverConfigFilename).Wait();
            Storage.Instance.DeleteFile(ModuleHealthCheck.healthCheckFilename).Wait();
        }

        /// <summary>
        /// Returns the captured requests excluding the init-time off-queue infrastructure
        /// requests: the SDK Behavior Settings (Server Config) fetch (method=sc) and the SDK
        /// Health Check (hc=). Both are on by default and sent off-queue at init, so tests
        /// asserting on the normal request flow filter them out.
        /// </summary>
        public static List<MockHttpServer.RequestInfo> NonServerConfigRequests(MockHttpServer server)
        {
            return server.Requests.Where(r => r.Body == null || (!r.Body.Contains("method=sc") && !r.Body.Contains("hc="))).ToList();
        }

        public static string DCSSerialize(object obj)
        {
            using (MemoryStream memoryStream = new MemoryStream())
            using (StreamReader reader = new StreamReader(memoryStream)) {
                DataContractSerializer serializer = new DataContractSerializer(obj.GetType());
                serializer.WriteObject(memoryStream, obj);
                memoryStream.Position = 0;
                return reader.ReadToEnd();
            }
        }

        public static T DCSDeserialize<T>(string xml)
        {
            Type toType = typeof(T);
            using (Stream stream = new MemoryStream()) {
                byte[] data = System.Text.Encoding.UTF8.GetBytes(xml);
                stream.Write(data, 0, data.Length);
                stream.Position = 0;
                DataContractSerializer deserializer = new DataContractSerializer(toType);
                return (T)deserializer.ReadObject(stream);
            }
        }


        public static void MemoryStreamWrite(String filepath, MemoryStream ms)
        {
            ms.Seek(0, SeekOrigin.Begin);//go to start of stream
            using (FileStream file = new FileStream(filepath, FileMode.Create, System.IO.FileAccess.Write)) {
                //file.Write(ms.GetBuffer(), 0, (int)file.Length);


                byte[] bytes = new byte[ms.Length];
                //ms.Read(bytes, 0, (int)ms.Length);

                ReadWholeArray(ms, bytes);
                file.Write(bytes, 0, bytes.Length);
                //ms.Close();
            }
        }

        public static MemoryStream MemoryStreamRead(String filepath)
        {
            MemoryStream ms = new MemoryStream();
            using (FileStream file = new FileStream(filepath, FileMode.Open, System.IO.FileAccess.Read)) {
                //ms.SetLength(file.Length);
                //file.Read(ms.GetBuffer(), 0, (int)file.Length);

                byte[] bytes = new byte[file.Length];
                ReadWholeArray(file, bytes);
                //file.Read(bytes, 0, (int)file.Length);
                ms.Write(bytes, 0, (int)file.Length);
            }
            return ms;
        }

        /// <summary>
        /// Reads data into a complete array, throwing an EndOfStreamException
        /// if the stream runs out of data first, or if an IOException
        /// naturally occurs.
        /// </summary>
        /// <param name="stream">The stream to read data from</param>
        /// <param name="data">The array to read bytes into. The array
        /// will be completely filled from the stream, so an appropriate
        /// size must be given.</param>
        /// http://jonskeet.uk/csharp/readbinary.html
        public static void ReadWholeArray(Stream stream, byte[] data)
        {
            int offset = 0;
            int remaining = data.Length;
            while (remaining > 0) {
                int read = stream.Read(data, offset, remaining);
                if (read <= 0) {
                    throw new EndOfStreamException(String.Format("End of stream reached with {0} bytes left to read", remaining));
                }
                remaining -= read;
                offset += read;
            }
        }

        public static CountlyConfig CreateConfig()
        {
            //enable this globally
            //https://stackoverflow.com/questions/2859790/the-request-was-aborted-could-not-create-ssl-tls-secure-channel
            //to use TLS 1.2
            ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072;

            return CountlyImpl.CreateCountlyConfig();
        }

        public static CountlyConfig GetConfig()
        {
            return new CountlyConfig() { serverUrl = SERVER_URL, appKey = APP_KEY, appVersion = APP_VERSION, developerProvidedDeviceId = DEVICE_ID };
        }

        public static Dictionary<ConsentFeatures, bool> AllConsentValues(bool IsGiven)
        {
            Dictionary<ConsentFeatures, bool> consent = new Dictionary<ConsentFeatures, bool>();
            consent.Add(ConsentFeatures.Crashes, IsGiven);
            consent.Add(ConsentFeatures.Events, IsGiven);
            consent.Add(ConsentFeatures.Location, IsGiven);
            consent.Add(ConsentFeatures.Sessions, IsGiven);
            consent.Add(ConsentFeatures.Users, IsGiven);

            return consent;
        }

        public static String[] CreateLargeStrings(int stepAmount, int stepSize)
        {
            StringBuilder sbSingleStep = new StringBuilder();

            for (int a = 0; a < stepSize; a++) {
                sbSingleStep.Append("A");
            }

            String acc = "";
            String[] steps = new string[stepAmount];

            for (int a = 0; a < stepAmount; a++) {
                acc += sbSingleStep.ToString();
                steps[a] = acc;
            }

            return steps;
        }

        public static Dictionary<string, string> GetParams(string query)
        {
            int idx = 1;
            string[] tempParams = query.Split('?');
            if (tempParams.Length < 2) {
                idx = 0;
            }
            string[] queryParams = query.Split('?')[idx].Split('&');
            Dictionary<string, string> result = new Dictionary<string, string>();

            if (queryParams.Length < 1) {
                return result;
            }

            foreach (string param in queryParams) {
                string[] kv = param.Split('=');
                if (kv.Length > 0) {
                    result[kv[0]] = Uri.UnescapeDataString(kv[1]);
                }
            }

            return result;
        }

        /// <summary>
        /// Returns the local time of a timestamp in milliseconds
        /// </summary>
        internal static DateTime LocalTime(long timestamp)
        {
            return new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddMilliseconds(timestamp).ToLocalTime();
        }

        internal static void ValidateBaseParams(Dictionary<string, string> queryParams, string deviceId, string appKey, long timestamp = 0)
        {
            //Time related params
            if (timestamp > 0) {
                DateTime dateTime = LocalTime(timestamp);

                int dow = (int)dateTime.DayOfWeek;
                int hour = dateTime.TimeOfDay.Hours;
                string timezone = TimeZoneInfo.Local.GetUtcOffset(dateTime).TotalMinutes.ToString(CultureInfo.InvariantCulture);

                Assert.Equal(queryParams["tz"], timezone);
                Assert.Equal(int.Parse(queryParams["hour"]), hour);
                Assert.Equal(int.Parse(queryParams["dow"]), dow);
                Assert.Equal(long.Parse(queryParams["timestamp"]), timestamp);
            } else {
                Assert.True(int.Parse(queryParams["tz"]) >= 0);
                Assert.True(int.Parse(queryParams["hour"]) >= 0);
                Assert.True(int.Parse(queryParams["dow"]) >= 0);
                Assert.True(long.Parse(queryParams["timestamp"]) > 0);
            }

            //sdk related params
            Assert.Equal(queryParams["av"], TestHelper.APP_VERSION);
            Assert.Equal(queryParams["sdk_name"], Countly.Instance.sdkName());
            Assert.Equal(queryParams["sdk_version"], TestHelper.SDK_VERSION);
            Assert.Equal(queryParams["device_id"], deviceId);
            Assert.Equal(queryParams["app_key"], appKey);
            Assert.Equal("0", queryParams["t"]);
            if (queryParams.ContainsKey("rr")) {
                Assert.True(int.Parse(queryParams["rr"]) >= 0);
            }
        }

        internal static void ValidateRequestInQueue(string deviceId, string appKey, IDictionary<string, object> paramaters, int rqIdx = 0, int rqSize = 1, long timestamp = 0, IDictionary<string, Action<string, object>> customValidators = null)
        {
            Assert.Equal(rqSize, Countly.Instance.StoredRequests.Count);
            string request = Countly.Instance.StoredRequests.ElementAt(rqIdx).Request;
            Dictionary<string, string> queryParams = TestHelper.GetParams(request);
            ValidateBaseParams(queryParams, deviceId, appKey, timestamp);
            Assert.Equal(10 + paramaters.Count, queryParams.Count);
            foreach (KeyValuePair<string, object> item in paramaters) {
                if (customValidators != null && customValidators.ContainsKey(item.Key)) {
                    customValidators[item.Key].Invoke(queryParams[item.Key], item.Value);
                } else {
                    Assert.Equal(item.Value.ToString(), queryParams[item.Key]);
                }
            }
        }

        internal static void ValidateRequest(Dictionary<string, string> request, IDictionary<string, object> paramaters, IDictionary<string, Action<string, object>> customValidators = null)
        {
            ValidateBaseParams(request, DEVICE_ID, APP_KEY, 0);
            Assert.Equal(11 + paramaters.Count, request.Count); // + rr
            foreach (KeyValuePair<string, object> item in paramaters) {
                if (customValidators != null && customValidators.ContainsKey(item.Key)) {
                    customValidators[item.Key].Invoke(request[item.Key], item.Value);
                } else {
                    Assert.Equal(item.Value.ToString(), request[item.Key]);
                }
            }
        }

        internal static string GetSessionMetrics()
        {
            return Json("_os", Countly.Instance.DeviceData.OS, "_os_version", Countly.Instance.DeviceData.OSVersion, "_resolution", Countly.Instance.DeviceData.Resolution, "_app_version", TestHelper.APP_VERSION, "_locale", CultureInfo.CurrentUICulture.Name);
        }

        internal static IDictionary<string, T> DictGeneric<T>(params T[] values)
        {
            IDictionary<string, T> result = new Dictionary<string, T>();
            if (values == null || values.Length == 0 || values.Length % 2 != 0) { return result; }

            for (int i = 0; i < values.Length; i += 2) {
                result[values[i].ToString()] = values[i + 1];
            }

            return result;
        }

        internal static Segmentation Segm(params string[] values)
        {
            Segmentation result = new Segmentation();
            if (values == null || values.Length == 0 || values.Length % 2 != 0) { return result; }

            for (int i = 0; i < values.Length; i += 2) {
                result.Add(values[i], values[i + 1]);
            }

            return result;
        }

        internal static string Json(params object[] values)
        {
            return JsonConvert.SerializeObject(Dict(values).Where(p => p.Value != null)
                .ToDictionary(p => p.Key, p => p.Value), Formatting.None, new JsonSerializerSettings() { NullValueHandling = NullValueHandling.Ignore });
        }

        internal static IDictionary<string, object> Dict(params object[] values)
        {
            return DictGeneric(values);
        }

        internal static IDictionary<string, string> DictS(params string[] values)
        {
            return DictGeneric(values);
        }
    }
}
