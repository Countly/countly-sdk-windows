using System;
using System.Diagnostics;
using CountlySDK.Helpers;

namespace CountlySDK.CountlyCommon
{
    /// <summary>
    /// The pause of the request queue after a slow server answer. It is kept in memory only, and ends by itself
    /// once its duration has passed.
    /// </summary>
    internal class RequestBackoff : IDisposable
    {
        private static readonly Stopwatch systemClock = Stopwatch.StartNew();

        // the longest due time a Timer accepts, about 49 days
        internal const long MaxTimerMs = 4294967294L;

        /// <summary>
        /// Milliseconds of a clock that only moves forward, unaffected by changes of the device time
        /// </summary>
        internal static readonly Func<long> SystemClockMs = () => systemClock.ElapsedMilliseconds;

        /// <summary>
        /// The clock the pause and the answer times are measured with, in milliseconds
        /// </summary>
        internal Func<long> clockMs = SystemClockMs;

        private readonly object backoffLock = new object();
        private long pausedUntilMs;
        private System.Threading.Timer resumeTimer;
        // the running pause, null when there is none; a timer callback of an ended pause finds another one here and does nothing
        private object currentPause;

        /// <summary>
        /// The current time of the backoff clock
        /// </summary>
        /// <returns>milliseconds</returns>
        internal long NowMs()
        {
            return clockMs();
        }

        /// <summary>
        /// Tells whether the request queue is paused now, and ends a pause whose duration has passed
        /// </summary>
        /// <returns>true while the queue may not be sent</returns>
        internal bool IsPaused()
        {
            lock (backoffLock) {
                if (currentPause != null && NowMs() >= pausedUntilMs) {
                    EndPause();
                }
                return currentPause != null;
            }
        }

        /// <summary>
        /// Pauses the request queue for the given duration, after which it is sent again by itself
        /// </summary>
        /// <param name="durationSeconds">length of the pause, at least 1 second; a longer one than MaxTimerMs is cut to it</param>
        /// <param name="resume">sends the queue again once the pause has ended by itself</param>
        internal void Start(int durationSeconds, Action resume)
        {
            long durationMs = Math.Min(durationSeconds * 1000L, MaxTimerMs);
            lock (backoffLock) {
                EndPause();
                pausedUntilMs = NowMs() + durationMs;
                object pause = new object();
                currentPause = pause;
                resumeTimer = new System.Threading.Timer(state => OnPauseElapsed(pause, resume), null, durationMs, System.Threading.Timeout.Infinite);
            }
        }

        /// <summary>
        /// Ends a pause without sending anything
        /// </summary>
        /// <returns>true when there was a pause, also one that has just run out and was not noticed yet, so that the queue still waits</returns>
        internal bool Stop()
        {
            lock (backoffLock) {
                bool paused = currentPause != null;
                EndPause();
                return paused;
            }
        }

        /// <summary>
        /// Standard disposal entry point for the timer: ends a pause like Stop
        /// </summary>
        public void Dispose()
        {
            Stop();
        }

        /// <summary>
        /// Ends the pause and stops its timer; called with backoffLock held
        /// </summary>
        private void EndPause()
        {
            currentPause = null;
            if (resumeTimer != null) {
                resumeTimer.Dispose();
                resumeTimer = null;
            }
        }

        /// <summary>
        /// Ends the pause once its duration has passed and sends the queue again
        /// </summary>
        /// <param name="pause">the pause the timer was started for</param>
        /// <param name="resume">sends the queue again</param>
        private void OnPauseElapsed(object pause, Action resume)
        {
            lock (backoffLock) {
                if (pause != currentPause) {
                    return;
                }
                EndPause();
            }

            try {
                resume();
            } catch (Exception ex) {
                UtilityHelper.CountlyLogging("[RequestBackoff] OnPauseElapsed, sending the queue again failed: " + ex.Message);
            }
        }
    }
}
