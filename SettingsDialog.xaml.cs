using System;
using System.IO;
using System.Security;
using System.Windows;
using NetworkTray7.Icons;
using NetworkTray7.Services;

namespace NetworkTray7
{
    /// <summary>Settings opened from the tray menu: start at logon. Applied on OK.</summary>
    public partial class SettingsDialog : Window
    {
        public SettingsDialog()
        {
            InitializeComponent();
            Icon = IconResource.CreateWindowIcon("Connect.ico");
            StartOnLogonBox.IsChecked = AppSettings.StartOnLogon;
        }

        private void OnOkClick(object sender, RoutedEventArgs e)
        {
            try
            {
                bool start = StartOnLogonBox.IsChecked == true;
                if (start != AppSettings.StartOnLogon) AppSettings.StartOnLogon = start;
            }
            catch (Exception ex)
            {
                if (!(ex is UnauthorizedAccessException || ex is SecurityException || ex is IOException)) throw;
                ErrorLog.Write("Saving start at logon failed", ex);
                MessageBox.Show(this, "The setting could not be saved:\n" + ex.Message, Title,
                    MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }
            Close();
        }

        /// <summary>
        /// IsCancel closes a window by itself only when it is shown modally (ShowDialog);
        /// this one is modeless, so Cancel (and Esc) close it here.
        /// </summary>
        private void OnCancelClick(object sender, RoutedEventArgs e)
        {
            Close();
        }
    }
}
