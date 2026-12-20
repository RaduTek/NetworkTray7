using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using NetworkTray7.Controls;
using NetworkTray7.Models;
using NetworkTray7.Services;
using Forms = System.Windows.Forms;

namespace NetworkTray7
{
    public partial class NetworkFlyout : FlyoutWindow
    {
        /// <summary>Flyout height when there is a Wi-Fi list to scroll.</summary>
        private const double WirelessHeight = 380;

        private readonly WlanClient _wlan;
        private readonly NetworkStatusService _status;

        public NetworkFlyout(WlanClient wlan, NetworkStatusService status)
        {
            InitializeComponent();
            _wlan = wlan;
            _status = status;

            AdapterList.ItemsSource = wlan.Adapters;
            ConnectionList.ItemsSource = status.Connections;

            wlan.Changed += (s, e) => UpdateLayoutForAdapters();
            status.Changed += (s, e) => UpdateHeader();
            UpdateLayoutForAdapters();

            // Each time the flyout opens: back to the top of the list, and a fresh scan
            // (results arrive as notifications).
            IsVisibleChanged += (s, e) =>
            {
                if (!IsVisible) return;
                BodyScroller.ScrollToTop();
                _wlan.Scan();
            };
        }

        /// <summary>
        /// Without Wi-Fi adapters the flyout only needs the connection rows, so it
        /// shrinks to its content; with them it keeps a fixed height and the list
        /// scrolls. Either way FlyoutWindow keeps the bottom edge at the taskbar.
        /// </summary>
        private void UpdateLayoutForAdapters()
        {
            bool hasWireless = _wlan.Adapters.Count > 0;
            AdapterList.Visibility = hasWireless ? Visibility.Visible : Visibility.Collapsed;

            if (hasWireless)
            {
                SizeToContent = SizeToContent.Manual;
                Height = WirelessHeight;
            }
            else
            {
                SizeToContent = SizeToContent.Height;
            }

            UpdateHeader(); // "Connections are available" depends on the Wi-Fi list
        }

        /// <summary>"Currently connected to:" with the rows, or "Not connected" and why.</summary>
        private void UpdateHeader()
        {
            bool connected = _status.Connections.Count > 0;
            HeaderText.Text = connected ? "Currently connected to:" : "Not connected";
            ConnectionList.Visibility = connected ? Visibility.Visible : Visibility.Collapsed;
            NotConnectedRow.Visibility = connected ? Visibility.Collapsed : Visibility.Visible;

            // Same icons as the tray: the "available" star with Wi-Fi networks in range,
            // "not available" with Wi-Fi adapters but nothing in range, else Ethernet's red X.
            bool available = _wlan.Adapters.Any(a => a.Networks.Count > 0);
            NotConnectedText.Text = available ? "Connections are available" : "No connections are available";
            NotConnectedIcon.Source = available ? "Tray/Wireless.Available.ico"
                : _wlan.Adapters.Count > 0 ? "Tray/Wireless.NotAvailable.ico"
                : "Tray/Ethernet.Disconnected.ico";
        }

        private void OnNetworkCenterClick(object sender, RoutedEventArgs e)
        {
            HideFlyout();
            ConnectionFolder.OpenNetworkAndSharingCenter();
        }

        private void OnRefreshClick(object sender, RoutedEventArgs e)
        {
            _wlan.Scan();
            _wlan.Refresh();
            _status.Refresh();
        }

        /// <summary>The selected item's Connect / Disconnect button.</summary>
        private void OnConnectButtonClick(object sender, RoutedEventArgs e)
        {
            var network = ((FrameworkElement)sender).DataContext as WirelessNetwork;
            if (network == null || network.Adapter == null) return;

            if (network.IsConnected)
                network.Adapter.Disconnect();
            else
                ShowConnectDialog(network);
        }

        // ---- Network context menu --------------------------------------------------

        private static WirelessNetwork MenuNetwork(object sender)
        {
            var network = ((FrameworkElement)sender).DataContext as WirelessNetwork;
            return network != null && network.Adapter != null ? network : null;
        }

