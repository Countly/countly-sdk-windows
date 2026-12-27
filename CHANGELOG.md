## XX.XX.XX
* ! Minor breaking change ! User details set while consent is required and not given for "users" are now dropped. Previously they were sent without the consent. Set them after the consent is given, at every start of the app. "UploadUserPicture" now returns false without the consent.

* Added numbers, booleans and lists as values of a "Segmentation". Each item of a list is a value of its own on the dashboard. Text values work as before.
* Added numbers and booleans as values of custom user properties, set with "Countly.UserDetails.Custom.Add". Text values work as before.
* Added a backoff mechanism. When the server answers a queued request slowly, the SDK pauses sending the request queue for a while, so a struggling server gets time to recover. Recording goes on, and sending starts again by itself. It is set in SDK behavior settings.
* Added configuration option "EnableTempConsentMode" to record in memory until the user gives or removes consent.
* Added configuration option "SetRequestTimeoutDuration" to set how long a request waits for the server.
* Added configuration option "SetRequestDropAgeHours" to drop requests that could not be sent for this many hours. Every request is kept by default.
* Added configuration option "MaxValueSizePicture" to set the longest user picture URL. The default is 4096 characters.
* Added a new function "RecordMetrics" to send the device metrics without a session.
* Added new functions "GiveAllConsents" and "RemoveAllConsents" to give or remove the consent for all features.

* Mitigated an issue where sessions were sent without the "sessions" consent while consent was required. A session the app began without the consent now begins once the consent is given, unless the app ended it first.
* Mitigated an issue where removing the "location" consent did not ask the server to erase the location.
* Mitigated an issue where a device ID change without merge began a session that the app had already ended.
* "SessionBegin" while a session is running is now ignored instead of sending another begin_session. It, and "SessionUpdate" or "SessionEnd" without a running session, now log a warning and are counted in the SDK health check.
* Mitigated an issue where updates were still sent after the end of a session that had begun twice. A second "SessionBegin" caused it and, while consent was required, giving the consent again after a device ID change without merge.
* Mitigated an issue where the app run time in a crash report was wrong when the app had not begun a session.
* Mitigated an issue where events that could not be sent before a device ID change without merge, and user details set while no session was running, were sent with the new device ID.
* Mitigated an issue where a running session was not ended when the SDK behavior settings had turned session tracking off.
* Mitigated an issue where the SDK could keep the earlier choice when a consent was changed back right away, and where removing the "sessions" consent ended the session only after the server had answered.
* Mitigated an issue where the consent given in the config was ignored at the first start when only the SDK behavior settings require consent.
* Mitigated an issue where the duration of every second view was not sent, because the end of a view that started while the view before it was being ended was lost. A view could also end twice at the end of a session.
* Mitigated an issue where the last events, crash reports and the end of the last view of a session were sent after the end of the session.
* The duration of a view is now sent as the duration of its event and no longer in the segmentation, as in the other events with a duration.
* Mitigated an issue where the hour and the weekday of requests were in UTC instead of the local time of the user, and events and views had none.
* Events and views now carry IDs that link them to the view and the custom event before them.
* Mitigated an issue where the server did not know that a user had given no consent. While consent is required, the SDK now sends the consent state after every init.
* Mitigated an issue where a content zone interval of 15 seconds, set with "ContentZoneTimerInterval" or in SDK behavior settings, was ignored. 15 seconds is the smallest valid interval.
* Mitigated an issue where only the first view after the init was marked as the first view of a session. Now the first view of every session is, and a view outside a session is not.
* Mitigated an issue where the running view did not end when the "views" consent was removed.
* Mitigated an issue where the breadcrumbs of a crash report were sent again with every later one.
* Mitigated an issue where breadcrumbs added without the "crashes" consent, or before it was removed, were sent once the consent was given.
* Mitigated an issue where a crash report could carry the breadcrumbs of the previous user after a device ID change without merge.
* Mitigated an issue where an event with a count below 1 was sent without its name and count. A count of 1 is used now, and a negative duration is ignored.
* Mitigated an issue where events sent by content were recorded without their duration, which left the average visible time of in-app messages and the average completion time of surveys empty.
* Mitigated an issue where a text cut at a length limit could end with half of an emoji. On .NET Framework, recording it threw an exception, and no more data was sent until the next start. Such an emoji is now left out, and half of one in a text from the app is replaced.
* Mitigated an issue where, on .NET Framework, data of 65,520 characters or more could not be sent. Recording such an event or crash threw an exception, such user details were dropped, and in backend mode the app crashed.
* Mitigated an issue where an "&" or a "+" in a value damaged the request. With an "&" in a user detail, such as a picture URL with two parameters, all user details of that request were lost, and a "+" arrived as a space.
* Mitigated an issue where events, crash reports and user details that waited to be sent were credited to the new user after a device ID change without merge.
* Mitigated an issue where, after a device ID change without merge, user details that were already sent were sent again for the new user at the next start of the app, or with "DisableAutoSendUserDetails" at the next save. Such a change now empties the user details.
* Mitigated an issue where, with "DisableAutoSendUserDetails", user details saved while a request was being sent were not sent until the next change.
* Mitigated an issue where user details that waited to be sent were still sent, with the next event or session, after the "users" consent was removed.
* Mitigated an issue where custom user properties added with "UserDetails.Custom" after the first save were not sent until another user detail changed.
* Mitigated an issue where a very large number in SDK behavior settings made the init, the start of a session or, in backend mode, the first event fail, at every later start too. A number above 2147483647 is now ignored, and an interval longer than a timer can hold is shortened.
* Mitigated an issue where a device ID change with merge could send events and fetch the SDK behavior settings with the new device ID before the merge request.
* Mitigated an issue where an upload could stop before everything was sent, when the app recorded new data while a slow server answered. The rest waited for the next upload.
* Mitigated an issue where the app crashed when user details were saved, or "BackendMode" was called, before the init. User details saved before the init are now sent after it.
* Mitigated an issue where the app crashed when "SetConsent", "RecordException" or "RemoteConfig().GetValue" was called with a null value, or a custom user property was added without a name. An exception without a message is now sent with its stack trace.
* Mitigated an issue where, in backend mode, the app crashed on a session without a device ID, a null value in a location or direct request, a timestamp that is not in milliseconds, or a text user property that starts with "{" and is no JSON object.

