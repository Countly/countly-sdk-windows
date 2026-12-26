using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Web;
using CountlySDK;
using CountlySDK.CountlyCommon.Helpers;
using CountlySDK.Entities;
using CountlySDK.Helpers;
using Newtonsoft.Json.Linq;
using Xunit;
using static CountlySDK.CountlyCommon.CountlyBase;

namespace TestProject_common
{
    public class UserDetailsTests : IDisposable
    {
        /// <summary>
        /// Test setup
        /// </summary>
        public UserDetailsTests()
        {
            CountlyImpl.SetPCLStorageIfNeeded();
            Countly.Instance.HaltInternal().Wait(); // synchronous teardown: avoid async-void Halt racing with the next Init
            TestHelper.CleanDataFiles();
            Countly.Instance.deferUpload = false;
        }

        /// <summary>
        /// Test cleanup
        /// </summary>
        public void Dispose()
        {

        }

        [Fact]
        /// <summary>
        /// It validate user detail segments limits.
        /// </summary>
        public void TestUserProfileFieldsLimits()
        {
            CountlyConfig cc = TestHelper.CreateConfig();
            cc.MaxValueSize = 3;
            cc.DisableManualUserDetailsSave().DisableAutoSendUserDetails();

            Countly.Instance.Init(cc).Wait();

            Countly.UserDetails.Name = "Full Name";
            Countly.UserDetails.Username = "username";
            Countly.UserDetails.Email = "useremail@email.com";
            Countly.UserDetails.Organization = "Organization";
            Countly.UserDetails.Phone = "222-222-222";
            Countly.UserDetails.Gender = "Male";
            Countly.UserDetails.Picture = "12345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890" +
                    "12345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890" +
                    "12345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890" +
                    "12345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890" +
                    "12345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890" +
                    "12345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890.png";

            Assert.Equal("Ful", Countly.UserDetails.Name);
            Assert.Equal("use", Countly.UserDetails.Username);
            Assert.Equal("use", Countly.UserDetails.Email);
            Assert.Equal("Org", Countly.UserDetails.Organization);
            Assert.Equal("222", Countly.UserDetails.Phone);
            Assert.Equal(4096, Countly.UserDetails.Picture.Length);
            Assert.Equal("Mal", Countly.UserDetails.Gender);
        }

        [Fact]
        /// <summary>
        /// It validate user detail segments limits.
        /// </summary>
        public void TestUserDetailSegmentLimits()
        {
            CountlyConfig cc = TestHelper.CreateConfig();
            cc.MaxKeyLength = 5;
            cc.MaxValueSize = 6;
            cc.DisableManualUserDetailsSave().DisableAutoSendUserDetails();
            Countly.Instance.Init(cc).Wait();

            Countly.UserDetails.Custom.Add("Hair", "Black_1");
            Countly.UserDetails.Custom.Add("Height", "5.9");

            Dictionary<string, string> custom = Countly.UserDetails.Custom.ToDictionary();

            Assert.Equal("Black_", custom["Hair"].ToString());
            Assert.Equal("5.9", custom["Heigh"].ToString());

        }

        [Fact]
        /// <summary>
        /// An emoji counts as two characters, so a length limit can fall inside one. The emoji is left out then, because half of it can not be sent.
        /// </summary>
        public void UserDetails_LimitInsideAnEmoji_LeavesItOut()
        {
            using (MockHttpServer server = InitWithMockServer(cc => {
                cc.MaxKeyLength = 5;
                cc.MaxValueSize = 5;
            })) {
                string picture = new string('p', 4095);

                Countly.UserDetails.Name = "Anna😀!";
                Countly.UserDetails.Picture = picture + "😀";
                Countly.UserDetails.Custom.Add("mood😀s", "good😀!");
                Countly.UserDetails.Push("tags😀s", "blue😀!");

                JObject sent = JObject.Parse(SaveAndUpload(server).Single().Params["user_details"]);
                Assert.Equal("Anna", (string)sent["name"]);
                Assert.Equal(picture, (string)sent["picture"]);
                Assert.Equal("{\"mood\":\"good\",\"tags\":{\"$push\":\"blue\"}}", sent["custom"].ToString(Newtonsoft.Json.Formatting.None));
            }
        }

        [Fact]
        /// <summary>
        /// The characters that separate the parameters of a request, and a '+', which stands for a space there, arrive as a part of the user details
        /// </summary>
        public void UserDetails_SeparatorsOfARequest_ArriveUnchanged()
        {
            using (MockHttpServer server = InitWithMockServer()) {
                Countly.UserDetails.Name = "Tom & Jerry";
                Countly.UserDetails.Picture = "https://example.com/picture.png?size=1&user=2";
                Countly.UserDetails.Custom.Add("plan", "A+B #1 = 100%");
                Countly.UserDetails.Push("teams", "R&D");

                JObject sent = JObject.Parse(HttpUtility.ParseQueryString(SaveAndUpload(server).Single().Body)["user_details"]);
                Assert.Equal("Tom & Jerry", (string)sent["name"]);
                Assert.Equal("https://example.com/picture.png?size=1&user=2", (string)sent["picture"]);
                Assert.Equal("{\"plan\":\"A+B #1 = 100%\",\"teams\":{\"$push\":\"R&D\"}}", sent["custom"].ToString(Newtonsoft.Json.Formatting.None));
            }
        }

        [Fact]
        /// <summary>
        /// .NET Framework escapes only texts of less than 65,520 characters. Longer user details are sent too.
        /// </summary>
        public void UserDetails_LongText_IsSent()
        {
            using (MockHttpServer server = InitWithMockServer(cc => cc.MaxValueSize = 100000)) {
                string name = new string('x', 70000);

                Countly.UserDetails.Name = name;

                Assert.Equal(name, (string)JObject.Parse(SaveAndUpload(server).Single().Params["user_details"])["name"]);
            }
        }

