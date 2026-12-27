using System.Threading.Tasks;
using CountlySDK;
using CountlySDK.Entities;
using Xunit;

[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace TestProject_common
{
    static class CountlyImpl
    {
        public static void SetPCLStorageIfNeeded()
        {
            // this platform needs no extra storage
        }

        public static async Task StartLegacyCountlySession(string serverUrl, string appKey, string appVersion)
        {
            CountlyConfig config = new CountlyConfig {
                serverUrl = serverUrl,
                appKey = appKey,
                appVersion = appVersion
            };
            config.DisableAutoSendUserDetails().DisableManualUserDetailsSave();

            await Countly.Instance.Init(config);
            await Countly.Instance.SessionBegin();
        }

        public static CountlyConfig CreateCountlyConfig()
        {
            return new CountlyConfig { serverUrl = ServerInfo.serverURL, appKey = ServerInfo.appKey, appVersion = ServerInfo.appVersion };
        }
    }
}
