using System;
using System.IO;
using System.Security;
using System.Xml;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

namespace NetworkTray7.Services
{
    /// <summary>
    /// Settings in HKCU\Software\NetworkTray7, and the logon entry in HKCU\...\Run.
    /// Works for both deployments: a standalone exe is started by its path; a ClickOnce
    /// install through its Start menu .appref-ms, which survives updates.
    /// </summary>
    internal static class AppSettings
    {
        private const string KeyPath = @"Software\NetworkTray7";
        private const string RunPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string RunName = "NetworkTray7";
        private const string ClickOnceFirstRunName = "ClickOnceFirstRunDone";

        /// <summary>True when started as a ClickOnce application.</summary>
        public static bool IsClickOnce
        {
            get { return AppDomain.CurrentDomain.ActivationContext != null; }
        }

        public static bool StartOnLogon
        {
            get
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunPath))
                    return k != null && k.GetValue(RunName) != null;
            }
            set
            {
                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(RunPath))
                {
                    if (value) k.SetValue(RunName, LogonCommand(), RegistryValueKind.String);
                    else k.DeleteValue(RunName, false);
                }
            }
        }

        /// <summary>
        /// The first ClickOnce launch turns on start at logon. Returns true when it did,
        /// so the caller can tell the user; later launches return false.
        /// </summary>
        public static bool ApplyClickOnceFirstRun()
        {
            if (!IsClickOnce) return false;
            try
            {
                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(KeyPath))
                {
                    if (k.GetValue(ClickOnceFirstRunName) != null) return false;
                    StartOnLogon = true;
                    k.SetValue(ClickOnceFirstRunName, 1, RegistryValueKind.DWord);
                    return true;
                }
            }
            catch (UnauthorizedAccessException ex) { ErrorLog.Write("First run setup failed", ex); }
            catch (SecurityException ex) { ErrorLog.Write("First run setup failed", ex); }
            catch (IOException ex) { ErrorLog.Write("First run setup failed", ex); }
            return false;
        }

        /// <summary>
        /// Under ClickOnce, rewrites an enabled logon entry so it goes through the Start menu
        /// shortcut (e.g. one written while the shortcut could not be found).
        /// </summary>
        public static void RepairStartOnLogon()
        {
            if (!IsClickOnce) return;
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunPath, true))
                {
                    if (k == null) return;
                    string old = k.GetValue(RunName) as string;
                    if (old == null) return;
                    string cmd = LogonCommand();
                    if (!string.Equals(old, cmd, StringComparison.OrdinalIgnoreCase))
                        k.SetValue(RunName, cmd, RegistryValueKind.String);
                }
            }
            catch (UnauthorizedAccessException ex) { ErrorLog.Write("Logon entry repair failed", ex); }
            catch (SecurityException ex) { ErrorLog.Write("Logon entry repair failed", ex); }
        }

        /// <summary>
        /// The command for the Run key. A ClickOnce install is started through its .appref-ms shortcut,
        /// which stays put across updates and launches the current version; anything else by the exe path.
        /// </summary>
        private static string LogonCommand()
        {
            string shortcut = ClickOnceShortcut();
            // Same form as Windows' own open verb for .appref-ms (ShOpenVerbShortcut %1|%2): rundll32 hands dfshim
            // the rest of the line as one string, so the path is not quoted, and '|' separates it from the (empty) arguments.
            if (shortcut != null) return "rundll32.exe dfshim.dll,ShOpenVerbShortcut " + shortcut + "|";
            return "\"" + Forms.Application.ExecutablePath + "\"";
        }

        /// <summary>The Start menu .appref-ms of this ClickOnce install, or null when not ClickOnce-deployed or not found.</summary>
        private static string ClickOnceShortcut()
        {
            ActivationContext ctx = AppDomain.CurrentDomain.ActivationContext;
            if (ctx == null) return null;

            // The deployment manifest's <description> names the Start menu folder (publisher, optional suite) and file (product).
            string publisher = null, suite = null, product = null;
            try
            {
                var doc = new XmlDocument();
                using (var ms = new MemoryStream(ctx.DeploymentManifestBytes)) doc.Load(ms);
                foreach (XmlNode n in doc.GetElementsByTagName("description", "urn:schemas-microsoft-com:asm.v1"))
                {
                    foreach (XmlAttribute a in n.Attributes)
                    {
                        if (a.LocalName == "publisher") publisher = a.Value;
                        else if (a.LocalName == "suiteName") suite = a.Value;
                        else if (a.LocalName == "product") product = a.Value;
                    }
                }
            }
            catch (XmlException ex) { ErrorLog.Write("Deployment manifest unreadable", ex); }
            if (string.IsNullOrEmpty(product)) return null;

            string programs = Environment.GetFolderPath(Environment.SpecialFolder.Programs);
            string folder = string.IsNullOrEmpty(publisher) ? programs : Path.Combine(programs, publisher);
            if (!string.IsNullOrEmpty(suite)) folder = Path.Combine(folder, suite);
            string path = Path.Combine(folder, product + ".appref-ms");
            if (File.Exists(path)) return path;

            // Names with characters ClickOnce had to replace: look for the file by product name instead.
            try
            {
                foreach (string f in Directory.GetFiles(programs, "*.appref-ms", SearchOption.AllDirectories))
                    if (string.Equals(Path.GetFileNameWithoutExtension(f), product, StringComparison.OrdinalIgnoreCase)) return f;
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            ErrorLog.Write("ClickOnce shortcut not found", path);
            return null;
        }
    }
}
