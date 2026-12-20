using System;
using System.Collections.Generic;
using System.ComponentModel;
using NetworkTray7.Interop;

namespace NetworkTray7.Models
{
    /// <summary>
    /// A connected network as Windows' Network List Manager sees it: one header row
    /// in the flyout. Ethernet and Wi-Fi on different networks give two rows.
    /// </summary>
    public class ConnectionStatus : INotifyPropertyChanged
    {
        private string _name;
        private int _category;
        private int _connectivity;
        private bool _isWireless;
        private IList<Guid> _adapterIds = new Guid[0];

        internal ConnectionStatus(Guid networkId)
        {
            NetworkId = networkId;
        }

        public event PropertyChangedEventHandler PropertyChanged;

        public Guid NetworkId { get; private set; }

        /// <summary>Network name, e.g. "HomeNetwork" or "Unidentified network".</summary>
        public string Name
        {
            get { return _name; }
            private set { if (_name != value) { _name = value; OnPropertyChanged("Name"); } }
        }

        /// <summary>Home.ico / Workplace.ico / Public.ico, from the network category.</summary>
        public string PlaceIcon
        {
            get
            {
                switch (_category)
                {
                    case NlmConstants.NLM_NETWORK_CATEGORY_PRIVATE: return "Home.ico";
                    case NlmConstants.NLM_NETWORK_CATEGORY_DOMAIN_AUTHENTICATED: return "Workplace.ico";
                    default: return "Public.ico";
                }
            }
        }

        public bool HasInternet
        {
            get
            {
                return (_connectivity & (NlmConstants.NLM_CONNECTIVITY_IPV4_INTERNET |
                                         NlmConstants.NLM_CONNECTIVITY_IPV6_INTERNET)) != 0;
            }
        }

        public string AccessText
        {
            get
            {
                if (HasInternet) return "Internet access";
                const int local = NlmConstants.NLM_CONNECTIVITY_IPV4_SUBNET | NlmConstants.NLM_CONNECTIVITY_IPV4_LOCALNETWORK |
                                  NlmConstants.NLM_CONNECTIVITY_IPV6_SUBNET | NlmConstants.NLM_CONNECTIVITY_IPV6_LOCALNETWORK;
                return (_connectivity & local) != 0 ? "No Internet access" : "No network access";
            }
        }

        /// <summary>True if a wireless adapter carries this network.</summary>
        public bool IsWireless
        {
            get { return _isWireless; }
        }

        /// <summary>The adapters connected to this network.</summary>
        public IList<Guid> AdapterIds
        {
            get { return _adapterIds; }
        }

        internal void Update(string name, int category, int connectivity, bool isWireless, IList<Guid> adapterIds)
        {
            Name = name;
            _isWireless = isWireless;
            _adapterIds = adapterIds;

            if (_category != category)
            {
                _category = category;
                OnPropertyChanged("PlaceIcon");
            }
            if (_connectivity != connectivity)
            {
                _connectivity = connectivity;
                OnPropertyChanged("HasInternet");
                OnPropertyChanged("AccessText");
            }
        }

        private void OnPropertyChanged(string name)
        {
            var handler = PropertyChanged;
            if (handler != null) handler(this, new PropertyChangedEventArgs(name));
        }
    }
}