        private void OnMenuConnect(object sender, RoutedEventArgs e)
        {
            var network = MenuNetwork(sender);
            if (network != null && !network.IsConnected) ShowConnectDialog(network);
        }

        /// <summary>Windows' "&lt;connection&gt; Status" window for the network's adapter.</summary>
        private void OnMenuStatus(object sender, RoutedEventArgs e)
        {
            var network = MenuNetwork(sender);
            if (network == null) return;
            HideFlyout();
            ConnectionFolder.ShowStatus(network.Adapter.Name);
        }

        /// <summary>Windows' "Wireless Network Properties" for the saved profile.</summary>
        private void OnMenuProperties(object sender, RoutedEventArgs e)
        {
            var network = MenuNetwork(sender);
            if (network == null) return;
            HideFlyout();
            _wlan.ShowProperties(network);
        }

        /// <summary>Deletes the saved profile; the flyout stays open and the row updates.</summary>
        private void OnMenuForget(object sender, RoutedEventArgs e)
        {
            var network = MenuNetwork(sender);
            if (network != null) _wlan.Forget(network);
        }

        private ConnectDialog _connectDialog;

        /// <summary>
        /// Hides the flyout and opens the "Connect to a Network" dialog for the network,
        /// on the flyout's screen. Replaces a dialog that is already open.
        /// </summary>
        private void ShowConnectDialog(WirelessNetwork network)
        {
            var screen = Forms.Screen.FromHandle(new WindowInteropHelper(this).Handle);

            if (_connectDialog != null) _connectDialog.Close();
            HideFlyout();

            var dialog = new ConnectDialog(network, _wlan, screen);
            dialog.Closed += (s, e) => { if (_connectDialog == s) _connectDialog = null; };
            _connectDialog = dialog;
            dialog.ShowDocked();
        }

        /// <summary>Double-clicking a network connects to it; it never disconnects.</summary>
        private void OnNetworkItemDoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton != MouseButton.Left) return;

            var item = (ListBoxItem)sender;

            // Fast clicks on the item's own button or checkbox are theirs, not the item's
            // (e.g. two clicks on Disconnect must not reconnect).
            if (IsWithinButton(e.OriginalSource as DependencyObject, item)) return;

            var network = item.DataContext as WirelessNetwork;
            if (network == null || network.Adapter == null || network.IsConnected) return;

            e.Handled = true;
            ShowConnectDialog(network);
        }

        /// <summary>
        /// Hides a scroll bar left showing with nothing to scroll. When the content
        /// shrinks (e.g. selecting another network: the new row's details open before
        /// the old row's close, so the list overflows for a moment), the ScrollViewer is
        /// re-measured only at its child's request, and then it lets an Auto scroll bar
        /// appear but never disappear. Measuring it again from outside lets it hide.
        /// </summary>
        private void OnListScrollChanged(object sender, ScrollChangedEventArgs e)
        {
            var scroller = (ScrollViewer)sender;
            if (e.OriginalSource != scroller) return;
            if (scroller.ComputedVerticalScrollBarVisibility == Visibility.Visible &&
                scroller.ExtentHeight <= scroller.ViewportHeight)
                scroller.InvalidateMeasure();
        }

        /// <summary>
        /// Panning past the end of the list would otherwise make Windows bounce
        /// the whole flyout window; the list just stops at its ends instead.
        /// </summary>
        private void OnListBoundaryFeedback(object sender, ManipulationBoundaryFeedbackEventArgs e)
        {
            e.Handled = true;
        }

        /// <summary>True if <paramref name="element"/> is inside a button or checkbox within <paramref name="container"/>.</summary>
        private static bool IsWithinButton(DependencyObject element, DependencyObject container)
        {
            while (element != null && element != container)
            {
                if (element is ButtonBase) return true;
                element = element is Visual || element is System.Windows.Media.Media3D.Visual3D
                    ? VisualTreeHelper.GetParent(element)
                    : LogicalTreeHelper.GetParent(element);
            }
            return false;
        }
    }
}
