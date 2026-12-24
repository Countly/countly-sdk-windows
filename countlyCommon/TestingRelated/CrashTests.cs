using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CountlySDK;
using CountlySDK.Entities;
using Newtonsoft.Json.Linq;
using Xunit;

namespace TestProject_common
{
    public class CrashTests : IDisposable
    {
        /// <summary>
        /// Test setup
        /// </summary>
        public CrashTests()
        {
            CountlyImpl.SetPCLStorageIfNeeded();
            Countly.Halt();
            TestHelper.CleanDataFiles();
            Countly.Instance.deferUpload = true;
        }

        /// <summary>
        /// Test cleanup
        /// </summary>
        public void Dispose()
        {

        }

        [Fact]
        /// <summary>
        /// It validates the limits of total allowed bread crumbs and size of a breadcrumb.
        /// </summary>
        public void TestLimitOfAllowedBreadCrumbs()
        {
            CountlyConfig cc = TestHelper.CreateConfig();
            cc.MaxValueSize = 14;
            cc.MaxBreadcrumbCount = 5;


            Countly.Instance.Init(cc).Wait();
            Countly.Instance.SessionBegin().Wait();

            Countly.Instance.AddCrashBreadCrumb("bread_crumbs_1");
            Countly.Instance.AddCrashBreadCrumb("bread_crumbs_2");
            Countly.Instance.AddCrashBreadCrumb("bread_crumbs_3_");
            Countly.Instance.AddCrashBreadCrumb("bread_crumbs_4");
            Countly.Instance.AddCrashBreadCrumb("bread_crumbs_5");
            Countly.Instance.AddCrashBreadCrumb("bread_crumbs_6_");

            Assert.Equal(5, Countly.Instance.CrashBreadcrumbs.Count);

            Assert.Equal("bread_crumbs_2", Countly.Instance.CrashBreadcrumbs.Dequeue());
            Assert.Equal("bread_crumbs_3", Countly.Instance.CrashBreadcrumbs.Dequeue());
            Assert.Equal("bread_crumbs_4", Countly.Instance.CrashBreadcrumbs.Dequeue());
            Assert.Equal("bread_crumbs_5", Countly.Instance.CrashBreadcrumbs.Dequeue());
            Assert.Equal("bread_crumbs_6", Countly.Instance.CrashBreadcrumbs.Dequeue());

            Countly.Instance.SessionEnd().Wait();

        }

        [Fact]
        /// <summary>
        /// An emoji counts as two characters, so a length limit can fall inside one. The emoji is left out then, because half of it can not be sent.
        /// </summary>
        public async Task RecordException_LimitsInsideAnEmoji_LeaveItOut()
        {
            JObject crash = await SendException(cc => {
                cc.MaxKeyLength = 5;
                cc.MaxValueSize = 5;
                cc.MaxStackTraceLineLength = 5;
            }, "fail😀!", "line😀!\nnext", "open😀!", new Dictionary<string, string> { { "mood😀s", "good😀!" } });

            Assert.Equal("fail", (string)crash["_name"]);
            Assert.Equal("line\nnext", (string)crash["_error"]);
            Assert.Equal("open", (string)crash["_logs"]);
            Assert.Equal("{\"mood\":\"good\"}", crash["_custom"].ToString(Newtonsoft.Json.Formatting.None));
        }

        [Fact]
        /// <summary>
        /// .NET Framework escapes only texts of less than 65,520 characters. A longer report is sent too, for example one with many breadcrumbs.
        /// </summary>
        public async Task RecordException_LongReport_IsSent()
        {
            string breadcrumb = new string('x', 70000);

            JObject crash = await SendException(cc => cc.MaxValueSize = 100000, "failure", "stack trace", breadcrumb, null);

            Assert.Equal(breadcrumb, (string)crash["_logs"]);
        }

        [Fact]
        /// <summary>
        /// An exception can come without a message. Its stack trace is still sent.
        /// </summary>
        public async Task RecordException_WithoutTitle_IsSentWithItsStackTrace()
        {
            JObject crash = await SendException(cc => { }, null, "at Program.Main()", "open", null);

            Assert.Equal("at Program.Main()", (string)crash["_error"]);
            Assert.Null(crash["_name"]);
        }

        [Fact]
        /// <summary>
        /// Without a title and a stack trace there is nothing to report, so the call is ignored
        /// </summary>
        public async Task RecordException_WithoutTitleAndStackTrace_IsIgnored()
        {
            await Countly.Instance.Init(TestHelper.GetConfig());

            Assert.False(await Countly.RecordException(null));

            Assert.Empty(Countly.Instance.Exceptions);
        }

        /// <summary>
        /// Records an exception with a breadcrumb and returns the report as the server got it
        /// </summary>
        private static async Task<JObject> SendException(Action<CountlyConfig> configure, string error, string stackTrace, string breadcrumb, Dictionary<string, string> customInfo)
        {
            using (MockHttpServer server = new MockHttpServer()) {
                CountlyConfig cc = TestHelper.GetConfig();
                cc.serverUrl = server.Url;
                configure(cc);
                Countly.Instance.deferUpload = false;
                await Countly.Instance.Init(cc);

                Countly.Instance.AddCrashBreadCrumb(breadcrumb);
                Assert.True(await Countly.RecordException(error, stackTrace, customInfo));

                return JObject.Parse(server.Requests.Single(request => request.Params.ContainsKey("crash")).Params["crash"]);
            }
        }

        [Fact]
        /// <summary>
        /// It validates the Count of allowed Segmentation Values.
        /// </summary>
        public void TestSizeOfAllowedSegment()
        {
            CountlyConfig cc = TestHelper.CreateConfig();
            cc.MaxValueSize = 14;
            cc.MaxBreadcrumbCount = 5;
            cc.MaxSegmentationValues = 2;


            Countly.Instance.Init(cc).Wait();
            Countly.Instance.SessionBegin().Wait();

            Dictionary<string, object> seg = new Dictionary<string, object>{
                { "Time Spent", "1234455"},
                { "Retry Attempts", "10"},
                { "Extra", "10"}
            };

            Dictionary<string, string> customInfo = new Dictionary<string, string>();
            customInfo.Add("Key1", "Value1");
            customInfo.Add("Key2", "Value2");
            customInfo.Add("Key3", "Value3");
            Countly.RecordException("error", "stackTrace", customInfo).Wait();

            ExceptionEvent model = Countly.Instance.Exceptions[0];

            Assert.Equal("error", model.Name);
            Assert.Equal("stackTrace", model.Error);
            Assert.Equal(2, model.Custom.Count);
            Assert.Equal("Value1", model.Custom["Key1"]);
            Assert.Equal("Value2", model.Custom["Key2"]);
            Assert.False(model.Custom.ContainsKey("Key3"));

            Countly.Instance.SessionEnd().Wait();

        }
    }
}
