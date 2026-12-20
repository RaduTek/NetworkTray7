using System;
using System.ComponentModel;
using NetworkTray7.Interop;

namespace NetworkTray7.Models
{
    /// <summary>
    /// A wireless network seen by an adapter, as shown in the flyout list. One object
    /// per SSID and security type; refreshes update it in place so the list keeps
    /// its selection.
    /// </summary>
    public class WirelessNetwork : INotifyPropertyChanged
    {
        private int _signalBars;
        private bool _isConnected;
        private bool _hasProfile;
        private string _profileName;
        private bool _connectAutomatically = true;

        internal WirelessNetwork(WirelessNetworkInfo info)
        {
            Key = info.Key;
            Ssid = info.Ssid;
            SsidBytes = info.SsidBytes;
            IsHidden = info.IsHidden;
            IsSecured = info.IsSecured;
            AuthAlgorithm = info.AuthAlgorithm;
            CipherAlgorithm = info.CipherAlgorithm;
            Update(info);
        }

        public event PropertyChangedEventHandler PropertyChanged;

        /// <summary>The adapter that sees this network (set when added to it).</summary>
        public WirelessAdapter Adapter { get; internal set; }

        /// <summary>Identity within an adapter: SSID bytes and security type.</summary>
        internal string Key { get; private set; }

        /// <summary>The network's name; null for a hidden network.</summary>
        public string Ssid { get; private set; }

        internal byte[] SsidBytes { get; private set; }

        /// <summary>
        /// A network that doesn't broadcast its name: listed as "Other Network", and
        /// connecting asks for the name first. One entry stands for all hidden networks
        /// of its security type.
        /// </summary>
        public bool IsHidden { get; private set; }

        /// <summary>The name shown in the list.</summary>
        public string DisplayName
        {
            get { return IsHidden ? "Other Network" : Ssid; }
        }

        public bool IsSecured { get; private set; }

        /// <summary>DOT11_AUTH_ALGORITHM of the network.</summary>
        internal int AuthAlgorithm { get; private set; }

        /// <summary>DOT11_CIPHER_ALGORITHM of the network.</summary>
        internal int CipherAlgorithm { get; private set; }

        /// <summary>Open (unsecured) networks get the warning shield.</summary>
        public bool IsOpen
        {
            get { return !IsSecured; }
        }

        /// <summary>WPA/WPA2-Enterprise: needs 802.1X sign-in, which the tray cannot set up.</summary>
        public bool RequiresOneX
        {
            get { return AuthAlgorithm == WlanApi.AUTH_WPA || AuthAlgorithm == WlanApi.AUTH_RSNA; }
        }

        /// <summary>Signal strength in bars, 0..5.</summary>
        public int SignalBars
        {
            get { return _signalBars; }
            private set
            {
                if (_signalBars == value) return;
                _signalBars = value;
                OnPropertyChanged("SignalBars");
                OnPropertyChanged("SignalIcon");
                OnPropertyChanged("ToolTip");
            }
        }

        /// <summary>True while the adapter is connected to this network.</summary>
        public bool IsConnected
        {
            get { return _isConnected; }
            private set
            {
                if (_isConnected == value) return;
                _isConnected = value;
                OnPropertyChanged("IsConnected");
                OnPropertyChanged("IsDisconnected");
            }
        }

        /// <summary>For bindings that show something only when not connected (the "Connect" menu item).</summary>
        public bool IsDisconnected
        {
            get { return !_isConnected; }
        }

        /// <summary>True if Windows has a saved profile (and so the key) for this network.</summary>
        public bool HasProfile
        {
            get { return _hasProfile; }
            private set
            {
                if (_hasProfile == value) return;
                _hasProfile = value;
                OnPropertyChanged("HasProfile");
            }
        }

        /// <summary>Name of the saved profile, or null.</summary>
        public string ProfileName
        {
            get { return _profileName; }
            private set { _profileName = value; }
        }

        /// <summary>The "Connect automatically" option shown under a selected network.</summary>
        public bool ConnectAutomatically
        {
            get { return _connectAutomatically; }
            set
            {
                if (_connectAutomatically == value) return;
                _connectAutomatically = value;
                OnPropertyChanged("ConnectAutomatically");
            }
        }

        /// <summary>Assets icon for the signal strength.</summary>
        public string SignalIcon
        {
            get { return "Wireless Signal " + SignalBars + ".ico"; }
        }

        public string ToolTip
        {
            get
            {
                return "Name: " + DisplayName + "\nSignal Strength: " + SignalText +
                       "\nSecurity Type: " + SecurityText;
            }
        }

        public string SecurityText
        {
            get
            {
                if (!IsSecured) return "Unsecured";
                switch (AuthAlgorithm)
                {
                    case WlanApi.AUTH_RSNA_PSK: return "WPA2-PSK";
                    case WlanApi.AUTH_WPA_PSK: return "WPA-PSK";
                    case WlanApi.AUTH_RSNA: return "WPA2-Enterprise";
                    case WlanApi.AUTH_WPA: return "WPA-Enterprise";
                    default: return "WEP";
                }
            }
        }

        private string SignalText
        {
            get
            {
                switch (SignalBars)
                {
                    case 5: return "Excellent";
                    case 4: return "Very good";
                    case 3: return "Good";
                    case 2: return "Low";
                    default: return "Very low";
                }
            }
        }

        /// <summary>Takes the latest scan data for this network.</summary>
        internal void Update(WirelessNetworkInfo info)
        {
            SignalBars = info.SignalBars;
            IsConnected = info.IsConnected;
            ProfileName = info.ProfileName;

            // Read the profile's connection mode only when the profile first shows up,
            // so a refresh never overrides what the user ticked in the list.
            if (info.HasProfile && !HasProfile && info.ConnectAutomatically.HasValue)
                ConnectAutomatically = info.ConnectAutomatically.Value;
            HasProfile = info.HasProfile;
        }

        private void OnPropertyChanged(string name)
        {
            var handler = PropertyChanged;
            if (handler != null) handler(this, new PropertyChangedEventArgs(name));
        }
    }

    /// <summary>One network from a scan, already merged per SSID and security type.</summary>
    internal sealed class WirelessNetworkInfo
    {
        public string Key;
        public string Ssid;
        public byte[] SsidBytes;
        public bool IsHidden;
        public bool IsSecured;
        public int AuthAlgorithm;
        public int CipherAlgorithm;
        public int SignalBars;
        public bool IsConnected;
        public bool HasProfile;
        public string ProfileName;
        /// <summary>The saved profile's connection mode (auto), if it could be read.</summary>
        public bool? ConnectAutomatically;
    }
}
