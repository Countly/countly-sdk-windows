using System;
using System.Collections.Generic;
using System.Runtime.Serialization;
using System.Threading;
using System.Threading.Tasks;
using CountlySDK.CountlyCommon.Entities;
using CountlySDK.CountlyCommon.Helpers;
using CountlySDK.CountlyCommon.Server.Responses;
using CountlySDK.Entities;
using CountlySDK.Helpers;
using Newtonsoft.Json.Linq;
using static CountlySDK.CountlyCommon.CountlyBase;

namespace CountlySDK.CountlyCommon
{
    internal interface IServerConfigProvider
    {
        bool GetTrackingEnabled();
        bool GetNetworkingEnabled();
        bool GetSessionTrackingEnabled();
        bool GetViewTrackingEnabled();
        bool GetCustomEventTrackingEnabled();
        bool GetCrashReportingEnabled();
        bool GetLocationTrackingEnabled();
        bool GetEnterContentZoneEnabled();
        bool GetRefreshContentZoneEnabled();
    }

    internal class ModuleServerConfig : IServerConfigProvider
    {
        internal const string serverConfigFilename = "server_config.xml";

        private static readonly string[] BoolKeys = { "tracking", "networking", "cr", "log", "st", "vt", "cet", "crt", "lt", "ecz", "rcz", "bom" };
        private static readonly string[] PositiveIntKeys = { "rqs", "eqs", "sui", "scui", "lkl", "lvs", "lsv", "lbc", "ltlpt", "ltl", "upcl", "bom_at", "bom_ra", "bom_d" };
        // Listing filters (string arrays) + journey trigger events.
        private static readonly string[] StringArrayKeys = { "eb", "ew", "upb", "upw", "sb", "sw", "jte", "jtv" };
        // Per-event segmentation filters (objects mapping event name -> array of segmentation keys).
        private static readonly string[] ObjectKeys = { "esb", "esw" };
        // If a fetch carries one filter type, the stored opposite type is evicted per category-pairing rules.
        private static readonly string[] WhitelistKeys = { "ew", "upw", "sw", "esw" };
        private static readonly string[] BlacklistKeys = { "eb", "upb", "sb", "esb" };
        // Content zone poll interval; values below 15 seconds are rejected (matches the config setter).
        private const string ContentZoneIntervalKey = "czi";
        private const int ContentZoneIntervalMin = 15;
        // Drop-old-request time in hours; 0 disables the feature.
        private const string DropOldRequestTimeKey = "dort";
        // Share of the maximum request queue size up to which a slow answer pauses the queue, above 0 and at most 1.
        private const string BackoffQueuePercentageKey = "bom_rqp";

        private readonly RequestHelper requestHelper;
        private readonly Func<string> ServerUrl;
        private readonly object configLock = new object();

        // Effective gate state (defaults: allowed; only enter-content-zone defaults to off).
        private bool currentTracking = true;
        private bool currentNetworking = true;
        private bool currentSessionTracking = true;
        private bool currentViewTracking = true;
        private bool currentCustomEventTracking = true;
        private bool currentCrashReporting = true;
        private bool currentLocationTracking = true;
        private bool currentEnterContentZone = false;
        private bool currentRefreshContentZone = true;

        // Listing filters: empty set = no filtering. Each is a blacklist unless its whitelist flag is set.
        private HashSet<string> eventFilter = new HashSet<string>();
        private bool eventFilterIsWhitelist = false;
        private HashSet<string> userPropertyFilter = new HashSet<string>();
        private bool userPropertyFilterIsWhitelist = false;
        private HashSet<string> segmentationFilter = new HashSet<string>();
        private bool segmentationFilterIsWhitelist = false;
        private Dictionary<string, HashSet<string>> eventSegmentationFilter = new Dictionary<string, HashSet<string>>();
        private bool eventSegmentationFilterIsWhitelist = false;
        private HashSet<string> journeyTriggerEvents = new HashSet<string>();
        private HashSet<string> journeyTriggerViews = new HashSet<string>();
        // the content triggers ("jt") next to the settings, null when the answer has none
        private ContentTriggers currentContentTriggers;
        private bool autoContentTriggersDisabled;
        // whether the 'ecz' entry is decided: by the settings in use at init, else by the first answer of the run
        private bool eczDecided;
        private bool eczDecision;