        [Fact]
        /// <summary>
        /// It validates that user property changes triggered with session calls
        /// </summary>
        public void SetUserDetails_SessionTriggers()
        {
            var server = new MockHttpServer();
            CountlyConfig cc = TestHelper.GetConfig();
            cc.serverUrl = server.Url;

            Countly.Instance.Init(cc).Wait();

            Countly.UserDetails.Custom.Add("Papa", "Black_1");
            Countly.Instance.SessionBegin().Wait();
            System.Threading.Thread.Sleep(2000);

            Countly.UserDetails.Name = "John";
            Countly.Instance.SessionUpdate(2).Wait();
            System.Threading.Thread.Sleep(2000);

            Countly.UserDetails.Email = "Doe@doe.com";
            Countly.Instance.SessionEnd().Wait();
            System.Threading.Thread.Sleep(2000);

            var reqs = TestHelper.NonServerConfigRequests(server);
            Assert.Equal(6, reqs.Count);

            TestHelper.ValidateRequest(reqs[0].Params, TestHelper.Dict("user_details", TestHelper.Json("custom", TestHelper.Dict("Papa", "Black_1"))));
            TestHelper.ValidateRequest(reqs[1].Params, TestHelper.Dict("begin_session", "1", "metrics", TestHelper.GetSessionMetrics()));
            TestHelper.ValidateRequest(reqs[2].Params, TestHelper.Dict("user_details", TestHelper.Json("name", "John")));
            TestHelper.ValidateRequest(reqs[3].Params, TestHelper.Dict("session_duration", 2));
            TestHelper.ValidateRequest(reqs[4].Params, TestHelper.Dict("user_details", TestHelper.Json("email", "Doe@doe.com")));
            TestHelper.ValidateRequest(reqs[5].Params, TestHelper.Dict("end_session", "1", "session_duration", 2));

            server.Dispose();
        }

        [Fact]
        /// <summary>
        /// A user-details change notification with EMPTY details (nothing to send) must not leave
        /// 'isChanged' stuck true - upload waiters (e.g. ValidateDataPointUpload) would spin on it forever.
        /// </summary>
        public void EmptyUserDetails_SessionFlow_DoesNotStayChanged()
        {
            var server = new MockHttpServer();
            CountlyConfig cc = TestHelper.GetConfig();
            cc.serverUrl = server.Url;
            Countly.Instance.Init(cc).Wait();

            // Arm the pending-change flag while the details themselves stay empty ("{}"),
            // mirroring what the lazy first load of UserDetails does on a fresh run.
            Countly.UserDetails._custom = new Dictionary<string, string>();
            Countly.Instance.SessionBegin().Wait();

            Assert.False(Countly.UserDetails.isChanged);
            server.Dispose();
        }

        [Fact]
        /// <summary>
        /// It validates that user property changes are not triggered with session calls when disabled
        /// </summary>
        public void SetUserDetails_SessionTriggers_Disable()
        {
            var server = new MockHttpServer();
            CountlyConfig cc = TestHelper.GetConfig();
            cc.serverUrl = server.Url;
            cc.DisableAutoSendUserDetails();

            Countly.Instance.Init(cc).Wait();

            Countly.UserDetails.Custom.Add("Papa", "Black_1");
            Countly.Instance.SessionBegin().Wait();
            System.Threading.Thread.Sleep(2000);

            Countly.UserDetails.Name = "John";
            Countly.Instance.SessionUpdate(2).Wait();
            System.Threading.Thread.Sleep(2000);

            Countly.UserDetails.Email = "Doe@doe.com";
            Countly.Instance.SessionEnd().Wait();
            System.Threading.Thread.Sleep(2000);
            Countly.UserDetails.Save();
            System.Threading.Thread.Sleep(200);

            var reqs = TestHelper.NonServerConfigRequests(server);
            Assert.Equal(4, reqs.Count);

            TestHelper.ValidateRequest(reqs[0].Params, TestHelper.Dict("begin_session", "1", "metrics", TestHelper.GetSessionMetrics()));
            TestHelper.ValidateRequest(reqs[1].Params, TestHelper.Dict("session_duration", 2));
            TestHelper.ValidateRequest(reqs[2].Params, TestHelper.Dict("end_session", "1", "session_duration", 2));

            TestHelper.ValidateRequest(reqs[3].Params, TestHelper.Dict("user_details", TestHelper.Json("name", "John", "email", "Doe@doe.com", "custom", TestHelper.Dict("Papa", "Black_1"))));

            server.Dispose();
        }

        [Fact]
        /// <summary>
        /// This shows the default behavior before the auto send user properties changes
        /// </summary>
        public void SetUserDetails_SessionTriggers_Disable_ManualSaveDisabled()
        {
            var server = new MockHttpServer();
            CountlyConfig cc = TestHelper.GetConfig();
            cc.serverUrl = server.Url;
            cc.DisableAutoSendUserDetails();
            cc.DisableManualUserDetailsSave();

            Countly.Instance.Init(cc).Wait();

            Countly.UserDetails.Custom.Add("Papa", "Black_1");
            Countly.Instance.SessionBegin().Wait();
            System.Threading.Thread.Sleep(2000);

            Countly.UserDetails.Name = "John";
            Countly.Instance.SessionUpdate(2).Wait();
            System.Threading.Thread.Sleep(2000);

            Countly.UserDetails.Email = "Doe@doe.com";
            Countly.Instance.SessionEnd().Wait();
            System.Threading.Thread.Sleep(2000);
            Countly.UserDetails.Save(); // will not work

            var reqs = TestHelper.NonServerConfigRequests(server);
            Assert.Equal(6, reqs.Count);

            TestHelper.ValidateRequest(reqs[0].Params, TestHelper.Dict("user_details", TestHelper.Json("custom", TestHelper.Dict("Papa", "Black_1"))));
            TestHelper.ValidateRequest(reqs[1].Params, TestHelper.Dict("begin_session", "1", "metrics", TestHelper.GetSessionMetrics()));
            TestHelper.ValidateRequest(reqs[2].Params, TestHelper.Dict("user_details", TestHelper.Json("name", "John", "custom", TestHelper.Dict("Papa", "Black_1"))));
            TestHelper.ValidateRequest(reqs[3].Params, TestHelper.Dict("session_duration", 2));
            TestHelper.ValidateRequest(reqs[4].Params, TestHelper.Dict("user_details", TestHelper.Json("name", "John", "email", "Doe@doe.com", "custom", TestHelper.Dict("Papa", "Black_1"))));
            TestHelper.ValidateRequest(reqs[5].Params, TestHelper.Dict("end_session", "1", "session_duration", 2));

            server.Dispose();
        }


