using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using CountlySDK.CountlyCommon.Entities;
using CountlySDK.CountlyCommon.Helpers;
using CountlySDK.CountlyCommon.Server;
using CountlySDK.CountlyCommon.Server.Responses;
using CountlySDK.Entities;
using CountlySDK.Helpers;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using static CountlySDK.CountlyCommon.Helpers.RequestHelper;
using static CountlySDK.Entities.EntityBase.DeviceBase;
using static CountlySDK.Helpers.TimeHelper;

namespace CountlySDK.CountlyCommon
{
    public abstract class CountlyBase
    {
        internal class IRequestHelperImpl : IRequestHelper
        {
            CountlyBase _base = null;
            internal IRequestHelperImpl(CountlyBase instance)
            {
                _base = instance;
            }

            public string GetAppKey()
            {
                return _base.AppKey;
            }

            public string GetSDKName()
            {
                return _base.sdkName();
            }

            public string GetSDKVersion() { return sdkVersion; }

            async Task<DeviceId> IRequestHelper.GetDeviceId()
            {
                DeviceId deviceId = await _base.DeviceData.GetDeviceId();
                return deviceId;
            }

            public TimeInstant GetTimeInstant() { return _base.timeHelper.GetUniqueInstant(); }

            public string GetAppVersion()
            {
                return _base.AppVersion;
            }
        }

        // Current version of the Count.ly SDK as a displayable string.
        protected const string sdkVersion = "26.12.0";

        public enum LogLevel { VERBOSE, DEBUG, INFO, WARNING, ERROR };

        internal CountlyConfig Configuration;
        internal ModuleBackendMode moduleBackendMode;
        internal ModuleRemoteConfig moduleRemoteConfig;
        internal ModuleFeedback moduleFeedback;
        internal ModuleContent moduleContent;
        internal ModuleServerConfig moduleServerConfig;
        internal ModuleHealthCheck moduleHealthCheck;
        internal readonly RequestBackoff requestBackoff = new RequestBackoff();

        public abstract string sdkName();

        // How often update session is sent
        protected int sessionUpdateInterval = 60;

        // Server url provided by a user
        protected string ServerUrl = null;

        // Application key provided by a user
        protected string AppKey = null;

        // Application version provided by a user
        protected string AppVersion = null;

        // Indicates sync process with a server
        internal bool uploadInProgress = false;

        internal TimeHelper timeHelper;
        internal RequestHelper requestHelper;

        internal readonly IDictionary<string, DateTime> TimedEvents = new Dictionary<string, DateTime>();

        //if stored event/sesstion/exception upload should be defered to a later time
        //if set to true, upload will not happen, but will just return "true"
        //data will still be saved in their respective files
        internal bool deferUpload = false;

        // File that stores events objects
        internal const string eventsFilename = "events.xml";
        // File that stores sessions objects
        internal const string sessionsFilename = "sessions.xml";
        // File that stores exceptions objects
        internal const string exceptionsFilename = "exceptions.xml";
        // File that stores temporary stored unhandled exception objects (currently used only for the windows target)
        internal const string unhandledExceptionFilename = "unhandled_exceptions.xml";
        // File that stores user details object
        internal const string userDetailsFilename = "userdetails.xml";
        // File that stores unsent stored requests
        internal const string storedRequestsFilename = "storedRequests.xml";

        // Events queue
        internal List<CountlyEvent> Events { get; set; }

        // Session queue
        internal List<SessionEvent> Sessions { get; set; }

        // Exceptions queue
        internal List<ExceptionEvent> Exceptions { get; set; }

        // Events and crash report of the uploads that are on their way; packing the queues into requests leaves them out
        private List<CountlyEvent> eventsInFlight = null;
        private ExceptionEvent exceptionInFlight = null;
        private bool userDetailsInFlight;
        // the app key and the device ID of what is being sent; set when one of them changes meanwhile without a merge
        private RequestOwner ownerInFlight;
        // 'Upload' has to look at the queues once more: a request was sent, or another caller found an upload at work and left its data to it
        private bool uploadAgain;
        // backend mode: the app asked to send its queue, so no pause starts until the queue is empty or a request fails
        private bool sendingToTheEnd;
        // the SDK behavior settings are fetched for the new device ID once its merge request is sent
        private bool fetchSettingsAfterMerge;
        // the same for what waits for the answer of the user, when the answer comes while a merge request of this run is in the queue
        private bool startFeaturesAfterMerge;

        private static CountlyUserDetails userDetails;
        // User details info
        public static CountlyUserDetails UserDetails
        {
            get {
                lock (Countly.Instance.sync) {
                    if (userDetails == null) {
                        userDetails = Storage.Instance.LoadFromFile<CountlyUserDetails>(userDetailsFilename).Result;

                        if (userDetails == null) {
                            userDetails = new CountlyUserDetails();
                        } else {
                            userDetails.isNotificationEnabled = true;
                        }

                        userDetails.UserDetailsChanged += Countly.Instance.OnUserDetailsChanged;
                        if (Countly.Instance.Configuration != null) {
                            userDetails.manualUserDetailsSave = Countly.Instance.Configuration.manualUserDetailsSave;
                        }
                    }
                }
                return userDetails;
            }
        }

        // StoredRequests queue
        internal Queue<StoredRequest> StoredRequests { get; set; }

        // Used for thread-safe operations
        protected object sync = new object();

        internal readonly Queue<string> CrashBreadcrumbs = new Queue<string>();

        // When the SDK was initialized, the start of the app run time in crash reports
        protected DateTime startTime;

        // When the last session update was sent
        internal DateTime lastSessionUpdateTime;

        // If this is true, then a "begin session" has been called and there hasn't been an "end session"
        // this would indicate that we have to resume session tracking once consent is given
        internal bool automaticSessionTrackingStarted = false;

        // True from a "begin session" request until its "end session" request
        private bool sessionRunning = false;

        // True while the update timer runs
        private bool updateTimerRunning;

        // How many device ID or app key changes are going on. Until they are done nothing is uploaded and no session begins,
        // so nothing of the new user or app can go out under the old device ID or app key, or the other way around
        private int userChangesInProgress;

        //holds device info
        internal Device DeviceData = new Device();

        /// <summary>
        /// Determines if Countly debug messages are displayed to Output window
        /// </summary>
        public static bool IsLoggingEnabled { get; set; }

        /// <summary>
        /// Saves events to the storage
        /// </summary>
        /// <returns>True if success, otherwise - False</returns>
        protected abstract bool SaveEvents();

        /// <summary>
        /// Saves sessions to the storage
        /// </summary>
        /// <returns>True if success, otherwise - False</returns>
        protected abstract bool SaveSessions();

        /// <summary>
        /// Saves exceptions to the storage
        /// </summary>
        protected abstract bool SaveExceptions();

        /// <summary>
        /// Saves the given unhandled exception to storage
        /// </summary>
        internal abstract bool SaveUnhandledException(ExceptionEvent exceptionEvent);

        /// <summary>
        /// Saves user details info to the storage
        /// </summary>
        protected abstract bool SaveUserDetails();

        internal bool consentRequired = false;
        internal Dictionary<ConsentFeatures, bool> givenConsent = new Dictionary<ConsentFeatures, bool>();

        // Whether the consent of the current user is given or refused for all features, by the config or by a call; used only with 'EnableTempConsentMode'
        private bool consentAnswered;
        // The answer that came while the init was still loading the stored data, null when none came
        private bool? answerDuringInit;
        // What is recorded while the consent is undecided, in memory only. The stored queues hold only what does not depend on the answer
        private readonly List<CountlyEvent> heldEvents = new List<CountlyEvent>();
        private Queue<StoredRequest> heldRequests = new Queue<StoredRequest>();
        // How many held requests were dropped, because too many waited, and are not reported yet
        private int droppedRequests;
        // Changes with a refusal and with another user. A call that records notes it before it checks the consent; when it is another
        // one at the time the call stores something, that belongs to the visit before. Volatile, because the calls read it without sync
        internal volatile int currentVisit;
        // The features that work with answers of the server
        private static readonly ConsentFeatures[] serverFeatures = {
            ConsentFeatures.Push, ConsentFeatures.Feedback, ConsentFeatures.StarRating, ConsentFeatures.RemoteConfig, ConsentFeatures.Content
        };

        /// <summary>
        /// Whether "EnableTempConsentMode" is on, which has no effect in backend mode
        /// </summary>
        internal bool TempConsentMode { get { return Configuration != null && Configuration.tempConsentModeEnabled && !Configuration.backendMode; } }

        /// <summary>
        /// True with "EnableTempConsentMode" while consent is required and the current user has neither given nor refused it.
        /// Until then the SDK records into memory, and nothing recorded is sent or stored.
        /// </summary>
        internal bool ConsentIsUndecided { get { return TempConsentMode && consentRequired && !consentAnswered; } }

        internal enum ConsentChangedAction
        {
            Initialization,
            ConsentUpdated,
            DeviceIDChangedNotMerged,
        }
        public enum ConsentFeatures
        {
            Sessions, Events, Location, Crashes, Users, Views, Push, Feedback, StarRating, RemoteConfig, Content
        };

        internal abstract Metrics GetSessionMetrics();
        internal abstract void InformSessionEvent();

        internal async Task<bool> SaveStoredRequests()
        {
            lock (sync) {
                return Storage.Instance.SaveToFile<Queue<StoredRequest>>(storedRequestsFilename, StoredRequests).Result;
            }
        }

        internal async Task UpdateSessionInternal(int? elapsedTime = null)
        {
            UtilityHelper.CountlyLogging("[CountlyBase] Session Update happening'");

            // A session-timer tick can land while/after Halt nulls the SDK state. Work on local
            // captures and bail out on a halted or never-initialized SDK instead of crashing.
            CountlyConfig config = Configuration;
            if (config == null || !IsInitialized()) {
                UtilityHelper.CountlyLogging("[CountlyBase] UpdateSessionInternal, SDK is not initialized (or halted), ignoring session update");
                return;
            }

            if (config.backendMode) {
                ModuleBackendMode backendMode = moduleBackendMode;
                if (backendMode != null) {
                    backendMode.OnTimer();
                    Upload();
                }
                return;
            }

            int visit = currentVisit;
            if (!sessionRunning || !SessionsCanBeTracked()) {
                UtilityHelper.CountlyLogging("[CountlyBase] UpdateSessionInternal, no session to update, sending only the stored data");
                await SendStoredData();
                return;
            }

            moduleHealthCheck?.SaveState();

            if (elapsedTime == null) {
                moduleHealthCheck?.RecordUsage("sessions", "update:a");
                //calculate elapsed time from the last time update was sent (includes manual calls)
                elapsedTime = (int)DateTime.Now.Subtract(lastSessionUpdateTime).TotalSeconds;
            }
            UtilityHelper.CountlyLogging("Session Update elapsed time: [" + elapsedTime + "]");

            lastSessionUpdateTime = DateTime.Now;

            Dictionary<string, object> requestParams =
               new Dictionary<string, object> {
                   { "session_duration", elapsedTime.Value }
               };

            if (Configuration.autoSendUserDetails) {
                UserDetails.Save();
            }

            string request = await requestHelper.BuildRequest(requestParams);
            await AddRequest(request, visit: visit);
            await Upload();
        }

        /// <summary>
        /// Starts the update timer, unless it runs already. It runs from the app's "SessionBegin" to its "SessionEnd",
        /// also while no session is running: without the "sessions" consent it still sends the stored data.
        /// </summary>
        private void StartUpdateTimer()
        {
            lock (sync) {
                if (updateTimerRunning) {
                    return;
                }
                updateTimerRunning = true;
            }
            SessionTimerStart();
        }

        /// <summary>
        /// Stops the update timer
        /// </summary>
        private void StopUpdateTimer()
        {
            lock (sync) {
                updateTimerRunning = false;
            }
            SessionTimerStop();
        }

        protected async Task EndSessionInternal()
        {
            if (Configuration.backendMode) {
                UtilityHelper.CountlyLogging("[CountlyBase] SessionEnd, Backend Mode enabled, returning");
                return;
            }

            moduleHealthCheck?.SaveState();

            int visit = currentVisit;
            if (!sessionRunning) {
                UtilityHelper.CountlyLogging("[CountlyBase] EndSessionInternal, no session is running, ignoring session end");
                return;
            }
            UtilityHelper.CountlyLogging("[CountlyBase] EndSessionInternal'");

            sessionRunning = false;
            firstView = true;

            //report the duration of current view
            reportViewDuration();

            //the server has to get what was recorded in the session while the session still runs
            lock (sync) {
                KeepOwnerOfRecordedData();
            }

            double elapsedTime = DateTime.Now.Subtract(lastSessionUpdateTime).TotalSeconds;


            if (elapsedTime > int.MaxValue) {
                UtilityHelper.CountlyLogging("[EndSessionInternal] about to be reported duration exceed max data type size. Setting to 0", LogLevel.ERROR);
                //assume something has gone wrong
                elapsedTime = 0;
            }

            int elapsedTimeSeconds = (int)elapsedTime;

            if (elapsedTimeSeconds < 0) {
                UtilityHelper.CountlyLogging("[EndSessionInternal] session duration is about to be reported as negative. Setting to 0", LogLevel.ERROR);
                elapsedTimeSeconds = 0;
            }

            Dictionary<string, object> requestParams = new Dictionary<string, object> {
                { "end_session", 1 },
                { "session_duration", elapsedTimeSeconds }
            };

            if (Configuration.autoSendUserDetails) {
                UserDetails.Save();
            }

            string request = await requestHelper.BuildRequest(requestParams);
            await AddRequest(request, visit: visit);
            await Upload();
        }

        /// <summary>
        /// Upload sessions, events &amp; exception queues
        /// </summary>
        /// <returns>True if success, false when an upload failed or data waits for the end of a pause after a slow answer</returns>
        internal async Task<bool> Upload()
        {
            UtilityHelper.CountlyLogging("[CountlyBase] Calling 'Upload'");
            ReportDroppedRequests();

            if (moduleServerConfig != null && !moduleServerConfig.GetNetworkingEnabled()) {
                UtilityHelper.CountlyLogging("[CountlyBase] Upload, networking disabled by server config, skipping upload");
                return true;
            }

            RemoveTooOldRequests();
            FetchSettingsAfterMerge();

            bool success = false;

            // Iterative drain with a no-progress guard. The guard stops once a pass has no reason for another one, so no stuck queue can loop forever.
            while (true) {
                if (deferUpload || userChangesInProgress > 0) {
                    return true;
                }

                if (Configuration.autoSendUserDetails) {
                    success = await UploadStoredRequests();
                    if (success) {
                        success = await UploadSessions();
                    }
                } else {
                    success = await UploadSessions();
                }

                if (success) {
                    success = await UploadEvents();
                }

                if (success) {
                    success = await UploadExceptions();
                }

                if (success && !Configuration.autoSendUserDetails) {
                    success = await UploadUserDetails();
                }

                // Drain the request queue in BOTH modes.
                if (success) {
                    success = await UploadStoredRequests();
                }

                if (!success || uploadInProgress) {
                    UtilityHelper.CountlyLogging("[CountlyBase] Upload, after one loop, in progress or unsuccessful");
                    break;
                }

                int sC, exC, evC, rC;
                bool isChanged, lookAgain;

                lock (sync) {
                    lookAgain = uploadAgain;
                    uploadAgain = false;
                    sC = Sessions.Count;
                    exC = Exceptions.Count;
                    evC = Events.Count;
                    rC = StoredRequests.Count;
                    isChanged = !Configuration.autoSendUserDetails && UserDetails.isChanged && HasConsent(ConsentFeatures.Users);
                }

                UtilityHelper.CountlyLogging("[CountlyBase] Upload, after one loop, " + sC + " " + exC + " " + evC + " " + rC + " " + isChanged);

                int pending = sC + exC + evC + rC + (isChanged ? 1 : 0);
                if (pending == 0 || !lookAgain) {
                    // Everything drained, or a pass sent nothing and nobody left data to it (an item can't be flushed)
                    // -> stop instead of looping forever; leftovers retry on the next Upload() trigger.
                    break;
                }
            }

            return success;
        }

        private async Task<bool> UploadStoredRequests()
        {
            UtilityHelper.CountlyLogging("[CountlyBase] Calling 'UploadStoredRequests'");
            StoredRequest sr = null;

            lock (sync) {
                if (LeaveToRunningUpload()) {
                    return true;
                }
                if (IsHeldBack("UploadStoredRequests", StoredRequests.Count)) {
                    return false;
                }
                uploadInProgress = true;

                if (StoredRequests.Count > 0) {
                    sr = StoredRequests.Peek();
                }
            }

            if (sr != null) {
                RequestResult requestResult = await Api.Instance.SendStoredRequest(ServerUrl, sr, GetRemainingRequestCount());

                if (requestResult != null && requestResult.IsSuccess()) {
                    //if it's a successful or bad request, remove it from the queue
                    lock (sync) {
                        uploadInProgress = false;

                        //remove the executed request, unless it left the queue while it was being sent
                        if (StoredRequests.Count > 0 && StoredRequests.Peek() == sr) {
                            StoredRequests.Dequeue();
                        } else {
                            UtilityHelper.CountlyLogging("[CountlyBase] UploadStoredRequests, the sent request is no longer in the queue");
                        }

                        if (!Configuration.backendMode) {
                            bool success = SaveStoredRequests().Result;//todo, handle this in the future
                        }

                        OnRequestSent(requestResult, sr.Request);
                    }
                    FetchSettingsAfterMerge();
                    return true;
                } else {
                    ReportFailedQueuedRequest(requestResult);
                    lock (sync) {
                        uploadInProgress = false;
                        sendingToTheEnd = false;
                    }
                    return false;
                }
            } else {
                lock (sync) { uploadInProgress = false; }
                return true;
            }
        }

        /// <summary>
        /// Tells whether another upload is at work. What the caller came for is then left to that one, which looks at the
        /// queues once more before it ends. Called with sync held.
        /// </summary>
        /// <returns>true when the caller has nothing to do</returns>
        private bool LeaveToRunningUpload()
        {
            uploadAgain = uploadAgain || uploadInProgress;
            return uploadInProgress;
        }

        /// <summary>
        /// Tells whether a device ID change with merge is not sent yet; called with sync held. Until it is, only stored
        /// requests are sent: with anything else under the new device ID the server would create the new user first, and the
        /// merge would then join two users instead of moving one.
        /// </summary>
        /// <returns>true while a merge request is in the queue</returns>
        private bool MergeRequestWaits()
        {
            return StoredRequests.Any(request => request.IdMerge);
        }

        /// <summary>
        /// Fetches the SDK behavior settings that a device ID change with merge has put off, once its merge request has left
        /// the queue: sent, or removed without being sent. Also starts the features that the answer of the user has put off.
        /// </summary>
        private void FetchSettingsAfterMerge()
        {
            bool fetch, start;
            lock (sync) {
                fetch = fetchSettingsAfterMerge;
                start = startFeaturesAfterMerge;
                if (!(fetch || start) || MergeRequestWaits()) {
                    return;
                }
                fetchSettingsAfterMerge = false;
                startFeaturesAfterMerge = false;
            }
            if (fetch) {
                _ = moduleServerConfig?.FetchServerConfig();
            }
            if (start) {
                _ = StartServerFeatures();
            }
        }

