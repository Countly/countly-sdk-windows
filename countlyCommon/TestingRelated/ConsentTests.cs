using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Linq;
using System.Web;
using CountlySDK;
using CountlySDK.CountlyCommon.Entities;
using CountlySDK.Entities;
using Newtonsoft.Json.Linq;
using Xunit;
using static CountlySDK.CountlyCommon.CountlyBase;

namespace TestProject_common
{
    public class ConsentTests : IDisposable
    {
        /// <summary>
        /// Test setup
        /// </summary>
        public ConsentTests()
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
            Countly.Halt();
            TestHelper.CleanDataFiles();
        }

        /// <summary>
        /// Assert an array of consent against the expected value.
        /// </summary>
        /// <param name="expectedValue"> an expected values of consents</param>
        /// <param name="consents"> an array consents</param>
        private void AssertConsentArray(ConsentFeatures[] consents, bool expectedValue)
        {
            foreach (ConsentFeatures consent in consents) {
                Assert.Equal(expectedValue, Countly.Instance.IsConsentGiven(consent));
            }
        }

        /// <summary>
        /// Assert all consents against the expected value.
        /// </summary>
        /// <param name="expectedValue">an expected values of consents</param>
        private void AssertConsentAll(bool expectedValue)
        {
            ConsentFeatures[] consents = System.Enum.GetValues(typeof(ConsentFeatures)).Cast<ConsentFeatures>().ToArray();
            AssertConsentArray(consents, expectedValue);
        }

        [Fact]
        /// <summary>
        /// Consent changes that are null are ignored, and the consents given before stay
        /// </summary>
        public void SetConsent_Null_IsIgnored()
        {
            CountlyConfig cc = TestHelper.GetConfig();
            cc.consentRequired = true;
            cc.givenConsent = new Dictionary<ConsentFeatures, bool> { { ConsentFeatures.Events, true } };
            Countly.Instance.Init(cc).Wait();

            Countly.Instance.SetConsent(null).Wait();

            Assert.True(Countly.Instance.IsConsentGiven(ConsentFeatures.Events));
        }

        [Fact]
        public void ConsentSimple()
        {
            CountlyConfig cc = TestHelper.CreateConfig();
            cc.consentRequired = true;
            Countly.Instance.Init(cc).Wait();
            Countly.Instance.SessionBegin().Wait();


            TestHelper.ValidateDataPointUpload().Wait();
            Countly.Instance.SessionEnd().Wait();
            TestHelper.ValidateDataPointUpload().Wait();
        }

        [Fact]
        public void ConsentSimpleDenied()
        {
            Dictionary<ConsentFeatures, bool> consent = new Dictionary<ConsentFeatures, bool>();
            consent.Add(ConsentFeatures.Crashes, false);
            consent.Add(ConsentFeatures.Events, false);
            consent.Add(ConsentFeatures.Location, false);
            consent.Add(ConsentFeatures.Sessions, false);
            consent.Add(ConsentFeatures.Users, false);

            CountlyConfig cc = TestHelper.CreateConfig();
            cc.givenConsent = consent;
            cc.consentRequired = true;
            Countly.Instance.Init(cc).Wait();
            Countly.Instance.SessionBegin().Wait();


            TestHelper.ValidateDataPointUpload().Wait();
            Countly.Instance.SessionEnd().Wait();
            TestHelper.ValidateDataPointUpload().Wait();
        }

        [Fact]
        public void ConsentSimpleAllowed()
        {
            Dictionary<ConsentFeatures, bool> consent = new Dictionary<ConsentFeatures, bool>();
            consent.Add(ConsentFeatures.Crashes, true);
            consent.Add(ConsentFeatures.Events, true);
            consent.Add(ConsentFeatures.Location, true);
            consent.Add(ConsentFeatures.Sessions, true);
            consent.Add(ConsentFeatures.Users, true);

            CountlyConfig cc = TestHelper.CreateConfig();
            cc.givenConsent = consent;
            cc.consentRequired = true;
            Countly.Instance.Init(cc).Wait();
            Countly.Instance.SessionBegin().Wait();


            TestHelper.ValidateDataPointUpload().Wait();
            Countly.Instance.SessionEnd().Wait();
            TestHelper.ValidateDataPointUpload().Wait();
        }