        // Requests older than this many hours are dropped from the queue (0 = disabled).
        private int currentDropOldRequestTime = 0;
        private int currentUserPropertyCacheLimit = 100;

        // Request queue backoff: on/off, accepted answer time in seconds, queue share, request age in hours, pause in seconds.
        private bool currentBackoffEnabled = true;
        private int currentBackoffAcceptedTimeout = 10;
        private double currentBackoffQueuePercentage = 0.5;
        private int currentBackoffRequestAge = 24;
        private int currentBackoffDuration = 60;

        // SBS self-refresh interval in HOURS (server-tunable via 'scui'). Default 4h.
        private int currentServerConfigUpdateInterval = 4;

        private bool updatesDisabled = false;
        private JObject providedConfig = null;   // sanitized inner config from developer-provided settings
        private JObject storedConfig = null;     // sanitized inner config from the persisted envelope
        private JObject storedFullConfig = null; // full {v,t,c} envelope (for merge + persist)

        private System.Threading.Timer refreshTimer = null;

        // true when a fetch was put off, because the consent is undecided
        internal bool fetchWaits;

        public ModuleServerConfig(RequestHelper requestHelper, Func<string> serverUrl)
        {
            this.requestHelper = requestHelper;
            ServerUrl = serverUrl;
        }

        public bool GetTrackingEnabled() { lock (configLock) { return currentTracking; } }

        public bool GetNetworkingEnabled() { lock (configLock) { return currentNetworking; } }

        public bool GetSessionTrackingEnabled() { lock (configLock) { return currentSessionTracking; } }

        public bool GetViewTrackingEnabled() { lock (configLock) { return currentViewTracking; } }

        public bool GetCustomEventTrackingEnabled() { lock (configLock) { return currentCustomEventTracking; } }

        public bool GetCrashReportingEnabled() { lock (configLock) { return currentCrashReporting; } }

        public bool GetLocationTrackingEnabled() { lock (configLock) { return currentLocationTracking; } }

        public bool GetEnterContentZoneEnabled() { lock (configLock) { return currentEnterContentZone; } }

        public bool GetRefreshContentZoneEnabled() { lock (configLock) { return currentRefreshContentZone; } }

        internal int GetDropOldRequestTimeHours() { lock (configLock) { return currentDropOldRequestTime; } }

        internal int GetUserPropertyCacheLimit() { lock (configLock) { return currentUserPropertyCacheLimit; } }

        /// <summary>Whether a slow answer may pause the request queue ("bom").</summary>
        internal bool GetBackoffEnabled() { lock (configLock) { return currentBackoffEnabled; } }

        /// <summary>The answer time in seconds from which a queued request counts as slow ("bom_at").</summary>
        internal int GetBackoffAcceptedTimeoutSeconds() { lock (configLock) { return currentBackoffAcceptedTimeout; } }

        /// <summary>The share of the maximum request queue size up to which a slow answer pauses the queue ("bom_rqp").</summary>
        internal double GetBackoffQueuePercentage() { lock (configLock) { return currentBackoffQueuePercentage; } }

        /// <summary>The age in hours up to which a slowly answered request pauses the queue ("bom_ra").</summary>
        internal int GetBackoffRequestAgeHours() { lock (configLock) { return currentBackoffRequestAge; } }

        /// <summary>How many seconds the request queue is paused ("bom_d").</summary>
        internal int GetBackoffDurationSeconds() { lock (configLock) { return currentBackoffDuration; } }

        internal bool IsEventKeyAllowed(string key) { lock (configLock) { return IsAllowedByFilter(key, eventFilter, eventFilterIsWhitelist); } }