        /// <summary>
        /// Tells whether something waits that may not be sent now, because the request queue is paused after a slow answer;
        /// called with sync held
        /// </summary>
        /// <param name="caller">name of the upload method, for the log line</param>
        /// <param name="waiting">how much waits for the upload method, 0 when it has nothing to send</param>
        /// <returns>true while the pause holds it back</returns>
        private bool IsHeldBack(string caller, int waiting)
        {
            if (waiting == 0 || !requestBackoff.IsPaused()) {
                return false;
            }
            UtilityHelper.CountlyLogging("[CountlyBase] " + caller + ", [" + waiting + "] waiting, the request queue is paused after a slow answer");
            return true;
        }

        /// <summary>
        /// Counts a request that was sent from the queues, and pauses them when its answer was slow. Called with sync held,
        /// so no other upload sends before the pause starts.
        /// </summary>
        /// <param name="answer">the answer of the request</param>
        /// <param name="storedRequest">the text of the request when it came from storage, so it can be old. Null when it was built right before it was sent</param>
        private void OnRequestSent(RequestResult answer, string storedRequest = null)
        {
            uploadAgain = true;
            StartBackoffIfSlow(answer, storedRequest);
        }

        /// <summary>
        /// Pauses the request queue after a request with recorded data succeeded, when its answer was slow, few requests
        /// are left in the queue and the request is recent. A request answered in time ends the current series of
        /// backoffs. Called with sync held.
        /// </summary>
        /// <param name="answer">the answer of the request</param>
        /// <param name="storedRequest">the text of the request when it came from storage, so it can be old. Null when it was built right before it was sent</param>
        private void StartBackoffIfSlow(RequestResult answer, string storedRequest = null)
        {
            ModuleServerConfig serverConfig = moduleServerConfig;
            ModuleHealthCheck healthCheck = moduleHealthCheck;
            int remaining = GetWaitingRequestCount();
            bool pauseAllowed = !sendingToTheEnd;
            sendingToTheEnd = sendingToTheEnd && remaining > 0;
            if (serverConfig == null || !serverConfig.GetBackoffEnabled()) {
                return;
            }

            if (answer.serverUrl != ServerUrl) {
                UtilityHelper.CountlyLogging("[CountlyBase] StartBackoffIfSlow, the server URL changed during the request, so its answer time tells nothing about the current server");
                return;
            }

            if (answer.answerMs < serverConfig.GetBackoffAcceptedTimeoutSeconds() * 1000L) {
                healthCheck?.LogAnsweredInTime();
                return;
            }

            if (!pauseAllowed) {
                UtilityHelper.CountlyLogging("[CountlyBase] StartBackoffIfSlow, slow answer, but the app asked to send the whole queue, so sending goes on");
                return;
            }

            if (MergeRequestWaits()) {
                UtilityHelper.CountlyLogging("[CountlyBase] StartBackoffIfSlow, slow answer, but a device ID merge request is waiting, so sending goes on");
                return;
            }

            if (remaining > Configuration.RequestQueueMaxSize * serverConfig.GetBackoffQueuePercentage()) {
                UtilityHelper.CountlyLogging("[CountlyBase] StartBackoffIfSlow, slow answer, but [" + remaining + "] requests are waiting, so sending goes on");
                return;
            }

            long nowMs = timeHelper.ToUnixTime(DateTime.UtcNow);
            if (IsRequestTooOld(storedRequest, nowMs - serverConfig.GetBackoffRequestAgeHours() * 3600000L)) {
                UtilityHelper.CountlyLogging("[CountlyBase] StartBackoffIfSlow, slow answer to an old request, so sending goes on");
                return;
            }

            int durationSeconds = serverConfig.GetBackoffDurationSeconds();
            UtilityHelper.CountlyLogging("[CountlyBase] StartBackoffIfSlow, the server answered in [" + answer.answerMs + "] ms, pausing the request queue for [" + durationSeconds + "] seconds", LogLevel.WARNING);
            requestBackoff.Start(durationSeconds, OnBackoffEnded);
            healthCheck?.LogBackoff();
            healthCheck?.SaveState();
        }

        /// <summary>
        /// Ends a running pause of the request queue, because its reason is gone, and sends the queue
        /// </summary>
        internal void EndBackoff()
        {
            if (!requestBackoff.Stop()) {
                return;
            }
            UtilityHelper.CountlyLogging("[CountlyBase] EndBackoff, the pause of the request queue ends early");
            _ = Upload();
        }

        /// <summary>
        /// Sends the queue again once a pause of the request queue has ended by itself
        /// </summary>
        private void OnBackoffEnded()
        {
            if (!IsInitialized()) {
                return;
            }
            _ = Upload();
        }

        /// <summary>
        /// Uploads sessions queue to Countly server
        /// </summary>
        /// <returns></returns>
        private async Task<bool> UploadSessions()
        {
            UtilityHelper.CountlyLogging("[CountlyBase] Calling 'UploadSessions'");
            SessionEvent sessionEvent = null;

            lock (sync) {
                if (LeaveToRunningUpload() || MergeRequestWaits()) {
                    return true;
                }
                if (IsHeldBack("UploadSessions", Sessions.Count)) {
                    return false;
                }
                uploadInProgress = true;

                if (Sessions.Count > 0) {
                    sessionEvent = Sessions[0];
                }
            }

            if (sessionEvent != null) {
                int remainingRequests = GetRemainingRequestCount();
                string sentDetails = TakeChangedUserDetails();
                RequestResult requestResult = await Api.Instance.SendSession(ServerUrl, remainingRequests, sessionEvent, sentDetails);

                if (requestResult != null && requestResult.IsSuccess()) {
                    //if it's a successful or bad request, remove it from the queue
                    EndUserDetailsSend(true);
                    if (!Configuration.backendMode) {
                        SaveUserDetails();
                    }

                    lock (sync) {
                        uploadInProgress = false;

                        try {
                            Sessions.Remove(sessionEvent);
                        } catch (Exception ex) {
                            UtilityHelper.CountlyLogging("[UploadSessions] Failed at removing session." + ex.ToString());
                        }

                        if (!Configuration.backendMode) {
                            bool success = SaveSessions();//todo, handle this in the future

                        }

                        OnRequestSent(requestResult, sessionEvent.Content);
                    }

                    int sessionCount = 0;
                    lock (sync) {
                        sessionCount = Sessions.Count;
                    }

                    if (sessionCount > 0) {
                        return await UploadSessions();
                    } else {
                        return true;
                    }
                } else {
                    EndUserDetailsSend(false);
                    ReportFailedQueuedRequest(requestResult);
                    uploadInProgress = false;
                    return false;
                }
            } else {
                uploadInProgress = false;
                return true;
            }
        }

        /// <summary>
        /// Start a timed event.
        /// </summary>
        /// <param name="key">event key</param>
        /// <returns></returns>
        public void StartEvent(string key)
        {
            if (Configuration?.backendMode ?? false) {
                UtilityHelper.CountlyLogging("[CountlyBase] StartEvent, Backend Mode enabled, returning");
                return;
            }

            UtilityHelper.CountlyLogging("[CountlyBase] StartEvent : key = " + key);
            moduleHealthCheck?.RecordUsage("events", "start");

            if (!Countly.Instance.IsInitialized()) {
                UtilityHelper.CountlyLogging("[CountlyBase] StartEvent: SDK must initialized before calling 'StartEvent'", LogLevel.WARNING);
                ModuleHealthCheck.Track("w101");
                return;
            }


            if (!IsConsentGiven(ConsentFeatures.Events)) {
                return;
            }

            if (string.IsNullOrEmpty(key) || key == " ") {
                UtilityHelper.CountlyLogging("[CountlyBase] StartEvent : The event key '" + key + "' isn't valid.", LogLevel.WARNING);
                ModuleHealthCheck.Track("w700", "events");
                return;
            }

            if (TimedEvents.ContainsKey(key)) {
                UtilityHelper.CountlyLogging("[CountlyBase] StartEvent : Event with key '" + key + "' has already started.", LogLevel.WARNING);
                ModuleHealthCheck.Track("w722", "events");
                return;
            }

            TimedEvents.Add(key, DateTime.Now);

        }

        /// <summary>
        /// Cancel a timed event.
        /// </summary>
        /// <param name="key">event key</param>
        /// <returns></returns>
        public void CancelEvent(string key)
        {
            if (Configuration?.backendMode ?? false) {
                UtilityHelper.CountlyLogging("[CountlyBase] CancelEvent, Backend Mode enabled, returning");
                return;
            }

            UtilityHelper.CountlyLogging("[CountlyBase] CancelEvent : key = " + key);
            moduleHealthCheck?.RecordUsage("events", "cancel");

            if (!IsConsentGiven(ConsentFeatures.Events)) {
                return;
            }

            if (string.IsNullOrEmpty(key) || key == " ") {
                UtilityHelper.CountlyLogging("[CountlyBase] CancelEvent : The event key '" + key + "' isn't valid.", LogLevel.WARNING);
                ModuleHealthCheck.Track("w700", "events");
                return;
            }

            if (!TimedEvents.ContainsKey(key)) {
                UtilityHelper.CountlyLogging("[CountlyBase] CancelEvent : Time event with key '" + key + "' doesn't exist.", LogLevel.WARNING);
                ModuleHealthCheck.Track("w721", "events");
                return;
            }

            TimedEvents.Remove(key);
        }

        /// <summary>
        /// Add all recorded events to request queue
        /// </summary>
        private void CancelAllTimedEvents()
        {
            TimedEvents.Clear();
        }

        /// <summary>
        /// End a timed event.
        /// </summary>
        /// <param name="key">event key</param>
        /// <param name="segmentation">custom segmentation you want to set, leave null if you don't want to add anything</param>
        /// <param name="count">how many of these events have occurred, default value is "1"</param>
        /// <param name="sum">set sum if needed, default value is "0"</param>
        /// <returns></returns>
        public async Task EndEvent(string key, Segmentation segmentation = null, int count = 1, double? sum = 0)
        {
            if (Configuration?.backendMode ?? false) {
                UtilityHelper.CountlyLogging("[CountlyBase] EndEvent, Backend Mode enabled, returning");
                return;
            }

            UtilityHelper.CountlyLogging("[CountlyBase] EndEvent : key = " + key + ", segmentation = " + segmentation + ", count = " + count + ", sum = " + sum);
            moduleHealthCheck?.RecordUsage("events", "end");

            int visit = currentVisit;
            if (!IsConsentGiven(ConsentFeatures.Events)) {
                return;
            }

            if (string.IsNullOrEmpty(key) || key == " ") {
                UtilityHelper.CountlyLogging("[CountlyBase] EndEvent : The event key '" + key + "' isn't valid.", LogLevel.WARNING);
                ModuleHealthCheck.Track("w701", "events");
                return;
            }

            if (!TimedEvents.TryGetValue(key, out DateTime startTime)) {
                UtilityHelper.CountlyLogging("[CountlyBase] EndEvent : Time event with key '" + key + "' doesn't exist.", LogLevel.WARNING);
                ModuleHealthCheck.Track("w720", "events");
                return;
            }

            double duration = (DateTime.Now - startTime).TotalSeconds;

            await RecordEventFromApp(key, count, sum, duration, segmentation, visit);

            TimedEvents.Remove(key);
        }

        /// <summary>
        /// Records a custom event with no segmentation values, a count of one and a sum of zero
        /// </summary>
        /// <param name="Key">Name of the custom event, required, must not be the empty string</param>
        /// <returns>True if event is uploaded successfully, False - queued for delayed upload</returns>
        public static Task<bool> RecordEvent(string Key)
        {
            UtilityHelper.CountlyLogging("[CountlyBase] RecordEvent(k)");
            return Countly.RecordEvent(Key, 1, null, null, null);
        }

        /// <summary>
        /// Records a custom event with no segmentation values, the specified count, and a sum of zero.
        /// </summary>
        /// <param name="Key">Name of the custom event, required, must not be the empty string</param>
        /// <param name="Count">Count to associate with the event, should be more than zero</param>
        /// <returns>True if event is uploaded successfully, False - queued for delayed upload</returns>
        public static Task<bool> RecordEvent(string Key, int Count)
        {
            UtilityHelper.CountlyLogging("[CountlyBase] RecordEvent(kc)");
            return Countly.RecordEvent(Key, Count, null, null, null);
        }

        /// <summary>
        /// Records a custom event with no segmentation values, and the specified count and sum.
        /// </summary>
        /// <param name="Key">Name of the custom event, required, must not be the empty string</param>
        /// <param name="Count">Count to associate with the event, should be more than zero</param>
        /// <param name="Sum">Sum to associate with the event</param>
        /// <returns>True if event is uploaded successfully, False - queued for delayed upload</returns>
        public static Task<bool> RecordEvent(string Key, int Count, double? Sum)
        {
            UtilityHelper.CountlyLogging("[CountlyBase] RecordEvent(kcs)");
            return Countly.RecordEvent(Key, Count, Sum, null, null);
        }

        /// <summary>
        /// Records a custom event with the specified segmentation values and count, and a sum of zero.
        /// </summary>
        /// <param name="Key">Name of the custom event, required, must not be the empty string</param>
        /// <param name="Count">Count to associate with the event, should be more than zero</param>
        /// <param name="Segmentation">Segmentation object to associate with the event, can be null</param>
        /// <returns>True if event is uploaded successfully, False - queued for delayed upload</returns>
        public static Task<bool> RecordEvent(string Key, int Count, Segmentation Segmentation)
        {
            UtilityHelper.CountlyLogging("[CountlyBase] RecordEvent(kcS)");
            return Countly.RecordEvent(Key, Count, null, null, Segmentation);
        }

        /// <summary>
        /// Records a custom event with the specified segmentation values, count and a sum
        /// </summary>
        /// <param name="Key">Name of the custom event, required, must not be the empty string</param>
        /// <param name="Count">Count to associate with the event, should be more than zero</param>
        /// <param name="Sum">Sum to associate with the event</param>
        /// <param name="Segmentation">Segmentation object to associate with the event, can be null</param>
        /// <returns>True if event is uploaded successfully, False - queued for delayed upload</returns>
        public static Task<bool> RecordEvent(string Key, int Count, double? Sum, Segmentation Segmentation)
        {
            UtilityHelper.CountlyLogging("[CountlyBase] RecordEvent(kcsS)");
            return Countly.RecordEvent(Key, Count, Sum, null, Segmentation);
        }

        /// <summary>
        /// Records a custom event with the specified segmentation values, count and a sum
        /// </summary>
        /// <param name="Key">Name of the custom event, required, must not be the empty string</param>
        /// <param name="Count">Count to associate with the event, should be more than zero</param>
        /// <param name="Sum">Sum to associate with the event</param>
        /// <param name="Duration">Event duration</param>
        /// <param name="Segmentation">Segmentation object to associate with the event, can be null</param>
        /// <returns>True if event is uploaded successfully, False - queued for delayed upload</returns>
        public static Task<bool> RecordEvent(string Key, int Count, double? Sum, double? Duration, Segmentation Segmentation)
        {
            if (Countly.Instance.Configuration?.backendMode ?? false) {
                UtilityHelper.CountlyLogging("[CountlyBase] RecordEvent, Backend Mode enabled, returning false");
                return BoolTask(false);
            }

            Countly.Instance.moduleHealthCheck?.RecordUsage("events", "record");
            return Countly.Instance.RecordEventFromApp(Key, Count, Sum, Duration, Segmentation);
        }

        /// <summary>
        /// Checks an event of the app, also the one an ended timed event records, cuts it to the limits and records it
        /// </summary>
        /// <param name="Key">Name of the custom event, required, must not be null or the empty string</param>
        /// <param name="Count">Count to associate with the event</param>
        /// <param name="Sum">Sum to associate with the event</param>
        /// <param name="Duration">Event duration</param>
        /// <param name="Segmentation">Segmentation object to associate with the event, can be null</param>
        /// <param name="visit">see 'RecordEventWithTrigger'</param>
        /// <returns>True if event is uploaded successfully, False - queued for delayed upload or rejected</returns>
        internal Task<bool> RecordEventFromApp(string Key, int Count, double? Sum, double? Duration, Segmentation Segmentation, int? visit = null)
        {
            if (!IsInitialized()) {
                UtilityHelper.CountlyLogging("SDK must initialized before calling 'RecordEvent'", LogLevel.WARNING);
                ModuleHealthCheck.Track("w101");
                return BoolTask(false);
            }

            if (UtilityHelper.IsNullOrEmptyOrWhiteSpace(Key)) {
                UtilityHelper.CountlyLogging("[CountlyBase] RecordEvent : The event key can't be null or empty, the event is ignored", LogLevel.WARNING);
                ModuleHealthCheck.Track("w701", "events");
                return BoolTask(false);
            }

            if (Count < 1) {
                UtilityHelper.CountlyLogging("[CountlyBase] RecordEvent : The count [" + Count + "] is below 1, 1 is used", LogLevel.WARNING);
                ModuleHealthCheck.Track("w750", "events");
                Count = 1;
            }

            if (Duration < 0) {
                UtilityHelper.CountlyLogging("[CountlyBase] RecordEvent : The duration [" + Duration + "] is negative, it is ignored", LogLevel.WARNING);
                ModuleHealthCheck.Track("w750", "events");
                Duration = null;
            }

            CountlyConfig config = Configuration;
            // the content triggers match the key as the app passed it, before the limit cuts it
            ContentTrigger trigger = ContentTrigger.Event(Key, !IsReservedEventKey(Key));
            if (Key.Length > config.MaxKeyLength) {
                UtilityHelper.CountlyLogging("[CountlyBase] RecordEvent : Max allowed key length is " + config.MaxKeyLength, LogLevel.WARNING);
                ModuleHealthCheck.Track("w201", "events");
                Key = UtilityHelper.Cut(Key, config.MaxKeyLength);
            }

            Segmentation segments = UtilityHelper.RemoveExtraSegments(Segmentation, config.MaxSegmentationValues, "events");
            segments = UtilityHelper.FixSegmentKeysAndValues(segments, config.MaxKeyLength, config.MaxValueSize, "events");
            return RecordEventWithTrigger(Key, Count, Sum, Duration, segments, trigger, visit);
        }

        /// <summary>
        /// Records a custom event with the specified values
        /// </summary>
        /// <param name="Key">Name of the custom event, required, must not be the empty string</param>
        /// <param name="Count">Count to associate with the event, should be more than zero</param>
        /// <param name="Sum">Sum to associate with the event</param>
        /// <param name="Segmentation">Segmentation object to associate with the event, can be null</param>
        /// <returns>True if event is uploaded successfully, False - queued for delayed upload</returns>
        protected Task<bool> RecordEventInternal(string Key, int Count, double? Sum, double? Duration, Segmentation Segmentation)
        {
            return RecordEventWithTrigger(Key, Count, Sum, Duration, Segmentation, null);
        }