        [Fact]
        /// <summary>
        /// It validates that user property changes triggered with session and event calls
        /// </summary>
        public void SetUserDetails_SessionEventsTriggers()
        {
            var server = new MockHttpServer();
            CountlyConfig cc = TestHelper.GetConfig();
            cc.serverUrl = server.Url;

            Countly.Instance.Init(cc).Wait();

            Countly.UserDetails.Custom.Add("Papa", "Black_1");
            Countly.Instance.SessionBegin().Wait();
            System.Threading.Thread.Sleep(2000);

            Countly.RecordEvent("Test");
            Countly.UserDetails.Name = "John";
            System.Threading.Thread.Sleep(200);
            Countly.RecordEvent("Test1");
            System.Threading.Thread.Sleep(200);

            Countly.UserDetails.Email = "Doe@doe.com";
            Countly.Instance.SessionEnd().Wait();
            System.Threading.Thread.Sleep(2000);
            Countly.UserDetails.Save(); // will not work

            var reqs = TestHelper.NonServerConfigRequests(server);
            Assert.Equal(7, reqs.Count);

            TestHelper.ValidateRequest(reqs[0].Params, TestHelper.Dict("user_details", TestHelper.Json("custom", TestHelper.Dict("Papa", "Black_1"))));
            TestHelper.ValidateRequest(reqs[1].Params, TestHelper.Dict("begin_session", "1", "metrics", TestHelper.GetSessionMetrics()));
            Assert.Contains("Test", reqs[2].Params["events"]);
            TestHelper.ValidateRequest(reqs[3].Params, TestHelper.Dict("user_details", TestHelper.Json("name", "John")));
            Assert.Contains("Test1", reqs[4].Params["events"]);
            TestHelper.ValidateRequest(reqs[5].Params, TestHelper.Dict("user_details", TestHelper.Json("email", "Doe@doe.com")));
            // session_duration here is wall-clock derived (~2.4s of sleeps), so it rounds to 2 or 3
            // depending on machine/CI speed. Validate its presence with a tolerant range instead of
            // an exact value to avoid timing flakiness.
            TestHelper.ValidateRequest(reqs[6].Params, TestHelper.Dict("end_session", "1", "session_duration", 3),
                new Dictionary<string, Action<string, object>> {
                    { "session_duration", (actual, _) => Assert.True(int.Parse(actual) >= 2 && int.Parse(actual) <= 4, "session_duration was " + actual) }
                });

            server.Dispose();
        }

        [Fact]
        /// <summary>
        /// "Increment" sends "$inc" with 1 for the key
        /// </summary>
        public void Modifier_Increment()
        {
            ValidateSingleModifierRequest(() => Countly.UserDetails.Increment("visits"), TestHelper.Dict("visits", TestHelper.Dict("$inc", 1)));
        }

        [Fact]
        /// <summary>
        /// "IncrementBy" sends "$inc" with the given value
        /// </summary>
        public void Modifier_IncrementBy()
        {
            ValidateSingleModifierRequest(() => Countly.UserDetails.IncrementBy("score", 5), TestHelper.Dict("score", TestHelper.Dict("$inc", 5)));
        }

        [Fact]
        /// <summary>
        /// "Multiply" sends "$mul" with the given value
        /// </summary>
        public void Modifier_Multiply()
        {
            ValidateSingleModifierRequest(() => Countly.UserDetails.Multiply("price", 3), TestHelper.Dict("price", TestHelper.Dict("$mul", 3)));
        }

        [Fact]
        /// <summary>
        /// "SaveMax" sends "$max" with the given value
        /// </summary>
        public void Modifier_SaveMax()
        {
            ValidateSingleModifierRequest(() => Countly.UserDetails.SaveMax("best", 10), TestHelper.Dict("best", TestHelper.Dict("$max", 10)));
        }

        [Fact]
        /// <summary>
        /// "SaveMin" sends "$min" with the given value
        /// </summary>
        public void Modifier_SaveMin()
        {
            ValidateSingleModifierRequest(() => Countly.UserDetails.SaveMin("fastest", 2), TestHelper.Dict("fastest", TestHelper.Dict("$min", 2)));
        }

        [Fact]
        /// <summary>
        /// "SetOnce" sends "$setOnce" with the given value
        /// </summary>
        public void Modifier_SetOnce()
        {
            ValidateSingleModifierRequest(() => Countly.UserDetails.SetOnce("first_seen", "2026-10-26"), TestHelper.Dict("first_seen", TestHelper.Dict("$setOnce", "2026-10-26")));
        }

        [Fact]
        /// <summary>
        /// "Push" sends "$push" with the given value
        /// </summary>
        public void Modifier_Push()
        {
            ValidateSingleModifierRequest(() => Countly.UserDetails.Push("tags", "news"), TestHelper.Dict("tags", TestHelper.Dict("$push", "news")));
        }

        [Fact]
        /// <summary>
        /// "PushUnique" sends "$addToSet" with the given value
        /// </summary>
        public void Modifier_PushUnique()
        {
            ValidateSingleModifierRequest(() => Countly.UserDetails.PushUnique("tags", "news"), TestHelper.Dict("tags", TestHelper.Dict("$addToSet", "news")));
        }

        [Fact]
        /// <summary>
        /// "Pull" sends "$pull" with the given value
        /// </summary>
        public void Modifier_Pull()
        {
            ValidateSingleModifierRequest(() => Countly.UserDetails.Pull("tags", "news"), TestHelper.Dict("tags", TestHelper.Dict("$pull", "news")));
        }

        [Fact]
        /// <summary>
        /// Array modifiers on one key accumulate into that key's pending object; a repeated one becomes an array
        /// </summary>
        public void Modifiers_ArrayOpsOnOneKey_Accumulate()
        {
            ValidateSingleModifierRequest(() => {
                Countly.UserDetails.Push("tags", "a");
                Countly.UserDetails.Push("tags", "b");
                Countly.UserDetails.Pull("tags", "c");
                Countly.UserDetails.PushUnique("tags", "d");
            }, TestHelper.Dict("tags", TestHelper.Dict("$push", new[] { "a", "b" }, "$pull", "c", "$addToSet", "d")));
        }

