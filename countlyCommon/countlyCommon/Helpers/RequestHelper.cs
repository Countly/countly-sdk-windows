using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using CountlySDK.CountlyCommon.Entities;
using CountlySDK.Helpers;
using Newtonsoft.Json;
using static CountlySDK.CountlyCommon.CountlyBase;
using static CountlySDK.Helpers.TimeHelper;

namespace CountlySDK.CountlyCommon.Helpers
{
    /// <summary>
    /// The app and the user that a request belongs to
    /// </summary>
    internal sealed class RequestOwner
    {
        internal readonly string AppKey;
        internal readonly DeviceId DeviceId;

        /// <summary>
        /// Creates the owner of a request
        /// </summary>
        /// <param name="appKey">key of the app</param>
        /// <param name="deviceId">device ID of the user, with its type</param>
        internal RequestOwner(string appKey, DeviceId deviceId)
        {
            AppKey = appKey;
            DeviceId = deviceId;
        }
    }

    internal class RequestHelper
    {

        internal interface IRequestHelper
        {
            string GetAppKey();
            string GetSDKName();
            string GetSDKVersion();
            string GetAppVersion();
            Task<DeviceId> GetDeviceId();
            TimeInstant GetTimeInstant();
        }

        private readonly IRequestHelper _interface;

        internal RequestHelper(IRequestHelper exposed)
        {
            _interface = exposed;
        }

        /// <summary>
        /// Returns the app key the requests are built with now
        /// </summary>
        internal string GetAppKey()
        {
            return _interface.GetAppKey();
        }

        internal async Task<Dictionary<string, object>> GetBaseParams()
        {
            return GetBaseParams(await GetOwner());
        }

        /// <summary>
        /// Returns the app key and the device ID the requests are built with now
        /// </summary>
        private async Task<RequestOwner> GetOwner()
        {
            return new RequestOwner(_interface.GetAppKey(), await _interface.GetDeviceId());
        }

        /// <summary>
        /// Returns the parameters that every request has, for the given owner
        /// </summary>
        /// <param name="owner">app key and device ID to use</param>
        /// <returns>a new dictionary with a timestamp of its own</returns>
        private Dictionary<string, object> GetBaseParams(RequestOwner owner)
        {
            TimeInstant timeInstant = _interface.GetTimeInstant();
            Dictionary<string, object> baseParams = new Dictionary<string, object>
             {
                {"app_key", owner.AppKey},
                {"device_id", owner.DeviceId.deviceId},
                {"t", owner.DeviceId.Type()},
                {"sdk_name", _interface.GetSDKName()},
                {"sdk_version", _interface.GetSDKVersion()},
                {"timestamp", timeInstant.Timestamp},
                {"dow", timeInstant.Dow},
                {"hour", timeInstant.Hour},
                {"tz", timeInstant.Timezone},
            };
            if (!string.IsNullOrEmpty(_interface.GetAppVersion())) {
                baseParams.Add("av", _interface.GetAppVersion());
            }

            return baseParams;
        }


        internal string CreateConsentUpdateRequest(Dictionary<ConsentFeatures, bool> updatedConsentChanges)
        {
            Debug.Assert(updatedConsentChanges != null);
            Debug.Assert(updatedConsentChanges.Count > 0);

            string consentChanges = "{";
            ConsentFeatures[] consents = System.Enum.GetValues(typeof(ConsentFeatures)).Cast<ConsentFeatures>().ToArray();

            for (int a = 0; a < consents.Length; a++) {
                if (a != 0) { consentChanges += ","; }

                ConsentFeatures key = consents[a];
                bool value = updatedConsentChanges.ContainsKey(key) && updatedConsentChanges[key];

                switch (key) {
                    case ConsentFeatures.Crashes:
                        consentChanges += "\"crashes\":" + (value ? "true" : "false");
                        break;
                    case ConsentFeatures.Events:
                        consentChanges += "\"events\":" + (value ? "true" : "false");
                        break;
                    case ConsentFeatures.Location:
                        consentChanges += "\"location\":" + (value ? "true" : "false");
                        break;
                    case ConsentFeatures.Sessions:
                        consentChanges += "\"sessions\":" + (value ? "true" : "false");
                        break;
                    case ConsentFeatures.Users:
                        consentChanges += "\"users\":" + (value ? "true" : "false");
                        break;
                    case ConsentFeatures.Views:
                        consentChanges += "\"views\":" + (value ? "true" : "false");
                        break;
                    case ConsentFeatures.Feedback:
                        consentChanges += "\"feedback\":" + (value ? "true" : "false");
                        break;
                    case ConsentFeatures.StarRating:
                        consentChanges += "\"star-rating\":" + (value ? "true" : "false");
                        break;
                    case ConsentFeatures.Push:
                        consentChanges += "\"push\":" + (value ? "true" : "false");
                        break;
                    case ConsentFeatures.RemoteConfig:
                        consentChanges += "\"remote-config\":" + (value ? "true" : "false");
                        break;
                    case ConsentFeatures.Content:
                        consentChanges += "\"content\":" + (value ? "true" : "false");
                        break;
                    default:
                        consentChanges += "\"unknown\":false";
                        break;
                }
            }

            consentChanges += "}";

            return consentChanges;
        }