## 26.12.0
* Added content triggers. While the content zone is entered, an event, view, session, user property, recorded exception or consent change that starts a journey or campaign with content now requests that content immediately. Turn them off with "DisableAutoContentTriggers()" on the config.
* Added support for journey trigger views set in SDK behavior settings.
* Improved journey trigger events set in SDK behavior settings. They now request content immediately, the same way as content triggers.
* The "enter content zone" SDK behavior setting now applies only when the SDK starts, with the settings the SDK has at that moment. A later change applies at the next start.
* Added custom user property modifiers to "UserDetails": "Increment", "IncrementBy", "Multiply", "SaveMax", "SaveMin", "SetOnce", "Push", "PushUnique" and "Pull". They are sent once, with the next user details save.
* Added a new function "RecordView(viewName, segmentation)" for recording a view with custom segmentation.
* Added method usage and log codes to the SDK health check.
* Log lines now use the levels of the SDK development guide.
* Added a new function "ChangeServerUrl" to change the server URL after init.
* Added a new function "ChangeAppKey" to change the app key after init.
* Added new queue functions "FlushQueues", "AttemptToSendStoredRequests", "ReplaceAllAppKeysInQueueWithCurrentAppKey" and "RemoveDifferentAppKeysFromQueue".
* Added configuration option "EnableRequestCompression". Request bodies between 1 KB and 1 MB are then sent gzip-compressed, once the server's SDK Behavior Settings answer says it reads them.
* The assembly version of "Countly.dll" now stays 26.1.0.0 in later releases, so "Countly.UI.WebView2" and other libraries built against SDK 26.1.0 or later work with every later SDK version on .NET Framework without binding redirects. The file version and the package version show the release.
* Added support for Native AOT, with no app setting needed. Where the runtime cannot read the XML storage format back, such as Native AOT apps, the SDK now stores data as JSON and moves data stored as XML by an earlier version on first launch. Other apps keep XML.