        /// <summary>
        /// Records an event and tells the content module about it, by the given trigger, or by its key
        /// when none is given. The visit is 'currentVisit' from before the caller read something of the user, else null. The two
        /// events of a view come with the ID of the view and of the view before it.
        /// </summary>
        internal async Task<bool> RecordEventWithTrigger(string Key, int Count, double? Sum, double? Duration, Segmentation Segmentation, ContentTrigger trigger, int? visit = null, string viewId = null, string previousViewId = null)
        {
            UtilityHelper.CountlyLogging("[CountlyBase] Calling 'RecordEventInternal'");
            if (moduleServerConfig != null && !moduleServerConfig.GetTrackingEnabled()) {
                UtilityHelper.CountlyLogging("[CountlyBase] RecordEventInternal, tracking disabled by server config, ignoring event", LogLevel.WARNING);
                ModuleHealthCheck.Track("w505");
                return true;
            }
            if (!IsReservedEventKey(Key) && moduleServerConfig != null && !moduleServerConfig.GetCustomEventTrackingEnabled()) {
                UtilityHelper.CountlyLogging("[CountlyBase] RecordEventInternal, custom event tracking disabled by server config, ignoring event");
                return true;
            }
            if (!IsReservedEventKey(Key) && moduleServerConfig != null) {
                if (!moduleServerConfig.IsEventKeyAllowed(Key)) {
                    UtilityHelper.CountlyLogging("[CountlyBase] RecordEventInternal, event key filtered out by server config, ignoring event");
                    return true;
                }
                moduleServerConfig.FilterEventSegmentation(Key, Segmentation);
            }
            if (!Countly.Instance.IsServerURLCorrect(ServerUrl)) { return false; }
            visit = visit ?? currentVisit;
            if (!CheckConsentOnKey(Key)) { return true; }

            TimeInstant timeInstant = timeHelper.GetUniqueInstant();
            CountlyEvent cEvent = new CountlyEvent(Key, Count, Sum, Duration, Segmentation, timeInstant.Timestamp);

            bool saveSuccess = true;
            lock (sync) {
                if (visit != currentVisit) {
                    return true;
                }
                if (viewId == null) {
                    LinkEvent(cEvent);
                } else {
                    cEvent.Id = viewId;
                    cEvent.PreviousViewId = previousViewId;
                }
                if (ConsentIsUndecided) {
                    heldEvents.Add(cEvent);
                    // 15 events per request, as 'UploadEvents' sends them
                    if (heldEvents.Count == 15) {
                        HoldEventsAsRequest();
                    }
                } else {
                    Events.Add(cEvent);
                    saveSuccess = SaveEvents();
                }
            }

            if (Configuration.autoSendUserDetails) {
                UserDetails.Save();
            }

            if (saveSuccess) {
                //todo rework this
                saveSuccess = await Upload();
                NotifyContentTrigger(trigger ?? (Key == VIEW_EVENT_KEY ? null : ContentTrigger.Event(Key, !IsReservedEventKey(Key))));
            }

            return saveSuccess;
        }

        /// <summary>
        /// Gives an event its ID and links it to the current view. An event of the app is also linked to the one it recorded
        /// before. Called with sync held.
        /// </summary>
        private void LinkEvent(CountlyEvent recordedEvent)
        {
            recordedEvent.Id = Guid.NewGuid().ToString();
            recordedEvent.CurrentViewId = currentViewId;
            if (!IsReservedEventKey(recordedEvent.Key)) {
                recordedEvent.PreviousEventId = previousEventId;
                previousEventId = recordedEvent.Id;
            }
        }

        /// <summary>
        /// Forgets the last event and the current view, so that what is recorded next is not linked to them. The running view
        /// keeps its ID for its end. Called with sync held.
        /// </summary>
        private void ForgetEventLinks()
        {
            previousEventId = "";
            currentViewId = "";
        }

        /// <summary>
        /// Tells the content module about something recorded that can be a content trigger.
        /// </summary>
        internal void NotifyContentTrigger(ContentTrigger trigger)
        {
            ModuleContent content = moduleContent;
            if (content != null && trigger != null) {
                content.OnContentTrigger(trigger);
            }
        }

        /// <summary>SDK-internal events ("[CLY]_" prefixed) are not custom events, so the 'cet' gate must not block them.</summary>
        private bool IsReservedEventKey(string key)
        {
            return key.StartsWith("[CLY]_", StringComparison.Ordinal);
        }

        private bool CheckConsentOnKey(string key)
        {
            if (key.Equals(VIEW_EVENT_KEY)) {
                return IsConsentGiven(ConsentFeatures.Views);
            } else if (key.Equals(NPS_EVENT_KEY)) {
                return IsConsentGiven(ConsentFeatures.Feedback);
            } else if (key.Equals(SURVEY_EVENT_KEY)) {
                return IsConsentGiven(ConsentFeatures.Feedback);
            } else if (key.Equals(STAR_RATING_EVENT_KEY)) {
                return IsConsentGiven(ConsentFeatures.StarRating);
            } else if (key.Equals(PUSH_ACTION_EVENT_KEY)) {
                return IsConsentGiven(ConsentFeatures.Push);
            } else if (key.Equals(ORIENTATION_EVENT_KEY)) {
                return IsConsentGiven(ConsentFeatures.Users);
            } else {
                return IsConsentGiven(ConsentFeatures.Events);
            }

        }

        /// <summary>
        /// Counts the requests it takes to send everything that waits: stored requests, sessions, crash reports, events in
        /// requests of 15, and changed user details
        /// </summary>
        /// <returns>number of requests</returns>
        private int GetWaitingRequestCount()
        {
            int sC, exC, evC, rC, uC;

            lock (sync) {
                sC = Sessions.Count;
                exC = Exceptions.Count;
                evC = (int)Math.Floor((double)(Events.Count / 15)); // in UploadEvents() function Math.Min is used to send events by 15 chunks
                rC = StoredRequests.Count;
                uC = UserDetails.isChanged && HasConsent(ConsentFeatures.Users) ? 1 : 0;
            }

            return sC + exC + evC + rC + uC;
        }

        /// <summary>
        /// Counts the requests that are left after the one that is sent now, for its "rr" parameter
        /// </summary>
        /// <returns>number of requests</returns>
        private int GetRemainingRequestCount()
        {
            return Math.Max(GetWaitingRequestCount() - 1, 0);
        }

        /// <summary>
        /// Uploads event queue to Countly server
        /// </summary>
        /// <returns>True if success</returns>
        private async Task<bool> UploadEvents()
        {
            UtilityHelper.CountlyLogging("[CountlyBase] Calling 'UploadEvents'");
            List<CountlyEvent> eventsToSend = null;
            int remainingRequests = 0;
            string sentDetails = null;
            string baseRequest = null;

            lock (sync) {
                // Allow uploading in one thread only
                if (LeaveToRunningUpload() || MergeRequestWaits()) {
                    return true;
                }
                if (IsHeldBack("UploadEvents", Events.Count)) {
                    return false;
                }

                uploadInProgress = true;

                if (Events.Count > 0) {
                    // the app key and the device ID are taken in the same step as the events, so that a change of them can not come in between
                    eventsToSend = Events.Take(15).ToList();
                    eventsInFlight = eventsToSend;
                    remainingRequests = GetRemainingRequestCount();
                    sentDetails = TakeChangedUserDetails();
                    baseRequest = requestHelper.BuildRequest(CurrentOwner());
                }
            }

            if (eventsToSend != null) {
                RequestResult requestResult = await Api.Instance.SendEvents(ServerUrl, baseRequest, remainingRequests, eventsToSend, sentDetails);

                if (requestResult != null && requestResult.IsSuccess()) {
                    //if it's a successful or bad request, remove it from the queue
                    int eventsCountToUploadAgain = 0;

                    EndUserDetailsSend(true);

                    if (!Configuration.backendMode) {
                        SaveUserDetails();
                    }

                    lock (sync) {
                        EndSend();
                        uploadInProgress = false;

                        try {
                            foreach (CountlyEvent sentEvent in eventsToSend) {
                                Events.Remove(sentEvent);
                            }
                        } catch (Exception ex) {
                            UtilityHelper.CountlyLogging("[UploadEvents] Failed at removing events." + ex.ToString());
                        }

                        if (!Configuration.backendMode) {
                            bool success = SaveEvents();//todo, react to this in the future

                        }
                        eventsCountToUploadAgain = Events.Count;
                        OnRequestSent(requestResult);
                    }

                    if (eventsCountToUploadAgain > 0) {
                        // Upload events added during sync
                        return await UploadEvents();
                    } else {
                        return true;
                    }
                } else {
                    EndUserDetailsSend(false);
                    ReportFailedQueuedRequest(requestResult);
                    lock (sync) {
                        RequestOwner oldOwner = EndSend();
                        if (oldOwner != null) {
                            MoveToRequestQueue(eventsToSend.Contains, exception => false, oldOwner);
                        }
                        uploadInProgress = false;
                    }
                    return false;
                }
            } else {
                uploadInProgress = false;
                return true;
            }
        }

        /// <summary>
        /// Records exception
        /// </summary>
        /// <param name="error">exception title</param>
        /// <returns>True if exception successfully uploaded, False - queued for delayed upload</returns>
        public static async Task<bool> RecordException(string error)
        {
            if (!Countly.Instance.IsInitialized()) {
                UtilityHelper.CountlyLogging("[CountlyBase] RecordException: SDK must initialized before calling 'RecordException(error)'", LogLevel.WARNING);
                ModuleHealthCheck.Track("w101");
                return false;
            }

            return await RecordException(error, null, null);
        }

        /// <summary>
        /// Records exception with stacktrace
        /// </summary>
        /// <param name="error">exception title</param>
        /// <param name="stackTrace">exception stacktrace</param>
        /// <returns>True if exception successfully uploaded, False - queued for delayed upload</returns>
        public static async Task<bool> RecordException(string error, string stackTrace = null)
        {
            if (!Countly.Instance.IsInitialized()) {
                UtilityHelper.CountlyLogging("[CountlyBase] RecordException: SDK must initialized before calling 'RecordExceptionRecordException(error, stackTrace)'", LogLevel.WARNING);
                ModuleHealthCheck.Track("w101");
                return false;
            }

            return await RecordException(error, stackTrace, null);
        }

        /// <summary>
        /// Records unhandled exception with stacktrace
        /// </summary>
        /// <param name="error">exception title</param>
        /// <param name="stackTrace">exception stacktrace</param>
        protected async Task<bool> RecordUnhandledException(string error, string stackTrace)
        {
            if (!Countly.Instance.IsInitialized()) {
                UtilityHelper.CountlyLogging("[CountlyBase] RecordException: SDK must initialized before calling 'RecordException(error, stackTrace)'", LogLevel.WARNING);
                ModuleHealthCheck.Track("w101");
                return false;
            }

            return await RecordException(error, stackTrace, null, true);
        }

        /// <summary>
        /// Records exception with stacktrace and custom info
        /// </summary>
        /// <param name="error">exception title</param>
        /// <param name="stackTrace">exception stacktrace</param>
        /// <param name="customInfo">exception custom info</param>
        /// <returns>True if exception successfully uploaded, False - queued for delayed upload</returns>
        public static async Task<bool> RecordException(string error, string stackTrace, Dictionary<string, string> customInfo)
        {
            if (!Countly.Instance.IsInitialized()) {
                UtilityHelper.CountlyLogging("[CountlyBase] RecordException: SDK must initialized before calling 'RecordException(error, stackTrace, customInfo)'", LogLevel.WARNING);
                ModuleHealthCheck.Track("w101");
                return false;
            }

            return await RecordException(error, stackTrace, customInfo, false);
        }

        /// <summary>
        /// Records exception with stacktrace and custom info
        /// </summary>
        /// <param name="error">exception title</param>
        /// <param name="stackTrace">exception stacktrace</param>
        /// <param name="customInfo">exception custom info</param>
        /// <param name="unhandled">bool indicates is exception is fatal or not</param>
        /// <returns>True if exception successfully uploaded, False - queued for delayed upload</returns>
        public static async Task<bool> RecordException(string error, string stackTrace, Dictionary<string, string> customInfo, bool unhandled)
        {
            if (Countly.Instance.Configuration?.backendMode ?? false) {
                UtilityHelper.CountlyLogging("[CountlyBase] RecordException, Backend Mode enabled, returning false");
                return false;
            }

            Countly.Instance.moduleHealthCheck?.RecordUsage("crashes", "record");
            if (!Countly.Instance.IsInitialized()) {
                UtilityHelper.CountlyLogging("[CountlyBase] RecordException: SDK must initialized before calling 'RecordException(error, stackTrace, customInfo, unhandled)'", LogLevel.WARNING);
                ModuleHealthCheck.Track("w101");
                return false;
            }

            return await Countly.Instance.RecordExceptionInternal(error, stackTrace, customInfo, unhandled);
        }

        /// <summary>
        /// Records exception with stacktrace and custom info
        /// </summary>
        /// <param name="error">exception title</param>
        /// <param name="stackTrace">exception stacktrace</param>
        /// <param name="customInfo">exception custom info</param>
        /// <param name="unhandled">bool indicates is exception is fatal or not</param>
        /// <returns>True if exception successfully uploaded, False - queued for delayed upload</returns>
        internal async Task<bool> RecordExceptionInternal(string error, string stackTrace, Dictionary<string, string> customInfo, bool unhandled)
        {
            UtilityHelper.CountlyLogging("[CountlyBase] Calling 'RecordException'");
            if (moduleServerConfig != null && !moduleServerConfig.GetCrashReportingEnabled()) {
                UtilityHelper.CountlyLogging("[CountlyBase] RecordException, crash reporting disabled by server config, ignoring exception");
                return true;
            }
            if (!IsServerURLCorrect(ServerUrl)) { return false; }
            int visit = currentVisit;
            if (!IsConsentGiven(ConsentFeatures.Crashes)) { return true; }
            if (error == null && string.IsNullOrEmpty(stackTrace)) {
                UtilityHelper.CountlyLogging("[CountlyBase] RecordException, both the title and the stack trace are missing, ignoring", LogLevel.WARNING);
                return false;
            }

            TimeSpan run = DateTime.Now.Subtract(startTime);

            CountlyConfig config = Countly.Instance.Configuration;
            Dictionary<string, string> segmentation = UtilityHelper.RemoveExtraSegments(customInfo, config.MaxSegmentationValues, "crashes");
            segmentation = UtilityHelper.FixSegmentKeysAndValues(segmentation, config.MaxKeyLength, config.MaxValueSize, "crashes");

            string breadcrumbs;
            lock (sync) {
                // the next crash report has only the ones that come after this one
                breadcrumbs = string.Join("\n", CrashBreadcrumbs.ToArray());
                CrashBreadcrumbs.Clear();
            }

            ExceptionEvent eEvent = new ExceptionEvent(UtilityHelper.TrimKey(error, config.MaxKeyLength, "crashes", "w205"), UtilityHelper.ManipulateStackTrace(stackTrace, Configuration.MaxStackTraceLinesPerThread, Configuration.MaxStackTraceLineLength, "crashes") ?? string.Empty, unhandled, breadcrumbs, run, AppVersion, segmentation, DeviceData);

            if (!unhandled) {
                bool saveSuccess = true;
                lock (sync) {
                    if (!HoldException(eEvent, visit)) {
                        Exceptions.Add(eEvent);
                        saveSuccess = SaveExceptions();
                    }
                }

                if (saveSuccess) {
                    bool uploaded = await Upload();
                    NotifyContentTrigger(ContentTrigger.Of(ContentTriggers.KeyCrash));
                    return uploaded;
                }

                return false;
            } else {
                //since it's unhandled, we assume that the app is gonna crash soon
                //only save the exception and upload it later
                lock (sync) {
                    if (!HoldException(eEvent, visit)) {
                        SaveUnhandledException(eEvent);
                    }
                }
                return false;
            }
        }

        /// <summary>
        /// Uploads exceptions queue to Countly server
        /// </summary>
        /// <returns>True if success</returns>
        protected async Task<bool> UploadExceptions()
        {
            UtilityHelper.CountlyLogging("[CountlyBase] Calling 'UploadExceptions'");
            ExceptionEvent exEvent = null;//the exception event that will be uploaded
            string baseRequest = null;

            lock (sync) {
                // Allow uploading in one thread only
                if (LeaveToRunningUpload() || MergeRequestWaits()) {
                    return true;
                }
                if (IsHeldBack("UploadExceptions", Exceptions.Count)) {
                    return false;
                }

                uploadInProgress = true;

                if (Exceptions.Count > 0) {
                    // the app key and the device ID are taken in the same step, see 'UploadEvents'
                    exEvent = Exceptions[0];
                    exceptionInFlight = exEvent;
                    baseRequest = requestHelper.BuildRequest(CurrentOwner());
                }
            }

            //if there is at least one exception stored, do the upload
            if (exEvent != null) {
                //do the exception upload
                exEvent.Name = UtilityHelper.TrimKey(exEvent.Name, Configuration.MaxKeyLength, null, null); // this is here because already saved exceptions need to be truncated too
                RequestResult requestResult = await Api.Instance.SendException(ServerUrl, baseRequest, GetRemainingRequestCount(), exEvent);

                //check if we got a response and that it was a success
                if (requestResult != null && requestResult.IsSuccess()) {
                    //if it's a successful or bad request, remove it from the queue
                    int exceptionsCountToUploadAgain = 0;

                    lock (sync) {
                        EndSend();
                        try {
                            Exceptions.Remove(exEvent);
                        } catch (Exception ex) {
                            UtilityHelper.CountlyLogging("[UploadExceptions] thrown exception when removing entry, " + ex.ToString());
                        }

                        if (!Configuration.backendMode) {
                            SaveExceptions();//todo, in the future, react to this failing

                        }

                        exceptionsCountToUploadAgain = Exceptions.Count;
                        uploadInProgress = false;//mark that we have stoped upload
                        OnRequestSent(requestResult);
                    }

                    if (exceptionsCountToUploadAgain > 0) {
                        // Upload next exception
                        return await UploadExceptions();
                    } else {
                        //no exceptions left to upload
                        return true;
                    }
                } else {
                    //if the received response was not a success
                    ReportFailedQueuedRequest(requestResult);
                    lock (sync) {
                        RequestOwner oldOwner = EndSend();
                        if (oldOwner != null) {
                            MoveToRequestQueue(queuedEvent => false, exception => exception == exEvent, oldOwner);
                        }
                        uploadInProgress = false;
                    }
                    return false;
                }
            } else {
                //if there are no exceptions to upload
                uploadInProgress = false;
                return true;
            }
        }

        /// <summary>
        /// Uploads user details
        /// </summary>
        /// <returns>true if details are successfully uploaded, false otherwise</returns>
        internal async Task<bool> UploadUserDetails()
        {
            UtilityHelper.CountlyLogging("[CountlyBase] Calling 'UploadUserDetails'");
            if (!IsServerURLCorrect(ServerUrl)) { return false; }
            if (!HasConsent(ConsentFeatures.Users)) { return true; }

            int remainingRequests;
            string sentDetails;
            string baseRequest;
            lock (sync) {
                //upload only when needed
                if (!UserDetails.isChanged) {
                    return true;
                }

                // Allow uploading in one thread only
                if (LeaveToRunningUpload() || MergeRequestWaits()) {
                    return true;
                }
                if (IsHeldBack("UploadUserDetails", 1)) {
                    return false;
                }

                uploadInProgress = true;
                remainingRequests = GetRemainingRequestCount();
                sentDetails = TakeChangedUserDetails();
                baseRequest = requestHelper.BuildRequest(CurrentOwner());
            }

            RequestResult requestResult = await Api.Instance.SendUserDetails(ServerUrl, baseRequest, remainingRequests, sentDetails);
            bool sent = requestResult != null && requestResult.IsSuccess();

            lock (sync) {
                uploadInProgress = false;
                EndUserDetailsSend(sent);
                if (sent) {
                    OnRequestSent(requestResult);
                }
            }

            if (sent) {
                //if it's a successful or bad request, remove it from the queue              
                if (!Configuration.backendMode) {
                    SaveUserDetails();

                }

                return true;
            } else {
                ReportFailedQueuedRequest(requestResult);
                return false;
            }
        }

