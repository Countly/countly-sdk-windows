/*
Copyright (c) 2012, 2013, 2014, 2015, 2016, 2017 Countly

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in
all copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN
THE SOFTWARE.
*/

using System;
using System.Globalization;

namespace CountlySDK.Helpers
{
    internal class TimeHelper
    {

        internal class TimeInstant
        {
            // the last millisecond a DateTime can hold, the end of the year 9999
            internal const long MaxTimestamp = 253402300799999L;

            public int Dow { get; private set; }
            public int Hour { get; private set; }
            public string Timezone { get; private set; }
            public long Timestamp { get; private set; }

            internal TimeInstant(long timestampInMillis, int hour, int dow, string timezone)
            {
                Dow = dow;
                Hour = hour;
                Timezone = timezone;
                Timestamp = timestampInMillis;
            }

            internal static TimeInstant Get(long timestampInMillis)
            {
                return Get(timestampInMillis, TimeZoneInfo.Local);
            }

            /// <summary>
            /// Returns a moment with its hour and weekday in the given time zone
            /// </summary>
            /// <param name="timestampInMillis">milliseconds since 1970, at most 'MaxTimestamp'</param>
            /// <param name="zone">the time zone</param>
            /// <returns>the moment</returns>
            internal static TimeInstant Get(long timestampInMillis, TimeZoneInfo zone)
            {
                if (timestampInMillis < 0L) {
                    timestampInMillis = 0;
                    UtilityHelper.CountlyLogging("[TimeInstant][Get] Provided timestamp was less than 0. Value was overridden to 0.");
                }

                TimeSpan time = TimeSpan.FromMilliseconds(timestampInMillis);
                DateTime utcTime = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc) + time;
                DateTime localTime = TimeZoneInfo.ConvertTimeFromUtc(utcTime, zone);

                long timestamp = timestampInMillis;
                int dow = (int)localTime.DayOfWeek;
                int hour = localTime.TimeOfDay.Hours;
                string timezone = zone.GetUtcOffset(utcTime).TotalMinutes.ToString(CultureInfo.InvariantCulture);

                return new TimeInstant(timestamp, hour, dow, timezone);
            }
        }

        //variable to hold last used timestamp
        private long _lastMilliSecTimeStamp = 0;
        //guards the read-modify-write on _lastMilliSecTimeStamp so concurrent callers
        //(events/views recorded from multiple threads) never receive the same value
        private readonly object timeLock = new object();

        internal TimeHelper() { }

        /// <summary>
        /// Converts DateTime to Unix time format
        /// </summary>
        /// <param name="date">DateTime object</param>
        /// <returns>Unix timestamp</returns>
        public long ToUnixTime(DateTime date)
        {
            TimeSpan ts = date.Subtract(new DateTime(1970, 1, 1));
            long calculatedMillis = (long)ts.TotalMilliseconds;

            return calculatedMillis;
        }

        public long GetUniqueUnixTime()
        {
            lock (timeLock) {
                long calculatedMillis = ToUnixTime(DateTime.Now.ToUniversalTime());

                if (_lastMilliSecTimeStamp >= calculatedMillis) {
                    ++_lastMilliSecTimeStamp;
                } else {
                    _lastMilliSecTimeStamp = calculatedMillis;
                }

                return _lastMilliSecTimeStamp;
            }
        }

        public TimeInstant GetUniqueInstant()
        {
            long currentTimestamp = GetUniqueUnixTime();
            TimeInstant timeInstant = TimeInstant.Get(currentTimestamp);
            return timeInstant;
        }
    }
}
