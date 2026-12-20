using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using NetworkTray7.Controls;
using NetworkTray7.Icons;
using NetworkTray7.Interop;
using NetworkTray7.Models;
using NetworkTray7.Services;
using Forms = System.Windows.Forms;

namespace NetworkTray7
{
    /// <summary>
    /// "Connect to a Network" dialog, docked to the bottom-right corner of the work
    /// area with no gap. Asks for the security key of a secured network, shows a
    /// marquee bar while connecting, and an error if the connection fails.
    /// </summary>
    public partial class ConnectDialog : Window
    {
        private enum DialogState { SsidPrompt, KeyPrompt, Connecting, Failed }

        private readonly WirelessNetwork _network;
        private readonly WlanClient _wlan;
        private readonly Forms.Screen _screen;
        private DialogState _state;
        private bool _connecting;      // an attempt is running in WlanClient
        private bool _useSavedProfile; // connect with the saved profile instead of a typed key
        private bool _canRetry = true;
        private bool _docking;         // resizes keep the dialog in the corner

        /// <param name="network">The network to connect to.</param>
        /// <param name="wlan">The client that connects.</param>
        /// <param name="screen">The screen whose work-area corner the dialog docks to.</param>
        public ConnectDialog(WirelessNetwork network, WlanClient wlan, Forms.Screen screen)
        {
            InitializeComponent();
            Icon = IconResource.CreateWindowIcon("Connect.ico");
            SizeChanged += OnSizeChanged;
            _network = network;
            _wlan = wlan;
            _screen = screen;
            _useSavedProfile = network.HasProfile;

            if (network.RequiresOneX && !network.HasProfile)
            {
                _canRetry = false;
                ShowError("This network needs enterprise (802.1X) sign-in, which can't be set up from here.");
            }
            else if (network.IsHidden)
            {
                ShowSsidPrompt();
            }
            else if (network.IsSecured && !_useSavedProfile)
            {
                ShowKeyPrompt();
            }
            else
            {
                StartConnecting();
            }
        }

        /// <summary>Shows the dialog docked to the work-area corner and activates it.</summary>
        public void ShowDocked()
        {
            new WindowInteropHelper(this).EnsureHandle(); // for the DPI scale
            Reposition();
            _docking = true; // from here on, every resize re-docks (also any during Show)
            Show();
            Reposition();
            Activate();
        }

        // ---- States ------------------------------------------------------------

        /// <summary>The name in titles: the SSID, or the one typed for a hidden network.</summary>
        private string NetworkName
        {
            get { return _network.IsHidden ? SsidText.Text : _network.Ssid; }
        }