        internal bool IsUserPropertyAllowed(string key) { lock (configLock) { return IsAllowedByFilter(key, userPropertyFilter, userPropertyFilterIsWhitelist); } }

        internal bool IsJourneyTriggerEvent(string key) { lock (configLock) { return journeyTriggerEvents.Contains(key); } }

        internal bool IsJourneyTriggerView(string name) { lock (configLock) { return journeyTriggerViews.Contains(name); } }

        /// <summary>The content triggers the server sent, null when it sent none or an invalid value, or when they are turned off.</summary>
        internal ContentTriggers GetContentTriggers() { lock (configLock) { return currentContentTriggers; } }

        /// <summary>
        /// Whether the SDK enters the content zone because of 'ecz': the settings in use at init decide,
        /// and without stored or provided settings the first behavior settings answer of the run. A
        /// later change takes effect at the next init.
        /// </summary>
        internal bool GetEnterContentZoneDecision() { lock (configLock) { return eczDecided && eczDecision; } }

        /// <summary>Empty filter = everything allowed; whitelist keeps listed keys, blacklist drops them.</summary>
        private static bool IsAllowedByFilter(string key, HashSet<string> filter, bool isWhitelist)
        {
            if (filter.Count == 0) { return true; }
            bool contains = filter.Contains(key);
            return isWhitelist ? contains : !contains;
        }

        /// <summary>Applies the global (sb/sw) then the per-event (esb/esw) segmentation filters in place.</summary>
        internal void FilterEventSegmentation(string eventKey, Segmentation segmentation)
        {
            if (segmentation == null || segmentation.segmentation == null || segmentation.segmentation.Count == 0) { return; }
            lock (configLock) {
                if (segmentationFilter.Count > 0) {
                    RemoveFilteredItems(segmentation, segmentationFilter, segmentationFilterIsWhitelist);
                }
                HashSet<string> eventRules;
                if (eventSegmentationFilter.TryGetValue(eventKey, out eventRules) && eventRules.Count > 0) {
                    RemoveFilteredItems(segmentation, eventRules, eventSegmentationFilterIsWhitelist);
                }
            }
        }

        private static void RemoveFilteredItems(Segmentation segmentation, HashSet<string> filter, bool isWhitelist)
        {
            List<SegmentationItem> items = segmentation.segmentation;
            for (int i = items.Count - 1; i >= 0; i--) {
                if (!IsAllowedByFilter(items[i].Key, filter, isWhitelist)) {
                    UtilityHelper.CountlyLogging("[ModuleServerConfig] FilterEventSegmentation, segmentation key filtered out by server config: " + items[i].Key);
                    items.RemoveAt(i);
                }
            }
        }

        /// <summary>Applies the user property filter (upb/upw) and the cache limit (upcl) to custom user properties.</summary>
        internal CustomInfo FilterUserProperties(CustomInfo properties)
        {
            lock (configLock) {
                CustomInfo result = new CustomInfo();
                int count = 0;
                foreach (CustomInfoItem item in properties.CopyItems()) {
                    if (!IsAllowedByFilter(item.Name, userPropertyFilter, userPropertyFilterIsWhitelist)) {
                        UtilityHelper.CountlyLogging("[ModuleServerConfig] FilterUserProperties, user property filtered out by server config: " + item.Name);
                        continue;
                    }
                    if (count >= currentUserPropertyCacheLimit) {
                        UtilityHelper.CountlyLogging("[ModuleServerConfig] FilterUserProperties, user property cache limit [" + currentUserPropertyCacheLimit + "] reached, dropping: " + item.Name, LogLevel.WARNING);
                        ModuleHealthCheck.Track("w203");
                        continue;
                    }
                    result.Add(item.Name, item.Value, item.IsJson);
                    count++;
                }
                return result;
            }
        }