        [Fact]
        /// <summary>
        /// A numeric modifier or "SetOnce" replaces the key's pending object, and a later array modifier joins it
        /// </summary>
        public void Modifiers_NumericOpsOnOneKey_ReplacePending()
        {
            ValidateSingleModifierRequest(() => {
                Countly.UserDetails.Push("a", "x");
                Countly.UserDetails.Increment("a");
                Countly.UserDetails.Multiply("a", 3);
                Countly.UserDetails.SetOnce("b", "first");
                Countly.UserDetails.SaveMax("b", 4);
                Countly.UserDetails.SaveMin("c", 9);
                Countly.UserDetails.SetOnce("c", "first");
                Countly.UserDetails.IncrementBy("d", 2);
                Countly.UserDetails.Push("d", "y");
            }, TestHelper.Dict(
                "a", TestHelper.Dict("$mul", 3),
                "b", TestHelper.Dict("$max", 4),
                "c", TestHelper.Dict("$setOnce", "first"),
                "d", TestHelper.Dict("$inc", 2, "$push", "y")));
        }

        [Fact]
        /// <summary>
        /// Modifiers are sent once: the next user details request no longer carries them
        /// </summary>
        public void Modifiers_ClearedAfterSend()
        {
            MockHttpServer server = InitWithMockServer();

            Countly.UserDetails.Increment("visits");
            SaveAndUpload(server);
            Countly.UserDetails.Name = "John";
            List<MockHttpServer.RequestInfo> requests = SaveAndUpload(server);

            Assert.Equal(2, requests.Count);
            ValidateCustomRequest(requests[0], TestHelper.Dict("visits", TestHelper.Dict("$inc", 1)));
            TestHelper.ValidateRequest(requests[1].Params, TestHelper.Dict("user_details", TestHelper.Json("name", "John")));
            server.Dispose();
        }

        [Fact]
        /// <summary>
        /// Custom string properties stay as they were, date-like ones included, and are sent in the same "custom" object as the modifiers
        /// </summary>
        public void Modifiers_SentBesideCustomStringProperties()
        {
            ValidateSingleModifierRequest(() => {
                Countly.UserDetails.Custom.Add("hair", "black");
                Countly.UserDetails.Custom.Add("signup", "2026-10-26T10:00:00.000+05:30");
                Countly.UserDetails.Increment("visits");
                Assert.Equal(TestHelper.DictS("hair", "black", "signup", "2026-10-26T10:00:00.000+05:30"), Countly.UserDetails.Custom.ToDictionary());
            }, TestHelper.Dict("hair", "black", "signup", "2026-10-26T10:00:00.000+05:30", "visits", TestHelper.Dict("$inc", 1)));
        }

        [Fact]
        /// <summary>
        /// Numbers and booleans are sent with their type, next to modifiers, and text stays text. Limits cut only names and text.
        /// </summary>
        public void CustomProperties_AreSentWithTheirType()
        {
            ValidateSingleModifierRequest(cc => { cc.MaxKeyLength = 6; cc.MaxValueSize = 3; }, () => {
                Countly.UserDetails.Custom.Add("text", "12345");
                Countly.UserDetails.Custom.Add("a_number", 12345);
                Countly.UserDetails.Custom.Add("large", long.MaxValue);
                Countly.UserDetails.Custom.Add("height", 1.755);
                Countly.UserDetails.Custom.Add("yes", true);
                Countly.UserDetails.Custom.Add("no", false);
                Countly.UserDetails.Increment("visits");
            }, TestHelper.Dict("text", "123", "a_numb", 12345, "large", long.MaxValue, "height", 1.755, "yes", true, "no", false, "visits", TestHelper.Dict("$inc", 1)));
        }

        [Fact]
        /// <summary>
        /// A later value replaces the one with the same name, whatever its type is, and a number that is not finite is ignored
        /// </summary>
        public void CustomProperties_AreReplacedWithTheirType()
        {
            CustomInfo custom = new CustomInfo();
            custom.Add("a", "1");
            custom.Add("a", 1);
            custom.Add("b", 2.5);
            custom.Add("b", "2.5");
            custom.Add("c", true);
            custom.Add("c", (string)null);
            custom.Add("d", double.NaN);
            custom.Add("e", double.NegativeInfinity);

            Assert.Equal("{\"a\":1,\"b\":\"2.5\"}", RequestHelper.Json(custom.ToJson()));
            Assert.Equal("1", custom["a"]);
        }

        [Fact]
        /// <summary>
        /// Properties that are not sent yet keep their type over a restart
        /// </summary>
        public void CustomProperties_AreStoredWithTheirType()
        {
            CountlyUserDetails details = new CountlyUserDetails();
            details.Custom.Add("text", "5");
            details.Custom.Add("number", 5);
            details.Custom.Add("yes", true);

            string stored = TestHelper.DCSSerialize(details);
            Assert.Equal("{\"custom\":{\"text\":\"5\",\"number\":5,\"yes\":true}}", RequestHelper.Json(TestHelper.DCSDeserialize<CountlyUserDetails>(stored)));
        }

        [Fact]
        /// <summary>
        /// A modifier on the key of a custom string property replaces that property in the request, as in Android
        /// </summary>
        public void Modifier_OverridesCustomPropertyWithSameKey()
        {
            ValidateSingleModifierRequest(() => {
                Countly.UserDetails.Custom.Add("level", "5");
                Countly.UserDetails.IncrementBy("level", 2);
            }, TestHelper.Dict("level", TestHelper.Dict("$inc", 2)));
        }

        [Fact]
        /// <summary>
        /// A modifier recorded while a save clears the user details stays pending and goes out with the next save
        /// </summary>
        public void Modifiers_PendingAfterClear_SentWithNextSave()
        {
            ValidateSingleModifierRequest(() => {
                Countly.UserDetails.Increment("visits");
                Countly.UserDetails.Clear();
            }, TestHelper.Dict("visits", TestHelper.Dict("$inc", 1)));
        }