* Mitigated an issue where, in apps running on .NET Core 3.1 or older, Windows 8.1, 10 and 11 were reported as Windows 8 (6.2.9200) when the app did not declare support for them in its manifest.
* Mitigated an issue where the health check reported a request that got no answer, or a failed health check, remote config, behavior settings or feedback widget request, as the last failed request, and counted a health check the server did not confirm as an SDK warning.
* Mitigated an issue where a delivered health check also cleared what was counted while it was on its way.
* Mitigated an issue where "DownloadKeys" with keys to include or omit downloaded every key, as the keys were not sent as a JSON array. A download of some keys now replaces only the values it returns, and the other stored values stay.
* Mitigated an issue where "RecordEvent" and "AddCrashBreadCrumb" threw an exception when called with a null value.
* Mitigated an issue where an unsent request could be dropped when the queue changed while a request was being sent.
* Mitigated an issue where journey trigger events with keys longer than the key length limit never matched.
* Mitigated an issue where, in an app published with Native AOT, events, views, crashes and user details were sent with empty content, and the SDK could crash on the next launch.

## 26.1.0

* ! Minor breaking change !  Added support for SDK Behavior Settings, enabled by default:
  * Added configuration option "SetSDKBehaviorSettings" to seed behavior settings for first run / offline.
  * Added configuration option "DisableSDKBehaviorSettingsUpdates" to stop only the network fetch (provided and stored settings still apply).

* Added support for the Log Listener feature with new init time configuration option "SetLogListener" callback that receives every SDK log message and its level.
* Added support for SDK Health Checks. This can be turned off with the new configuration option "DisableHealthCheck()".
* Added support for Remote Config feature accesible through "Countly.Instance.RemoteConfig()" interface:
  * "DownloadKeys" for fetching RC values from server
  * "GetValues" for accessing all RC values
  * "GetValue" for accessing the given RC value
  * "EnrollIntoABTestsForKeys" for enrolling the user into A/B tests for the given keys
  * "ExitABTestsForKeys" for removing the user from A/B tests for the given keys (no keys exits all)
* Added configuration option "DisableAutoEnrollInABTesting" to stop automatically opting users into A/B tests during Remote Config download (auto opt-in is enabled by default).
* Added configuration option "EnableRemoteConfigAutomaticTriggers" to automatically download remote config values:
  * After initialization finishes.
  * RemoteConfig consent is given.
  * After the device ID is changed to a different user.
* Added support for the Feedback Widgets feature (Surveys, NPS, Ratings) accessible through the "Countly.Instance.Feedback()" interface:
  * "GetAvailableFeedbackWidgets" for fetching the list of available feedback widgets from the server
  * "GetFeedbackWidgetData" for fetching a widget's definition (for building a custom UI)
  * "ReportFeedbackWidgetManually" for reporting a widget result, or marking it closed
  * "ConstructFeedbackWidgetUrl" for building a widget's display URL
  * This feature uses "Feedback" consent (and "StarRating" consent for rating widgets).
  * Needs "Countly.UI.WebView2" for displaying feedback widgets on WPF and WinForms.
* Added support for the experimental Content feature accessible through the "Countly.Instance.Content()" interface:
  * "EnterContentZone" / "ExitContentZone" for starting and stopping periodic content fetching
  * "RefreshContentZone" for forcing an immediate refresh
  * Added "ContentZoneTimerInterval" and a global content callback to the configuration object
  * This feature uses "Content" consent.
  * Needs "Countly.UI.WebView2" for displaying content on WPF.

