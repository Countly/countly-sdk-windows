using System;
using System.Collections.Concurrent;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CountlySDK.Helpers;
using Xunit;

namespace TestProject_common
{
    public class TimeHelperTests
    {
        [Theory]
        [InlineData(345, 13, 2)]
        [InlineData(-480, 23, 1)]
        [InlineData(0, 7, 2)]
        /// <summary>
        /// A moment has the hour and the weekday of the time zone, next to its offset: here Tuesday, 7:40 in UTC
        /// </summary>
        public void TimeInstant_HasTheHourAndWeekdayOfTheTimeZone(int offset, int hour, int weekday)
        {
            TimeZoneInfo zone = TimeZoneInfo.CreateCustomTimeZone("zone", TimeSpan.FromMinutes(offset), "zone", "zone");

            TimeHelper.TimeInstant instant = TimeHelper.TimeInstant.Get(1666683640551, zone);

            Assert.Equal(1666683640551, instant.Timestamp);
            Assert.Equal(hour, instant.Hour);
            Assert.Equal(weekday, instant.Dow);
            Assert.Equal(offset.ToString(), instant.Timezone);
        }

        [Fact]
        /// <summary>
        /// The last moment a date can have is accepted, also where the local time is ahead of UTC
        /// </summary>
        public void TimeInstant_LastTimestamp()
        {
            TimeZoneInfo zone = TimeZoneInfo.CreateCustomTimeZone("zone", TimeSpan.FromHours(14), "zone", "zone");

            Assert.Equal(TimeHelper.TimeInstant.MaxTimestamp, TimeHelper.TimeInstant.Get(TimeHelper.TimeInstant.MaxTimestamp, zone).Timestamp);
        }

        /// <summary>
        /// GetUniqueUnixTime must hand out a strictly-unique value on every call, even when
        /// hammered from many threads at once. The counter is a read-modify-write on a shared
        /// field, so without synchronization two threads can observe the same value and both
        /// return it. This drives concurrent callers hard and asserts every value is unique.
        /// </summary>
        [Fact]
        public void GetUniqueUnixTime_UnderConcurrency_ReturnsAllUniqueValues()
        {
            TimeHelper timeHelper = new TimeHelper();
            const int threadCount = 8;
            const int perThread = 20000;

            ConcurrentQueue<long> results = new ConcurrentQueue<long>();

            using (Barrier barrier = new Barrier(threadCount)) {
                Task[] tasks = new Task[threadCount];
                for (int t = 0; t < threadCount; t++) {
                    tasks[t] = Task.Run(() => {
                        barrier.SignalAndWait();
                        for (int i = 0; i < perThread; i++) {
                            results.Enqueue(timeHelper.GetUniqueUnixTime());
                        }
                    });
                }

                Task.WaitAll(tasks);
            }

            int total = threadCount * perThread;
            int distinct = results.Distinct().Count();
            Assert.Equal(total, distinct);
        }
    }
}