        [Fact]
        /// <summary>
        /// Pending modifiers live in memory only: the stored user details snapshot never contains them
        /// </summary>
        public void Modifiers_NotInStoredSnapshot()
        {
            MockHttpServer server = InitWithMockServer();

            Countly.UserDetails.Name = "John";
            Countly.UserDetails.Increment("visits");
            string stored = TestHelper.DCSSerialize(Countly.UserDetails);

            Assert.Contains("John", stored);
            Assert.DoesNotContain("visits", stored);
            Assert.DoesNotContain("$inc", stored);
            server.Dispose();
        }

        [Fact]
        /// <summary>
        /// Keys are truncated to "MaxKeyLength" and string values to "MaxValueSize", numbers are kept;
        /// keys that truncate to the same key share one pending object
        /// </summary>
        public void Modifiers_KeyAndValueLimits()
        {
            ValidateSingleModifierRequest(cc => {
                cc.MaxKeyLength = 5;
                cc.MaxValueSize = 3;
            }, () => {
                Countly.UserDetails.Push("colors_1", "yellow");
                Countly.UserDetails.Push("colors_2", "purple");
                Countly.UserDetails.SetOnce("nickname", "Johnny");
                Countly.UserDetails.IncrementBy("counter", -12345);
            }, TestHelper.Dict(
                "color", TestHelper.Dict("$push", new[] { "yel", "pur" }),
                "nickn", TestHelper.Dict("$setOnce", "Joh"),
                "count", TestHelper.Dict("$inc", -12345)));
        }

        [Fact]
        /// <summary>
        /// A null or empty key, or a null value, is ignored without touching valid modifiers; an empty string value is kept
        /// </summary>
        public void Modifiers_InvalidInputIgnored()
        {
            ValidateSingleModifierRequest(() => {
                Countly.UserDetails.Increment(null);
                Countly.UserDetails.IncrementBy("", 2);
                Countly.UserDetails.SetOnce("nickname", null);
                Countly.UserDetails.PushUnique(null, "x");
                Countly.UserDetails.Pull("tags", null);
                Countly.UserDetails.Push("tags", "");
            }, TestHelper.Dict("tags", TestHelper.Dict("$push", "")));
        }

        [Fact]
        /// <summary>
        /// Modifiers recorded before "Init" are ignored without crashing
        /// </summary>
        public void Modifiers_BeforeInit_Ignored()
        {
            Countly.UserDetails.Increment("early");
            Countly.UserDetails.Push("early_tags", "a");
            MockHttpServer server = InitWithMockServer();

            Countly.UserDetails.Increment("late");
            List<MockHttpServer.RequestInfo> requests = SaveAndUpload(server);

            Assert.Single(requests);
            ValidateCustomRequest(requests[0], TestHelper.Dict("late", TestHelper.Dict("$inc", 1)));
            server.Dispose();
        }

        [Fact]
        /// <summary>
        /// When consent is required, modifiers are ignored until "Users" consent is given
        /// </summary>
        public void Modifiers_RequireUsersConsent()
        {
            ValidateSingleModifierRequest(cc => cc.consentRequired = true, () => {
                Countly.UserDetails.Increment("denied");
                Countly.Instance.SetConsent(new Dictionary<ConsentFeatures, bool> { { ConsentFeatures.Users, true } }).Wait();
                Countly.UserDetails.Increment("granted");
            }, TestHelper.Dict("granted", TestHelper.Dict("$inc", 1)));
        }

        [Fact]
        /// <summary>
        /// Removing "Users" consent drops the modifiers that were waiting for a save
        /// </summary>
        public void Modifiers_UsersConsentRemoved_PendingDropped()
        {
            ValidateSingleModifierRequest(cc => {
                cc.consentRequired = true;
                cc.givenConsent = new Dictionary<ConsentFeatures, bool> { { ConsentFeatures.Users, true } };
            }, () => {
                Countly.UserDetails.Increment("before_removal");
                Countly.Instance.SetConsent(new Dictionary<ConsentFeatures, bool> { { ConsentFeatures.Users, false } }).Wait();
                Countly.Instance.SetConsent(new Dictionary<ConsentFeatures, bool> { { ConsentFeatures.Users, true } }).Wait();
                Countly.UserDetails.Increment("after_consent");
            }, TestHelper.Dict("after_consent", TestHelper.Dict("$inc", 1)));
        }

        [Fact]
        /// <summary>
        /// A save drops the pending modifiers once "Users" consent is no longer given,
        /// even before the consent removal has been fully processed
        /// </summary>
        public void Modifiers_SaveWithoutUsersConsent_PendingDropped()
        {
            ValidateSingleModifierRequest(cc => {
                cc.consentRequired = true;
                cc.givenConsent = new Dictionary<ConsentFeatures, bool> { { ConsentFeatures.Users, true } };
            }, () => {
                Countly.UserDetails.Increment("before_removal");
                Countly.Instance.givenConsent[ConsentFeatures.Users] = false;
                Countly.UserDetails.Save();
                WaitUntil(() => !Countly.UserDetails.isChanged);
                Countly.Instance.givenConsent[ConsentFeatures.Users] = true;
                Countly.UserDetails.Increment("after_consent");
            }, TestHelper.Dict("after_consent", TestHelper.Dict("$inc", 1)));
        }

        [Fact]
        /// <summary>
        /// A device ID change without merge first queues the pending modifiers under the old device ID,
        /// so they stay with the user they were recorded for
        /// </summary>
        public void Modifiers_DeviceIdChangeWithoutMerge_SentUnderOldId()
        {
            using (MockHttpServer server = InitWithMockServer()) {
                Countly.UserDetails.Increment("visits");
                Countly.Instance.ChangeDeviceId("new_device_id").Wait();

                List<MockHttpServer.RequestInfo> requests = UserDetailsRequests(server);
                Assert.Single(requests);
                ValidateCustomRequest(requests[0], TestHelper.Dict("visits", TestHelper.Dict("$inc", 1)));
            }
        }