        /// <summary>
        /// Case: if 'RequiresConsent' is set in the configuration and no consent is given during initialization.
        /// Result: All features shouldn't work.
        /// </summary>
        [Fact]
        public void TestConsentDefaultValuesWithRequiresConsentTrue()
        {
            CountlyConfig cc = TestHelper.CreateConfig();
            cc.consentRequired = true;

            Countly.Instance.Init(cc).Wait();
            AssertConsentAll(expectedValue: false);
        }

        /// <summary>
        /// Case: if 'RequiresConsent' isn't set in the configuration during initialization.
        /// Result: All features should work.
        /// </summary>
        [Fact]
        public void TestDefaultStateOfConsents()
        {
            CountlyConfig cc = TestHelper.CreateConfig();
            cc.consentRequired = false;

            Dictionary<ConsentFeatures, bool> consent = new Dictionary<ConsentFeatures, bool>();
            consent.Add(ConsentFeatures.Crashes, true);
            consent.Add(ConsentFeatures.Events, true);

            cc.givenConsent = consent;

            Countly.Instance.Init(cc).Wait();
            AssertConsentAll(expectedValue: true);
        }

        /// <summary>
        /// Case: if 'RequiresConsent' isn't set in the configuration during initialization.
        /// Result: Consent request should not send.
        /// </summary>
        [Fact]
        public void TestConsentsRequest_RequiresConsent_IsFalse()
        {
            CountlyConfig cc = TestHelper.CreateConfig();
            cc.consentRequired = false;

            Dictionary<ConsentFeatures, bool> consent = new Dictionary<ConsentFeatures, bool>();
            consent.Add(ConsentFeatures.Crashes, true);
            consent.Add(ConsentFeatures.Events, true);

            cc.givenConsent = consent;

            Countly.Instance.Init(cc).Wait();
            Assert.Empty(Countly.Instance.StoredRequests);
        }

        /// <summary>
        /// It validates the initial consent request that generates after SDK initialization.
        /// </summary>
        [Fact]
        public void TestConsentRequest()
        {
            CountlyConfig cc = TestHelper.CreateConfig();
            cc.consentRequired = true;

            Dictionary<ConsentFeatures, bool> consent = new Dictionary<ConsentFeatures, bool>();
            consent.Add(ConsentFeatures.Crashes, true);
            consent.Add(ConsentFeatures.Events, true);
            consent.Add(ConsentFeatures.Location, true);
            consent.Add(ConsentFeatures.Sessions, true);
            consent.Add(ConsentFeatures.Users, true);

            cc.givenConsent = consent;

            Countly.Instance.deferUpload = true;
            Countly.Instance.Init(cc).Wait();

            Assert.Single(Countly.Instance.StoredRequests);
            StoredRequest request = Countly.Instance.StoredRequests.Dequeue();
            NameValueCollection collection = HttpUtility.ParseQueryString(request.Request);
            Assert.False(string.IsNullOrEmpty(collection.Get("t")));
            JObject consentObj = JObject.Parse(collection.Get("consent"));

            Assert.Equal(11, consentObj.Count);
            Assert.False(consentObj.GetValue("push").ToObject<bool>());
            Assert.True(consentObj.GetValue("users").ToObject<bool>());
            Assert.False(consentObj.GetValue("views").ToObject<bool>());
            Assert.True(consentObj.GetValue("events").ToObject<bool>());
            Assert.True(consentObj.GetValue("crashes").ToObject<bool>());
            Assert.True(consentObj.GetValue("sessions").ToObject<bool>());
            Assert.True(consentObj.GetValue("location").ToObject<bool>());
            Assert.False(consentObj.GetValue("feedback").ToObject<bool>());
            Assert.False(consentObj.GetValue("star-rating").ToObject<bool>());
            Assert.False(consentObj.GetValue("remote-config").ToObject<bool>());
            Assert.False(consentObj.GetValue("content").ToObject<bool>());
        }