        /// <summary>
        /// Synchronously loads stored settings, parses developer-provided settings, and applies
        /// both (provided first, stored second) to the effective configuration. No network I/O.
        /// </summary>
        internal void InitializeServerConfig(CountlyConfigBase config)
        {
            currentDropOldRequestTime = config.backendMode ? 0 : config.RequestDropAgeHours;
            updatesDisabled = config.sdkBehaviorSettingsUpdatesDisabled;
            autoContentTriggersDisabled = config.autoContentTriggersDisabled;
            providedConfig = Sanitize(ExtractConfigObject(config.providedSdkBehaviorSettings));
            LoadStoredConfig();
            ApplyEffectiveConfig();
            lock (configLock) {
                if (storedFullConfig == null && !autoContentTriggersDisabled) {
                    currentContentTriggers = ContentTriggers.Parse(ExtractContentTriggers(config.providedSdkBehaviorSettings));
                }
                if ((storedConfig != null && storedConfig.HasValues) || (providedConfig != null && providedConfig.HasValues)) {
                    eczDecided = true;
                    eczDecision = currentEnterContentZone;
                }
            }
        }

        /// <summary>The "jt" value of settings the developer provided, null when they have none.</summary>
        private static JToken ExtractContentTriggers(string json)
        {
            if (string.IsNullOrEmpty(json)) { return null; }
            try {
                return JObject.Parse(json)["jt"];
            } catch (Exception) {
                return null;
            }
        }

        private void LoadStoredConfig()
        {
            ServerConfigEntity entity = Storage.Instance.LoadFromFile<ServerConfigEntity>(serverConfigFilename).Result;
            if (entity == null || string.IsNullOrEmpty(entity.Json)) { return; }
            try {
                JObject env = JObject.Parse(entity.Json);
                if (!ValidateEnvelope(env)) { return; }
                storedFullConfig = env;
                storedConfig = Sanitize((JObject)env["c"]);
                currentContentTriggers = autoContentTriggersDisabled ? null : ContentTriggers.Parse(env["jt"]);
            } catch (Exception ex) {
                UtilityHelper.CountlyLogging("[ModuleServerConfig] LoadStoredConfig, failed to parse stored config: " + ex.Message, LogLevel.ERROR);
                ModuleHealthCheck.Track("e503");
            }
        }

        private void ApplyEffectiveConfig()
        {
            ApplyConfigMap(providedConfig);
            ApplyConfigMap(storedConfig);
        }

