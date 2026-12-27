using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CountlySDK.CountlyCommon.Helpers;
using CountlySDK.CountlyCommon.Server.Responses;
using CountlySDK.Helpers;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using static CountlySDK.CountlyCommon.CountlyBase;

namespace CountlySDK.CountlyCommon
{
    internal class ModuleRemoteConfig : RemoteConfig
    {
        private readonly RequestHelper requestHelper;
        private readonly Func<string> ServerUrl;
        private readonly IDictionary<string, RCData> rcValues = new Dictionary<string, RCData>();
        private readonly object RCLock = new object();
        private readonly bool AutoEnrollEnabled;

        public ModuleRemoteConfig(RequestHelper requestHelper, Func<string> serverUrl, bool autoEnroll)
        {
            this.requestHelper = requestHelper;
            ServerUrl = serverUrl;
            AutoEnrollEnabled = autoEnroll;
        }

        public async Task DownloadKeys(List<string> keysToInclude = null, List<string> keysToOmit = null)
        {
            UtilityHelper.CountlyLogging("[ModuleRemoteConfig] FetchRemoteConfig called");

            IDictionary<string, object> rcParams = new Dictionary<string, object> {
                { "method", "rc" },
                { "metrics", Countly.Instance.GetSessionMetrics().ToString() }
            };

            List<string> includeKeys = ValidKeys(keysToInclude);
            List<string> omitKeys = ValidKeys(keysToOmit);
            bool fullValueUpdate = true;
            if (includeKeys.Count > 0)
            {
                rcParams.Add("keys", JsonConvert.SerializeObject(includeKeys));
                fullValueUpdate = false;
            }
            else if (omitKeys.Count > 0)
            {
                rcParams.Add("omit_keys", JsonConvert.SerializeObject(omitKeys));
                fullValueUpdate = false;
            }

            if (AutoEnrollEnabled)
            {
                rcParams.Add("oi", "1");
            }

            string serverUrl = ServerUrl();
            string appKey = requestHelper.GetAppKey();
            RequestResult requestResult = await Api.Instance.SendDirectRequest(serverUrl, await requestHelper.BuildRequest(rcParams));
            UtilityHelper.CountlyLogging("[ModuleRemoteConfig] FetchRemoteConfig, got server response code: [" + requestResult.responseCode + "], text: [" + requestResult.responseText + "]");
            if (requestResult.responseCode == 200 && requestResult.responseText != null)
            {
                try
                {
                    Dictionary<string, object> newValues = JsonConvert.DeserializeObject<Dictionary<string, object>>(requestResult.responseText);
                    if (serverUrl != ServerUrl() || appKey != requestHelper.GetAppKey())
                    {
                        UtilityHelper.CountlyLogging("[ModuleRemoteConfig] FetchRemoteConfig, the server URL or app key changed during the download, ignoring the answer");
                        return;
                    }
                    lock (RCLock)
                    {
                        if (fullValueUpdate)
                        {
                            rcValues.Clear();
                        }
                        foreach (KeyValuePair<string, object> kv in newValues)
                        {
                            rcValues[kv.Key] = new RCData
                            {
                                Value = kv.Value,
                                IsCurrentUsersData = true
                            };
                        }
                    }
                    UtilityHelper.CountlyLogging("[ModuleRemoteConfig] FetchRemoteConfig succeeded, fetched " + newValues.Count + " keys, full value update: [" + fullValueUpdate + "]");
                }
                catch (Exception ex)
                {
                    UtilityHelper.CountlyLogging("[ModuleRemoteConfig] FetchRemoteConfig failed to parse response: " + ex.Message, LogLevel.ERROR);
                }
            }
            else
            {
                UtilityHelper.CountlyLogging("[ModuleRemoteConfig] FetchRemoteConfig request failed request is not success ");
            }
        }

        /// <summary>
        /// The keys of a download call that are neither null nor empty
        /// </summary>
        /// <param name="keys">the keys given to the call, or null</param>
        /// <returns>the valid keys, never null</returns>
        private static List<string> ValidKeys(List<string> keys)
        {
            return keys == null ? new List<string>() : keys.Where(key => !string.IsNullOrEmpty(key)).ToList();
        }

        public IDictionary<string, RCData> GetValues()
        {
            lock (RCLock)
            {
                return new Dictionary<string, RCData>(rcValues);
            }
        }

        public RCData GetValue(string key)
        {
            if (string.IsNullOrEmpty(key)) {
                UtilityHelper.CountlyLogging("[ModuleRemoteConfig] GetValue, the key is null or empty, ignoring", LogLevel.WARNING);
                return null;
            }

            GetValues().TryGetValue(key, out RCData value);
            return value;
        }

