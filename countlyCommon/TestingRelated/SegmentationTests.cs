using System;
using System.Collections.Generic;
using CountlySDK;
using CountlySDK.CountlyCommon.Helpers;
using CountlySDK.Entities;
using Xunit;
using static CountlySDK.CountlyCommon.CountlyBase;

namespace TestProject_common
{
    public class SegmentationTests : IDisposable
    {
        /// <summary>
        /// Test setup
        /// </summary>
        public SegmentationTests()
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
            Countly.Instance.HaltInternal().Wait();
        }

        [Fact]
        /// <summary>
        /// It validates the invalid key values
        /// All values are accepted
        /// Only validated invalid keys
        /// </summary>
        public void InvalidKeyValues()
        {
            Segmentation segmentation = new Segmentation();

            segmentation.Add(null, null);
            Assert.Empty(segmentation.segmentation);

            segmentation.Add("", null);
            Assert.Empty(segmentation.segmentation);

            segmentation.Add(" ", null);
            Assert.Equal(" ", segmentation.segmentation[0].Key);
            Assert.Null(segmentation.segmentation[0].Value);
        }

        [Fact]
        /// <summary>
        /// It validates valid values
        /// </summary>
        public void ValidKeyValues()
        {
            Segmentation segmentation = new Segmentation();

            segmentation.Add("1", "2");
            Assert.Equal("1", segmentation.segmentation[0].Key);
            Assert.Equal("2", segmentation.segmentation[0].Value);

            segmentation.Add("3", "4");
            Assert.Equal("3", segmentation.segmentation[1].Key);
            Assert.Equal("4", segmentation.segmentation[1].Value);
            Assert.Equal(2, segmentation.segmentation.Count);

        }

        [Fact]
        /// <summary>
        /// It validates valid values with same keys,
        /// this test shows no same keys accepted
        /// </summary>
        public void ValidKeyValues_SameKeys()
        {
            Segmentation segmentation = new Segmentation();

            segmentation.Add("1", "2");
            Assert.Equal("1", segmentation.segmentation[0].Key);
            Assert.Equal("2", segmentation.segmentation[0].Value);

            segmentation.Add("1", "4");
            Assert.Equal("1", segmentation.segmentation[0].Key);
            Assert.Equal("4", segmentation.segmentation[0].Value);
            Assert.Single(segmentation.segmentation);

        }

        /// <summary>
        /// Records an event with the given segmentation and returns the segmentation as the server gets it, which must be the
        /// same after a restart
        /// </summary>
        private static string SentSegmentation(Segmentation segmentation, CountlyConfig config = null)
        {
            Countly.Instance.Init(config ?? TestHelper.CreateConfig()).Wait();
            Countly.RecordEvent("purchase", 1, segmentation).Wait();

            CountlyEvent recorded = Assert.Single(Countly.Instance.Events);
            CountlyEvent restored = TestHelper.DCSDeserialize<CountlyEvent>(TestHelper.DCSSerialize(recorded));
            Assert.Equal(0, recorded.CompareTo(restored));
            Assert.Equal(RequestHelper.Json(recorded), RequestHelper.Json(restored));
            return RequestHelper.Json(recorded.segmentation);
        }

        [Fact]
        /// <summary>
        /// Numbers, booleans and lists are sent with their type, and text stays text
        /// </summary>
        public void Values_AreSentWithTheirType()
        {
            Segmentation segmentation = new Segmentation();
            segmentation.Add("text", "5");
            segmentation.Add("whole", 2147483647);
            segmentation.Add("large", long.MinValue);
            segmentation.Add("decimal", 1.5);
            segmentation.Add("yes", true);
            segmentation.Add("texts", new[] { "a \"b\"", "2026-12-25T10:00:00.10Z" });
            segmentation.Add("numbers", new List<int> { 1, 2 });
            segmentation.Add("decimals", new[] { 1.1, 2 });
            segmentation.Add("flags", new[] { true, false });
            segmentation.Add("mixed", new object[] { "a", 2, 3.5, false });
            segmentation.Add("empty", new string[0]);

            Assert.Equal("{\"text\":\"5\",\"whole\":2147483647,\"large\":-9223372036854775808,\"decimal\":1.5,\"yes\":true,"
                + "\"texts\":[\"a \\\"b\\\"\",\"2026-12-25T10:00:00.10Z\"],\"numbers\":[1,2],\"decimals\":[1.1,2.0],\"flags\":[true,false],"
                + "\"mixed\":[\"a\",2,3.5,false],\"empty\":[]}", SentSegmentation(segmentation));
        }

        [Fact]
        /// <summary>
        /// A later value replaces the one with the same key, whatever its type is
        /// </summary>
        public void Values_WithTheSameKey_AreReplaced()
        {
            Segmentation segmentation = new Segmentation();
            segmentation.Add("a", "1");
            segmentation.Add("a", 1);
            segmentation.Add("b", new[] { 1 });
            segmentation.Add("b", "[1]");

            Assert.Equal("{\"a\":1,\"b\":\"[1]\"}", SentSegmentation(segmentation));
        }

        [Fact]
        /// <summary>
        /// What the dashboard cannot show is left out: numbers that are not finite, and items of a list that are neither text,
        /// a number nor a boolean. A list that has nothing else is left out as a whole
        /// </summary>
        public void Values_WithAnUnsupportedType_AreLeftOut()
        {
            Segmentation segmentation = new Segmentation();
            segmentation.Add("not a number", double.NaN);
            segmentation.Add("infinite", double.PositiveInfinity);
            segmentation.Add("mixed", new object[] { "a", null, new[] { 1 }, new Dictionary<string, int> { { "b", 3 } }, float.NaN, 2 });
            segmentation.Add("objects", new object[] { new Dictionary<string, int> { { "b", 3 } } });
            segmentation.Add("", 1);
            segmentation.Add(null, new[] { 1 });

            Assert.Equal("{\"mixed\":[\"a\",2]}", SentSegmentation(segmentation));
        }

        [Fact]
        /// <summary>
        /// The limit for the length of a value cuts the text in a list, and no number, boolean or list as a whole
        /// </summary>
        public void Values_TextInAListIsCut()
        {
            CountlyConfig config = TestHelper.CreateConfig();
            config.MaxValueSize = 3;
            Segmentation segmentation = new Segmentation();
            segmentation.Add("text", "12345");
            segmentation.Add("number", 12345);
            segmentation.Add("yes", true);
            segmentation.Add("list", new object[] { "12345", 12345, true });

            Assert.Equal("{\"text\":\"123\",\"number\":12345,\"yes\":true,\"list\":[\"123\",12345,true]}", SentSegmentation(segmentation, config));
        }

        [Fact]
        /// <summary>
        /// The segmentation of a view keeps its types too
        /// </summary>
        public void Values_OfAView_AreSentWithTheirType()
        {
            Countly.Instance.Init(TestHelper.CreateConfig()).Wait();
            Segmentation segmentation = new Segmentation();
            segmentation.Add("level", 3);
            segmentation.Add("tags", new[] { "a", "b" });
            Countly.Instance.RecordView("Home", segmentation).Wait();

            string sent = RequestHelper.Json(Assert.Single(Countly.Instance.Events).segmentation);
            Assert.StartsWith("{\"level\":3,\"tags\":[\"a\",\"b\"],\"name\":\"Home\",\"visit\":\"1\"", sent);
        }

    }
}