        private void ApplyConfigMap(JObject c)
        {
            if (c == null) { return; }
            CountlyConfigBase config = Countly.Instance.Configuration;
            lock (configLock) {
                if (c["tracking"] != null) { currentTracking = c["tracking"].Value<bool>(); }
                if (c["networking"] != null) { currentNetworking = c["networking"].Value<bool>(); }
                if (c["st"] != null) { currentSessionTracking = c["st"].Value<bool>(); }
                if (c["vt"] != null) { currentViewTracking = c["vt"].Value<bool>(); }
                if (c["cet"] != null) { currentCustomEventTracking = c["cet"].Value<bool>(); }
                if (c["crt"] != null) { currentCrashReporting = c["crt"].Value<bool>(); }
                if (c["lt"] != null) { currentLocationTracking = c["lt"].Value<bool>(); }
                if (c["ecz"] != null) { currentEnterContentZone = c["ecz"].Value<bool>(); }
                if (c["rcz"] != null) { currentRefreshContentZone = c["rcz"].Value<bool>(); }
                if (c[DropOldRequestTimeKey] != null) { currentDropOldRequestTime = c[DropOldRequestTimeKey].Value<int>(); }
                if (c["upcl"] != null) { currentUserPropertyCacheLimit = c["upcl"].Value<int>(); }
                if (c["bom"] != null) { currentBackoffEnabled = c["bom"].Value<bool>(); }
                if (c["bom_at"] != null) { currentBackoffAcceptedTimeout = c["bom_at"].Value<int>(); }
                if (c[BackoffQueuePercentageKey] != null) { currentBackoffQueuePercentage = c[BackoffQueuePercentageKey].Value<double>(); }
                if (c["bom_ra"] != null) { currentBackoffRequestAge = c["bom_ra"].Value<int>(); }
                if (c["bom_d"] != null) { currentBackoffDuration = c["bom_d"].Value<int>(); }
                if (c["eb"] != null) { eventFilter = ExtractStringSet(c["eb"]); eventFilterIsWhitelist = false; } else if (c["ew"] != null) { eventFilter = ExtractStringSet(c["ew"]); eventFilterIsWhitelist = true; }
                if (c["upb"] != null) { userPropertyFilter = ExtractStringSet(c["upb"]); userPropertyFilterIsWhitelist = false; } else if (c["upw"] != null) { userPropertyFilter = ExtractStringSet(c["upw"]); userPropertyFilterIsWhitelist = true; }
                if (c["sb"] != null) { segmentationFilter = ExtractStringSet(c["sb"]); segmentationFilterIsWhitelist = false; } else if (c["sw"] != null) { segmentationFilter = ExtractStringSet(c["sw"]); segmentationFilterIsWhitelist = true; }
                if (c["esb"] != null) { eventSegmentationFilter = ExtractStringSetMap(c["esb"]); eventSegmentationFilterIsWhitelist = false; } else if (c["esw"] != null) { eventSegmentationFilter = ExtractStringSetMap(c["esw"]); eventSegmentationFilterIsWhitelist = true; }
                if (c["jte"] != null) { journeyTriggerEvents = ExtractStringSet(c["jte"]); }
                if (c["jtv"] != null) { journeyTriggerViews = ExtractStringSet(c["jtv"]); }
                if (c["log"] != null) { Countly.IsLoggingEnabled = c["log"].Value<bool>(); }
                if (c["scui"] != null) { currentServerConfigUpdateInterval = c["scui"].Value<int>(); }
                if (config != null) {
                    if (c["cr"] != null) { config.consentRequired = config.consentRequired || c["cr"].Value<bool>(); }
                    if (c["lkl"] != null) { config.MaxKeyLength = c["lkl"].Value<int>(); }
                    if (c["lvs"] != null) { config.MaxValueSize = c["lvs"].Value<int>(); }
                    if (c["lsv"] != null) { config.MaxSegmentationValues = c["lsv"].Value<int>(); }
                    if (c["lbc"] != null) { config.MaxBreadcrumbCount = c["lbc"].Value<int>(); }
                    if (c["ltlpt"] != null) { config.MaxStackTraceLinesPerThread = c["ltlpt"].Value<int>(); }
                    if (c["ltl"] != null) { config.MaxStackTraceLineLength = c["ltl"].Value<int>(); }
                    if (c["rqs"] != null) { config.RequestQueueMaxSize = c["rqs"].Value<int>(); }
                    if (c["eqs"] != null) { config.EventQueueThreshold = c["eqs"].Value<int>(); }
                    if (c["sui"] != null) { config.sessionUpdateInterval = c["sui"].Value<int>(); }
                    if (c[ContentZoneIntervalKey] != null) { config.ContentZoneTimerInterval = c[ContentZoneIntervalKey].Value<int>(); }
                }
            }
        }

        /// <summary>Collects the string entries of a JSON array (non-strings are skipped).</summary>
        private HashSet<string> ExtractStringSet(JToken arr)
        {
            HashSet<string> result = new HashSet<string>();
            foreach (JToken t in (JArray)arr) {
                if (t.Type == JTokenType.String) { result.Add(t.Value<string>()); }
            }
            return result;
        }

        /// <summary>Collects an event-name -> segmentation-key-set map from a JSON object of arrays.</summary>
        private Dictionary<string, HashSet<string>> ExtractStringSetMap(JToken obj)
        {
            Dictionary<string, HashSet<string>> result = new Dictionary<string, HashSet<string>>();
            foreach (KeyValuePair<string, JToken> kv in (JObject)obj) {
                if (kv.Value.Type == JTokenType.Array) { result[kv.Key] = ExtractStringSet(kv.Value); }
            }
            return result;
        }

