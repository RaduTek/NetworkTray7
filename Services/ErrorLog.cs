using System;
using System.IO;

namespace NetworkTray7.Services
{
    /// <summary>
    /// Appends errors to %LOCALAPPDATA%\NetworkTray7\error.log, so a crash or a
    /// swallowed failure on another machine leaves a stack trace behind.
    /// </summary>
    internal static class ErrorLog
    {
        private static readonly object Lock = new object();

        public static string FilePath
        {
            get
            {
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "NetworkTray7", "error.log");
            }
        }

        public static void Write(string context, object error)
        {
            try
            {
                lock (Lock)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                    File.AppendAllText(FilePath, string.Format("[{0:yyyy-MM-dd HH:mm:ss.fff}] {1} ({2})\r\n{3}\r\n\r\n",
                        DateTime.Now, context, Environment.OSVersion, error));
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