        /// <summary>
        /// Takes the changed user details for the request that is built next. A change after this call is not part of that
        /// request, so it marks them as changed again and is sent with a later one.
        /// </summary>
        /// <returns>the user details as json, because another user can come before the request is built; null when they have no change to send or the "users" consent is not given</returns>
        private string TakeChangedUserDetails()
        {
            lock (sync) {
                userDetailsInFlight = UserDetails.isChanged && HasConsent(ConsentFeatures.Users);
                if (!userDetailsInFlight) {
                    return null;
                }
                UserDetails.isChanged = false;
                return RequestHelper.Json(UserDetails);
            }
        }

        /// <summary>
        /// Ends the send of the user details that 'TakeChangedUserDetails' took, if any. When it failed they count as changed
        /// again, so that a later request sends them.
        /// </summary>
        /// <param name="sent">whether the request with the user details succeeded</param>
        private void EndUserDetailsSend(bool sent)
        {
            if (userDetailsInFlight && !sent) {
                UserDetails.isChanged = true;
            }
            userDetailsInFlight = false;
        }

        /// <summary>
        /// Keeps the status code and the answer of a queued request the server answered with a failure, for the health check
        /// </summary>
        /// <param name="requestResult">result of the request, null when there is none</param>
        private void ReportFailedQueuedRequest(RequestResult requestResult)
        {
            if (requestResult != null) {
                moduleHealthCheck?.LogFailedNetworkRequest(requestResult.responseCode, requestResult.responseText);
            }
        }

        /// <summary>
        /// Tells whether the health check may count the calls of a feature area, by the consent of the same name
        /// </summary>
        /// <param name="area">"sessions", "events", "views" or "crashes"</param>
        /// <returns>true while the area may be counted</returns>
        internal bool HealthAreaAllowed(string area)
        {
            switch (area) {
                case "sessions": return HasConsent(ConsentFeatures.Sessions);
                case "events": return HasConsent(ConsentFeatures.Events);
                case "views": return HasConsent(ConsentFeatures.Views);
                case "crashes": return HasConsent(ConsentFeatures.Crashes);
                default: return false;
            }
        }

        /// <summary>
        /// Raised when user details property is changed
        /// </summary>
        protected async void OnUserDetailsChanged()
        {
            int visit = currentVisit;
            if (!IsConsentGiven(ConsentFeatures.Users)) {
                DropUserDetails();
                return;
            }

            bool undecided;
            lock (sync) {
                if (visit != currentVisit) {
                    return;
                }
                undecided = ConsentIsUndecided;
                // while the consent is undecided they are recorded below, and no request of an earlier run may take them along
                UserDetails.isChanged = !undecided;
                UserDetails.isNotificationEnabled = false;

                UserDetails.Picture = UtilityHelper.TrimUrl(UserDetails.Picture, Configuration.MaxValueSizePicture);
                UserDetails.Name = UtilityHelper.TrimValue("Name", UserDetails.Name, Configuration.MaxValueSize);
                UserDetails.Email = UtilityHelper.TrimValue("Email", UserDetails.Email, Configuration.MaxValueSize);
                UserDetails.Phone = UtilityHelper.TrimValue("Phone", UserDetails.Phone, Configuration.MaxValueSize);
                UserDetails.Gender = UtilityHelper.TrimValue("Gender", UserDetails.Gender, Configuration.MaxValueSize);
                UserDetails.Username = UtilityHelper.TrimValue("Username", UserDetails.Username, Configuration.MaxValueSize);
                UserDetails.Organization = UtilityHelper.TrimValue("Organization", UserDetails.Organization, Configuration.MaxValueSize);

                UserDetails.Custom = UtilityHelper.FixSegmentKeysAndValues(UserDetails.Custom, Configuration.MaxKeyLength, Configuration.MaxValueSize);

                if (moduleServerConfig != null) {
                    UserDetails.Custom = moduleServerConfig.FilterUserProperties(UserDetails.Custom);
                }

                UserDetails.isNotificationEnabled = true;

                if (!Configuration.backendMode) {
                    SaveUserDetails();
                }
            }

            UtilityHelper.CountlyLogging("[Countly] OnUserDetailsChanged, autoSendUserDetails: [" + Configuration.autoSendUserDetails + "], if true they will be added to the RQ");

            if (Configuration.autoSendUserDetails) {
                await RecordUserDetails(visit);
            } else {
                if (undecided) {
                    await AddUserDetailsRequest(RequestHelper.Json(UserDetails), visit);
                }
                await RecordCustomModifiers(visit);
                await Upload();
            }
        }

        /// <summary>
        /// Drops the user details and custom property modifiers that were set without the "users" consent or wait when it is
        /// removed, from the storage too
        /// </summary>
        private void DropUserDetails()
        {
            UtilityHelper.CountlyLogging("[CountlyBase] DropUserDetails, no 'Users' consent, dropping the user details that are not sent yet");
            lock (sync) {
                UserDetails.isNotificationEnabled = false;
                UserDetails.Clear();
                UserDetails.isNotificationEnabled = true;
                UserDetails.TakeCustomModifiers();
                userDetailsInFlight = false;
                if (!Configuration.backendMode) {
                    SaveUserDetails();
                }
            }
        }

        /// <summary>
        /// Drops the user details, deletes their file, and forgets the content triggers that wait for the SDK behavior settings
        /// </summary>
        private async Task ForgetUser()
        {
            moduleContent?.ForgetEarlyTriggers();
            DropUserDetails();
            await Storage.Instance.DeleteFile(userDetailsFilename);
        }

        private async Task RecordUserDetails(int visit)
        {
            if (UserDetails == null) {
                return;
            }

            string userDetails = UserDetailsJson(TakeConsentedCustomModifiers());

            if (string.IsNullOrEmpty(userDetails) || userDetails.Equals("{}")) {
                // Nothing to send. Clear the changed flag anyway - leaving it set makes upload
                // waiters poll forever for a user-details request that will never be created.
                UserDetails.isChanged = false;
                return;
            }

            UserDetails.Clear();

            await AddUserDetailsRequest(userDetails, visit);

            return;
        }

        /// <summary>
        /// Queues the pending custom property modifiers as their own user details request, under the current device ID.
        /// Used when automatic sending is disabled, since the user details are then re-sent whole on every save and can't carry one-shot modifiers,
        /// and before a device ID change without merge, so the modifiers stay with the user they were recorded for.
        /// </summary>
        private async Task RecordCustomModifiers(int visit)
        {
            JObject modifiers = TakeConsentedCustomModifiers();
            if (modifiers == null) {
                return;
            }

            await AddUserDetailsRequest(new JObject { { "custom", modifiers } }.ToString(Formatting.None), visit);
        }

        /// <summary>
        /// Takes the pending custom property modifiers for a request, or drops them when 'Users' consent is not given
        /// </summary>
        private JObject TakeConsentedCustomModifiers()
        {
            JObject modifiers = UserDetails.TakeCustomModifiers();
            if (modifiers != null && !IsConsentGiven(ConsentFeatures.Users)) {
                UtilityHelper.CountlyLogging("[CountlyBase] TakeConsentedCustomModifiers, 'Users' consent not given, dropping the pending custom property modifiers");
                return null;
            }

            return modifiers;
        }

        /// <summary>
        /// Adds a user details request with the given json to the request queue
        /// </summary>
        /// <param name="userDetails">the json</param>
        /// <param name="visit">'currentVisit' from before the consent was checked, see 'AddRequest'</param>
        private async Task AddUserDetailsRequest(string userDetails, int visit)
        {
            Dictionary<string, object> requestParams = new Dictionary<string, object>() {
                { "user_details", userDetails }
            };

            string request = await requestHelper.BuildRequest(requestParams);
            await AddRequest(request, visit: visit);
            NotifyContentTrigger(ContentTrigger.UserProperties(SentPropertyNames(userDetails)));
        }

        /// <summary>
        /// The user properties a user details request sends, as content triggers name them: a user
        /// detail ("email"), or "custom." and the key of a custom property.
        /// </summary>
        private static List<string> SentPropertyNames(string userDetails)
        {
            List<string> names = new List<string>();
            try {
                JObject details = JObject.Parse(userDetails);
                foreach (JProperty property in details.Properties()) {
                    JObject custom = property.Name == "custom" ? property.Value as JObject : null;
                    if (custom == null) {
                        names.Add(property.Name);
                        continue;
                    }
                    foreach (JProperty customProperty in custom.Properties()) {
                        names.Add("custom." + customProperty.Name);
                    }
                }
            } catch (Exception) {
                // user details that can not be read send no property names
            }
            return names;
        }

        /// <summary>
        /// Serializes the user details for a request, with the given custom property modifiers merged into its "custom" object,
        /// where a modifier replaces a custom property of the same key
        /// </summary>
        private string UserDetailsJson(JObject modifiers)
        {
            if (modifiers == null) {
                return RequestHelper.Json(UserDetails);
            }

            JObject userDetails = JObject.FromObject(UserDetails, JsonSerializer.CreateDefault(RequestHelper.JsonSettings));
            userDetails.Merge(new JObject { { "custom", modifiers } });
            return userDetails.ToString(Formatting.None);
        }

        /// <summary>
        /// Uploads user picture. Accepted picture formats are .png, .gif and .jpeg and picture will be resized to maximal 150x150 dimensions
        /// </summary>
        /// <param name="imageStream">Image stream</param>
        /// <returns>true if image is successfully uploaded, false otherwise</returns>
        internal async Task<bool> UploadUserPicture(Stream imageStream)
        {
            if (!IsServerURLCorrect(ServerUrl)) {
                return false;
            }

            string baseRequest = null;
            string sentDetails = null;
            lock (sync) {
                // in one step with the check, because another user can come right after it
                if (HasConsent(ConsentFeatures.Users)) {
                    baseRequest = requestHelper.BuildRequest(CurrentOwner());
                    sentDetails = UserDetails.isChanged ? RequestHelper.Json(UserDetails) : null;
                }
            }
            if (baseRequest == null) {
                UtilityHelper.CountlyLogging("[CountlyBase] UploadUserPicture, 'Users' consent not given, ignoring");
                return false;
            }

            TimeInstant timeInstant = timeHelper.GetUniqueInstant();
            RequestResult requestResult = await Api.Instance.SendUserPicture(ServerUrl, baseRequest, GetRemainingRequestCount(), imageStream, sentDetails);

            bool uploaded = requestResult != null && requestResult.IsSuccess();
            if (!uploaded) {
                ReportFailedQueuedRequest(requestResult);
            }
            return uploaded;
        }

        /// <summary>
        /// Immediately disables session, event, exceptions &amp; user details tracking and clears any stored sessions, events, exceptions &amp; user details data.
        /// This API is useful if your app has a tracking opt-out switch, and you want to immediately
        /// disable tracking when a user opts out. Call StartSession to enable logging again
        /// </summary>
        public static async void Halt()
        {
            UtilityHelper.CountlyLogging("[CountlyBase] Calling 'Halt'");
            await Countly.Instance.HaltInternal();
        }

        /// <summary>
        /// This should clear all internal state
        /// </summary>
        /// <param name="clearStorage"></param>
        /// <returns></returns>
        internal async Task HaltInternal(bool clearStorage = true)
        {
            lock (sync) {
                StopUpdateTimer();

                TimedEvents.Clear();
                Events?.Clear();
                Sessions?.Clear();
                Exceptions?.Clear();
                CrashBreadcrumbs.Clear();
                DeviceData = new Device();
                StoredRequests?.Clear();

                if (UserDetails != null) {
                    UserDetails.UserDetailsChanged -= OnUserDetailsChanged;
                }
                userDetails = null;//set it null so that it can be loaded from the file system (if needed)

                consentRequired = false;
                givenConsent.Clear();
                heldEvents.Clear();
                heldRequests.Clear();
                droppedRequests = 0;

                ServerUrl = null;
                AppKey = null;

                sessionUpdateInterval = 60;
                AppVersion = null;
                uploadInProgress = false;
                ownerInFlight = null;
                userDetailsInFlight = false;
                sendingToTheEnd = false;
                fetchSettingsAfterMerge = false;
                startFeaturesAfterMerge = false;

                //clear session things
                startTime = new DateTime();
                lastSessionUpdateTime = new DateTime();
                automaticSessionTrackingStarted = false;
                sessionRunning = false;

                //clear view related things
                lastView = null;
                lastViewStart = 0;
                firstView = true;
                ForgetEventLinks();

                // modules
                moduleBackendMode = null;
                moduleRemoteConfig = null;
                moduleFeedback = null;
                if (moduleContent != null) { moduleContent.Halt(); } // stop the poll timer and the content triggers
                moduleContent = null;
                if (moduleServerConfig != null) { moduleServerConfig.StopTimer(); }
                moduleServerConfig = null;
                if (moduleHealthCheck != null) { moduleHealthCheck.UnregisterHooks(); }
                moduleHealthCheck = null;
                ModuleHealthCheck.ClearPending();
                requestBackoff.Stop();
                UtilityHelper.LogListenerHook = null;
            }
            if (clearStorage) {
                await ClearStorage();
            }
        }

        protected async Task ClearStorage()
        {
            await Storage.Instance.DeleteFile(eventsFilename);
            await Storage.Instance.DeleteFile(sessionsFilename);
            await Storage.Instance.DeleteFile(exceptionsFilename);
            await Storage.Instance.DeleteFile(userDetailsFilename);
            await Storage.Instance.DeleteFile(storedRequestsFilename);
            await Storage.Instance.DeleteFile(Device.deviceFilename);
            await Storage.Instance.DeleteFile(ModuleServerConfig.serverConfigFilename);
            await Storage.Instance.DeleteFile(ModuleContent.ContentTriggerGapsFilename);
            await Storage.Instance.DeleteFile(ModuleHealthCheck.healthCheckFilename);
        }

        /// <summary>
        /// Adds log breadcrumb
        /// </summary>
        /// <param name="log">log string</param>
        [Obsolete("'AddBreadCrumb' is deprecated, please use non static method 'AddCrashBreadCrumb' instead.")]
        public static void AddBreadCrumb(string log)
        {
            UtilityHelper.CountlyLogging("[CountlyBase] Calling 'AddBreadCrumb'");
            if (Countly.Instance.Configuration?.backendMode ?? false) {
                UtilityHelper.CountlyLogging("[CountlyBase] AddBreadCrumb, Backend Mode enabled, returning");
                return;
            }
            UtilityHelper.CountlyLogging("[CountlyBase] AddBreadCrumb is deprecated, use AddCrashBreadCrumb instead", LogLevel.WARNING);
            ModuleHealthCheck.Track("w120");
            Countly.Instance.moduleHealthCheck?.RecordUsage("crashes", "AddBreadCrumb:d");
            Countly.Instance.AddCrashBreadCrumbInternal(log);
        }

        /// <summary>
        /// Adds log breadcrumb
        /// </summary>
        /// <param name="log">log string</param>
        public void AddCrashBreadCrumb(string breadCrumb)
        {
            if (Configuration?.backendMode ?? false) {
                UtilityHelper.CountlyLogging("[CountlyBase] AddCrashBreadCrumb, Backend Mode enabled, returning");
                return;
            }

            UtilityHelper.CountlyLogging("[CountlyBase] Calling 'AddBreadCrumbs'");
            moduleHealthCheck?.RecordUsage("crashes", "log");
            AddCrashBreadCrumbInternal(breadCrumb);
        }

        /// <summary>
        /// Adds a breadcrumb the app recorded, cut to the value size limit; the oldest one is dropped when the breadcrumb limit is reached.
        /// It is ignored without the consent for crashes.
        /// </summary>
        /// <param name="breadCrumb">breadcrumb text, must not be null</param>
        internal void AddCrashBreadCrumbInternal(string breadCrumb)
        {
            if (!Countly.Instance.IsInitialized()) {
                UtilityHelper.CountlyLogging("[CountlyBase] AddBreadCrumb: SDK must initialized before calling 'AddBreadCrumb'", LogLevel.WARNING);
                ModuleHealthCheck.Track("w101");
                return;
            }

            if (breadCrumb == null) {
                UtilityHelper.CountlyLogging("[CountlyBase] AddBreadCrumb: the breadcrumb can't be null, it is ignored", LogLevel.WARNING);
                ModuleHealthCheck.Track("w700", "crashes");
                return;
            }

            int visit = currentVisit;
            string validLog = breadCrumb;
            if (breadCrumb.Length > Countly.Instance.Configuration.MaxValueSize) {
                UtilityHelper.CountlyLogging("[CountlyBase] AddBreadCrumb: Max allowed breadcrumb length is " + Countly.Instance.Configuration.MaxValueSize + ", the breadcrumb is cut", LogLevel.WARNING);
                ModuleHealthCheck.Track("w202", "crashes");
                validLog = UtilityHelper.Cut(breadCrumb, Countly.Instance.Configuration.MaxValueSize);
            }

            lock (sync) {
                if (visit != currentVisit || !IsConsentGiven(ConsentFeatures.Crashes)) {
                    return;
                }

                if (Countly.Instance.CrashBreadcrumbs.Count >= Countly.Instance.Configuration.MaxBreadcrumbCount) {
                    Countly.Instance.CrashBreadcrumbs.Dequeue();
                }

                Countly.Instance.CrashBreadcrumbs.Enqueue(validLog);
            }
        }

        public static async Task<string> GetDeviceId()
        {
            UtilityHelper.CountlyLogging("[CountlyBase] Calling 'GetDeviceId'");
            if (!Countly.Instance.IsInitialized()) {
                UtilityHelper.CountlyLogging("[CountlyBase] GetDeviceId: SDK must initialized before calling 'GetDeviceId'", LogLevel.WARNING);
                ModuleHealthCheck.Track("w101");
                return string.Empty;
            }

            DeviceId did = await Countly.Instance.DeviceData.GetDeviceId();
            return did.deviceId;
        }

        protected bool IsServerURLCorrect(string url)
        {
            if (string.IsNullOrEmpty(url)) {
                return false;
            }
            return true;
        }

        protected bool IsAppKeyCorrect(string appKey)
        {
            if (string.IsNullOrEmpty(appKey)) {
                return false;
            }
            return true;
        }

        protected abstract void SessionTimerStart();
        protected abstract void SessionTimerStop();