        /// <summary>Returns the inner config object: the "c" child if present, else the whole object.</summary>
        private JObject ExtractConfigObject(string json)
        {
            if (string.IsNullOrEmpty(json)) { return null; }
            try {
                JObject parsed = JObject.Parse(json);
                JToken inner = parsed["c"];
                if (inner != null && inner.Type == JTokenType.Object) { return (JObject)inner; }
                return parsed;
            } catch (Exception ex) {
                UtilityHelper.CountlyLogging("[ModuleServerConfig] ExtractConfigObject, failed to parse: " + ex.Message, LogLevel.WARNING);
                ModuleHealthCheck.Track("w121");
                return null;
            }
        }

        /// <summary>Envelope is valid iff it has v, t, and a non-empty c object.</summary>
        private bool ValidateEnvelope(JObject env)
        {
            if (env == null) { return false; }
            if (env["v"] == null || env["t"] == null || env["c"] == null) { return false; }
            JObject c = env["c"] as JObject;
            return c != null && c.HasValues;
        }

        /// <summary>Reads a whole number setting, which the SDK keeps as an int.</summary>
        /// <returns>the number, null when the value is no whole number or does not fit an int</returns>
        private static int? WholeNumber(JToken val)
        {
            if (val.Type != JTokenType.Integer) { return null; }
            try {
                return (int)val;
            } catch (OverflowException) {
                return null;
            }
        }

        /// <summary>Keeps only known keys with valid types/ranges; drops (and logs) the rest.</summary>
        private JObject Sanitize(JObject c)
        {
            JObject result = new JObject();
            if (c == null) { return result; }
            foreach (KeyValuePair<string, JToken> kv in c) {
                string key = kv.Key;
                JToken val = kv.Value;
                if (Array.IndexOf(BoolKeys, key) >= 0) {
                    if (val.Type == JTokenType.Boolean) { result[key] = val; } else {
                        UtilityHelper.CountlyLogging("[ModuleServerConfig] Sanitize, dropping non-boolean key: " + key, LogLevel.WARNING);
                        ModuleHealthCheck.Track("w121");
                    }
                } else if (Array.IndexOf(PositiveIntKeys, key) >= 0) {
                    if (WholeNumber(val) > 0) { result[key] = val; } else {
                        UtilityHelper.CountlyLogging("[ModuleServerConfig] Sanitize, dropping invalid positive-int key: " + key, LogLevel.WARNING);
                        ModuleHealthCheck.Track("w121");
                    }
                } else if (key == ContentZoneIntervalKey) {
                    if (WholeNumber(val) >= ContentZoneIntervalMin) { result[key] = val; } else {
                        UtilityHelper.CountlyLogging("[ModuleServerConfig] Sanitize, dropping invalid content zone interval (must be an integer >= " + ContentZoneIntervalMin + "): " + key, LogLevel.WARNING);
                        ModuleHealthCheck.Track("w121");
                    }
                } else if (key == DropOldRequestTimeKey) {
                    if (WholeNumber(val) >= 0) { result[key] = val; } else {
                        UtilityHelper.CountlyLogging("[ModuleServerConfig] Sanitize, dropping invalid non-negative-int key: " + key, LogLevel.WARNING);
                        ModuleHealthCheck.Track("w121");
                    }
                } else if (key == BackoffQueuePercentageKey) {
                    bool isNumber = val.Type == JTokenType.Integer || val.Type == JTokenType.Float;
                    double share = isNumber ? (double)val : 0;
                    if (share > 0 && share <= 1) { result[key] = val; } else {
                        UtilityHelper.CountlyLogging("[ModuleServerConfig] Sanitize, dropping invalid queue share (must be a number above 0 and at most 1): " + key, LogLevel.WARNING);
                        ModuleHealthCheck.Track("w121");
                    }
                } else if (Array.IndexOf(StringArrayKeys, key) >= 0) {
                    if (val.Type == JTokenType.Array) { result[key] = val; } else {
                        UtilityHelper.CountlyLogging("[ModuleServerConfig] Sanitize, dropping non-array key: " + key, LogLevel.WARNING);
                        ModuleHealthCheck.Track("w121");
                    }
                } else if (Array.IndexOf(ObjectKeys, key) >= 0) {
                    if (val.Type == JTokenType.Object) { result[key] = val; } else {
                        UtilityHelper.CountlyLogging("[ModuleServerConfig] Sanitize, dropping non-object key: " + key, LogLevel.WARNING);
                        ModuleHealthCheck.Track("w121");
                    }
                } else {
                    UtilityHelper.CountlyLogging("[ModuleServerConfig] Sanitize, dropping unsupported key: " + key);
                }
            }
            return result;
        }