        /// <summary>
        /// Removes the downloaded values, when they belong to another app
        /// </summary>
        internal void ClearValues()
        {
            lock (RCLock)
            {
                rcValues.Clear();
            }
        }

        public async Task EnrollIntoABTestsForKeys(List<string> keys)
        {
            if (Countly.Instance.ConsentIsUndecided) { return; }

            if (keys == null || keys.Count == 0) {
                UtilityHelper.CountlyLogging("[ModuleRemoteConfig] EnrollIntoABTestsForKeys, no keys provided, ignoring call", LogLevel.WARNING);
                ModuleHealthCheck.Track("w700");
                return;
            }

            IDictionary<string, object> abParams = new Dictionary<string, object> {
                { "method", "ab" },
                { "keys", JsonConvert.SerializeObject(keys) }
            };
            await Countly.Instance.AddRequest(await requestHelper.BuildRequest(abParams));
        }

        public async Task ExitABTestsForKeys(List<string> keys = null)
        {
            if (Countly.Instance.ConsentIsUndecided) { return; }

            IDictionary<string, object> abParams = new Dictionary<string, object> {
                { "method", "ab_opt_out" }
            };
            if (keys != null && keys.Count > 0) {
                abParams.Add("keys", JsonConvert.SerializeObject(keys));
            }
            await Countly.Instance.AddRequest(await requestHelper.BuildRequest(abParams));
        }
    }

    internal class MockRemoteConfig : RemoteConfig
    {
        internal MockRemoteConfig()
        {

        }

        async Task RemoteConfig.DownloadKeys(List<string> includeKeys, List<string> omitKeys)
        {
        }

        RCData RemoteConfig.GetValue(string key)
        {
            return new RCData();
        }

        IDictionary<string, RCData> RemoteConfig.GetValues()
        {
            return new Dictionary<string, RCData>();
        }

        async Task RemoteConfig.EnrollIntoABTestsForKeys(List<string> keys)
        {
        }

        async Task RemoteConfig.ExitABTestsForKeys(List<string> keys)
        {
        }
    }

    /// <summary>
    /// Represents a single Remote Config entry and its associated metadata.
    /// </summary>
    public class RCData
    {
        /// <summary>
        /// The value associated with the Remote Config key.
        /// This is a normalized CLR type (e.g. string, int, bool, double, or null).
        /// </summary>
        public object Value { get; internal set; }

        /// <summary>
        /// Indicates whether this value is specific to the current user
        /// </summary>
        public bool IsCurrentUsersData { get; internal set; }
    }

    /// <summary>
    /// Defines the contract for accessing and managing Remote Config data.
    /// </summary>
    public interface RemoteConfig
    {
        /// <summary>
        /// Downloads Remote Config values from the server.
        /// </summary>
        /// <param name="includeKeys">
        /// Optional list of keys to explicitly include in the download.
        /// When specified, only these keys will be requested, and only the keys the server returns replace
        /// the stored values; the other stored values stay.
        /// </param>
        /// <param name="omitKeys">
        /// Optional list of keys to exclude from the download, used when no key to include is given.
        /// These keys will be ignored even if they exist on the server, and their stored values stay.
        /// Without valid keys to include or omit, every stored value is replaced by the download.
        /// </param>
        /// <returns>
        /// A task that represents the asynchronous download operation.
        /// </returns>
        Task DownloadKeys(List<string> includeKeys = null, List<string> omitKeys = null);

        /// <summary>
        /// Returns a snapshot of all available Remote Config values.
        /// </summary>
        /// <returns>
        /// A dictionary mapping Remote Config keys to their corresponding data objects.
        /// </returns>
        IDictionary<string, RCData> GetValues();

        /// <summary>
        /// Returns the Remote Config data associated with the specified key.
        /// </summary>
        /// <param name="key">
        /// The Remote Config key to retrieve.
        /// </param>
        /// <returns>
        /// The corresponding <see cref="RCData"/> instance if the key exists;
        /// otherwise, <c>null</c>.
        /// </returns>
        RCData GetValue(string key);

        /// <summary>
        /// Enrolls the user into A/B tests for the given Remote Config keys (method=ab).
        /// A null or empty list is ignored.
        /// </summary>
        /// <param name="keys">The Remote Config keys to enroll into.</param>
        /// <returns>A task that represents the asynchronous enroll operation.</returns>
        Task EnrollIntoABTestsForKeys(List<string> keys);

        /// <summary>
        /// Exits the user from A/B tests for the given keys (method=ab_opt_out).
        /// Passing null or an empty list exits the user from ALL tests.
        /// </summary>
        /// <param name="keys">The keys to exit; null or empty exits all tests.</param>
        /// <returns>A task that represents the asynchronous exit operation.</returns>
        Task ExitABTestsForKeys(List<string> keys = null);
    }
}