        public async Task<bool> SetLocation(string gpsLocation, string ipAddress = null, string country_code = null, string city = null)
        {

            if (Configuration?.backendMode ?? false) {
                UtilityHelper.CountlyLogging("[CountlyBase] SetLocation, Backend Mode enabled, returning false");
                return false;
            }

            UtilityHelper.CountlyLogging("[CountlyBase] Calling 'SetLocation'");
            if (!IsInitialized()) {
                UtilityHelper.CountlyLogging("[CountlyBase] SetLocation: SDK must initialized before calling 'SetLocation'", LogLevel.WARNING);
                ModuleHealthCheck.Track("w101");
                return false;
            }

            if (moduleServerConfig != null && !moduleServerConfig.GetLocationTrackingEnabled()) {
                UtilityHelper.CountlyLogging("[CountlyBase] SetLocation, location tracking disabled by server config, ignoring");
                return true;
            }

            int visit = currentVisit;
            if (!IsConsentGiven(ConsentFeatures.Location)) { return true; }

            Dictionary<string, object> requestParams =
                new Dictionary<string, object>();

            /*
             * Empty country code, city and IP address can not be sent.
             */

            if (!string.IsNullOrEmpty(ipAddress)) {
                requestParams.Add("ip_address", ipAddress);
            }

            if (!string.IsNullOrEmpty(country_code)) {
                requestParams.Add("country_code", country_code);
            }

            if (!string.IsNullOrEmpty(city)) {
                requestParams.Add("city", city);
            }

            if (!string.IsNullOrEmpty(gpsLocation)) {
                requestParams.Add("location", gpsLocation);
            }

            if (requestParams.Count > 0) {
                string request = await requestHelper.BuildRequest(requestParams);
                //add the request to queue and upload it
                await AddRequest(request, visit: visit);
                return await Upload();
            }

            return true;
        }

        protected Dictionary<string, object> GetLocationParams()
        {
            Dictionary<string, object> locationParams =
               new Dictionary<string, object>();

            /* If location is disabled (by the developer or by server config) or no location consent
            is given, the SDK adds an empty location entry to every "begin_session" request. */
            if (Configuration.IsLocationDisabled || !IsConsentGiven(ConsentFeatures.Location)
                || (moduleServerConfig != null && !moduleServerConfig.GetLocationTrackingEnabled())) {
                locationParams.Add("location", string.Empty);
            } else {
                if (!string.IsNullOrEmpty(Configuration.IPAddress)) {
                    locationParams.Add("ip_address", Configuration.IPAddress);
                }

                if (!string.IsNullOrEmpty(Configuration.CountryCode)) {
                    locationParams.Add("country_code", Configuration.CountryCode);
                }

                if (!string.IsNullOrEmpty(Configuration.City)) {
                    locationParams.Add("city", Configuration.City);
                }

                if (!string.IsNullOrEmpty(Configuration.Location)) {
                    locationParams.Add("location", Configuration.Location);
                }
            }

            return locationParams;
        }

        /// <summary>
        /// Sends a request with an empty "location" parameter.
        /// </summary>
        /// <param name="visit">see 'AddRequest'</param>
        internal async Task SendRequestWithEmptyLocation(int? visit = null)
        {
            Dictionary<string, object> requestParams =
               new Dictionary<string, object> {
                   { "location", string.Empty }
               };

            string request = await requestHelper.BuildRequest(requestParams);
            await AddRequest(request, visit: visit);
        }

        public async Task<bool> DisableLocation()
        {
            if (Configuration?.backendMode ?? false) {
                UtilityHelper.CountlyLogging("[CountlyBase] DisableLocation, Backend Mode enabled, returning false");
                return false;
            }

            UtilityHelper.CountlyLogging("[CountlyBase] Calling 'DisableLocation'");
            if (!IsInitialized()) {
                UtilityHelper.CountlyLogging("[CountlyBase] DisableLocation: SDK must initialized before calling 'DisableLocation'", LogLevel.WARNING);
                ModuleHealthCheck.Track("w101");
                return false;
            }
            if (moduleServerConfig != null && !moduleServerConfig.GetLocationTrackingEnabled()) {
                UtilityHelper.CountlyLogging("[CountlyBase] DisableLocation, location tracking disabled by server config, ignoring");
                return true;
            }
            int visit = currentVisit;
            if (!IsConsentGiven(ConsentFeatures.Location)) { return true; }
            await SendRequestWithEmptyLocation(visit);
            return true;
        }

        internal bool IsInitialized()
        {
            if (ServerUrl != null && AppKey != null) {
                return true;
            }
            return false;
        }

        // Returns an already-completed Task with the given value. net35 has no Task.FromResult,
        // so we complete a TaskCompletionSource explicitly instead of scheduling a thread-pool
        // work item just to return a constant.
        private static Task<bool> BoolTask(bool value)
        {
            TaskCompletionSource<bool> tcs = new TaskCompletionSource<bool>();
            tcs.SetResult(value);
            return tcs.Task;
        }

