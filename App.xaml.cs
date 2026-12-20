using System;
using System.Threading.Tasks;
using System.Windows;
using NetworkTray7.Services;

namespace NetworkTray7
{
    public partial class App : Application
    {
        private NetworkTrayIcon _networkTray;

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

            // Themed WinForms controls (tray menu, etc.) without a Common-Controls
            // dependency in app.manifest, which ClickOnce publish can't handle.
            System.Windows.Forms.Application.EnableVisualStyles();

            base.OnStartup(e);
            AppSettings.RepairStartOnLogon();
            _networkTray = new NetworkTrayIcon();

            // First ClickOnce launch: start at logon is turned on; say so, and where to undo it.
            if (AppSettings.ApplyClickOnceFirstRun())
            {
                MessageBox.Show(
                    "Network Tray will now start automatically when you log on to Windows.\n\n" +
                    "To turn this off, right-click the network icon in the notification area and choose Settings.",
                    "Network Tray", MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }

        protected override void OnExit(ExitEventArgs e)
        {
            if (_networkTray != null)
            {
                _networkTray.Dispose();
                _networkTray = null;
            }
            base.OnExit(e);
        }
    }
}
