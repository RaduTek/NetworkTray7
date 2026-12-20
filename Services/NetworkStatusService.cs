using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Threading;
using System.Windows.Threading;
using Microsoft.Win32;
using NetworkTray7.Interop;
using NetworkTray7.Models;

namespace NetworkTray7.Services
{
    /// <summary>
    /// The networks the computer is connected to, over any adapter (Ethernet or Wi-Fi),
    /// from the Network List Manager. Refreshes on NLM events, with address changes
    /// as a fallback.
    /// The NLM object is created and used only on the background <see cref="WorkQueue"/>
    /// (thread-pool, MTA): made on the UI thread (STA), every call from elsewhere would
    /// be marshalled back onto it. Results are applied to <see cref="Connections"/> on
    /// the UI thread.
    /// </summary>
    public sealed class NetworkStatusService : IDisposable
    {
        private readonly Dispatcher _dispatcher;
        private readonly WorkQueue _queue = new WorkQueue("Network List Manager");
        private readonly ObservableCollection<ConnectionStatus> _connections = new ObservableCollection<ConnectionStatus>();
        private readonly DispatcherTimer _refreshTimer;

        // Worker-side state.
        private INetworkListManager _nlm;
        private readonly List<KeyValuePair<IConnectionPoint, int>> _advised = new List<KeyValuePair<IConnectionPoint, int>>();

        private int _refreshQueued;
        private bool _disposed;

        public NetworkStatusService()
        {
            _dispatcher = Dispatcher.CurrentDispatcher;
            Connections = new ReadOnlyObservableCollection<ConnectionStatus>(_connections);

            // At most one refresh per 300 ms however many events arrive.
            _refreshTimer = new DispatcherTimer(DispatcherPriority.Background, _dispatcher)
            {
                Interval = TimeSpan.FromMilliseconds(300)
            };
            _refreshTimer.Tick += (s, e) => { _refreshTimer.Stop(); Refresh(); };

            _queue.Enqueue(Open);
            NetworkChange.NetworkAddressChanged += OnSystemNetworkChange;
            NetworkChange.NetworkAvailabilityChanged += OnSystemNetworkChange;
            Refresh();
        }

        /// <summary>Raised on the UI thread after the connections were refreshed.</summary>
        public event EventHandler Changed;

        /// <summary>Connected networks, Internet-connected first.</summary>
        public ReadOnlyObservableCollection<ConnectionStatus> Connections { get; private set; }

        /// <summary>
        /// True while Windows is identifying a wired network: a cable is connected
        /// (adapter up) but no network is reported for it yet.
        /// </summary>
        public bool IsIdentifyingWired { get; private set; }

        /// <summary>Re-reads the connections in the background.</summary>
        public void Refresh()
        {
            if (_disposed || Interlocked.Exchange(ref _refreshQueued, 1) == 1) return;
            _queue.Enqueue(() =>
            {
                Interlocked.Exchange(ref _refreshQueued, 0);
                var snapshot = ReadStatus();
                _dispatcher.BeginInvoke(new Action(() => Apply(snapshot)));
            });
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _refreshTimer.Stop();
            NetworkChange.NetworkAddressChanged -= OnSystemNetworkChange;
            NetworkChange.NetworkAvailabilityChanged -= OnSystemNetworkChange;

            _queue.Enqueue(() =>
            {
                foreach (var advised in _advised)
                {
                    try { advised.Key.Unadvise(advised.Value); }
                    catch (COMException) { }
                }
                _advised.Clear();
                _nlm = null;
            });
            _queue.Drain(TimeSpan.FromSeconds(3));
        }

        // ---- UI thread ----------------------------------------------------------------