        [Fact]
        /// <summary>
        /// Keys blocked by the user property filter of the SDK Behavior Settings are ignored,
        /// matched after key truncation as custom properties are
        /// </summary>
        public void Modifiers_UserPropertyFilter()
        {
            ValidateSingleModifierRequest(cc => {
                cc.MaxKeyLength = 7;
                cc.SetSDKBehaviorSettings("{\"c\":{\"upb\":[\"blocked\"]}}");
                cc.DisableSDKBehaviorSettingsUpdates();
            }, () => {
                Countly.UserDetails.Increment("blocked");
                Countly.UserDetails.SaveMax("blocked_after_truncation", 3);
                Countly.UserDetails.Push("allowed", "a");
            }, TestHelper.Dict("allowed", TestHelper.Dict("$push", "a")));
        }

        [Fact]
        /// <summary>
        /// The user property cache limit of the SDK Behavior Settings caps how many keys hold pending modifiers,
        /// while a pending key still takes more modifiers
        /// </summary>
        public void Modifiers_UserPropertyCacheLimit()
        {
            ValidateSingleModifierRequest(cc => {
                cc.SetSDKBehaviorSettings("{\"c\":{\"upcl\":2}}");
                cc.DisableSDKBehaviorSettingsUpdates();
            }, () => {
                Countly.UserDetails.Increment("k1");
                Countly.UserDetails.Increment("k2");
                Countly.UserDetails.Increment("k3");
                Countly.UserDetails.Push("k1", "a");
            }, TestHelper.Dict(
                "k1", TestHelper.Dict("$inc", 1, "$push", "a"),
                "k2", TestHelper.Dict("$inc", 1)));
        }

        [Fact]
        /// <summary>
        /// When the server answers with an error, the modifier request stays queued and is later sent unchanged
        /// </summary>
        public void Modifiers_ServerError_RequestKeptForRetry()
        {
            bool serverFails = true;
            MockHttpServer server = InitWithMockServer(null, body => serverFails ? "{\"error\":\"unavailable\"}" : null);

            Countly.UserDetails.Increment("visits");
            SaveAndUpload(server);

            Assert.Single(Countly.Instance.StoredRequests);
            serverFails = false;
            Countly.Instance.Upload().Wait();
            List<MockHttpServer.RequestInfo> requests = UserDetailsRequests(server);

            Assert.Empty(Countly.Instance.StoredRequests);
            Assert.Equal(2, requests.Count);
            ValidateCustomRequest(requests[0], TestHelper.Dict("visits", TestHelper.Dict("$inc", 1)));
            ValidateCustomRequest(requests[1], TestHelper.Dict("visits", TestHelper.Dict("$inc", 1)));
            server.Dispose();
        }

        [Fact]
        /// <summary>
        /// With "DisableAutoSendUserDetails" the user details snapshot is re-sent whole on every save,
        /// so modifiers get their own queued request and are sent only once
        /// </summary>
        public void Modifiers_AutoSendDisabled_SentOnce()
        {
            MockHttpServer server = InitWithMockServer(cc => cc.DisableAutoSendUserDetails());

            Countly.UserDetails.Increment("visits");
            Countly.UserDetails.Save();
            WaitUntil(() => !Countly.UserDetails.isChanged && Countly.Instance.StoredRequests.Count == 0 && !Countly.Instance.uploadInProgress);
            Countly.UserDetails.Name = "John";
            Countly.UserDetails.Save();
            WaitUntil(() => !Countly.UserDetails.isChanged && Countly.Instance.StoredRequests.Count == 0 && !Countly.Instance.uploadInProgress);

            List<MockHttpServer.RequestInfo> requests = UserDetailsRequests(server);
            List<MockHttpServer.RequestInfo> modifierRequests = requests.Where(r => r.Params["user_details"].Contains("$inc")).ToList();
            Assert.Single(modifierRequests);
            ValidateCustomRequest(modifierRequests[0], TestHelper.Dict("visits", TestHelper.Dict("$inc", 1)));
            TestHelper.ValidateRequest(requests.Last().Params, TestHelper.Dict("user_details", TestHelper.Json("name", "John")));
            server.Dispose();
        }

        [Fact]
        /// <summary>
        /// Modifiers recorded from several threads at once are all kept
        /// </summary>
        public void Modifiers_ConcurrentCalls_AllKept()
        {
            ValidateSingleModifierRequest(() => {
                Thread[] threads = new Thread[4];
                for (int i = 0; i < threads.Length; i++) {
                    threads[i] = new Thread(() => {
                        for (int j = 0; j < 50; j++) {
                            Countly.UserDetails.Push("tags", "v");
                        }
                    });
                    threads[i].Start();
                }
                foreach (Thread thread in threads) {
                    thread.Join();
                }
            }, TestHelper.Dict("tags", TestHelper.Dict("$push", Enumerable.Repeat("v", 200).ToArray())));
        }