        /// <summary>
        /// Drops queued requests older than the 'dort' limit of the server settings or the one of the config (in hours).
        /// The request age is read from its embedded 'timestamp' parameter; 0 disables the feature.
        /// </summary>
        private void RemoveTooOldRequests()
        {
            if (moduleServerConfig == null) { return; }
            int dropAgeHours = moduleServerConfig.GetDropOldRequestTimeHours();
            if (dropAgeHours <= 0) { return; }

            long nowMs = (long)(DateTime.UtcNow - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalMilliseconds;
            long thresholdMs = nowMs - (dropAgeHours * 3600000L);

            lock (sync) {
                int originalCount = StoredRequests.Count;
                if (originalCount == 0) { return; }
                Queue<StoredRequest> keptRequests = new Queue<StoredRequest>();
                foreach (StoredRequest storedRequest in StoredRequests) {
                    if (IsRequestTooOld(storedRequest.Request, thresholdMs)) {
                        UtilityHelper.CountlyLogging("[CountlyBase] RemoveTooOldRequests, dropping request older than [" + dropAgeHours + "] hours: " + storedRequest.Request);
                    } else {
                        keptRequests.Enqueue(storedRequest);
                    }
                }
                if (keptRequests.Count != originalCount) {
                    StoredRequests = keptRequests;
                    SaveStoredRequests();
                }
            }
        }

        /// <summary>Reads the 'timestamp' parameter (unix ms) out of a request string; unparsable requests are kept.</summary>
        private static bool IsRequestTooOld(string request, long thresholdMs)
        {
            if (request == null) { return false; }
            int index = request.IndexOf("timestamp=", StringComparison.Ordinal);
            if (index < 0) { return false; }
            if (index > 0 && request[index - 1] != '&' && request[index - 1] != '?') { return false; }

            int start = index + "timestamp=".Length;
            int end = start;
            while (end < request.Length && char.IsDigit(request[end])) { end++; }

            long requestTimestampMs;
            if (!long.TryParse(request.Substring(start, end - start), out requestTimestampMs)) { return false; }
            return requestTimestampMs < thresholdMs;
        }

        /// <summary>
        /// Adds a request to the request queue, or to the ones in memory while the consent is undecided
        /// </summary>
        /// <param name="networkRequest">the request</param>
        /// <param name="isIdMerge">whether the request merges two device IDs</param>
        /// <param name="visit">'currentVisit' from before the consent was checked: when the data of that visit is deleted meanwhile, the request is dropped. Null when the request does not depend on it</param>
        internal async Task AddRequest(string networkRequest, bool isIdMerge = false, int? visit = null)
        {
            if (networkRequest == null) { return; }

            if (moduleServerConfig != null && !moduleServerConfig.GetTrackingEnabled()) {
                UtilityHelper.CountlyLogging("[CountlyBase] AddRequest, tracking disabled by server config, ignoring request", LogLevel.WARNING);
                ModuleHealthCheck.Track("w505");
                return;
            }

            lock (sync) {
                if (visit != null && visit != currentVisit) {
                    return;
                }
                if (ConsentIsUndecided) {
                    HoldRequest(networkRequest, isIdMerge);
                    return;
                }

                StoredRequest sr = new StoredRequest(networkRequest, isIdMerge);
                if (Configuration.backendMode) {
                    if (StoredRequests.Count >= Configuration.RequestQueueMaxSize) {
                        StoredRequests.Dequeue();
                    }
                }

                StoredRequests.Enqueue(sr);
                if (!Configuration.backendMode) {
                    SaveStoredRequests();
                } else {
                    UtilityHelper.CountlyLogging("[CountlyBase] AddRequest, Backend mode enabled, request storage disabled");
                }
            }
        }

        /// <summary>
        /// Keeps a request in memory until the user answers, behind the events recorded before it. When more wait than the
        /// request queue may hold, the oldest ones are dropped. Called with sync held.
        /// </summary>
        private void HoldRequest(string request, bool isIdMerge = false)
        {
            HoldEventsAsRequest();
            heldRequests.Enqueue(new StoredRequest(request, isIdMerge));
            while (heldRequests.Count > Math.Max(1, Configuration.RequestQueueMaxSize)) {
                heldRequests.Dequeue();
                droppedRequests++;
            }
        }

        /// <summary>
        /// Moves the held events into one held request, with the current app key and device ID. Called with sync held.
        /// </summary>
        private void HoldEventsAsRequest()
        {
            if (heldEvents.Count == 0) {
                return;
            }
            string eventsJson = RequestHelper.Json(heldEvents);
            heldEvents.Clear();
            HoldRequest(requestHelper.BuildRequest(CurrentOwner(), new Dictionary<string, object> { { "events", eventsJson } }));
        }

        /// <summary>
        /// Keeps a crash report in memory while the consent is undecided. Called with sync held.
        /// </summary>
        /// <param name="exceptionEvent">the crash report</param>
        /// <param name="visit">'currentVisit' from before the consent was checked, see 'AddRequest'</param>
        /// <returns>false when the crash report has to be stored, true when nothing is left to do for it</returns>
        private bool HoldException(ExceptionEvent exceptionEvent, int visit)
        {
            if (visit != currentVisit) {
                return true;
            }
            if (!ConsentIsUndecided) {
                return false;
            }
            HoldRequest(requestHelper.BuildRequest(CurrentOwner(), new Dictionary<string, object> { { "crash", RequestHelper.Json(exceptionEvent) } }));
            return true;
        }

        /// <summary>
        /// Reports the held requests that were dropped since the last call. Not done where they are dropped, because a log
        /// listener is code of the app and must not run there with sync held.
        /// </summary>
        private void ReportDroppedRequests()
        {
            int dropped;
            lock (sync) {
                dropped = droppedRequests;
                droppedRequests = 0;
            }
            for (int i = 0; i < dropped; i++) {
                UtilityHelper.CountlyLogging("[CountlyBase] ReportDroppedRequests, too many requests wait for the consent, the oldest one was dropped", LogLevel.WARNING);
                ModuleHealthCheck.Track("w310");
            }
        }

        public abstract Task Init(CountlyConfig config);

        protected async Task InitBase(CountlyConfig config)
        {
            UtilityHelper.LogListenerHook = config.LogListener;
            UtilityHelper.CountlyLogging("[CountlyBase] Calling 'InitBase' on SDK flavor: " + sdkName());
            if (!IsServerURLCorrect(config.serverUrl)) {
                UtilityHelper.CountlyLogging("[CountlyBase] InitBase: Invalid server url!");
                return;
            }

            if (!IsAppKeyCorrect(config.appKey)) {
                UtilityHelper.CountlyLogging("[CountlyBase] InitBase: Invalid application key!");
                return;
            }

            if (config.sessionUpdateInterval <= 0) {
                UtilityHelper.CountlyLogging("[CountlyBase] InitBase: Session update interval can't be less than 1 second.");
                return;
            }

            if (config.sdkFolderName != null && config.sdkFolderName.Length > 0) {
                Storage.Instance.sdkFolder = config.sdkFolderName;
            } else {
                UtilityHelper.CountlyLogging("[CountlyBase] Provided SDK folder name can't be 'null' or empty string.", LogLevel.WARNING);
                ModuleHealthCheck.Track("w121");
            }

            if (config.MaxValueSizePicture < 1) {
                config.ignoredValues.Add("MaxValueSizePicture, the length must be at least 1, using 4096 instead of [" + config.MaxValueSizePicture + "]");
                config.MaxValueSizePicture = 4096;
            }
            foreach (string warning in config.ignoredValues) {
                UtilityHelper.CountlyLogging("[CountlyBase] InitBase, " + warning, LogLevel.WARNING);
                ModuleHealthCheck.Track("w121");
            }
            config.ignoredValues.Clear();

            timeHelper = new TimeHelper();
            IRequestHelperImpl exposed = new IRequestHelperImpl(this);
            requestHelper = new RequestHelper(exposed);
            Api.Instance.customNetworkRequestHeaders = config.CustomNetworkRequestHeaders;
            Api.Instance.tamperingProtectionSalt = config.TamperingProtectionSalt;
            Api.Instance.requestTimeoutDuration = config.RequestTimeoutDuration;
            Api.Instance.ResetRequestCompression(config.requestCompressionEnabled);

            //remove last backslash
            if (config.serverUrl.EndsWith("/")) {
                config.serverUrl = config.serverUrl.Substring(0, config.serverUrl.Length - 1);
            }

            Configuration = config;
            if (TempConsentMode) {
                // before the first call can come in, so that nothing recorded during the init counts as recorded with consent, also
                // when it is the stored or provided settings that require it
                moduleServerConfig = new ModuleServerConfig(requestHelper, () => ServerUrl);
                moduleServerConfig.InitializeServerConfig(config);
                answerDuringInit = null;
                consentAnswered = config.givenConsent != null && IsForAllFeatures(config.givenConsent);
                consentRequired = config.consentRequired && !consentAnswered;
            }

            ServerUrl = config.serverUrl;
            AppKey = config.appKey;
            AppVersion = config.appVersion;
            sessionUpdateInterval = config.sessionUpdateInterval;

            if (config.developerProvidedDeviceId?.Length == 0) {
                UtilityHelper.CountlyLogging("[CountlyBase] InitBase: 'DeveloperProvidedDeviceId' cannot be empty string.");
                return;
            }

            await DeviceData.InitDeviceId((DeviceIdMethodInternal)config.deviceIdMethod, config.developerProvidedDeviceId);
            // makes the device ID when none was given, because later it is read while a lock is held
            await DeviceData.GetDeviceId();

            if (!Configuration.backendMode) {
                lock (sync) {
                    StoredRequests = Storage.Instance.LoadQueueFromFile<StoredRequest>(storedRequestsFilename).Result ?? new Queue<StoredRequest>();
                    Events = Storage.Instance.LoadListFromFile<CountlyEvent>(eventsFilename).Result ?? new List<CountlyEvent>();
                    Sessions = Storage.Instance.LoadListFromFile<SessionEvent>(sessionsFilename).Result ?? new List<SessionEvent>();
                    Exceptions = Storage.Instance.LoadListFromFile<ExceptionEvent>(exceptionsFilename).Result ?? new List<ExceptionEvent>();
                }
            } else {
                lock (sync) {
                    StoredRequests = new Queue<StoredRequest>();
                    Events = new List<CountlyEvent>();
                    Sessions = new List<SessionEvent>();
                    Exceptions = new List<ExceptionEvent>();
                }
            }

            //server config (SDK Behavior Settings): load+apply stored/provided before consent is read
            if (!TempConsentMode) {
                moduleServerConfig = new ModuleServerConfig(requestHelper, () => ServerUrl);
                moduleServerConfig.InitializeServerConfig(config);
            }
            sessionUpdateInterval = Configuration.sessionUpdateInterval;

            // created before the consent is sent, so that a slow or failed answer to that request is counted
            string hcAppVersion = (config.MetricOverride != null && config.MetricOverride.ContainsKey("_app_version"))
                ? config.MetricOverride["_app_version"] : config.appVersion;
            moduleHealthCheck = new ModuleHealthCheck(requestHelper, () => ServerUrl, config.healthCheckDisabled, hcAppVersion, HealthAreaAllowed);
            moduleHealthCheck.RegisterHooks();

            startTime = DateTime.Now;

            //consent related
            consentRequired = config.consentRequired;
            if (ConsentIsUndecided) {
                lock (sync) {
                    QueueDataOfEarlierRun();
                    OnConsentUndecided();
                }
                if (answerDuringInit != null) {
                    await AnswerConsent(answerDuringInit.Value);
                }
            }
            await SetInitialConsent();

            moduleRemoteConfig = new ModuleRemoteConfig(requestHelper, () => ServerUrl, Configuration.enableABTestingAutoEnroll);
            moduleFeedback = new ModuleFeedback(requestHelper, () => ServerUrl);
            moduleContent = new ModuleContent(requestHelper, () => ServerUrl);

            UtilityHelper.CountlyLogging("[CountlyBase] Finished 'InitBase'");

            await OnInitComplete();

            if (Configuration.backendMode) {
                moduleBackendMode = new ModuleBackendMode(this);
                SessionTimerStart();
            }
        }

        /// <summary>
        /// The time between two session updates in milliseconds, cut to the longest one a session timer can hold
        /// </summary>
        internal int SessionUpdateIntervalMs()
        {
            return TimerIntervalMs(sessionUpdateInterval);
        }

        /// <summary>
        /// Converts the interval of a timer to milliseconds, cut to the longest one that every timer can hold, about 24 days
        /// </summary>
        /// <param name="seconds">length of the interval</param>
        /// <returns>milliseconds</returns>
        internal static int TimerIntervalMs(int seconds)
        {
            return (int)Math.Min(seconds * 1000L, int.MaxValue);
        }

        /// <summary>
        /// Run session startup logic and start timer with the specified interval
        /// </summary>
        internal async Task OnInitComplete()
        {
            if (!IsConsentGiven(ConsentFeatures.Sessions)) {
                /* If location is disabled in init
                and no session consent is given. Send empty location as separate request.*/
                if (Configuration.IsLocationDisabled || !IsConsentGiven(ConsentFeatures.Location)) {
                    await SendRequestWithEmptyLocation();
                } else {
                    /*
                 * If there is no session consent, 
                 * location values set in init should be sent as a separate location request.
                 */
                    await SetLocation(Configuration.Location, Configuration.IPAddress, Configuration.CountryCode, Configuration.City);
                }
            }

            if (Configuration.remoteConfigAutomaticDownloadTriggers) {
                await RemoteConfig().DownloadKeys();
            }

            if (moduleServerConfig != null) {
                await moduleServerConfig.FetchServerConfig();
                bool consentWasRequired = consentRequired;
                consentRequired = Configuration.consentRequired;
                if (consentRequired && !consentWasRequired) {
                    //the settings require consent from now on, so the consent of the config counts, as it does at the next start
                    await SetInitialConsent();
                }
                TryAutoEnterContentZone();
            }

            // Health check: non-queued direct request to /i, sent after the SBS fetch.
            bool networkingOk = moduleServerConfig == null || moduleServerConfig.GetNetworkingEnabled();
            if (moduleHealthCheck != null && !Configuration.backendMode && networkingOk) {
                await moduleHealthCheck.SendHealthCheck();
            }
        }

        public enum DeviceIdType { DeveloperProvided = 0, SDKGenerated = 1 };

        /// <summary>
        /// Returns the device id type
        /// </summary>
        /// <returns>DeviceIdType</returns>
        public DeviceIdType GetDeviceIDType()
        {
            if (DeviceData.usedIdMethod == DeviceIdMethodInternal.developerSupplied) {
                return DeviceIdType.DeveloperProvided;
            } else {
                return DeviceIdType.SDKGenerated;
            }
        }

        /// <summary>
        /// Start tracking a session
        /// Should be called only once
        /// </summary>
        /// <returns></returns>
        public async Task SessionBegin()
        {
            UtilityHelper.CountlyLogging("[CountlyBase] Calling 'SessionBegin'");
            moduleHealthCheck?.RecordUsage("sessions", "begin");
            if (SessionsCanBeTracked() && sessionRunning) {
                UtilityHelper.CountlyLogging("[CountlyBase] SessionBegin, a session is already running, ignoring", LogLevel.WARNING);
                ModuleHealthCheck.Track("w760", "sessions");
                moduleHealthCheck?.SaveState();
                return;
            }
            await SessionBeginInternal();
        }

        /// <summary>
        /// Whether sessions can be tracked now: the "sessions" consent is given and the SDK behavior settings allow session
        /// tracking. A manual session call out of order is reported only then, as it would be ignored anyway otherwise.
        /// </summary>
        private bool SessionsCanBeTracked()
        {
            return IsConsentGiven(ConsentFeatures.Sessions) && (moduleServerConfig == null || moduleServerConfig.GetSessionTrackingEnabled());
        }

        /// <summary>
        /// Begins a session, for the app or for the SDK itself, and starts the session update timer
        /// </summary>
        internal async Task SessionBeginInternal()
        {
            if (!IsInitialized()) {
                UtilityHelper.CountlyLogging("[CountlyBase] SessionBegin: SDK must initialized before calling 'SessionBegin'", LogLevel.WARNING);
                ModuleHealthCheck.Track("w101");
                return;
            }

            if (Configuration.backendMode) {
                UtilityHelper.CountlyLogging("[CountlyBase] SessionBegin, Backend Mode enabled, returning");
                return;
            }

            if (moduleServerConfig != null && !moduleServerConfig.GetSessionTrackingEnabled()) {
                UtilityHelper.CountlyLogging("[CountlyBase] SessionBegin, session tracking disabled by server config, ignoring");
                return;
            }

            automaticSessionTrackingStarted = true;
            StartUpdateTimer();

            if (userChangesInProgress > 0) {
                UtilityHelper.CountlyLogging("[CountlyBase] SessionBegin, the device ID or app key is changing, the session begins afterwards");
                return;
            }

            int visit = currentVisit;
            if (!IsConsentGiven(ConsentFeatures.Sessions)) {
                UtilityHelper.CountlyLogging("[CountlyBase] SessionBegin, no consent for sessions, the session begins once it is given");
                await SendStoredData();
                return;
            }

            if (sessionRunning) {
                UtilityHelper.CountlyLogging("[CountlyBase] SessionBegin, a session is already running, ignoring");
                return;
            }

            lock (sync) {
                if (visit != currentVisit) {
                    return;
                }
                sessionRunning = true;
            }
            lastSessionUpdateTime = DateTime.Now;
            InformSessionEvent();

            Metrics metrics = GetSessionMetrics();

            // Adding location into session request
            Dictionary<string, object> requestParams = new Dictionary<string, object>(GetLocationParams()) {
                { "begin_session", 1 },
                { "metrics", metrics.ToString() }
            };

            if (Configuration.autoSendUserDetails) {
                UserDetails.Save();
            }

            string request = await requestHelper.BuildRequest(requestParams);
            await AddRequest(request, visit: visit);
            await Upload();
            NotifyContentTrigger(ContentTrigger.Of(ContentTriggers.KeySession));
        }

        /// <summary>
        /// Does what a session call does besides its session request: keeps the health check counters, saves the pending user
        /// details and sends the stored data
        /// </summary>
        private async Task SendStoredData()
        {
            moduleHealthCheck?.SaveState();
            if (Configuration.autoSendUserDetails) {
                UserDetails.Save();
            }
            await Upload();
        }

        /// <summary>
        /// Manually update session
        /// </summary>
        /// <returns></returns>
        public async Task SessionUpdate(int elapsedTimeSeconds)
        {
            UtilityHelper.CountlyLogging("[CountlyBase] Calling 'SessionUpdate'");
            // The initialization check must come first: before the first Init (or after Halt)
            // there is no Configuration object to read the backend-mode flag from.
            if (!IsInitialized() || Configuration == null) {
                UtilityHelper.CountlyLogging("[CountlyBase] SessionUpdate: SDK must initialized before calling 'SessionUpdate'", LogLevel.WARNING);
                ModuleHealthCheck.Track("w101");
                return;
            }

            if (Configuration.backendMode) {
                UtilityHelper.CountlyLogging("[CountlyBase] SessionUpdate, Backend Mode enabled, returning");
                return;
            }
            moduleHealthCheck?.RecordUsage("sessions", "update");
            if (elapsedTimeSeconds < 0) {
                UtilityHelper.CountlyLogging("[CountlyBase] SessionUpdate: Elapsed time can not be negative", LogLevel.WARNING);
                ModuleHealthCheck.Track("w700", "sessions");
                return;
            }
            if (SessionsCanBeTracked() && !sessionRunning) {
                UtilityHelper.CountlyLogging("[CountlyBase] SessionUpdate, no session is running, ignoring", LogLevel.WARNING);
                ModuleHealthCheck.Track("w760", "sessions");
            }
            await UpdateSessionInternal(elapsedTimeSeconds);
        }

        /// <summary>
        /// End tracking a session
        /// </summary>
        /// <returns></returns>
        public async Task SessionEnd()
        {
            UtilityHelper.CountlyLogging("[CountlyBase] Calling 'SessionEnd'");
            if (!IsInitialized()) {
                UtilityHelper.CountlyLogging("[CountlyBase] SessionEnd: SDK must initialized before calling 'SessionEnd'", LogLevel.WARNING);
                ModuleHealthCheck.Track("w101");
                return;
            }

            if (Configuration.backendMode) {
                UtilityHelper.CountlyLogging("[CountlyBase] SessionEnd, Backend Mode enabled, returning");
                return;
            }

            moduleHealthCheck?.RecordUsage("sessions", "end");
            automaticSessionTrackingStarted = false;
            StopUpdateTimer();
            if (!sessionRunning) {
                //the running view still ends here, otherwise only the next view would report its duration
                reportViewDuration();
                if (IsConsentGiven(ConsentFeatures.Sessions) && userChangesInProgress == 0) {
                    UtilityHelper.CountlyLogging("[CountlyBase] SessionEnd, no session is running, ignoring", LogLevel.WARNING);
                    ModuleHealthCheck.Track("w760", "sessions");
                }
                await SendStoredData();
                return;
            }
            await EndSessionInternal();
        }


        /// <summary>
        /// Queues everything recorded so far under the current device ID and app key, before one of them changes: the end of the
        /// running view, the events and crash reports, the pending user details and the end of the running session. What is
        /// being sent is left to 'KeepOwnerOfRecordedData'.
        /// </summary>
        private async Task QueueDataOfCurrentUser()
        {
            await QueueRecordedData();
            if (sessionRunning) {
                moduleHealthCheck?.RecordUsage("sessions", "end:a");
                await EndSessionInternal();
            }
            // the app may have recorded more meanwhile
            await QueueUserDetails();
        }

        /// <summary>
        /// After a device ID or app key change: begins a session if the app has one going on, and sends the queued requests
        /// </summary>
        private async Task ContinueAfterUserChange()
        {
            if (automaticSessionTrackingStarted) {
                moduleHealthCheck?.RecordUsage("sessions", "begin:a");
                await SessionBeginInternal();
            } else {
                await Upload();
            }
        }

        /// <summary>
        /// Change this devices Id
        /// </summary>
        /// <param name="newDeviceId">New Id that should be used</param>
        /// <param name="serverSideMerge">If set to true, old user id's data will be merged into new user</param>
        /// <returns></returns>
        public async Task ChangeDeviceId(string newDeviceId, bool serverSideMerge = false)
        {

            if (Configuration?.backendMode ?? false) {
                UtilityHelper.CountlyLogging("[CountlyBase] ChangeDeviceId, Backend Mode enabled, returning");
                return;
            }

            UtilityHelper.CountlyLogging("[CountlyBase] Calling 'ChangeDeviceId'");
            if (!IsInitialized()) {
                UtilityHelper.CountlyLogging("[CountlyBase] ChangeDeviceId: SDK must initialized before calling 'ChangeDeviceId'", LogLevel.WARNING);
                ModuleHealthCheck.Track("w101");
                return;
            }
            if (newDeviceId == null || newDeviceId.Length == 0) {
                UtilityHelper.CountlyLogging("[CountlyBase] ChangeDeviceId: New device id cannot be null or empty.", LogLevel.WARNING);
                ModuleHealthCheck.Track("w601");
                return;
            }
            DeviceId dId = await DeviceData.GetDeviceId();
            string oldId = dId.deviceId;

            if (newDeviceId.Equals(oldId)) {
                UtilityHelper.CountlyLogging("[CountlyBase] ChangeDeviceId: New device id is equal to the current one, returning");
                return;
            }

            if (!serverSideMerge) {
                //if no server side merge is needed, we just end the previous session and start a new session with the new id

                //Cancel all timed events
                CancelAllTimedEvents();

                lock (sync) { userChangesInProgress++; }
                try {
                    await QueueDataOfCurrentUser();
                    // the next save or, from the file, the next start of the app sends them whole, so the new user would get them too
                    if (ConsentIsUndecided) {
                        await ForgetUser();
                    } else {
                        UserDetails.Clear();
                        SaveUserDetails();
                    }

                    Task idStored;
                    lock (sync) {
                        KeepOwnerOfRecordedData();
                        ForgetEventLinks();
                        CrashBreadcrumbs.Clear();
                        idStored = DeviceData.SetPreferredDeviceIdMethod(DeviceIdMethodInternal.developerSupplied, newDeviceId);
                        if (TempConsentMode) {
                            // the answer was the one of the user before, and the settings can require the consent since then
                            consentAnswered = false;
                            consentRequired = Configuration.consentRequired;
                        }
                        if (ConsentIsUndecided) {
                            OnConsentUndecided();
                            DeleteHeldData();
                        }
                    }
                    await idStored;
                    // with 'EnableTempConsentMode' the step above has removed it, and the next user can have answered meanwhile
                    if (consentRequired && !TempConsentMode) {
                        await RemoveAllConsentInternal();
                    }
                } finally {
                    lock (sync) { userChangesInProgress--; }
                }
                await ContinueAfterUserChange();
                if (Configuration.remoteConfigAutomaticDownloadTriggers) {
                    await RemoteConfig().DownloadKeys();
                }
            } else {
                //need server merge, therefore send special request
                //create the required merge request
                Dictionary<string, object> requestParams =
                    new Dictionary<string, object> { { "old_device_id", oldId } };

                string request = requestHelper.BuildRequest(new RequestOwner(AppKey, new DeviceId(newDeviceId, DeviceIdMethodInternal.developerSupplied)), requestParams);

                Task idStored;
                lock (sync) {
                    // queued in the same step as the ID changes, so that an upload in progress sends nothing with the new ID before it
                    _ = AddRequest(request, true);
                    if (MergeRequestWaits()) {
                        // requests that do not wait for a pause would overtake it
                        requestBackoff.Stop();
                    }

                    //change device ID
                    idStored = DeviceData.SetPreferredDeviceIdMethod(DeviceIdMethodInternal.developerSupplied, newDeviceId);
                }
                await idStored;
                await Upload();
            }

            lock (sync) {
                // a merge request that could not be sent yet goes first, see 'MergeRequestWaits', but with networking off only new settings let it go
                fetchSettingsAfterMerge = MergeRequestWaits() && moduleServerConfig != null && moduleServerConfig.GetNetworkingEnabled();
                if (fetchSettingsAfterMerge) {
                    return;
                }
            }

            if (moduleServerConfig != null) { await moduleServerConfig.FetchServerConfig(); }
        }


        /// <summary>
        /// Set the device id
        /// </summary>
        /// <param name="newDeviceId">New Id that should be used</param>
        /// <returns></returns>
        public async Task SetId(string newDeviceId)
        {
            bool withMerge = true;

            if (GetDeviceIDType().Equals(DeviceIdType.DeveloperProvided)) {
                // an ID was provided by the host app previously
                // we can assume that a device ID change with merge was executed previously
                // now we change it without merging
                withMerge = false;
            }
            UtilityHelper.CountlyLogging("[CountlyBase] SetId, newDeviceId: [" + newDeviceId + "], withMerge: [" + withMerge.ToString() + "]");

            await ChangeDeviceId(newDeviceId, withMerge);
        }

        /// <summary>
        /// Sends the device metrics without a session, for example after an update of the app, so that the profile of the user
        /// and the metric reports get the new values. While consent is required, it needs the "Sessions" consent. Ignored in
        /// backend mode.
        /// </summary>
        /// <param name="metricOverride">metrics that replace the ones the SDK collects or got in the config, for this call only; an entry without a key or a value is ignored</param>
        public async Task RecordMetrics(IDictionary<string, string> metricOverride = null)
        {
            if (!CanRun("RecordMetrics", ignoredInBackendMode: true)) {
                return;
            }

            int visit = currentVisit;
            if (!IsConsentGiven(ConsentFeatures.Sessions)) {
                return;
            }

            if (metricOverride != null && metricOverride.Any(metric => string.IsNullOrEmpty(metric.Key) || string.IsNullOrEmpty(metric.Value))) {
                UtilityHelper.CountlyLogging("[CountlyBase] RecordMetrics, a metric without a key or a value is ignored", LogLevel.WARNING);
                ModuleHealthCheck.Track("w700");
            }

            Metrics metrics = GetSessionMetrics();
            metrics.SetMetricOverride(metricOverride);
            string request = await requestHelper.BuildRequest(new Dictionary<string, object>() { { "metrics", metrics.ToString() } });
            await AddRequest(request, visit: visit);
            await Upload();
        }

        /// <summary>
        /// Changes the server URL: queued and later requests, direct requests and the feedback widget URL included, go to
        /// the new server, while the app key, the salt and the custom request headers stay. Kept in memory only: the next
        /// init uses the config URL again. Afterwards the consent state is sent while consent is required, the SDK behavior
        /// settings are fetched and the remote config values are downloaded when automatic download triggers are enabled.
        /// </summary>
        /// <param name="serverUrl">absolute "http" or "https" URL, trailing "/" characters are removed; an invalid URL is ignored</param>
        public async Task ChangeServerUrl(string serverUrl)
        {
            if (!CanRun("ChangeServerUrl", ignoredInBackendMode: false)) {
                return;
            }

            string newServerUrl = serverUrl?.TrimEnd('/');
            if (!IsServerUrlValid(newServerUrl)) {
                UtilityHelper.CountlyLogging("[CountlyBase] ChangeServerUrl: [" + serverUrl + "] is not a valid http or https URL, the server URL stays the same", LogLevel.ERROR);
                ModuleHealthCheck.Track("e102");
                return;
            }

            lock (sync) {
                ServerUrl = newServerUrl;
            }
            UtilityHelper.CountlyLogging("[CountlyBase] ChangeServerUrl, server URL changed to [" + newServerUrl + "]");
            EndBackoff();

            await SendCatchUpRequests();
        }

        /// <summary>
        /// Changes the app key. Before the switch the running view is ended, the recorded events, crash reports and pending
        /// user details are queued and the running session is ended, all with the old app key; events and a crash report
        /// that are being sent keep it, also when their send fails. After the switch the old app's remote config values are
        /// removed, a session begins for the new app if one was running and the same requests follow as after
        /// 'ChangeServerUrl'. Queued requests keep their app key, see 'ReplaceAllAppKeysInQueueWithCurrentAppKey' and
        /// 'RemoveDifferentAppKeysFromQueue'. Kept in memory only: the next init uses the config app key again. Ignored in
        /// backend mode.
        /// </summary>
        /// <param name="appKey">app key of the new app; an empty key, "YOUR_APP_KEY" or the current key is ignored</param>
        public async Task ChangeAppKey(string appKey)
        {
            if (!CanRun("ChangeAppKey", ignoredInBackendMode: true)) {
                return;
            }

            if (UtilityHelper.IsNullOrEmptyOrWhiteSpace(appKey) || appKey == "YOUR_APP_KEY") {
                UtilityHelper.CountlyLogging("[CountlyBase] ChangeAppKey: [" + appKey + "] is not a valid app key, the app key stays the same", LogLevel.ERROR);
                ModuleHealthCheck.Track("e103");
                return;
            }

            if (appKey == AppKey) {
                UtilityHelper.CountlyLogging("[CountlyBase] ChangeAppKey: The new app key is the same as the current one, ignoring");
                return;
            }

            lock (sync) { userChangesInProgress++; }
            try {
                await QueueDataOfCurrentUser();
                lock (sync) {
                    KeepOwnerOfRecordedData();
                    ForgetEventLinks();
                    AppKey = appKey;
                }
            } finally {
                lock (sync) { userChangesInProgress--; }
            }
            UtilityHelper.CountlyLogging("[CountlyBase] ChangeAppKey, app key changed");
            moduleRemoteConfig?.ClearValues();

            await ContinueAfterUserChange();
            await SendCatchUpRequests();
        }

        /// <summary>
        /// Removes the requests, events and crash reports that are not sent yet. Timed events, the running view and the
        /// pending user details stay, and a request that is being sent is not stopped. Ignored in backend mode.
        /// </summary>
        public void FlushQueues()
        {
            if (!CanRun("FlushQueues", ignoredInBackendMode: true)) {
                return;
            }

            lock (sync) {
                UtilityHelper.CountlyLogging("[CountlyBase] FlushQueues, removing [" + (StoredRequests.Count + heldRequests.Count) + "] requests, [" + (Events.Count + heldEvents.Count) + "] events and [" + Exceptions.Count + "] crash reports");
                heldRequests.Clear();
                heldEvents.Clear();
                StoredRequests.Clear();
                Events.Clear();
                Exceptions.Clear();
                Sessions.Clear();
                _ = SaveStoredRequests();
                SaveEvents();
                SaveExceptions();
                SaveSessions();
            }
        }

        /// <summary>
        /// Sets the current app key in every queued request, so that the requests queued before an app key change go to the
        /// current app. Ignored in backend mode.
        /// </summary>
        public void ReplaceAllAppKeysInQueueWithCurrentAppKey()
        {
            if (!CanRun("ReplaceAllAppKeysInQueueWithCurrentAppKey", ignoredInBackendMode: true)) {
                return;
            }

            int count;
            lock (sync) {
                foreach (StoredRequest storedRequest in StoredRequests.Concat(heldRequests)) {
                    storedRequest.Request = WithAppKey(storedRequest.Request, AppKey);
                }
                count = StoredRequests.Count + heldRequests.Count;
                _ = SaveStoredRequests();
            }
            UtilityHelper.CountlyLogging("[CountlyBase] ReplaceAllAppKeysInQueueWithCurrentAppKey, set the current app key in [" + count + "] requests");
        }

        /// <summary>
        /// Removes the queued requests whose app key is not the current app key, for example the requests queued before an
        /// app key change. Ignored in backend mode.
        /// </summary>
        public void RemoveDifferentAppKeysFromQueue()
        {
            if (!CanRun("RemoveDifferentAppKeysFromQueue", ignoredInBackendMode: true)) {
                return;
            }

            int removed;
            lock (sync) {
                Queue<StoredRequest> keptRequests = RequestsOfCurrentApp(StoredRequests);
                Queue<StoredRequest> keptHeldRequests = RequestsOfCurrentApp(heldRequests);
                removed = StoredRequests.Count - keptRequests.Count + heldRequests.Count - keptHeldRequests.Count;
                StoredRequests = keptRequests;
                heldRequests = keptHeldRequests;
                _ = SaveStoredRequests();
            }
            UtilityHelper.CountlyLogging("[CountlyBase] RemoveDifferentAppKeysFromQueue, removed [" + removed + "] requests");
        }

        /// <summary>
        /// Returns the requests that have the current app key, in their order
        /// </summary>
        private Queue<StoredRequest> RequestsOfCurrentApp(Queue<StoredRequest> requests)
        {
            Queue<StoredRequest> keptRequests = new Queue<StoredRequest>();
            foreach (StoredRequest storedRequest in requests) {
                int start = FindAppKeyValue(storedRequest.Request, out int end);
                if (start >= 0 && UtilityHelper.DecodeDataForURL(storedRequest.Request.Substring(start, end - start)) == AppKey) {
                    keptRequests.Enqueue(storedRequest);
                }
            }
            return keptRequests;
        }

        /// <summary>
        /// Starts sending the stored requests, events and crash reports right away, without waiting for the next session
        /// update. Nothing is sent while the SDK behavior settings turn networking off, or during a pause after a slow
        /// server answer. In backend mode a pause ends and none starts until the queue is sent: the queue is only in memory,
        /// so an app calls this before it ends and gives the requests time to go out, because while another upload is at work
        /// the call returns before everything is sent.
        /// </summary>
        public async Task AttemptToSendStoredRequests()
        {
            if (!CanRun("AttemptToSendStoredRequests", ignoredInBackendMode: false)) {
                return;
            }

            if (Configuration.backendMode) {
                moduleBackendMode?.OnTimer();
                lock (sync) { sendingToTheEnd = StoredRequests.Count > 0; }
                // last, because the uploads of the pooled events can start a pause before the line above
                requestBackoff.Stop();
            }
            await Upload();
        }

        /// <summary>
        /// Logs the call of a public method and tells whether it may run: not in backend mode when the method is ignored
        /// there, and not before init, which also counts the "w101" log code. Both cases log a warning.
        /// </summary>
        /// <param name="method">name of the public method, for the log lines</param>
        /// <param name="ignoredInBackendMode">true when the method does nothing in backend mode</param>
        /// <returns>true when the method may run</returns>
        private bool CanRun(string method, bool ignoredInBackendMode)
        {
            if (ignoredInBackendMode && (Configuration?.backendMode ?? false)) {
                UtilityHelper.CountlyLogging("[CountlyBase] " + method + ", Backend Mode enabled, returning", LogLevel.WARNING);
                return false;
            }

            UtilityHelper.CountlyLogging("[CountlyBase] Calling '" + method + "'");
            if (!IsInitialized()) {
                UtilityHelper.CountlyLogging("[CountlyBase] " + method + ": SDK must initialized before calling '" + method + "'", LogLevel.WARNING);
                ModuleHealthCheck.Track("w101");
                return false;
            }
            return true;
        }

        /// <summary>
        /// Tells whether the URL can be the server URL: an absolute "http" or "https" URL with a host
        /// </summary>
        /// <param name="url">URL to check, can be null</param>
        /// <returns>true when the URL can be used</returns>
        private static bool IsServerUrlValid(string url)
        {
            return !string.IsNullOrEmpty(url) && Uri.TryCreate(url, UriKind.Absolute, out Uri uri)
                && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps) && uri.Host.Length > 0;
        }