        /// <summary>
        /// The consent states in the request queue, each with the app key it is for
        /// </summary>
        private static List<KeyValuePair<string, JObject>> QueuedConsentStates()
        {
            return Countly.Instance.StoredRequests.Select(stored => TestHelper.GetParams(stored.Request))
                .Where(request => request.ContainsKey("consent"))
                .Select(request => new KeyValuePair<string, JObject>(request["app_key"], JObject.Parse(request["consent"])))
                .ToList();
        }

        /// <summary>
        /// While consent is required, the server gets the state once after the init, also when the app gives no consent, and a
        /// new app gets it again.
        /// </summary>
        [Fact]
        public void TestConsentRequest_NoConsentGiven()
        {
            CountlyConfig cc = TestHelper.CreateConfig();
            cc.consentRequired = true;
            Countly.Instance.Init(cc).Wait();

            KeyValuePair<string, JObject> state = Assert.Single(QueuedConsentStates());
            Assert.Equal(11, state.Value.Count);
            Assert.All(state.Value.Properties(), feature => Assert.False((bool)feature.Value));

            Countly.Instance.ChangeAppKey("NEW_APP_KEY").Wait();
            Assert.Equal(new[] { TestHelper.APP_KEY, "NEW_APP_KEY" }, QueuedConsentStates().Select(sent => sent.Key));
        }

        /// <summary>
        /// The state is also sent when the SDK behavior settings start to require consent during the init.
        /// </summary>
        [Fact]
        public void TestConsentRequest_RequiredByTheSettings()
        {
            using (MockHttpServer server = new MockHttpServer(body => body.Contains("method=sc") ? "{\"v\":1,\"t\":1,\"c\":{\"cr\":true}}" : null)) {
                CountlyConfig cc = TestHelper.CreateConfig();
                cc.serverUrl = server.Url;
                Countly.Instance.Init(cc).Wait();

                Assert.True(Countly.Instance.consentRequired);
                Assert.Single(QueuedConsentStates());
            }
        }

        /// <summary>
        /// In backend mode every request is for a device of its own, so no state is sent.
        /// </summary>
        [Fact]
        public void TestConsentRequest_BackendMode()
        {
            CountlyConfig cc = TestHelper.CreateConfig();
            cc.consentRequired = true;
            cc.EnableBackendMode();
            Countly.Instance.Init(cc).Wait();

            Assert.Empty(QueuedConsentStates());
        }

