using System.Threading.Tasks;
using System;
using CountlySDK;
using CountlySDK.Entities;
using Xunit;

namespace TestProject_common
{
    public class FlowControlTestCases : IDisposable
    {
        /// <summary>
        /// Test setup
        /// </summary>
        public FlowControlTestCases()
        {
            TestHelper.CleanDataFiles();
            Countly.Halt();
        }

        /// <summary>
        /// Test cleanup
        /// </summary>
        public void Dispose()
        {
        }

        [Fact]
        public async Task SimpleControlFlow()
        {
            CountlyConfig cc = TestHelper.CreateConfig();
            await Countly.Instance.Init(cc);
            await Countly.Instance.SessionBegin();
            await Countly.Instance.SessionUpdate(10);
            Countly.Instance.lastSessionUpdateTime = DateTime.Now.AddSeconds(-10);
            await Countly.Instance.SessionEnd();
            await TestHelper.ValidateDataPointUpload();
        }

        [Fact]
        public async Task LegacyInitSimple()
        {
            await CountlyImpl.StartLegacyCountlySession("123", "234", "345");
            //reworked after removal of the deprecated function
            await Countly.Instance.SessionEnd();
        }
    }
}