        /// <summary>Asks for a hidden network's name; the security key, if any, comes next.</summary>
        private void ShowSsidPrompt()
        {
            SetState(DialogState.SsidPrompt, "Type the name (SSID) for the network");
            UpdateOkEnabled();
            Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
            {
                SsidText.Focus();
                SsidText.SelectAll();
            }));
        }

        private void ShowKeyPrompt()
        {
            SetState(DialogState.KeyPrompt, "Type the network security key");
            UpdateOkEnabled();
            FocusKeyBox(selectAll: true);
        }

        private void StartConnecting()
        {
            SetState(DialogState.Connecting, "Connecting to " + NetworkName + "...");
            OkButton.IsEnabled = false;
            FocusLater(CancelButton);

            // A typed key makes a new profile; otherwise the saved one (or an open-network profile) is used.
            string key = _network.IsSecured && !_useSavedProfile ? SecurityKey : null;
            _connecting = true;
            _wlan.Connect(_network, key, OnConnectCompleted, _network.IsHidden ? SsidText.Text : null);
        }

        /// <summary>WlanClient's result: null when connected, else the reason.</summary>
        private void OnConnectCompleted(string error)
        {
            _connecting = false;
            if (error == null)
                Close();
            else
                ShowError(error);
        }

        private void ShowError(string message)
        {
            SetState(DialogState.Failed, _network.IsHidden && SsidText.Text.Length == 0
                ? "Could not connect to the network"
                : "Could not connect to " + NetworkName);
            ErrorText.Text = _canRetry ? message + "\n\nClick OK to try again." : message;
            OkButton.IsEnabled = true;
            FocusLater(OkButton);
        }

        private void SetState(DialogState state, string title)
        {
            _state = state;
            TitleText.Text = title;
            SsidPanel.Visibility = state == DialogState.SsidPrompt ? Visibility.Visible : Visibility.Collapsed;
            KeyPanel.Visibility = state == DialogState.KeyPrompt ? Visibility.Visible : Visibility.Collapsed;
            ErrorText.Visibility = state == DialogState.Failed ? Visibility.Visible : Visibility.Collapsed;

            // Only animate the marquee while it is shown.
            bool connecting = state == DialogState.Connecting;
            Progress.Visibility = connecting ? Visibility.Visible : Visibility.Collapsed;
            Progress.IsIndeterminate = connecting;
        }

        // ---- Buttons -------------------------------------------------------------

        private void OnOkClick(object sender, RoutedEventArgs e)
        {
            switch (_state)
            {
                case DialogState.SsidPrompt:
                    if (SsidText.Text.Length == 0) break;
                    if (_network.IsSecured) ShowKeyPrompt();
                    else StartConnecting();
                    break;
                case DialogState.KeyPrompt:
                    if (SecurityKey.Length > 0) StartConnecting();
                    break;
                case DialogState.Failed:
                    if (!_canRetry)
                    {
                        Close();
                    }
                    else if (_network.IsHidden)
                    {
                        // The name may be what was wrong: ask again, with the last one (and key) filled in.
                        ShowSsidPrompt();
                    }
                    else if (_network.IsSecured)
                    {
                        // Ask for the key again, also when a saved key was refused (changed on the router).
                        _useSavedProfile = false;
                        ShowKeyPrompt();
                    }
                    else
                    {
                        StartConnecting();
                    }
                    break;
            }
        }

        private void OnCancelClick(object sender, RoutedEventArgs e)
        {
            Close();
        }

        protected override void OnClosed(EventArgs e)
        {
            // Cancel, Esc, the caption's close button: any close cancels a running attempt.
            if (_connecting)
            {
                _connecting = false;
                _wlan.CancelConnect(_network);
            }
            base.OnClosed(e);
        }

        // ---- Security key --------------------------------------------------------

        private bool HideCharacters
        {
            get { return HideCharactersBox.IsChecked == true; }
        }

        /// <summary>The key typed so far, from whichever box is showing.</summary>
        private string SecurityKey
        {
            get { return HideCharacters ? KeyPassword.Password : KeyText.Text; }
        }

        private void OnKeyChanged(object sender, RoutedEventArgs e)
        {
            UpdateOkEnabled();
        }

        private void OnSsidChanged(object sender, TextChangedEventArgs e)
        {
            UpdateOkEnabled();
        }

        private void UpdateOkEnabled()
        {
            if (_state == DialogState.SsidPrompt)
                OkButton.IsEnabled = SsidText.Text.Length > 0;
            else if (_state == DialogState.KeyPrompt)
                OkButton.IsEnabled = SecurityKey.Length > 0;
        }

        /// <summary>Swaps the password box and the plain text box, carrying the key over.</summary>
        private void OnHideCharactersChanged(object sender, RoutedEventArgs e)
        {
            if (KeyPassword == null || KeyText == null) return; // during InitializeComponent

            bool keyHadFocus = KeyPassword.IsKeyboardFocusWithin || KeyText.IsKeyboardFocusWithin;

            if (HideCharacters)
            {
                KeyPassword.Password = KeyText.Text;
                KeyText.Clear();
            }
            else
            {
                KeyText.Text = KeyPassword.Password;
                KeyPassword.Clear();
            }

            KeyPassword.Visibility = HideCharacters ? Visibility.Visible : Visibility.Collapsed;
            KeyText.Visibility = HideCharacters ? Visibility.Collapsed : Visibility.Visible;
            KeyLabel.Target = HideCharacters ? (UIElement)KeyPassword : KeyText;

            if (keyHadFocus) FocusKeyBox(selectAll: false);
        }

        private void FocusKeyBox(bool selectAll)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
            {
                if (HideCharacters)
                {
                    KeyPassword.Focus();
                    if (selectAll) KeyPassword.SelectAll();
                }
                else
                {
                    KeyText.Focus();
                    if (selectAll) KeyText.SelectAll();
                    else KeyText.CaretIndex = KeyText.Text.Length;
                }
            }));
        }

        private void FocusLater(IInputElement element)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() => element.Focus()));
        }

        // ---- Placement -----------------------------------------------------------

        /// <summary>
        /// Corrections (DIPs) to the corner position from WPF's outer window bounds:
        /// positive moves the dialog left / up. 0 = window rectangle flush with the
        /// work area's bottom-right corner.
        /// </summary>
        private const double RightOffset = 5;
        private const double BottomOffset = 5;

        /// <summary>
        /// Keeps the dialog in the corner when its size changes (SizeToContent, as the
        /// content switches between prompt, progress and error), like the original.
        /// A move without a size change (the user dragging the caption) is left alone.
        /// </summary>
        private void OnSizeChanged(object sender, SizeChangedEventArgs e)
        {
            if (_docking) Reposition(e.NewSize);
        }

        /// <summary>
        /// Puts the window's outer bounds in the bottom-right corner of the screen's
        /// work area. <paramref name="newSize"/> is the size the window is about to
        /// take (SizeChanged), when ActualWidth / ActualHeight may still be the old one.
        /// </summary>
        private void Reposition(Size? newSize = null)
        {
            double w = newSize.HasValue ? newSize.Value.Width : ActualWidth;
            double h = newSize.HasValue ? newSize.Value.Height : ActualHeight;
            if (w <= 0 || h <= 0) return;

            Rect wa = ScreenPlacement.WorkArea(this, _screen);
            Left = wa.Right - w - RightOffset;
            Top = wa.Bottom - h - BottomOffset;
        }
    }
}