        private void Apply(StatusSnapshot read)
        {
            if (_disposed) return;
            IsIdentifyingWired = read.IsIdentifyingWired;
            var snapshot = read.Connections;

            for (int i = _connections.Count - 1; i >= 0; i--)
                if (!snapshot.Any(c => c.NetworkId == _connections[i].NetworkId))
                    _connections.RemoveAt(i);

            foreach (var c in snapshot)
            {
                var status = _connections.FirstOrDefault(s => s.NetworkId == c.NetworkId);
                if (status == null)
                {
                    status = new ConnectionStatus(c.NetworkId);
                    _connections.Add(status);
                }
                status.Update(c.Name, c.Category, c.Connectivity, c.IsWireless, c.AdapterIds);
            }

            // Internet first, then wireless, then by name; stable across refreshes.
            var sorted = _connections
                .OrderByDescending(s => s.HasInternet)
                .ThenByDescending(s => s.IsWireless)
                .ThenBy(s => s.Name, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
            for (int i = 0; i < sorted.Count; i++)
            {
                int from = _connections.IndexOf(sorted[i]);
                if (from != i) _connections.Move(from, i);
            }

            var handler = Changed;
            if (handler != null) handler(this, EventArgs.Empty);
        }

        private void ScheduleRefresh()
        {
            if (!_disposed && !_refreshTimer.IsEnabled) _refreshTimer.Start();
        }

        /// <summary>Any thread: coalesce into one refresh.</summary>
        private void ScheduleRefreshFromAnyThread()
        {
            _dispatcher.BeginInvoke(new Action(ScheduleRefresh));
        }

        private void OnSystemNetworkChange(object sender, EventArgs e)
        {
            ScheduleRefreshFromAnyThread();
        }

        // ---- Worker (WorkQueue, MTA) -----------------------------------------------

        private void Open()
        {
            try
            {
                _nlm = (INetworkListManager)Activator.CreateInstance(
                    Type.GetTypeFromCLSID(NlmConstants.CLSID_NetworkListManager));
            }
            catch (COMException ex)
            {
                ErrorLog.Write("Network List Manager unavailable", ex);
                return; // no rows: the flyout shows "Not connected"
            }

            // Without events the address-change fallback still refreshes.
            var sink = new EventSink(this);
            try
            {
                Advise(typeof(INetworkEvents).GUID, sink);
                Advise(typeof(INetworkConnectionEvents).GUID, sink);
            }
            catch (Exception ex)
            {
                if (!(ex is COMException) && !(ex is InvalidCastException)) throw;
                ErrorLog.Write("Network List Manager events", ex);
            }
        }

        private void Advise(Guid iid, object sink)
        {
            IConnectionPoint point;
            ((IConnectionPointContainer)_nlm).FindConnectionPoint(ref iid, out point);
            int cookie;
            point.Advise(sink, out cookie);
            _advised.Add(new KeyValuePair<IConnectionPoint, int>(point, cookie));
        }

        private StatusSnapshot ReadStatus()
        {
            var nics = NetworkInterface.GetAllNetworkInterfaces();
            var connections = ReadConnections(nics);

            // A wired adapter that is up but not yet behind any network NLM reports is
            // still being identified. Adapters NLA ignores (endpoint devices such as
            // VMware host adapters) never get a network, so they don't count.
            var identified = new HashSet<string>(
                connections.SelectMany(c => c.AdapterIds).Select(id => id.ToString("B")),
                StringComparer.OrdinalIgnoreCase);
            var ignored = AdaptersIgnoredByNla();
            bool identifying = _nlm != null && nics.Any(nic =>
                IsWired(nic) &&
                nic.OperationalStatus == OperationalStatus.Up &&
                !identified.Contains(nic.Id) &&
                !ignored.Contains(nic.Id));

            return new StatusSnapshot { Connections = connections, IsIdentifyingWired = identifying };
        }

        private static bool IsWired(NetworkInterface nic)
        {
            switch (nic.NetworkInterfaceType)
            {
                case NetworkInterfaceType.Ethernet:
                case NetworkInterfaceType.Ethernet3Megabit:
                case NetworkInterfaceType.FastEthernetT:
                case NetworkInterfaceType.FastEthernetFx:
                case NetworkInterfaceType.GigabitEthernet:
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>
        /// Adapter IDs whose driver marks them as endpoint devices (*NdisDeviceType = 1),
        /// which network location awareness skips, from the network adapter class key.
        /// </summary>
        private static HashSet<string> AdaptersIgnoredByNla()
        {
            var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            const string classKey = @"SYSTEM\CurrentControlSet\Control\Class\{4D36E972-E325-11CE-BFC1-08002BE10318}";
            try
            {
                using (var adapters = Registry.LocalMachine.OpenSubKey(classKey))
                {
                    if (adapters == null) return result;
                    foreach (var name in adapters.GetSubKeyNames())
                    {
                        RegistryKey adapter;
                        try { adapter = adapters.OpenSubKey(name); }
                        catch (System.Security.SecurityException) { continue; } // e.g. "Properties"
                        if (adapter == null) continue;
                        using (adapter)
                        {
                            var id = adapter.GetValue("NetCfgInstanceId") as string;
                            var type = adapter.GetValue("*NdisDeviceType");
                            if (id != null && type != null && Convert.ToInt32(type) == 1)
                                result.Add(id);
                        }
                    }
                }
            }
            catch (System.Security.SecurityException) { }
            catch (UnauthorizedAccessException) { }
            return result;
        }

        private List<Snapshot> ReadConnections(NetworkInterface[] nics)
        {
            var result = new List<Snapshot>();
            if (_nlm == null) return result;

            var wireless = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var nic in nics)
                if (nic.NetworkInterfaceType == NetworkInterfaceType.Wireless80211)
                    wireless.Add(nic.Id);

            try
            {
                foreach (var network in Enumerate(_nlm.GetNetworks(NlmConstants.NLM_ENUM_NETWORK_CONNECTED)))
                {
                    var adapterIds = new List<Guid>();
                    foreach (var connection in Enumerate(network.GetNetworkConnections()))
                        adapterIds.Add(connection.GetAdapterId());

                    result.Add(new Snapshot
                    {
                        NetworkId = network.GetNetworkId(),
                        Name = network.GetName(),
                        Category = network.GetCategory(),
                        Connectivity = network.GetConnectivity(),
                        IsWireless = adapterIds.Any(id => wireless.Contains(id.ToString("B"))),
                        AdapterIds = adapterIds
                    });
                }
            }
            catch (COMException ex)
            {
                // Networks can disappear mid-enumeration; the next event refreshes again.
                ErrorLog.Write("Network List Manager enumeration", ex);
            }
            return result;
        }

        private static IEnumerable<INetwork> Enumerate(IEnumNetworks e)
        {
            INetwork item;
            uint fetched;
            while (e.Next(1, out item, out fetched) == 0 && fetched == 1)
                yield return item;
        }

        private static IEnumerable<INetworkConnection> Enumerate(IEnumNetworkConnections e)
        {
            INetworkConnection item;
            uint fetched;
            while (e.Next(1, out item, out fetched) == 0 && fetched == 1)
                yield return item;
        }

        private sealed class StatusSnapshot
        {
            public List<Snapshot> Connections;
            public bool IsIdentifyingWired;
        }

        private sealed class Snapshot
        {
            public Guid NetworkId;
            public string Name;
            public int Category;
            public int Connectivity;
            public bool IsWireless;
            public List<Guid> AdapterIds;
        }

        /// <summary>NLM event sink (called on COM threads); every event just schedules a refresh.</summary>
        [ComVisible(true)]
        [ClassInterface(ClassInterfaceType.None)]
        public sealed class EventSink : INetworkEvents, INetworkConnectionEvents
        {
            private readonly NetworkStatusService _owner;

            internal EventSink(NetworkStatusService owner)
            {
                _owner = owner;
            }

            public void NetworkAdded(Guid networkId) { _owner.ScheduleRefreshFromAnyThread(); }
            public void NetworkDeleted(Guid networkId) { _owner.ScheduleRefreshFromAnyThread(); }
            public void NetworkConnectivityChanged(Guid networkId, int connectivity) { _owner.ScheduleRefreshFromAnyThread(); }
            public void NetworkPropertyChanged(Guid networkId, int flags) { _owner.ScheduleRefreshFromAnyThread(); }
            public void NetworkConnectionConnectivityChanged(Guid connectionId, int connectivity) { _owner.ScheduleRefreshFromAnyThread(); }
            public void NetworkConnectionPropertyChanged(Guid connectionId, int flags) { _owner.ScheduleRefreshFromAnyThread(); }
        }
    }
}