        [Theory]
        [InlineData(true, true)]
        [InlineData(false, true)]
        [InlineData(false, false)]
        /// <summary>
        /// Without the "Users" consent no user detail is stored or sent, neither on its own nor with a session or an event,
        /// whether the app saves it or the SDK does
        /// </summary>
        public void UserDetails_WithoutUsersConsent_AreNotStoredOrSent(bool autoSendUserDetails, bool manualSave)
        {
            using (MockHttpServer server = new MockHttpServer()) {
                InitWithConsent(server, autoSendUserDetails, false, manualSave);

                Countly.UserDetails.Name = "secret_name";
                Countly.UserDetails.Custom.Add("secret_key", "secret_value");
                Countly.UserDetails.Save();
                Assert.DoesNotContain("secret", StoredUserDetails());
                Countly.Instance.SessionBegin().Wait();
                Countly.UserDetails.Email = "secret_mail";
                Countly.RecordEvent("purchase").Wait();
                Countly.Instance.SessionEnd().Wait();
                Countly.Instance.Upload().Wait();

                Assert.Contains(server.Requests, r => r.Params.ContainsKey("begin_session"));
                Assert.Contains(server.Requests, r => r.Params.ContainsKey("events"));
                Assert.Empty(UserDetailsRequests(server));
            }
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        /// <summary>
        /// Only the user details set after the "Users" consent was given are sent, not those set before it
        /// </summary>
        public void UserDetails_SetBeforeUsersConsent_AreNotSentAfterIt(bool autoSendUserDetails)
        {
            using (MockHttpServer server = new MockHttpServer()) {
                InitWithConsent(server, autoSendUserDetails, false);

                Countly.UserDetails.Name = "too_early";
                SetUsersConsent(true);
                Countly.UserDetails.Username = "in_time";
                Countly.UserDetails.Save();
                Countly.RecordEvent("purchase").Wait();
                WaitUntil(() => UserDetailsRequests(server).Count > 0 && !Countly.Instance.uploadInProgress);

                Assert.Equal("{\"username\":\"in_time\"}", Assert.Single(UserDetailsRequests(server)).Params["user_details"]);
            }
        }

        [Fact]
        /// <summary>
        /// A user detail that the app sets while the request with the new consent is on its way is kept
        /// </summary>
        public void UserDetails_SetWhileUsersConsentIsBeingSent_AreKept()
        {
            bool consentIsGiven = false;
            Func<string, string> setDuringConsentRequest = body => {
                if (consentIsGiven && body.Contains("consent=")) {
                    consentIsGiven = false;
                    Countly.UserDetails.Name = "in_time";
                }
                return null;
            };
            using (MockHttpServer server = new MockHttpServer(setDuringConsentRequest)) {
                InitWithConsent(server, true, false);

                consentIsGiven = true;
                SetUsersConsent(true);
                Countly.RecordEvent("purchase").Wait();
                Countly.Instance.Upload().Wait();

                Assert.Equal("{\"name\":\"in_time\"}", Assert.Single(UserDetailsRequests(server)).Params["user_details"]);
            }
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        /// <summary>
        /// Removing the "Users" consent drops the user details that wait, from the storage too. With automatic sending a save
        /// has already queued them, and what was queued with the consent is still sent.
        /// </summary>
        public void UserDetails_UsersConsentRemoved_WaitingOnesAreDropped(bool autoSendUserDetails)
        {
            using (MockHttpServer server = new MockHttpServer()) {
                InitWithConsent(server, autoSendUserDetails, true);
                Countly.Instance.deferUpload = true;

                Countly.UserDetails.Name = "saved_name";
                Countly.UserDetails.Save();
                Countly.UserDetails.Email = "waiting_mail";
                SetUsersConsent(false);
                Assert.DoesNotContain("saved_name", StoredUserDetails());
                SetUsersConsent(true);
                Countly.Instance.deferUpload = false;
                Countly.UserDetails.Save();
                Countly.RecordEvent("purchase").Wait();
                Countly.Instance.Upload().Wait();

                Assert.Equal(autoSendUserDetails ? 1 : 0, UserDetailsRequests(server).Count);
                Assert.Equal(autoSendUserDetails, server.Requests.Any(r => r.Body.Contains("saved_name")));
                Assert.DoesNotContain(server.Requests, r => r.Body.Contains("waiting_mail"));
            }
        }

        [Fact]
        /// <summary>
        /// User details that are being sent while the "Users" consent is removed are not sent again when that send fails
        /// </summary>
        public void UserDetails_BeingSentWhileUsersConsentIsRemoved_AreNotSentAgain()
        {
            bool failed = false;
            Func<string, string> removeDuringSend = body => {
                if (body.Contains("held_name")) {
                    SetUsersConsent(false);
                }
                return null;
            };
            using (MockHttpServer server = new MockHttpServer(removeDuringSend, body => {
                failed = body.Contains("held_name");
                return failed ? 503 : 200;
            })) {
                InitWithConsent(server, false, true);

                Countly.UserDetails.Name = "held_name";
                Countly.UserDetails.Save();
                WaitUntil(() => failed && !Countly.Instance.uploadInProgress);
                SetUsersConsent(true);
                Countly.RecordEvent("purchase").Wait();
                Countly.Instance.Upload().Wait();

                Assert.Contains("held_name", Assert.Single(UserDetailsRequests(server)).Params["user_details"]);
                Assert.False(Countly.UserDetails.isChanged);
            }
        }

        [Fact]
        /// <summary>
        /// User details that were saved with the "Users" consent, but not sent before the app ended, wait for the consent of the
        /// next start. Until then they do not count as a request that is left.
        /// </summary>
        public void UserDetails_OfTheLastRun_WaitForUsersConsent()
        {
            bool down = true;
            using (MockHttpServer server = new MockHttpServer(null, _ => down ? 503 : 200)) {
                InitWithConsent(server, false, true);
                Countly.UserDetails.Name = "name_of_the_last_run";
                Countly.UserDetails.Save();
                WaitUntil(() => UserDetailsRequests(server).Count > 0 && !Countly.Instance.uploadInProgress);
                Countly.Instance.HaltInternal(false).Wait();

                down = false;
                int sentBefore = UserDetailsRequests(server).Count;
                InitWithConsent(server, false, false);
                Countly.Instance.SessionBegin().Wait();
                Countly.RecordEvent("purchase").Wait();
                Assert.Equal("0", Assert.Single(server.Requests.Where(r => r.Params.ContainsKey("begin_session"))).Params["rr"]);
                Assert.Contains(server.Requests, r => r.Params.ContainsKey("events"));
                Assert.Equal(sentBefore, UserDetailsRequests(server).Count);

                SetUsersConsent(true);
                Assert.Equal(sentBefore + 1, UserDetailsRequests(server).Count);
                Assert.Equal("{\"name\":\"name_of_the_last_run\"}", UserDetailsRequests(server).Last().Params["user_details"]);
            }
        }

        [Fact]
        /// <summary>
        /// User details that are set before the init are sent when the config gives the "Users" consent
        /// </summary>
        public void UserDetails_SetBeforeInit_AreSentWithTheConsentOfTheConfig()
        {
            using (MockHttpServer server = new MockHttpServer()) {
                Countly.UserDetails.Name = "early_name";
                InitWithConsent(server, true, true);
                Countly.RecordEvent("purchase").Wait();
                Countly.Instance.Upload().Wait();

                Assert.Equal("{\"name\":\"early_name\"}", Assert.Single(UserDetailsRequests(server)).Params["user_details"]);
            }
        }

        [Fact]
        /// <summary>
        /// A user picture is uploaded only with the "Users" consent
        /// </summary>
        public void UploadUserPicture_RequiresUsersConsent()
        {
            using (MockHttpServer server = new MockHttpServer()) {
                InitWithConsent(server, true, false);
                Assert.False(Countly.UserDetails.UploadUserPicture(new MemoryStream(new byte[] { 1, 2, 3 })).Result);
                Assert.Empty(UserDetailsRequests(server));

                SetUsersConsent(true);
                Assert.True(Countly.UserDetails.UploadUserPicture(new MemoryStream(new byte[] { 1, 2, 3 })).Result);
                Assert.Single(UserDetailsRequests(server));
            }
        }

        /// <summary>
        /// Initializes the SDK against the given mock server with consent required, where every consent but "Users" is given
        /// </summary>
        private static void InitWithConsent(MockHttpServer server, bool autoSendUserDetails, bool usersConsent, bool manualSave = true)
        {
            CountlyConfig cc = TestHelper.GetConfig();
            cc.serverUrl = server.Url;
            cc.consentRequired = true;
            cc.givenConsent = TestHelper.AllConsentValues(true);
            cc.givenConsent[ConsentFeatures.Users] = usersConsent;
            if (!autoSendUserDetails) {
                cc.DisableAutoSendUserDetails();
            }
            if (!manualSave) {
                cc.DisableManualUserDetailsSave();
            }
            Countly.Instance.Init(cc).Wait();
        }

        /// <summary>
        /// Gives or removes only the "Users" consent
        /// </summary>
        private static void SetUsersConsent(bool given)
        {
            Countly.Instance.SetConsent(new Dictionary<ConsentFeatures, bool> { { ConsentFeatures.Users, given } }).Wait();
        }

        /// <summary>
        /// The user details in the storage as text, empty when there are none
        /// </summary>
        private static string StoredUserDetails()
        {
            CountlyUserDetails stored = Storage.Instance.LoadFromFile<CountlyUserDetails>(userDetailsFilename).Result;
            return stored == null ? "" : stored.ToString();
        }

        /// <summary>
        /// Initializes the SDK against a new mock server, after letting the test adjust the configuration
        /// </summary>
        private static MockHttpServer InitWithMockServer(Action<CountlyConfig> configure = null, Func<string, string> customResponse = null)
        {
            MockHttpServer server = new MockHttpServer(customResponse);
            CountlyConfig cc = TestHelper.GetConfig();
            cc.serverUrl = server.Url;
            configure?.Invoke(cc);
            Countly.Instance.Init(cc).Wait();
            return server;
        }

        /// <summary>
        /// Saves the user details, uploads the request it queues and returns the user details requests the server received
        /// </summary>
        private static List<MockHttpServer.RequestInfo> SaveAndUpload(MockHttpServer server)
        {
            Countly.UserDetails.Save();
            WaitUntil(() => Countly.Instance.StoredRequests.Count > 0);
            Countly.Instance.Upload().Wait();
            return UserDetailsRequests(server);
        }

        /// <summary>
        /// Returns the requests the server received that carry user details
        /// </summary>
        private static List<MockHttpServer.RequestInfo> UserDetailsRequests(MockHttpServer server)
        {
            return TestHelper.NonServerConfigRequests(server).Where(r => r.Params.ContainsKey("user_details")).ToList();
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        /// <summary>
        /// A custom property without a name is ignored, and the others are sent
        /// </summary>
        public void CustomProperty_WithoutName_IsIgnored(string name)
        {
            using (MockHttpServer server = new MockHttpServer()) {
                CountlyConfig cc = TestHelper.GetConfig();
                cc.serverUrl = server.Url;
                Countly.Instance.deferUpload = false;
                Countly.Instance.Init(cc).Wait();

                Countly.UserDetails.Custom.Add(name, "added");
                Countly.UserDetails.Custom[name] = "set";
                Countly.UserDetails.Custom.Add("plan", "trial");
                Countly.UserDetails.Save();
                Countly.Instance.Upload().Wait();

                Assert.Equal("{\"custom\":{\"plan\":\"trial\"}}", Assert.Single(UserDetailsRequests(server)).Params["user_details"]);
            }
        }

        [Fact]
        /// <summary>
        /// A custom property that an earlier version stored without a name is left out, and the others are sent
        /// </summary>
        public void StoredCustomProperty_WithoutName_IsLeftOut()
        {
            CustomInfo stored = new CustomInfo();
            stored.items.Add(new CustomInfoItem(null, "nameless"));
            stored.items.Add(new CustomInfoItem("plan", "trial"));

            Assert.Equal(new Dictionary<string, string> { { "plan", "trial" } }, stored.ToDictionary());
        }

        /// <summary>
        /// Polls the condition until it holds, failing after five seconds, since user details are saved by an async void handler
        /// </summary>
        private static void WaitUntil(Func<bool> condition)
        {
            DateTime deadline = DateTime.Now.AddSeconds(5);
            while (!condition()) {
                Assert.True(DateTime.Now < deadline, "Timed out waiting for the user details request");
                Thread.Sleep(10);
            }
        }

        /// <summary>
        /// Records modifiers on a freshly initialized SDK, saves, and asserts the single user details request the server receives
        /// </summary>
        private static void ValidateSingleModifierRequest(Action modify, IDictionary<string, object> expectedCustom)
        {
            ValidateSingleModifierRequest(null, modify, expectedCustom);
        }

        /// <summary>
        /// Records modifiers on an SDK initialized with the adjusted configuration, saves, and asserts the single user details request the server receives
        /// </summary>
        private static void ValidateSingleModifierRequest(Action<CountlyConfig> configure, Action modify, IDictionary<string, object> expectedCustom)
        {
            MockHttpServer server = InitWithMockServer(configure);

            modify();
            List<MockHttpServer.RequestInfo> requests = SaveAndUpload(server);

            Assert.Single(requests);
            ValidateCustomRequest(requests[0], expectedCustom);
            server.Dispose();
        }

        /// <summary>
        /// Asserts that the request's user details hold exactly the given "custom" object and nothing else
        /// </summary>
        private static void ValidateCustomRequest(MockHttpServer.RequestInfo request, IDictionary<string, object> expectedCustom)
        {
            TestHelper.ValidateRequest(request.Params, TestHelper.Dict("user_details", TestHelper.Json("custom", expectedCustom)));
        }
    }
}
