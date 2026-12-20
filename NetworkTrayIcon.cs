using System;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Threading;
using NetworkTray7.Icons;
using NetworkTray7.Models;
using NetworkTray7.Services;
using Forms = System.Windows.Forms;

namespace NetworkTray7
{
    /// <summary>
    /// The Network notification-area icon. Left click toggles the flyout,
    /// right click shows the context menu. The icon and tooltip follow the
    /// connection status and the Wi-Fi state.
    /// </summary>
    public sealed class NetworkTrayIcon : IDisposable
    {
        private const int ConnectingFrames = 9;

        private readonly Forms.NotifyIcon _notifyIcon;
        private readonly WlanClient _wlan;
        private readonly NetworkStatusService _status;
        private readonly NetworkFlyout _flyout;
        private readonly DispatcherTimer _connectingTimer;
        private System.Drawing.Icon _currentIcon;
        private string _currentIconName;
        private int _connectingFrame;
        private SettingsDialog _settings;

        public NetworkTrayIcon()
        {
            _wlan = new WlanClient();
            _status = new NetworkStatusService();
            _flyout = new NetworkFlyout(_wlan, _status);

            _notifyIcon = new Forms.NotifyIcon
            {
                ContextMenu = new Forms.ContextMenu(new[]
                {
                    new Forms.MenuItem("Troubleshoot problems"),
                    new Forms.MenuItem("Open Network and Sharing Center",
                        (s, e) => ConnectionFolder.OpenNetworkAndSharingCenter()),
                    new Forms.MenuItem("-"),
                    new Forms.MenuItem("Settings...", (s, e) => ShowSettings()),
                    new Forms.MenuItem("Exit", (s, e) => Application.Current.Shutdown()),
                }),
            };
            _notifyIcon.MouseClick += OnMouseClick;

            // Connecting.1..9 frames: Wi-Fi while a connection attempt runs, Ethernet
            // while Windows identifies a wired network and there is no other connection.
            _connectingTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
            _connectingTimer.Tick += (s, e) =>
            {
                _connectingFrame = _connectingFrame % ConnectingFrames + 1;
                UpdateState();
            };

            _wlan.Changed += (s, e) => UpdateState();
            _status.Changed += (s, e) => UpdateState();
            UpdateState();
            _notifyIcon.Visible = true;
        }

        /// <summary>Sets the tray icon (Assets-relative .ico name) and tooltip (max 63 chars).</summary>
        public void SetState(string iconName, string tooltip)
        {
            if (iconName != _currentIconName)
            {
                // Load the frame matching the tray size for the current DPI (16, 20, 24, 32...).
                var icon = IconResource.CreateGdiIcon(iconName, Forms.SystemInformation.SmallIconSize);
                _notifyIcon.Icon = icon;
                if (_currentIcon != null) _currentIcon.Dispose();
                _currentIcon = icon;
                _currentIconName = iconName;
            }

            _notifyIcon.Text = tooltip.Length > 63 ? tooltip.Substring(0, 63) : tooltip;
        }

        /// <summary>
        /// Picks the icon and tooltip. Connected: Wi-Fi bars when a wireless network is
        /// connected, else Ethernet; the warning variant when no network has Internet
        /// access. Not connected: the "available" star if Wi-Fi networks are in range,
        /// "not available" with Wi-Fi adapters but nothing in range, else the red X.
        /// </summary>
        private void UpdateState()
        {
            // Which animation plays, if any: a Wi-Fi attempt wins over wired identification,
            // which only animates while nothing else is connected.
            string animation = _wlan.IsConnecting ? "Tray/Wireless.Connecting."
                : _status.IsIdentifyingWired && _status.Connections.Count == 0 ? "Tray/Ethernet.Connecting."
                : null;

            if (animation != null)
            {
                if (!_connectingTimer.IsEnabled)
                {
                    _connectingFrame = 1;
                    _connectingTimer.Start();
                }
            }
            else
            {
                _connectingTimer.Stop();
            }

            var connections = _status.Connections;
            string icon;
            string tooltip;

            if (connections.Count > 0)
            {
                bool internet = connections.Any(c => c.HasInternet);
                var wireless = connections.FirstOrDefault(c => c.IsWireless);
                if (wireless != null)
                {
                    int bars = SignalBarsFor(wireless);
                    icon = internet ? "Tray/Wireless.Signal." + bars + ".ico"
                                    : "Tray/Wireless.Signal.Warning." + bars + ".ico";
                }
                else
                {
                    icon = internet ? "Tray/Ethernet.ico" : "Tray/Ethernet.Warning.ico";
                }

                var sb = new StringBuilder();
                foreach (var c in connections)
                {
                    if (sb.Length > 0) sb.Append('\n');
                    sb.Append(c.Name).Append('\n').Append(c.AccessText);
                }
                tooltip = sb.ToString();
            }
            else if (_status.IsIdentifyingWired)
            {
                icon = "Tray/Ethernet.Connecting.1.ico"; // animated below
                tooltip = "Identifying...";
            }
            else if (_wlan.Adapters.Any(a => a.Networks.Count > 0))
            {
                icon = "Tray/Wireless.Available.ico";
                tooltip = "Not connected\nConnections are available";
            }
            else
            {
                icon = _wlan.Adapters.Count > 0 ? "Tray/Wireless.NotAvailable.ico" : "Tray/Ethernet.Disconnected.ico";
                tooltip = "Not connected\nNo connections are available";
            }

            if (animation != null)
                icon = animation + _connectingFrame + ".ico";

            SetState(icon, tooltip);
        }

        /// <summary>Signal bars of the Wi-Fi network carrying the connection (5 if unknown).</summary>
        private int SignalBarsFor(ConnectionStatus connection)
        {
            foreach (var adapter in _wlan.Adapters)
            {
                if (!connection.AdapterIds.Contains(adapter.Id)) continue;
                var network = adapter.ConnectedNetwork;
                if (network != null) return network.SignalBars;
            }
            return 5;
        }

        /// <summary>Opens the settings dialog, or brings the open one to the front.</summary>
        private void ShowSettings()
        {
            if (_settings == null)
            {
                _settings = new SettingsDialog();
                _settings.Closed += (s, e) => _settings = null;
                _settings.Show();
            }
            if (_settings.WindowState == WindowState.Minimized) _settings.WindowState = WindowState.Normal;
            _settings.Activate();
        }

        /// <summary>Opens the flyout without a tray click (another launch of the app), or brings it forward.</summary>
        public void ShowFlyout()
        {
            if (_flyout.IsVisible)
                _flyout.Activate();
            else
                _flyout.ShowNearNotificationArea();
        }

        private void OnMouseClick(object sender, Forms.MouseEventArgs e)
        {
            if (e.Button != Forms.MouseButtons.Left) return;

            if (_flyout.IsVisible)
                _flyout.HideFlyout();
            else if (!_flyout.WasJustHidden) // this click is what deactivated it
                _flyout.ShowNearTray();
        }

        public void Dispose()
        {
            _connectingTimer.Stop();
            if (_settings != null) _settings.Close();
            _notifyIcon.Visible = false;
            _notifyIcon.Dispose();
            if (_currentIcon != null) _currentIcon.Dispose();
            _flyout.Destroy();
            _status.Dispose();
            _wlan.Dispose();
        }
    }
}
