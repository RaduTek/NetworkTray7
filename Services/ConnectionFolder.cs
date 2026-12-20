using System;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace NetworkTray7.Services
{
    /// <summary>Windows' Network Connections folder (ncpa.cpl) and Network and Sharing Center, driven through the shell.</summary>
    internal static class ConnectionFolder
    {
        /// <summary>
        /// Opens the classic Network and Sharing Center by its shell CLSID (Vista and later).
        /// Not "control /name Microsoft.NetworkAndSharingCenter": Windows 10 redirects
        /// that to the Settings app.
        /// </summary>
        public static void OpenNetworkAndSharingCenter()
        {
            try
            {
                Process.Start("explorer.exe", "shell:::{8E908FC9-BECC-40f6-915B-F4CA0E70D03D}");
            }
            catch (System.ComponentModel.Win32Exception ex)
            {
                ErrorLog.Write("Network and Sharing Center", ex);
            }
        }

        private const string FolderPath = "shell:::{7007ACC7-3202-11D1-AAD2-00805FC1270E}";

        /// <summary>
        /// Opens the "&lt;connection&gt; Status" window: the default verb of a connected
        /// connection, so it works in any display language. The window lives on the
        /// calling thread, so call this on the UI thread. Falls back to the folder.
        /// </summary>
        public static void ShowStatus(string connectionName)
        {
            try
            {
                dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application"));
                dynamic folder = shell.NameSpace(FolderPath);
                if (folder != null)
                {
                    foreach (dynamic item in folder.Items())
                    {
                        if (string.Equals((string)item.Name, connectionName, StringComparison.CurrentCultureIgnoreCase))
                        {
                            item.InvokeVerb();
                            return;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                if (!(ex is COMException) && !(ex is Microsoft.CSharp.RuntimeBinder.RuntimeBinderException)) throw;
                ErrorLog.Write("Connection status", ex);
            }

            Process.Start("ncpa.cpl");
        }
    }
}
