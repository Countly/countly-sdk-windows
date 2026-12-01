using Windows.ApplicationModel.Activation;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

namespace CountlyTestUwp
{
    /// <summary>
    /// Runs one launch of the SDK feature scenarios each time the app is activated with the arguments
    /// "&lt;launch&gt; &lt;server URL&gt;", writes the results to the app's local folder and closes.
    /// </summary>
    sealed partial class App : Application
    {
        /// <summary>
        /// Creates the app and records an unhandled exception as a failure of the running launch.
        /// </summary>
        public App()
        {
            InitializeComponent();
            UnhandledException += OnUnhandledException;
        }

        /// <summary>
        /// Shows a window, which the system requires of a launched app, runs the launch and closes the app.
        /// </summary>
        protected override async void OnLaunched(LaunchActivatedEventArgs e)
        {
            if (e.PrelaunchActivated) {
                return;
            }

            Window.Current.Content = new TextBlock { Text = "Countly SDK feature tests: " + e.Arguments };
            Window.Current.Activate();

            await FeatureLaunches.Run(e.Arguments);
            Exit();
        }

        /// <summary>
        /// Writes the exception that ends the app to the result file.
        /// </summary>
        private void OnUnhandledException(object sender, UnhandledExceptionEventArgs e)
        {
            Results.Fail("app", "unhandled exception: " + e.Exception);
            Results.Finish();
        }
    }
}