        /// <summary>
        /// Builds request by adding Base params into supplied queryParams parameters.
        /// The data is appended in the URL.
        /// </summary>
        /// <param name="queryParams"></param>
        /// <returns></returns>
        internal async Task<string> BuildRequest(IDictionary<string, object> queryParams = null)
        {
            return BuildRequest(await GetOwner(), queryParams);
        }

        /// <summary>
        /// Builds a request for the given owner, whatever the app key and the device ID are now
        /// </summary>
        /// <param name="owner">app key and device ID to use</param>
        /// <param name="queryParams">parameters to add to the ones that every request has</param>
        /// <returns>the request</returns>
        internal string BuildRequest(RequestOwner owner, IDictionary<string, object> queryParams = null)
        {
            IDictionary<string, object> requestData = GetBaseParams(owner);

            if (queryParams != null && queryParams.Count() > 0) {
                foreach (KeyValuePair<string, object> item in queryParams) {
                    if (!requestData.ContainsKey(item.Key)) {
                        requestData.Add(item.Key, item.Value);
                    }
                }
            }

            string data = BuildQueryString(requestData);

            return data;
        }

        /// <summary>
        /// Builds query string using supplied queryParams parameters.
        /// </summary>
        /// <param name="queryParams"></param>
        /// <returns></returns>
        internal string BuildQueryString(IDictionary<string, object> queryParams)
        {
            //  Dictionary<string, object> queryParams = JsonConvert.DeserializeObject<Dictionary<string, object>>(data);
            StringBuilder requestStringBuilder = new StringBuilder();

            //Query params supplied for creating request
            foreach (KeyValuePair<string, object> item in queryParams) {
                if (!string.IsNullOrEmpty(item.Key) && item.Value != null) {
                    requestStringBuilder.AppendFormat(requestStringBuilder.Length == 0 ? "{0}={1}" : "&{0}={1}", item.Key,
                        EscapeValue(item.Key, Convert.ToString(item.Value)));
                }
            }

            return requestStringBuilder.ToString();
        }

        /// <summary>
        /// Escapes the value of a request parameter. A device ID keeps the form it was always sent in, without an escape for separators,
        /// because the server takes a device ID in another form for a new user
        /// </summary>
        private static string EscapeValue(string key, string value)
        {
            bool isDeviceId = key == "device_id" || key == "old_device_id";
            return isDeviceId ? UtilityHelper.EscapeText(value, Uri.EscapeUriString) : UtilityHelper.EncodeDataForURL(value);
        }

        /// <summary>
        /// Serializer settings of request json, null values are ignored
        /// </summary>
        internal static readonly JsonSerializerSettings JsonSettings = new JsonSerializerSettings() { NullValueHandling = NullValueHandling.Ignore };

        /// <summary>
        /// Converts and object that has JsonSerializer annotations to String
        /// No formatting and null values are ignored
        /// </summary>
        /// <param name="obj"></param>
        /// <returns></returns>
        internal static string Json(object obj)
        {
            return JsonConvert.SerializeObject(obj, Formatting.None, JsonSettings);
        }
    }
}