* Fixed public APIs (RecordEvent, RecordView, RecordException, SetLocation, DisableLocation, StartEvent, EndEvent, CancelEvent, AddCrashBreadCrumb, ChangeDeviceId, SetConsent) throwing a NullReferenceException when called before "Init"; they now safely no-op until the SDK is initialized.
* Fixed the SDK constructing a new HttpClient for every request, which could exhaust sockets under sustained use; a single shared client with a request timeout is now reused.
* Fixed the .NET Framework (net35/net45) networking path leaking the HTTP response stream and losing the real status code on 4xx/5xx responses.
* Fixed unique-timestamp generation not being thread-safe, which could hand out duplicate timestamps when recording from multiple threads at once.
* Fixed a bug where the request queue was not processed when automatic user property saving ("autoSendUserDetails") was disabled, so queued requests (for example from a manual session update) were never uploaded and could cause the SDK to loop indefinitely.
* Fixed a possible bug where SDK could kept re-processing user details on every session call and upload-completion checks could wait indefinitely.
* Fixed a crash ("NullReferenceException") when a session-timer tick landed while/after "Halt" cleared the SDK state, and when "SessionUpdate" was called before the first "Init".

## 25.4.3
* ! Minor breaking change ! User properties will now be automatically saved under the following conditions:
  * When an event is recorded
  * During an internal timer tick
  * When a session call made

* Added a new function "UserDetails.Save()" for enqueuing cached user details manually. User details will now be saved upon with above triggers and manual "Save" call.

* Mitigated an issue preventing recording multiple user details.

## 25.4.2
* Added support for distinguishing macOS as a distinct OS value in metrics.

## 25.4.1
* Mitigated an issue where Windows 11 Enterprise and other commercial editions were incorrectly reported as Windows 10.

## 25.4.0
* Added a new function "SetId(newDeviceId)" for managing device ID changes according to the device ID Type.
* Added a new configuration function "addCustomNetworkRequestHeaders(IDictionary<string, string>)" to add custom request headers to each request.
* Added support for parameter tamper protection:
  * Added a new configuration function "SetParamaterTamperingProtectionSalt(string)" to provide salt value for checksums.

* Mitigated an issue where changing to same ID was permitted. 
* Mitigated an issue where internal limits were not applied to error names.
* Mitigated an issue where POST requests were not formed correctly.

## 24.1.1
* Fixed a bug where same, null, and empty keys were permitted in the Segmentation.
* Fixed an issue where some requests are not url encoded.

## 24.1.0
* New BackendMode features added and accesible through "Countly.Instance.BackendMode()" interface:
  * "ChangeDeviceIdWithMerge"
  * "RecordUserProperties"
  * "RecordException"
  * "RecordDirectRequest"
  * "EndSession"
  * "UpdateSession"
  * "BeginSession"
  * "StopView"
  * "StartView"

* Metric override is added and accessible through "CountlyConfig.SetMetricOverride()"
* "cpuId" and "multipleFields" device id generation methods are deprecated from Net Framework 3.5 and 4.5 versions

## 23.12.0
* Backend mode added and accesible through "Countly.Instance.BackendMode()" interface
* The following methods added to the "CountlyConfig":
  * "EnableBackendMode" function added to enable backend mode
  * "SetMaxRequestQueueSize" to change maximum request queue size, can be used only with backend mode for now
  * "SetMaxRequestQueueSize" to change maximum event queue size, can be used only with backend mode for now
  * "SetBackendModeAppEQSizeToSend" to change backend mode per app event cache maximum size
  * "SetBackendModeServerEQSizeToSend" to change backend mode global event cache maximum size

## 23.02.0
* !! Major breaking change !! Explicit support (and an SDK flavor) for "Portable Class Library Profile 259 (.NETFramework 4.5, Windows 8.0, WindowsPhone 8.0, WindowsPhoneApp 8.1)" has been removed.
* !! Major breaking change !! Explicit support (and an SDK flavor) for ".NET Framework 4.0 Client library" has been removed.
* !! Major breaking change !! Explicit support (and an SDK flavor) for "Universal Windows Platform" has been removed.
* !! Major breaking change !! The explicit "netcore" target has been removed from the nuspec configuration
* Added Explicit support and an SDK flavor for ".NET Framework 4.5"
* Default max segmentation value count changed from 30 to 100

