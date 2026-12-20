using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using NetworkTray7.Services;

namespace NetworkTray7.Models
{
    /// <summary>A wireless adapter: one expandable section of the flyout list.</summary>
    public class WirelessAdapter : INotifyPropertyChanged
    {
        private readonly WlanClient _client;
        private readonly ObservableCollection<WirelessNetwork> _networks = new ObservableCollection<WirelessNetwork>();
        private string _name;
        private bool _isRadioOn = true;

        internal WirelessAdapter(WlanClient client, Guid id, string name)
        {
            _client = client;
            Id = id;
            _name = name;
            IsExpanded = true;
            Networks = new ReadOnlyObservableCollection<WirelessNetwork>(_networks);
        }

        public event PropertyChangedEventHandler PropertyChanged;

        /// <summary>The WLAN interface GUID (also the network adapter's ID).</summary>
        public Guid Id { get; private set; }

        /// <summary>Connection name, e.g. "Wireless Network Connection".</summary>
        public string Name
        {
            get { return _name; }
            internal set
            {
                if (_name == value) return;
                _name = value;
                OnPropertyChanged("Name");
            }
        }

        /// <summary>Whether the section is open. Bound two-way to the expander.</summary>
        public bool IsExpanded { get; set; }

        /// <summary>False when the radio is off (switch, airplane mode).</summary>
        public bool IsRadioOn
        {
            get { return _isRadioOn; }
            internal set
            {
                if (_isRadioOn == value) return;
                _isRadioOn = value;
                OnPropertyChanged("IsRadioOn");
                OnPropertyChanged("StatusText");
            }
        }

        /// <summary>Shown instead of the list when it is empty; null when there are networks.</summary>
        public string StatusText
        {
            get
            {
                if (!IsRadioOn) return "Wireless is turned off";
                return _networks.Count == 0 ? "No networks are available" : null;
            }
        }

        public ReadOnlyObservableCollection<WirelessNetwork> Networks { get; private set; }

        /// <summary>The network the adapter is connected to, or null.</summary>
        public WirelessNetwork ConnectedNetwork
        {
            get { return _networks.FirstOrDefault(n => n.IsConnected); }
        }

        /// <summary>Disconnects the adapter from its network.</summary>
        public void Disconnect()
        {
            _client.Disconnect(this);
        }

        /// <summary>
        /// Brings the list in line with a scan: updates networks still there, adds new
        /// ones, drops the rest, and sorts connected first, then by signal and name.
        /// </summary>
        internal void UpdateNetworks(IEnumerable<WirelessNetworkInfo> infos)
        {
            var byKey = new Dictionary<string, WirelessNetworkInfo>();
            foreach (var info in infos) byKey[info.Key] = info;

            for (int i = _networks.Count - 1; i >= 0; i--)
                if (!byKey.ContainsKey(_networks[i].Key))
                    _networks.RemoveAt(i);

            foreach (var info in byKey.Values)
            {
                var existing = _networks.FirstOrDefault(n => n.Key == info.Key);
                if (existing != null)
                {
                    existing.Update(info);
                }
                else
                {
                    var network = new WirelessNetwork(info) { Adapter = this };
                    _networks.Add(network);
                }
            }

            var sorted = _networks
                .OrderByDescending(n => n.IsConnected)
                .ThenBy(n => n.IsHidden) // "Other Network" entries go last, as on Windows 7
                .ThenByDescending(n => n.SignalBars)
                .ThenBy(n => n.DisplayName, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
            for (int i = 0; i < sorted.Count; i++)
            {
                int from = _networks.IndexOf(sorted[i]);
                if (from != i) _networks.Move(from, i);
            }

            OnPropertyChanged("StatusText");
        }

        private void OnPropertyChanged(string name)
        {
            var handler = PropertyChanged;
            if (handler != null) handler(this, new PropertyChangedEventArgs(name));
        }
    }
}
