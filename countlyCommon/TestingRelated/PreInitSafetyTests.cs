using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CountlySDK;
using CountlySDK.Entities;
using Xunit;
using static CountlySDK.CountlyCommon.CountlyBase;

namespace TestProject_common
{
    /// <summary>
    /// Public entry points must not crash the host app when they are called before Init
    /// (a common race: an async Init running while telemetry calls arrive). In the
    /// never-initialized state Configuration is null, and several guards used to dereference
    /// Configuration.backendMode before the IsInitialized() check, throwing a
    /// NullReferenceException. These tests pin the "no throw, no-op" contract.
    /// </summary>
    public class PreInitSafetyTests : IDisposable
    {
        public PreInitSafetyTests()
        {
            TestHelper.CleanDataFiles();
            Countly.Halt();
            TestHelper.CleanDataFiles();
            // Simulate the genuine never-initialized state: Halt clears ServerUrl/AppKey but
            // intentionally leaves Configuration set, so we null it explicitly here.
            Countly.Instance.Configuration = null;
        }

        public void Dispose()
        {
        }

        [Fact]
        public async Task RecordEvent_BeforeInit_ReturnsFalseWithoutThrowing()
        {
            bool result = await Countly.RecordEvent("pre_init_event");
            Assert.False(result);
        }

        [Fact]
        public async Task RecordView_BeforeInit_ReturnsFalseWithoutThrowing()
        {
            bool result = await Countly.Instance.RecordView("pre_init_view");
            Assert.False(result);
        }

        [Fact]
        /// <summary>Recording a view with segmentation before Init is ignored without throwing.</summary>
        public async Task RecordViewWithSegmentation_BeforeInit_ReturnsFalseWithoutThrowing()
        {
            bool result = await Countly.Instance.RecordView("pre_init_view", TestHelper.Segm("color", "red"));
            Assert.False(result);
        }

        [Fact]
        public async Task RecordException_BeforeInit_ReturnsFalseWithoutThrowing()
        {
            bool result = await Countly.RecordException("err", "stack", null, false);
            Assert.False(result);
        }

        [Fact]
        public async Task SetLocation_BeforeInit_ReturnsFalseWithoutThrowing()
        {
            bool result = await Countly.Instance.SetLocation("12.34,56.78");
            Assert.False(result);
        }

        [Fact]
        public async Task DisableLocation_BeforeInit_ReturnsFalseWithoutThrowing()
        {
            bool result = await Countly.Instance.DisableLocation();
            Assert.False(result);
        }

        [Fact]
        public void StartEvent_BeforeInit_DoesNotThrow()
        {
            Countly.Instance.StartEvent("pre_init_timed");
        }

        [Fact]
        public void AddCrashBreadCrumb_BeforeInit_DoesNotThrow()
        {
            Countly.Instance.AddCrashBreadCrumb("crumb");
        }

        [Fact]
        public async Task ChangeDeviceId_BeforeInit_DoesNotThrow()
        {
            await Countly.Instance.ChangeDeviceId("new_device_id");
        }

        [Fact]
        public async Task SetConsent_BeforeInit_DoesNotThrow()
        {
            await Countly.Instance.SetConsent(new Dictionary<ConsentFeatures, bool> { { ConsentFeatures.Events, true } });
        }

        [Fact]
        /// <summary>Changing the server URL or the app key and the queue operations before Init are ignored without throwing.</summary>
        public async Task ServerUrlAppKeyAndQueueCalls_BeforeInit_AreIgnoredWithoutThrowing()
        {
            await Countly.Instance.ChangeServerUrl("https://example.com");
            await Countly.Instance.ChangeAppKey("new_app_key");
            Countly.Instance.FlushQueues();
            Countly.Instance.ReplaceAllAppKeysInQueueWithCurrentAppKey();
            Countly.Instance.RemoveDifferentAppKeysFromQueue();
            await Countly.Instance.AttemptToSendStoredRequests();

            Assert.False(Countly.Instance.IsInitialized());
            Assert.Null(Countly.Instance.Configuration);
        }

        [Fact]
        /// <summary>Asking for the backend mode before Init returns null without throwing.</summary>
        public void BackendMode_BeforeInit_ReturnsNullWithoutThrowing()
        {
            Assert.Null(Countly.Instance.BackendMode());
        }

        [Fact]
        /// <summary>User details saved before Init are kept without throwing, and go out with the first event after it.</summary>
        public void UserDetailsSave_BeforeInit_IsSentAfterIt()
        {
            Countly.UserDetails.Name = "early_name";
            Countly.UserDetails.Custom.Add("plan", "trial");
            Countly.UserDetails.Save();

            using (MockHttpServer server = new MockHttpServer()) {
                Countly.Instance.deferUpload = false;
                Countly.Instance.Init(new CountlyConfig { serverUrl = server.Url, appKey = "APP_KEY", appVersion = "1.0" }).Wait();
                Countly.RecordEvent("purchase").Wait();
                Countly.Instance.Upload().Wait();

                string details = server.Requests.Single(request => request.Params.ContainsKey("user_details")).Params["user_details"];
                Assert.Equal("{\"name\":\"early_name\",\"custom\":{\"plan\":\"trial\"}}", details);
            }
        }
    }
}