        /// <summary>
        /// Network fetch of SDK Behavior Settings (direct, off-queue, /o/sdk?method=sc).
        /// No-op when updates are disabled. Always (re)starts the refresh timer when enabled,
        /// so periodic refresh survives a failed fetch. Put off while the consent is undecided.
        /// </summary>
        internal async Task FetchServerConfig()
        {
            if (updatesDisabled) {
                UtilityHelper.CountlyLogging("[ModuleServerConfig] FetchServerConfig, updates disabled, skipping network fetch");
                OnFetchSettled(false);
                return;
            }
            fetchWaits = Countly.Instance.ConsentIsUndecided;
            if (fetchWaits) {
                UtilityHelper.CountlyLogging("[ModuleServerConfig] FetchServerConfig, the consent is undecided, the settings are fetched after the answer");
                return;
            }
            bool answered = await FetchAndApply();
            StartTimer();
            OnFetchSettled(answered);
        }

        /// <summary>
        /// Decides the 'ecz' entry on the first answer of a run when no settings were stored at init,
        /// and tells the content module that the answer arrived, or that none will arrive.
        /// </summary>
        private void OnFetchSettled(bool answered)
        {
            lock (configLock) {
                if (!eczDecided) {
                    eczDecided = true;
                    eczDecision = answered && currentEnterContentZone;
                }
            }
            ModuleContent content = Countly.Instance.moduleContent;
            if (content != null) {
                content.OnBehaviorSettingsSettled(answered);
            }
        }

        /// <returns>true when a behavior settings answer arrived and was applied</returns>
        private async Task<bool> FetchAndApply()
        {
            IDictionary<string, object> scParams = new Dictionary<string, object> { { "method", "sc" } };
            if (Api.Instance.RequestCompressionEnabled) {
                scParams["gzip"] = 1;
            }
            if (!autoContentTriggersDisabled) {
                scParams["jt"] = 1;
            }
            string serverUrl = ServerUrl();
            string appKey = requestHelper.GetAppKey();
            RequestResult requestResult = await Api.Instance.SendDirectRequest(serverUrl, await requestHelper.BuildRequest(scParams));
            UtilityHelper.CountlyLogging("[ModuleServerConfig] FetchServerConfig, response code: [" + requestResult.responseCode + "], text: [" + requestResult.responseText + "]");

            if (requestResult.responseCode != 200 || requestResult.responseText == null) {
                UtilityHelper.CountlyLogging("[ModuleServerConfig] FetchServerConfig, request failed, keeping current settings");
                return false;
            }

            JObject env;
            try {
                env = JObject.Parse(requestResult.responseText);
            } catch (Exception ex) {
                UtilityHelper.CountlyLogging("[ModuleServerConfig] FetchServerConfig, failed to parse response: " + ex.Message);
                return false;
            }

            if (serverUrl != ServerUrl() || appKey != requestHelper.GetAppKey()) {
                UtilityHelper.CountlyLogging("[ModuleServerConfig] FetchServerConfig, the server URL or app key changed during the fetch, ignoring the answer");
                return false;
            }

            // the content triggers come next to the settings, also when the settings are empty
            bool answered = env["v"] != null && env["t"] != null;
            if (answered) {
                ApplyContentTriggers(env["jt"]);
            }

            // read before the envelope check, as an answer with empty settings still tells whether the server reads gzip
            JToken gzip = env["gzip"];
            Api.Instance.OnGzipAnswer(serverUrl, gzip != null && gzip.Type == JTokenType.Boolean && (bool)gzip);

            if (!ValidateEnvelope(env)) {
                UtilityHelper.CountlyLogging("[ModuleServerConfig] FetchServerConfig, invalid envelope, keeping current settings");
                return answered;
            }

            MergeAndPersist(env);
            ApplyEffectiveConfig();
            await Countly.Instance.OnSettingsApplied();
            if (!GetBackoffEnabled()) {
                Countly.Instance.EndBackoff();
            }
            return true;
        }