        /// <summary>
        /// Finds the value of the "app_key" parameter in a queued request
        /// </summary>
        /// <param name="request">request string, with or without a leading "/i?"</param>
        /// <param name="end">index after the value</param>
        /// <returns>index of the value, or -1 when the request has no app key</returns>
        private static int FindAppKeyValue(string request, out int end)
        {
            end = -1;
            if (request == null) { return -1; }
            int index = request.IndexOf("app_key=", StringComparison.Ordinal);
            while (index > 0 && request[index - 1] != '&' && request[index - 1] != '?') {
                index = request.IndexOf("app_key=", index + 1, StringComparison.Ordinal);
            }
            if (index < 0) { return -1; }

            int start = index + "app_key=".Length;
            end = request.IndexOf('&', start);
            if (end < 0) { end = request.Length; }
            return start;
        }

        /// <summary>
        /// Returns the request with the given app key as its "app_key" parameter; a request without one is returned as it is
        /// </summary>
        /// <param name="request">request string, with or without a leading "/i?"</param>
        /// <param name="appKey">app key to set</param>
        /// <returns>the request with the app key</returns>
        private static string WithAppKey(string request, string appKey)
        {
            int start = FindAppKeyValue(request, out int end);
            if (start < 0) { return request; }
            return request.Substring(0, start) + UtilityHelper.EncodeDataForURL(appKey) + request.Substring(end);
        }

        /// <summary>
        /// Returns the app key and the device ID that requests are sent with now
        /// </summary>
        private RequestOwner CurrentOwner()
        {
            return new RequestOwner(AppKey, DeviceData.GetDeviceId().Result);
        }

        /// <summary>
        /// Makes the recorded events and crash reports keep the current app key and device ID: what waits is moved into the
        /// request queue, events that wait for the answer of the user into a held request, and what is being sent follows when
        /// its send fails. Called with sync held, the last time in the same step as the app key or the device ID changes, so
        /// that nothing recorded before is left behind.
        /// </summary>
        private void KeepOwnerOfRecordedData()
        {
            HoldEventsAsRequest();
            RequestOwner owner = CurrentOwner();
            MoveToRequestQueue(recordedEvent => eventsInFlight == null || !eventsInFlight.Contains(recordedEvent), exception => exception != exceptionInFlight, owner);
            if (ownerInFlight == null && (eventsInFlight != null || exceptionInFlight != null)) {
                ownerInFlight = owner;
            }
        }

        /// <summary>
        /// Marks that the events or the crash report are not being sent any more. Called with sync held.
        /// </summary>
        /// <returns>the owner that 'KeepOwnerOfRecordedData' kept for them meanwhile, null when they belong to the current one</returns>
        private RequestOwner EndSend()
        {
            eventsInFlight = null;
            exceptionInFlight = null;
            RequestOwner owner = ownerInFlight;
            ownerInFlight = null;
            return owner;
        }

        /// <summary>
        /// Ends the running view and moves the recorded events, crash reports and user details into the request queue, so
        /// that they keep the app key and the device ID they were recorded with
        /// </summary>
        private async Task QueueRecordedData()
        {
            reportViewDuration();
            lock (sync) {
                KeepOwnerOfRecordedData();
            }
            await QueueUserDetails();
        }

        /// <summary>
        /// Moves the user details and custom property modifiers that are not sent yet into the request queue, also those the
        /// app has not saved yet
        /// </summary>
        private async Task QueueUserDetails()
        {
            if (UserDetails.hasUnsavedChanges) {
                UserDetails.Save();
            }
            lock (sync) {
                // details that are being sent are queued too: when their send fails, they must not be sent for a new user
                if (!Configuration.autoSendUserDetails && (UserDetails.isChanged || userDetailsInFlight) && HasConsent(ConsentFeatures.Users)) {
                    // also while the SDK behavior settings turn tracking off, see 'MoveToRequestQueue'
                    StoredRequests.Enqueue(new StoredRequest(requestHelper.BuildRequest(CurrentOwner(), new Dictionary<string, object> { { "user_details", RequestHelper.Json(UserDetails) } })));
                    _ = SaveStoredRequests();
                    userDetailsInFlight = false;
                    UserDetails.isChanged = false;
                    SaveUserDetails();
                }
            }
            await RecordCustomModifiers(currentVisit);
        }

        /// <summary>
        /// Moves the queued events and crash reports that the conditions select into the request queue, also while the SDK
        /// behavior settings turn tracking off, because they were recorded before. Called with sync held.
        /// </summary>
        /// <param name="takeEvent">selects the events to move</param>
        /// <param name="takeException">selects the crash reports to move</param>
        /// <param name="owner">the app key and the device ID they are sent with</param>
        private void MoveToRequestQueue(Func<CountlyEvent, bool> takeEvent, Func<ExceptionEvent, bool> takeException, RequestOwner owner)
        {
            List<CountlyEvent> events = Events.Where(takeEvent).ToList();
            List<ExceptionEvent> exceptions = Exceptions.Where(takeException).ToList();
            if (events.Count == 0 && exceptions.Count == 0) {
                return;
            }

            // 15 events per request, as 'UploadEvents' sends them
            for (int i = 0; i < events.Count; i += 15) {
                string eventsJson = RequestHelper.Json(events.GetRange(i, Math.Min(15, events.Count - i)));
                StoredRequests.Enqueue(new StoredRequest(requestHelper.BuildRequest(owner, new Dictionary<string, object> { { "events", eventsJson } })));
            }

            foreach (ExceptionEvent exception in exceptions) {
                StoredRequests.Enqueue(new StoredRequest(requestHelper.BuildRequest(owner, new Dictionary<string, object> { { "crash", RequestHelper.Json(exception) } })));
            }

            // the request queue is saved first and once: an app that ends in between finds the data in one of the files
            _ = SaveStoredRequests();
            if (events.Count > 0) {
                Events.RemoveAll(new Predicate<CountlyEvent>(takeEvent));
                SaveEvents();
            }
            if (exceptions.Count > 0) {
                Exceptions.RemoveAll(new Predicate<ExceptionEvent>(takeException));
                SaveExceptions();
            }
        }

        /// <summary>
        /// Brings a server or app that is new to this device up to date: sends the consent state while consent is required and not
        /// undecided, fetches the SDK behavior settings and downloads the remote config values when automatic download triggers are
        /// enabled
        /// </summary>
        private async Task SendCatchUpRequests()
        {
            if (consentRequired && !Configuration.backendMode && !ConsentIsUndecided) {
                await SendConsentChanges(givenConsent);
            }

            if (moduleServerConfig != null) {
                await moduleServerConfig.FetchServerConfig();
            }

            if (Configuration.remoteConfigAutomaticDownloadTriggers) {
                await RemoteConfig().DownloadKeys();
            }
        }

        /// <summary>
        /// Tells whether a feature may work now: with the consent of the user, or while the consent is undecided when the feature
        /// only records
        /// </summary>
        internal bool IsConsentGiven(ConsentFeatures feature)
        {
            return ConsentIsUndecided ? !serverFeatures.Contains(feature) : HasConsent(feature);
        }

        /// <summary>
        /// Tells whether the user has given the consent for a feature, or none is required
        /// </summary>
        private bool HasConsent(ConsentFeatures feature)
        {
            //if consent is not required, all is fine
            if (!consentRequired) { return true; };

            //if it's required
            //check if it's given
            if (givenConsent == null) { return false; }

            //nothing set for a feature, pressume that it's denied
            return givenConsent.TryGetValue(feature, out bool given) && given;
        }

        public async Task SetConsent(Dictionary<ConsentFeatures, bool> consentChanges)
        {
            if (Configuration?.backendMode ?? false) {
                UtilityHelper.CountlyLogging("[CountlyBase] SetConsent, Backend Mode enabled, returning");
                return;
            }

            UtilityHelper.CountlyLogging("[CountlyBase] Calling 'SetConsent'");
            await SetConsentInternal(consentChanges, ConsentChangedAction.ConsentUpdated);
        }

        /// <summary>
        /// Gives the consent for all features. With "EnableTempConsentMode" on the config, the answer of the user also stores
        /// and sends what was recorded before it. Ignored while consent is not required, and in backend mode.
        /// </summary>
        public async Task GiveAllConsents()
        {
            if (CanRun("GiveAllConsents", ignoredInBackendMode: true)) {
                await SetConsentInternal(ConsentForAllFeatures(true), ConsentChangedAction.ConsentUpdated);
            }
        }

        /// <summary>
        /// Removes the consent for all features. With "EnableTempConsentMode" on the config, the answer of the user also
        /// deletes what was recorded before it. Ignored while consent is not required, and in backend mode.
        /// </summary>
        public async Task RemoveAllConsents()
        {
            if (CanRun("RemoveAllConsents", ignoredInBackendMode: true)) {
                await SetConsentInternal(ConsentForAllFeatures(false), ConsentChangedAction.ConsentUpdated);
            }
        }

        /// <summary>
        /// Returns the same consent value for every feature
        /// </summary>
        private static Dictionary<ConsentFeatures, bool> ConsentForAllFeatures(bool given)
        {
            return Enum.GetValues(typeof(ConsentFeatures)).Cast<ConsentFeatures>().ToDictionary(feature => feature, feature => given);
        }

        /// <summary>
        /// Tells whether the values give or refuse the consent for all features: every feature is named, with the same value
        /// </summary>
        private static bool IsForAllFeatures(Dictionary<ConsentFeatures, bool> consents)
        {
            return ConsentForAllFeatures(true).Keys.All(consents.ContainsKey) && consents.Values.Distinct().Count() == 1;
        }

        /// <summary>
        /// Takes the answer of the user while the consent is undecided. In one step the consent is given or refused, what was
        /// recorded is stored or deleted, and the consent state is queued, with a location erase after a refusal. Then the queue is
        /// sent, and what waited for the answer starts.
        /// </summary>
        /// <param name="given">true when the user gives the consent, false when the user refuses it</param>
        /// <returns>false when the consent is not undecided, so that the call is a normal consent change</returns>
        private async Task<bool> AnswerConsent(bool given)
        {
            bool mergedInThisRun;
            lock (sync) {
                if (!ConsentIsUndecided) {
                    return false;
                }
                if (moduleHealthCheck == null) {
                    // the init still loads the stored queues and takes the answer after it
                    answerDuringInit = given;
                    return true;
                }

                givenConsent = ConsentForAllFeatures(given);
                consentAnswered = true;
                if (given) {
                    HoldEventsAsRequest();
                    SaveUserDetails();
                    moduleHealthCheck.SaveState();
                } else {
                    DeleteHeldData();
                }
                mergedInThisRun = fetchSettingsAfterMerge || heldRequests.Any(request => request.IdMerge);
                if (moduleServerConfig.GetTrackingEnabled()) {
                    heldRequests.Enqueue(new StoredRequest(requestHelper.BuildRequest(CurrentOwner(), new Dictionary<string, object> { { "consent", requestHelper.CreateConsentUpdateRequest(givenConsent) } })));
                    if (!given) {
                        heldRequests.Enqueue(new StoredRequest(requestHelper.BuildRequest(CurrentOwner(), new Dictionary<string, object> { { "location", string.Empty } })));
                    }
                }
                foreach (StoredRequest heldRequest in heldRequests) {
                    StoredRequests.Enqueue(heldRequest);
                }
                heldRequests.Clear();
                if (MergeRequestWaits()) {
                    // as in 'ChangeDeviceId'
                    requestBackoff.Stop();
                }
                _ = SaveStoredRequests();
            }

            UtilityHelper.CountlyLogging("[CountlyBase] AnswerConsent, the consent is " + (given ? "given, what was recorded is stored and sent" : "refused, what was recorded is deleted"));
            if (!given) {
                await ForgetUser();
            }
            await Upload();

            lock (sync) {
                // a merge request of this run that could not be sent yet goes first, as in 'ChangeDeviceId'
                startFeaturesAfterMerge = mergedInThisRun && MergeRequestWaits() && moduleServerConfig != null && moduleServerConfig.GetNetworkingEnabled();
                if (startFeaturesAfterMerge) {
                    return true;
                }
            }
            await StartServerFeatures();
            return true;
        }

        /// <summary>
        /// Starts the features that need the server after the answer of the user, those that have the consent, and sends the
        /// settings fetch and the health check that waited for the answer
        /// </summary>
        private async Task StartServerFeatures()
        {
            if (Configuration.remoteConfigAutomaticDownloadTriggers) {
                await RemoteConfig().DownloadKeys();
            }
            if (moduleServerConfig != null && moduleServerConfig.fetchWaits) {
                await moduleServerConfig.FetchServerConfig();
            }
            if (moduleContent != null && !moduleContent.ZoneExited) {
                TryAutoEnterContentZone();
            }
            if (moduleHealthCheck != null && (moduleServerConfig == null || moduleServerConfig.GetNetworkingEnabled())) {
                await moduleHealthCheck.SendHealthCheck();
            }
        }

        /// <summary>
        /// Deletes what waits for the answer of the user and what the SDK keeps about the session, the views, the last and the timed
        /// events and the pending custom property modifiers. Called with sync held, after the consent is refused or the device ID has
        /// changed: a call that finds the new 'currentVisit' must find that too.
        /// </summary>
        private void DeleteHeldData()
        {
            heldEvents.Clear();
            heldRequests.Clear();
            sessionRunning = false;
            lastView = null;
            lastViewStart = 0;
            firstView = true;
            ForgetEventLinks();
            TimedEvents.Clear();
            CrashBreadcrumbs.Clear();
            currentVisit++;
            // after it, because a modifier is added without sync
            UserDetails.TakeCustomModifiers();
        }

        /// <summary>
        /// Drops what does not count any more when the consent becomes undecided: the content zone, the consent from before, and
        /// that user details wait for an upload, because they are in the request queue already. Called with sync held.
        /// </summary>
        private void OnConsentUndecided()
        {
            moduleContent?.LeaveContentZone();
            givenConsent = new Dictionary<ConsentFeatures, bool>();
            userDetailsInFlight = false;
            UserDetails.isChanged = false;
        }

        /// <summary>
        /// Moves the events, crash reports and user details that an earlier run could not send into the request queue, because they
        /// do not depend on the answer of the user in this run. Called with sync held.
        /// </summary>
        private void QueueDataOfEarlierRun()
        {
            KeepOwnerOfRecordedData();
            if (Configuration.autoSendUserDetails) {
                // the earlier run has queued them when it stored them
                return;
            }
            // read from the file, because the app can have changed the ones in memory before the init
            CountlyUserDetails storedDetails = Storage.Instance.LoadFromFile<CountlyUserDetails>(userDetailsFilename).Result;
            if (storedDetails != null && storedDetails.isChanged) {
                StoredRequests.Enqueue(new StoredRequest(requestHelper.BuildRequest(CurrentOwner(), new Dictionary<string, object> { { "user_details", RequestHelper.Json(storedDetails) } })));
                _ = SaveStoredRequests();
                storedDetails.isChanged = false;
                _ = Storage.Instance.SaveToFile<CountlyUserDetails>(userDetailsFilename, storedDetails);
            }
        }

        /// <summary>
        /// With "EnableTempConsentMode", makes the consent undecided when the SDK behavior settings require it from now on, unless
        /// the config gives or refuses it for all features. What was recorded before is sent as usual.
        /// </summary>
        internal async Task OnSettingsApplied()
        {
            if (!TempConsentMode || consentRequired || consentAnswered || !Configuration.consentRequired) {
                return;
            }
            // also the user details that the app has not saved yet
            await QueueUserDetails();
            lock (sync) {
                if (consentRequired) {
                    // another user came meanwhile, who can have answered already
                    return;
                }
                KeepOwnerOfRecordedData();
                consentRequired = true;
                OnConsentUndecided();
            }
        }