        /// <summary>
        /// Case: If 'RequiresConsent' is set in the configuration and individual consents are given and removed to multiple features after initialization.
        /// </summary>
        [Fact]
        public void TestGiveIndividualConsents()
        {
            CountlyConfig cc = TestHelper.CreateConfig();
            cc.consentRequired = true;

            Countly.Instance.Init(cc).Wait();
            Countly.Instance.deferUpload = true;

            //these should be the consent state and a empty location request
            Assert.Equal(2, Countly.Instance.StoredRequests.Count);
            StoredRequest request = Countly.Instance.StoredRequests.ElementAt(1);
            Assert.Contains("&location=", request.Request);


            Dictionary<ConsentFeatures, bool> consent = new Dictionary<ConsentFeatures, bool>();
            consent.Add(ConsentFeatures.Crashes, true);
            consent.Add(ConsentFeatures.Events, true);
            consent.Add(ConsentFeatures.Location, true);
            consent.Add(ConsentFeatures.Sessions, true);
            consent.Add(ConsentFeatures.Users, true);
            Countly.Instance.SetConsent(consent).Wait();

            Assert.Equal(3, Countly.Instance.StoredRequests.Count);
            //ignoring the first two requests, the third one is the consent one
            request = Countly.Instance.StoredRequests.ElementAt(2);
            NameValueCollection collection = HttpUtility.ParseQueryString(request.Request);
            JObject consentObj = JObject.Parse(collection.Get("consent"));

            Assert.Equal(11, consentObj.Count);
            Assert.False(consentObj.GetValue("push").ToObject<bool>());
            Assert.True(consentObj.GetValue("users").ToObject<bool>());
            Assert.False(consentObj.GetValue("views").ToObject<bool>());
            Assert.True(consentObj.GetValue("events").ToObject<bool>());
            Assert.True(consentObj.GetValue("crashes").ToObject<bool>());
            Assert.True(consentObj.GetValue("sessions").ToObject<bool>());
            Assert.True(consentObj.GetValue("location").ToObject<bool>());
            Assert.False(consentObj.GetValue("feedback").ToObject<bool>());
            Assert.False(consentObj.GetValue("star-rating").ToObject<bool>());
            Assert.False(consentObj.GetValue("remote-config").ToObject<bool>());
            Assert.False(consentObj.GetValue("content").ToObject<bool>());

            Dictionary<ConsentFeatures, bool> consentToRemove = new Dictionary<ConsentFeatures, bool>();
            consentToRemove.Add(ConsentFeatures.Crashes, false);
            consentToRemove.Add(ConsentFeatures.Sessions, false);
            Countly.Instance.SetConsent(consentToRemove).Wait();

            //there should now be a consent request with changes and a "end session" request
            Assert.Equal(4, Countly.Instance.StoredRequests.Count);

            request = Countly.Instance.StoredRequests.ElementAt(3);
            collection = HttpUtility.ParseQueryString(request.Request);
            consentObj = JObject.Parse(collection.Get("consent"));

            Assert.Equal(11, consentObj.Count);
            Assert.False(consentObj.GetValue("push").ToObject<bool>());
            Assert.True(consentObj.GetValue("users").ToObject<bool>());
            Assert.False(consentObj.GetValue("views").ToObject<bool>());
            Assert.True(consentObj.GetValue("events").ToObject<bool>());
            Assert.False(consentObj.GetValue("crashes").ToObject<bool>());
            Assert.False(consentObj.GetValue("sessions").ToObject<bool>());
            Assert.True(consentObj.GetValue("location").ToObject<bool>());
            Assert.False(consentObj.GetValue("feedback").ToObject<bool>());
            Assert.False(consentObj.GetValue("star-rating").ToObject<bool>());
            Assert.False(consentObj.GetValue("remote-config").ToObject<bool>());
            Assert.False(consentObj.GetValue("content").ToObject<bool>());
        }

        /// <summary>
        /// Case: One consent is removed after it was given.
        /// Result: The new consent state is sent, and for "location" also the request that erases the location.
        /// </summary>
        [Theory]
        [InlineData(ConsentFeatures.Location, 1)]
        [InlineData(ConsentFeatures.Events, 0)]
        public void RemoveConsent_ErasesTheLocationWithItsConsent(ConsentFeatures feature, int expectedErases)
        {
            CountlyConfig cc = TestHelper.CreateConfig();
            cc.consentRequired = true;
            cc.givenConsent = new Dictionary<ConsentFeatures, bool> { { ConsentFeatures.Location, true }, { ConsentFeatures.Events, true } };
            Countly.Instance.Init(cc).Wait();
            Countly.Instance.deferUpload = true;
            Countly.Instance.StoredRequests.Clear();

            Countly.Instance.SetConsent(new Dictionary<ConsentFeatures, bool> { { feature, false } }).Wait();

            List<NameValueCollection> requests = Countly.Instance.StoredRequests.Select(request => HttpUtility.ParseQueryString(request.Request)).ToList();
            Assert.Equal(1 + expectedErases, requests.Count);
            Assert.NotNull(requests[0].Get("consent"));
            Assert.Equal(expectedErases, requests.Count(request => request.Get("location") == string.Empty));
        }
    }
}