## 22.06.1
* Fixed empty OS name issue when running the SDK '.NET Standard' flavor with .NET MAUI.
* Updating 'Newtonsoft.Json' version to '13.0.3'
* Fixed a bug where a "end session" request would be created incorrectly when removing "session" consent.

## 22.06.0
* Added ability to record location information or disable location tracking during SDK initialization.
* Fixed 'os name' in metrics, 'os name' on windows 11 was reporting wrong.
* Fixed a bug where added session requests were not sent immediately.

## 22.02.1
* Static method "AddBreadCrumb" is deprecated. A non static method called 'AddCrashBreadCrumb' was added as a replacement.
* For the UWP flavor of the SDK, changing the target version to "Windows 10, version 2004"

## 22.02.0
* ! Minor breaking change ! Device ID is now sticky during init. If a device ID value was acquired by the SDK before, it will now ignore the init-time provided custom device ID value.
* Added ability to get device id type.
* Added calls to record Timed Events.

## 21.11.2
* Fixed a bug where 'User properties' were not being recorded.

## 21.11.1
* Fixed wrong SDK version number and SDK name.
* Fixed potential issues where device ID was not encoded.
* Fixed bug where the correct consent state was not sent when consent was removed.

## 21.11.0
* !! Major breaking change !! Changing device ID without merging will now clear the current consent. Consent has to be given again after performing this action.
* ! Minor breaking change ! This release will introduce configurable maximum size limits for values and keys throughout the SDK. If they exceeded the limits, they would be truncated.
* When changing consent, the SDK will now send the full state of the consent and not just the delta.
* Added additional time and timezone related information to all requests.
* Added following new configuration fields to manipulate internal SDK value and key limits:
  1. `MaxKeyLength` Set the maximum size of all string keys. Default value is **128**.
  2. `MaxValueSize` Set the maximum size of all values in our key-value pairs. Default value is **256**.
  3. `MaxSegmentationValues` Set the maximum amount of custom (dev provided) segmentation in one event. Default value is **30**.
  4. `MaxStackTraceLinesPerThread` Set the limits how many stack trace lines would be recorded per thread. Default value is **30**.
  5. `MaxStackTraceLineLength` Set the limits how many characters are allowed per stack trace line. Default value is **200**.
  6. `MaxBreadcrumbCount` Set the maximum amount of breadcrumbs. Default value is **100**.
  
## 20.11.0
* Fixed bug that occurred while getting device and system information on restricted machines.
* Removed deprecated function "EndSession"
* Removed deprecated function "StartSession"
* [net35, net40] Removed deprecated function "SetCustomDataPath"
* PLC flavour (.NETPortable4.5-Profile259) is deprecated and will be removed on next major release

## 20.05.1
* Fixed bug that occured when no cpu_id was got returned from OS
* Fixed bug with API requests, which failed if the request data contained '&'

## 20.05
* Added sdk metadata to requests
* Improved handling of failed API requests
* Fixed null access bug in user details
* Fixed session duration bug in end session requests

## 19.08.1
* Fixed a consent bug regarding "view" consent.

## 19.08
* Added functionality to manually record views

## 19.02.1
* [Common, UWP] Reworked Storage for UWP so that it does not use PCLStorage

## 19.02
* Added support for uploading larger server requests
* Fixed metrics that might reveal more information about users then wanted

## 18.10.0
* Removing support for wp7 and wp8 platform targets
* SDK should now have xml documentation
* Refactored internals so that they are the same among all platform targets. Each target has it's own platform specific overrides.
* Assemblies are now strong name signed
* Transformed the 'Countly' from a static class into a singleton
* Added new init and session control calls
* [net35] Adding option for providing custom data path.
* DeviceId is now saved and loaded on each start
* Adding new ways for generating deviceId
* Added functionality to used developer supplied deviceId
* Added functionality to change deviceId with or without on server merge
* Added functionality to create events with duration
* Added functinality to send location
* Adding functionality for user feature consent
* Added locale to metrics
* Fixed deserialization bugs
* Fixed bug where crashes would not show up in dashboard
* Fixed a timestamp bug

## 18.1.0
* Fixing multithreading bug
* Adding multithreading protections
* Adding UWP as target platform
