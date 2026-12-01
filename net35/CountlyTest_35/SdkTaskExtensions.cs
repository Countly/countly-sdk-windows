extern alias tpl;
using System;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using SdkTask = tpl::System.Threading.Tasks.Task;

namespace TestProject_common
{
    /// <summary>
    /// Lets the tests, which run on .NET Framework 4.x, await the tasks the net35 SDK returns. Those are the tasks of
    /// the Task Parallel Library backport, a different type from the framework's.
    /// </summary>
    internal static class SdkTaskExtensions
    {
        /// <summary>
        /// Awaiter for a task the SDK returned.
        /// </summary>
        /// <param name="task">the SDK's task</param>
        /// <returns>an awaiter that completes as the SDK's task does</returns>
        public static TaskAwaiter GetAwaiter(this SdkTask task)
        {
            Task done = ToFrameworkTask(task, () => true);
            return done.GetAwaiter();
        }

        /// <summary>
        /// Awaiter for a task with a result the SDK returned.
        /// </summary>
        /// <typeparam name="T">result type</typeparam>
        /// <param name="task">the SDK's task</param>
        /// <returns>an awaiter that completes with the SDK task's result</returns>
        public static TaskAwaiter<T> GetAwaiter<T>(this tpl::System.Threading.Tasks.Task<T> task)
        {
            return ToFrameworkTask(task, () => task.Result).GetAwaiter();
        }

        /// <summary>
        /// A framework task that completes as the SDK's task does: with its result, its exceptions or cancelled.
        /// </summary>
        /// <typeparam name="T">result type</typeparam>
        /// <param name="task">the SDK's task</param>
        /// <param name="result">reads the result once the SDK's task has succeeded</param>
        /// <returns>the framework task</returns>
        private static Task<T> ToFrameworkTask<T>(SdkTask task, Func<T> result)
        {
            TaskCompletionSource<T> source = new TaskCompletionSource<T>();
            task.ContinueWith(done => {
                if (done.IsFaulted) {
                    source.SetException(done.Exception.InnerExceptions);
                } else if (done.IsCanceled) {
                    source.SetCanceled();
                } else {
                    source.SetResult(result());
                }
            }, tpl::System.Threading.Tasks.TaskContinuationOptions.ExecuteSynchronously);
            return source.Task;
        }
    }
}