        internal async Task RemoveAllConsentInternal()
        {
            Dictionary<ConsentFeatures, bool> removedConsent = new Dictionary<ConsentFeatures, bool>();
            foreach (KeyValuePair<ConsentFeatures, bool> entry in givenConsent) {
                if (entry.Value) {
                    removedConsent[entry.Key] = false;
                }
            }
            await SetConsentInternal(removedConsent, ConsentChangedAction.DeviceIDChangedNotMerged);
        }

        /// <summary>
        /// Takes over the consent of the config, which can give none, and tells the server the state of every feature. With
        /// "EnableTempConsentMode" and no consent in the config, the server is told with the answer of the user.
        /// </summary>
        private async Task SetInitialConsent()
        {
            if (Configuration.givenConsent != null || !TempConsentMode) {
                await SetConsentInternal(Configuration.givenConsent ?? new Dictionary<ConsentFeatures, bool>(), ConsentChangedAction.Initialization);
            }
        }

        internal async Task SetConsentInternal(Dictionary<ConsentFeatures, bool> consentChanges, ConsentChangedAction action = ConsentChangedAction.ConsentUpdated)
        {
            UtilityHelper.CountlyLogging("[CountlyBase] Calling 'SetConsentInternal'");
            if (consentChanges == null) {
                UtilityHelper.CountlyLogging("[CountlyBase] SetConsent: 'consentChanges' cannot be null");
                return;
            }

            //if we don't need consent, no need to track it
            if (!consentRequired) { return; }

            if (TempConsentMode) {
                if (!IsForAllFeatures(consentChanges)) {
                    UtilityHelper.CountlyLogging("[CountlyBase] SetConsentInternal, with 'EnableTempConsentMode' the consent is given and removed for all features at once only, ignoring", LogLevel.WARNING);
                    ModuleHealthCheck.Track("w402");
                    return;
                }
                if (await AnswerConsent(consentChanges.Values.First())) {
                    return;
                }
            }

            EndViewBeforeConsentRemoval(consentChanges);
            Dictionary<ConsentFeatures, bool> valuesToUpdate = new Dictionary<ConsentFeatures, bool>();

            //filter out those values that are changed
            foreach (KeyValuePair<ConsentFeatures, bool> entry in consentChanges) {
                bool oldV = IsConsentGiven(entry.Key);
                bool containsOld = givenConsent.ContainsKey(entry.Key);
                bool newV = entry.Value;

                if (!containsOld || oldV != newV) {
                    if (entry.Key == ConsentFeatures.Users && newV && action == ConsentChangedAction.ConsentUpdated && UserDetails.hasUnsavedChanges) {
                        //set without the consent. Dropped before it counts as given, so that nothing set from now on is lost
                        DropUserDetails();
                    }

                    //if there is no entry about this feature, of the consent has changed, update the value
                    valuesToUpdate[entry.Key] = newV;
                    //mark changes locally
                    givenConsent[entry.Key] = newV;
                }
            }

            //the server also has to know the state when the app gives no consent, but in backend mode there is no user to tell it about
            bool sendInitialState = action == ConsentChangedAction.Initialization && !Configuration.backendMode;
            if (valuesToUpdate.Count > 0 || sendInitialState) {
                //send request of the consent changes
                bool sendChanges = action == ConsentChangedAction.ConsentUpdated || action == ConsentChangedAction.Initialization;
                if (sendChanges) {
                    await AddConsentRequest(givenConsent);
                }

                if (action == ConsentChangedAction.ConsentUpdated || action == ConsentChangedAction.DeviceIDChangedNotMerged) {
                    //features without consent stop before the SDK waits for the network
                    await ActionsOnConsentChanges(valuesToUpdate.Where(change => !change.Value), action);
                }

                if (sendChanges) {
                    await Upload();
                }

                if (action == ConsentChangedAction.ConsentUpdated) {
                    NotifyContentTrigger(ContentTrigger.Of(ContentTriggers.KeyConsent));
                    await ActionsOnConsentChanges(valuesToUpdate.Where(change => change.Value), action);
                }
            }
        }

        /// <summary>
        /// Ends the running view when the changes remove the consent for views, while that consent still counts, because the end
        /// of a view is recorded only with it. User details that lose their consent too are dropped before, as an event can save them.
        /// </summary>
        /// <param name="consentChanges">consent changes that are about to be applied</param>
        private void EndViewBeforeConsentRemoval(Dictionary<ConsentFeatures, bool> consentChanges)
        {
            if (!RemovesConsent(consentChanges, ConsentFeatures.Views)) {
                return;
            }

            if (RemovesConsent(consentChanges, ConsentFeatures.Users)) {
                DropUserDetails();
            }
            reportViewDuration();
        }

        /// <summary>
        /// Tells whether the changes remove a consent that is given now.
        /// </summary>
        /// <param name="consentChanges">consent changes that are about to be applied</param>
        /// <param name="feature">feature to look at</param>
        /// <returns>true when the feature has its consent and loses it</returns>
        private bool RemovesConsent(Dictionary<ConsentFeatures, bool> consentChanges, ConsentFeatures feature)
        {
            bool isGiven;
            return consentChanges.TryGetValue(feature, out isGiven) && !isGiven && IsConsentGiven(feature);
        }

        private async Task ActionsOnConsentChanges(IEnumerable<KeyValuePair<ConsentFeatures, bool>> updatedConsents, ConsentChangedAction action)
        {
            //react to consent changes locally
            foreach (KeyValuePair<ConsentFeatures, bool> entryChanges in updatedConsents) {
                bool isGiven = entryChanges.Value;
                ConsentFeatures feature = entryChanges.Key;

                if (IsConsentGiven(feature) != isGiven) {
                    //a later call changed the consent again while this one waited, and it runs the actions itself
                    continue;
                }

                //do special actions
                switch (feature) {
                    case ConsentFeatures.Crashes:
                        if (!isGiven) {
                            lock (sync) { CrashBreadcrumbs.Clear(); }
                        }
                        break;
                    case ConsentFeatures.Events:
                        CancelAllTimedEvents();
                        break;
                    case ConsentFeatures.Location:
                        if (!isGiven && action == ConsentChangedAction.ConsentUpdated) { await SendRequestWithEmptyLocation(); }
                        break;
                    case ConsentFeatures.Sessions:
                        if (isGiven && action == ConsentChangedAction.ConsentUpdated) {
                            //consent is being given

                            //we check if a session had been started before
                            if (automaticSessionTrackingStarted) {
                                //if 'automaticSessionTrackingStarted' is set to true then that means that a session was already started before
                                //this means that the user already had the intention for sessions to run (tried to use 'automatic' sessions
                                //to keep true to this original intention, we automatically start another session
                                moduleHealthCheck?.RecordUsage("sessions", "begin:a");
                                await SessionBeginInternal();
                            }
                        } else if (!isGiven) {
                            //session consent is being removed, which ends the running session
                            await EndSessionInternal();
                        }
                        break;
                    case ConsentFeatures.Users:
                        if (!isGiven) {
                            //user details and modifiers that wait are dropped, they must not be sent without consent
                            DropUserDetails();
                        }
                        break;
                    case ConsentFeatures.RemoteConfig:
                        if (isGiven && action == ConsentChangedAction.ConsentUpdated && Configuration.remoteConfigAutomaticDownloadTriggers) {
                            await RemoteConfig().DownloadKeys();
                        }
                        break;
                    case ConsentFeatures.Content:
                        //content consent removed -> stop the polling timer (and invalidate any in-flight fetch)
                        if (!isGiven && moduleContent != null) { moduleContent.LeaveContentZone(); }
                        break;
                }
            }
        }

        internal async Task SendConsentChanges(Dictionary<ConsentFeatures, bool> updatedConsentChanges)
        {
            await AddConsentRequest(updatedConsentChanges);
            await Upload();
        }

        /// <summary>
        /// Queues a request with the given consent values, without sending it
        /// </summary>
        /// <param name="updatedConsentChanges">consent of each feature</param>
        private async Task AddConsentRequest(Dictionary<ConsentFeatures, bool> updatedConsentChanges)
        {
            //create the required merge request
            TimeInstant timeInstant = timeHelper.GetUniqueInstant();
            string consentParam = requestHelper.CreateConsentUpdateRequest(updatedConsentChanges);

            Dictionary<string, object> requestParams =
                   new Dictionary<string, object> { { "consent", consentParam } };
            string request = await requestHelper.BuildRequest(requestParams);
            await AddRequest(request);
        }


        //track views
        private string lastView = null;
        private long lastViewStart = 0;
        // the name the app passed for the last view, which the content triggers match
        private string lastViewAsGiven;
        // IDs that the end of the running view is sent with
        private string lastViewId;
        private string idBeforeLastView;
        // IDs that what is recorded next is linked to
        private string currentViewId = "";
        private string previousEventId = "";
        private bool firstView = true;
        private const string NPS_EVENT_KEY = "[CLY]_nps";
        private const string VIEW_EVENT_KEY = "[CLY]_view";
        private const string SURVEY_EVENT_KEY = "[CLY]_survey";
        private const string STAR_RATING_EVENT_KEY = "[CLY]_star_rating";
        private const string PUSH_ACTION_EVENT_KEY = "[CLY]_push_action";
        private const string ORIENTATION_EVENT_KEY = "[CLY]_orientation";
        private static readonly string[] reservedViewSegmentationKeys = { "name", "visit", "start", "segment" };

        /// <summary>
        /// Records view
        /// </summary>
        /// <returns></returns>
        public Task<bool> RecordView(string viewName)
        {
            return RecordView(viewName, null);
        }

        /// <summary>
        /// Records view with custom segmentation, which is sent with the view's start event
        /// </summary>
        /// <param name="viewName">Name of the view, required, must not be null or empty</param>
        /// <param name="segmentation">Segmentation to add to the view, can be null. The reserved keys "name", "visit", "start" and "segment" are ignored</param>
        /// <returns>False if the view is rejected (backend mode, SDK not initialized, empty name, no views consent or view tracking turned off) or its upload fails, in which case it stays queued for a later upload; otherwise True</returns>
        public async Task<bool> RecordView(string viewName, Segmentation segmentation)
        {
            if (Configuration?.backendMode ?? false) {
                UtilityHelper.CountlyLogging("[CountlyBase] RecordView, Backend Mode enabled, returning false");
                return false;
            }

            UtilityHelper.CountlyLogging("[CountlyBase] Calling 'RecordView'");
            moduleHealthCheck?.RecordUsage("views", "start");
            if (!IsInitialized()) {
                UtilityHelper.CountlyLogging("[CountlyBase] RecordView: SDK must initialized before calling 'RecordView'", LogLevel.WARNING);
                ModuleHealthCheck.Track("w101");
                return false;
            }

            if (viewName == null || viewName.Length == 0) {
                UtilityHelper.CountlyLogging("[CountlyBase] RecordView: 'viewName' cannot be null or empty.", LogLevel.WARNING);
                ModuleHealthCheck.Track("w710", "views");
                return false;
            }

            if (moduleServerConfig != null && !moduleServerConfig.GetViewTrackingEnabled()) {
                UtilityHelper.CountlyLogging("[CountlyBase] RecordView, view tracking disabled by server config, ignoring view");
                return false;
            }

            int visit = currentVisit;
            if (!IsConsentGiven(ConsentFeatures.Views)) {
                //if we don't have consent, do nothing
                return false;
            }

            string viewNameAsGiven = viewName;
            if (viewName.Length > Configuration.MaxKeyLength) {
                UtilityHelper.CountlyLogging("[CountlyBase] RecordView : Max allowed key length is " + Configuration.MaxKeyLength, LogLevel.WARNING);
                ModuleHealthCheck.Track("w201", "views");
                viewName = UtilityHelper.Cut(viewName, Configuration.MaxKeyLength);
            }

            Segmentation segm = CreateCustomViewSegmentation(segmentation);
            reportViewDuration();
            bool isFirstView;
            string viewId = Guid.NewGuid().ToString();
            string previousViewId;
            lock (sync) {
                if (visit != currentVisit) {
                    return false;
                }
                lastView = viewName;
                lastViewAsGiven = viewNameAsGiven;
                lastViewStart = timeHelper.GetUniqueUnixTime();
                // a view outside a session is not the first one of any
                isFirstView = firstView && sessionRunning;
                firstView = firstView && !isFirstView;
                previousViewId = currentViewId;
                currentViewId = viewId;
                lastViewId = viewId;
                idBeforeLastView = previousViewId;
            }
            segm.Add("name", viewName);
            segm.Add("visit", "1");
            segm.Add("segment", "Windows");

            if (isFirstView) {
                segm.Add("start", "1");
            }
            return await RecordEventWithTrigger(VIEW_EVENT_KEY, 1, null, null, segm, ContentTrigger.View(viewNameAsGiven, false), visit, viewId, previousViewId);
        }

        /// <summary>
        /// Copies the segmentation given to 'RecordView' within the segmentation limits and without its reserved keys
        /// </summary>
        /// <param name="segmentation">Segmentation given to 'RecordView', can be null</param>
        /// <returns>A new segmentation object, never null</returns>
        private Segmentation CreateCustomViewSegmentation(Segmentation segmentation)
        {
            Segmentation custom = new Segmentation();
            if (segmentation == null) {
                return custom;
            }

            // reserved keys are checked after truncation, so that a longer key cannot be cut into one
            Segmentation truncated = UtilityHelper.FixSegmentKeysAndValues(segmentation, Configuration.MaxKeyLength, Configuration.MaxValueSize, "views");
            foreach (SegmentationItem item in truncated.segmentation) {
                if (reservedViewSegmentationKeys.Contains(item.Key)) {
                    UtilityHelper.CountlyLogging("[CountlyBase] RecordView, segmentation key [" + item.Key + "] is reserved and will be ignored", LogLevel.WARNING);
                    ModuleHealthCheck.Track("w700", "views");
                } else {
                    custom.Add(item.Key, item.Value, item.IsJson);
                }
            }

            return UtilityHelper.RemoveExtraSegments(custom, Configuration.MaxSegmentationValues, "views");
        }

        /// <summary>
        /// Reports duration of last view
        /// </summary>
        private async void reportViewDuration()
        {
            int visit = currentVisit;
            string endedView = lastView;
            string endedViewAsGiven = lastViewAsGiven;
            long endedViewStart = lastViewStart;
            string endedViewId = lastViewId;
            string idBeforeEndedView = idBeforeLastView;
            //forgotten before the upload: while it runs, the next view can start and another call can end the view again
            lastView = null;
            lastViewStart = 0;

            if (endedView != null && endedViewStart <= 0) {
                UtilityHelper.CountlyLogging("[CountlyBase] Last view start value is not normal: [" + endedViewStart + "]");
            }

            if (moduleServerConfig != null && !moduleServerConfig.GetViewTrackingEnabled()) {
                //if view tracking is disabled by server config, do nothing
                return;
            }

            if (!IsConsentGiven(ConsentFeatures.Views)) {
                //if we don't have consent, do nothing
                return;
            }

            //only record view if the view name is not null and if it has a reasonable duration
            //if the start is equal to 0, the duration would be set to the current timestamp
            //and therefore will be ignored
            if (endedView != null && endedViewStart > 0) {
                long timestampSeconds = (timeHelper.GetUniqueUnixTime() - endedViewStart) / 1000;
                Segmentation segm = new Segmentation();
                segm.Add("name", endedView);
                segm.Add("segment", "Windows");

                await RecordEventWithTrigger(VIEW_EVENT_KEY, 1, null, timestampSeconds, segm, ContentTrigger.View(endedViewAsGiven ?? endedView, true), visit, endedViewId, idBeforeEndedView);
            }
        }

        /// <summary>
        /// Backend mode to handle multi application cases and
        /// data migrations
        /// </summary>
        /// <returns>BackendMode interface to use backend mode features, null before the init and when backend mode is not enabled</returns>
        public BackendMode BackendMode()
        {
            if (!(Configuration?.backendMode ?? false)) {
                UtilityHelper.CountlyLogging("[CountlyBase] BackendMode, is not enabled or the SDK is not initialized, returning null", LogLevel.WARNING);
                return null;
            }

            return moduleBackendMode;
        }

        /// <summary>
        /// Provides access to the Remote Config module.
        /// </summary>
        /// <returns>
        /// A <see cref="RemoteConfig"/> instance.
        /// If backend mode is enabled, required consent is not granted,
        /// or the Remote Config module is unavailable, a no-op
        /// (dummy) implementation is returned instead.
        /// </returns>
        public RemoteConfig RemoteConfig()
        {
            if (Configuration == null || Configuration.backendMode) {
                UtilityHelper.CountlyLogging("[CountlyBase] RemoteConfig, backend mode is enabled or SDK not initialized, will omit this call");
                return new MockRemoteConfig();
            }

            if (moduleRemoteConfig == null) {
                return new MockRemoteConfig();
            }

            if (!IsConsentGiven(ConsentFeatures.RemoteConfig)) {
                return new MockRemoteConfig();
            }

            return moduleRemoteConfig;
        }

        /// <summary>
        /// Returns the Feedback interface for retrieving/displaying/reporting feedback widgets.
        /// If backend mode is enabled, the module is unavailable, or Feedback consent is not
        /// given, a no-op <see cref="MockFeedback"/> is returned instead.
        /// </summary>
        public Feedback Feedback()
        {
            if (Configuration == null || Configuration.backendMode) {
                UtilityHelper.CountlyLogging("[CountlyBase] Feedback, backend mode is enabled or SDK not initialized, will omit this call");
                return new MockFeedback();
            }

            if (moduleFeedback == null) {
                return new MockFeedback();
            }

            if (!IsConsentGiven(ConsentFeatures.Feedback)) {
                return new MockFeedback();
            }

            return moduleFeedback;
        }

        /// <summary>Registers the UI content-display bridge (ungated; no-op if uninitialized).</summary>
        public void SetContentDisplay(IContentDisplay display)
        {
            if (moduleContent != null) {
                moduleContent.display = display;
                // On Windows the display usually arrives after Init, so the server-config driven
                // "enter content zone after init" (ecz) is retried once the display is available.
                TryAutoEnterContentZone();
            }
        }

        /// <summary>
        /// Enters the content zone automatically when the server config enables 'ecz'.
        /// Called after init and when a content display gets registered.
        /// </summary>
        internal void TryAutoEnterContentZone()
        {
            if (moduleContent == null || moduleServerConfig == null) { return; }
            if (!moduleServerConfig.GetEnterContentZoneDecision()) { return; }
            if (!IsConsentGiven(ConsentFeatures.Content)) { return; }
            moduleContent.EnterContentZone();
        }

        /// <summary>
        /// Returns the Content interface (experimental). A no-op <see cref="MockContent"/> is
        /// returned when backend mode is enabled, the module is unavailable, or Content consent
        /// is not given.
        /// </summary>
        public Content Content()
        {
            if (Configuration == null || Configuration.backendMode) {
                return new MockContent();
            }
            if (moduleContent == null) {
                return new MockContent();
            }
            if (!IsConsentGiven(ConsentFeatures.Content)) {
                return new MockContent();
            }
            return moduleContent;
        }
    }
}