        /// <summary>
        /// Uses and stores the content triggers of an answer. An answer without them leaves none, so
        /// the journey trigger events and views apply.
        /// </summary>
        private void ApplyContentTriggers(JToken jt)
        {
            bool persist;
            lock (configLock) {
                currentContentTriggers = autoContentTriggersDisabled ? null : ContentTriggers.Parse(jt);
                if (jt != null && jt.Type != JTokenType.Null) {
                    if (storedFullConfig == null) { storedFullConfig = new JObject(); }
                    storedFullConfig["jt"] = jt;
                    persist = true;
                } else {
                    persist = storedFullConfig != null && storedFullConfig.Remove("jt");
                }
            }
            if (persist) { PersistStoredConfig(); }
        }

        private void MergeAndPersist(JObject env)
        {
            JObject incoming = Sanitize((JObject)env["c"]);
            lock (configLock) {
                if (storedFullConfig == null) { storedFullConfig = new JObject(); }
                storedFullConfig["v"] = env["v"];
                storedFullConfig["t"] = env["t"];
                if (storedConfig == null) { storedConfig = new JObject(); }
                EvictOppositeFilterKeys(incoming, storedConfig);
                foreach (KeyValuePair<string, JToken> kv in incoming) {
                    storedConfig[kv.Key] = kv.Value;
                }
                storedFullConfig["c"] = storedConfig;
            }
            PersistStoredConfig();
        }

        /// <summary>
        /// When a fetch carries filters of one type, the stored filters of the opposite type are
        /// removed so a server-side switch between blacklists and whitelists fully replaces the old set.
        /// </summary>
        private void EvictOppositeFilterKeys(JObject incoming, JObject stored)
        {
            bool hasWhitelist = false, hasBlacklist = false;
            foreach (string key in WhitelistKeys) { if (incoming[key] != null) { hasWhitelist = true; } }
            foreach (string key in BlacklistKeys) { if (incoming[key] != null) { hasBlacklist = true; } }
            if (hasWhitelist) { foreach (string key in BlacklistKeys) { stored.Remove(key); } }
            if (hasBlacklist) { foreach (string key in WhitelistKeys) { stored.Remove(key); } }
        }

        private void PersistStoredConfig()
        {
            string json;
            lock (configLock) {
                if (storedFullConfig == null) { return; }
                json = storedFullConfig.ToString(Newtonsoft.Json.Formatting.None);
            }
            Storage.Instance.SaveToFile<ServerConfigEntity>(serverConfigFilename, new ServerConfigEntity { Json = json }).Wait();
        }

        private void StartTimer()
        {
            StopTimer();
            long intervalMs = Math.Min(currentServerConfigUpdateInterval * 60L * 60L * 1000L, RequestBackoff.MaxTimerMs);
            refreshTimer = new System.Threading.Timer(OnTimerTick, null, intervalMs, intervalMs);
        }

        private void OnTimerTick(object state)
        {
            FetchServerConfig().Wait();
        }

        internal void StopTimer()
        {
            if (refreshTimer != null) {
                refreshTimer.Dispose();
                refreshTimer = null;
            }
        }
    }

    [DataContract]
    internal class ServerConfigEntity
    {
        [DataMember]
        public string Json;
    }
}
