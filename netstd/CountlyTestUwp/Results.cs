using System.IO;
using Windows.Storage;

namespace CountlyTestUwp
{
    /// <summary>
    /// Writes the result lines of one launch to "results-&lt;launch&gt;.txt" in the app's local folder, where the CI
    /// job reads them. The last line is "DONE failures=N"; a file without it means the launch did not finish.
    /// </summary>
    internal static class Results
    {
        private static readonly object sync = new object();
        private static string path;
        private static int failures;
        private static bool finished;

        /// <summary>
        /// Starts the result file of a launch, replacing the one an earlier activation wrote.
        /// </summary>
        internal static void Start(string launch)
        {
            lock (sync) {
                path = Path.Combine(ApplicationData.Current.LocalFolder.Path, "results-" + launch + ".txt");
                failures = 0;
                finished = false;
                File.Delete(path);
            }
        }

        /// <summary>
        /// Writes a line that explains a result without being one.
        /// </summary>
        internal static void Info(string text)
        {
            Write("[INFO] " + text);
        }

        /// <summary>
        /// Writes one check result and counts a failure.
        /// </summary>
        internal static void Check(string feature, string expectation, bool passed, string actual)
        {
            if (passed) {
                Write("[PASS] " + feature + ": " + expectation);
            } else {
                Fail(feature, expectation + " (got: " + (actual ?? "nothing") + ")");
            }
        }

        /// <summary>
        /// Writes a failure line and counts it.
        /// </summary>
        internal static void Fail(string feature, string detail)
        {
            lock (sync) {
                failures++;
            }
            Write("[FAIL] " + feature + ": " + detail);
        }

        /// <summary>
        /// Writes the closing line with the number of failures, once per launch.
        /// </summary>
        internal static void Finish()
        {
            lock (sync) {
                if (finished) {
                    return;
                }
                finished = true;
            }
            Write("DONE failures=" + failures);
        }

        /// <summary>
        /// Appends a line to the result file.
        /// </summary>
        private static void Write(string line)
        {
            lock (sync) {
                if (path == null) {
                    path = Path.Combine(ApplicationData.Current.LocalFolder.Path, "results-app.txt");
                }
                File.AppendAllText(path, line + "\r\n");
            }
        }
    }
}
