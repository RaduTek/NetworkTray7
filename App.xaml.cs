using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using NetworkTray7.Interop;
using NetworkTray7.Services;

namespace NetworkTray7
{
    public partial class App : Application
    {
        /// <summary>Per-session (Local\) name of the single-instance mutex and its event.</summary>
        private const string InstanceName = @"Local\NetworkTray7-5B1E6C2A-8F3D-4E7A-9C41-2D6F0B8A7E13";

        private NetworkTrayIcon _networkTray;
        private Mutex _instanceMutex;
        private EventWaitHandle _showFlyoutEvent;
        private RegisteredWaitHandle _showFlyoutWait;

        protected override void OnStartup(StartupEventArgs e)
        {
            // Leave a stack trace in %LOCALAPPDATA%\NetworkTray7\error.log for any failure.
            AppDomain.CurrentDomain.UnhandledException += (s, args) =>
                ErrorLog.Write("Unhandled exception (process ends)", args.ExceptionObject);
            TaskScheduler.UnobservedTaskException += (s, args) =>
            {
                ErrorLog.Write("Unobserved task exception", args.Exception);
                args.SetObserved();
            };
            // A tray icon should survive a failed refresh or click: log and carry on.
            DispatcherUnhandledException += (s, args) =>
            {
                ErrorLog.Write("UI thread exception", args.Exception);
                args.Handled = true;
            };

            // One instance per session: a later launch asks the running one to open its flyout.
            if (!ClaimSingleInstance())
            {
                // This process was just started by the user, so it may hand the foreground
                // on; without that the running instance could not activate its flyout.
                NativeMethods.AllowSetForegroundWindow(NativeMethods.ASFW_ANY);
                _showFlyoutEvent.Set();
                _showFlyoutEvent.Dispose();
                _showFlyoutEvent = null;
                Shutdown();
                return;
            }

            // Themed WinForms controls (tray menu, etc.) without a Common-Controls
            // dependency in app.manifest, which ClickOnce publish can't handle.
            System.Windows.Forms.Application.EnableVisualStyles();

            base.OnStartup(e);
            AppSettings.RepairStartOnLogon();
            _networkTray = new NetworkTrayIcon();

            _showFlyoutWait = ThreadPool.RegisterWaitForSingleObject(_showFlyoutEvent,
                (state, timedOut) => Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (_networkTray != null) _networkTray.ShowFlyout();
                })),
                null, Timeout.Infinite, false);

            // First ClickOnce launch: start at logon is turned on; say so, and where to undo it.
            if (AppSettings.ApplyClickOnceFirstRun())
            {
                MessageBox.Show(
                    "Network Tray will now start automatically when you log on to Windows.\n\n" +
                    "To turn this off, right-click the network icon in the notification area and choose Settings.",
                    "Network Tray", MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }

        /// <summary>
        /// Opens the "show flyout" event, then takes the instance mutex. The event is
        /// created before the mutex, so a later instance that finds the mutex taken
        /// always finds the event too. False if another instance already runs.
        /// </summary>
        private bool ClaimSingleInstance()
        {
            _showFlyoutEvent = new EventWaitHandle(false, EventResetMode.AutoReset, InstanceName + ".ShowFlyout");
            bool createdNew;
            _instanceMutex = new Mutex(true, InstanceName, out createdNew);
            if (createdNew) return true;

            _instanceMutex.Dispose();
            _instanceMutex = null;
            return false;
        }

        protected override void OnExit(ExitEventArgs e)
        {
            if (_showFlyoutWait != null)
            {
                _showFlyoutWait.Unregister(null);
                _showFlyoutWait = null;
            }
            if (_showFlyoutEvent != null)
            {
                _showFlyoutEvent.Dispose();
                _showFlyoutEvent = null;
            }
            if (_instanceMutex != null)
            {
                _instanceMutex.ReleaseMutex();
                _instanceMutex.Dispose();
                _instanceMutex = null;
            }

            if (_networkTray != null)
            {
                _networkTray.Dispose();
                _networkTray = null;
            }
            base.OnExit(e);
        }
    }
}
