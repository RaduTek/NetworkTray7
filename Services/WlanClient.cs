using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Threading;
using NetworkTray7.Interop;
using NetworkTray7.Models;

namespace NetworkTray7.Services
{
    /// <summary>
    /// The machine's Wi-Fi adapters and the networks they see, kept current from
    /// Native Wi-Fi notifications, plus connect / disconnect.
    /// The public members and the model objects belong to the UI thread. Every
    /// wlanapi call runs on a background <see cref="WorkQueue"/> (several of them
    /// block, some for seconds), and the results are applied on the dispatcher.
    /// With no WLAN service (or no wlanapi.dll) it simply has no adapters.
    /// </summary>
    public sealed class WlanClient : IDisposable
    {
        /// <summary>How long to wait for the connection result before giving up.</summary>
        private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(60);

        /// <summary>WLAN reason codes that mean the key is wrong or malformed.</summary>
        private static readonly uint[] BadKeyReasons =
        {
            0x40003, // invalid key length
            0x40004, // invalid PSK length
            0x40017, // key material contains invalid character
            0x48012, // entered key is not in a valid format
            0x48014, // PSK mismatch suspected
        };

        private readonly Dispatcher _dispatcher;
        private readonly WorkQueue _queue = new WorkQueue("WLAN");
        private readonly ObservableCollection<WirelessAdapter> _adapters = new ObservableCollection<WirelessAdapter>();
        private readonly Dictionary<Guid, PendingConnection> _pending = new Dictionary<Guid, PendingConnection>();
        private readonly DispatcherTimer _refreshTimer;
        private readonly WlanApi.WlanNotificationCallback _callback; // kept alive while registered

        // Worker-side state (touched only by queued work).
        private readonly Dictionary<string, bool?> _connectionModeCache = new Dictionary<string, bool?>();
        private IntPtr _handle;

        private int _refreshQueued; // 1 while a refresh is waiting in the queue
        private bool _disposed;

        public WlanClient()
        {
            _dispatcher = Dispatcher.CurrentDispatcher;
            Adapters = new ReadOnlyObservableCollection<WirelessAdapter>(_adapters);
            _callback = OnNotification;

            // Notifications come in bursts (scan results, signal, state): refresh at most
            // every 300 ms. The timer is not restarted by each notification, so a steady
            // stream still refreshes.
            _refreshTimer = new DispatcherTimer(DispatcherPriority.Background, _dispatcher)
            {
                Interval = TimeSpan.FromMilliseconds(300)
            };
            _refreshTimer.Tick += (s, e) => { _refreshTimer.Stop(); Refresh(); };

            _queue.Enqueue(Open);
            Refresh();
        }

        /// <summary>Raised on the UI thread after the adapters or networks changed, or a connection attempt started or ended.</summary>
        public event EventHandler Changed;

        /// <summary>The Wi-Fi adapters, in WLAN enumeration order.</summary>
        public ReadOnlyObservableCollection<WirelessAdapter> Adapters { get; private set; }

        /// <summary>True while a connection attempt started here is in progress.</summary>
        public bool IsConnecting
        {
            get { return _pending.Count > 0; }
        }

        /// <summary>Asks every adapter for a fresh scan; results arrive as notifications.</summary>
        public void Scan()
        {
            var ids = _adapters.Select(a => a.Id).ToList();
            _queue.Enqueue(() =>
            {
                if (_handle == IntPtr.Zero) return;
                foreach (var id in ids)
                {
                    var iface = id;
                    WlanApi.WlanScan(_handle, ref iface, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
                }
            });
        }

        /// <summary>
        /// Starts connecting to the network. With no key, a saved profile is used as it is
        /// (with its connection mode updated); otherwise a profile is made, from the key
        /// for a secured network, replacing any saved one. <paramref name="completed"/> is
        /// called later on the UI thread with null (connected) or the error to show,
        /// unless the attempt is cancelled with <see cref="CancelConnect"/>.
        /// A hidden network ("Other Network") needs <paramref name="hiddenSsid"/>, the
        /// name the user typed; its profile is marked as not broadcast.
        /// </summary>
        public void Connect(WirelessNetwork network, string key, Action<string> completed, string hiddenSsid = null)
        {
            if (_disposed || network.Adapter == null)
            {
                Post(() => completed("Wireless networking isn't available."));
                return;
            }

            var iface = network.Adapter.Id;
            CancelPending(iface, disconnect: false);

            string ssid = network.IsHidden ? hiddenSsid : network.Ssid;
            bool useSavedProfile = network.HasProfile && key == null;
            string xml = null;
            if (!useSavedProfile)
            {
                string error;
                xml = WlanProfileXml.Build(network, ssid, key ?? "", network.ConnectAutomatically, out error);
                if (xml == null)
                {
                    Post(() => completed(error));
                    return;
                }
            }

            var pending = new PendingConnection
            {
                Interface = iface,
                ProfileName = useSavedProfile ? network.ProfileName : WlanProfileXml.ProfileNameFor(ssid),
                CreatedProfile = !useSavedProfile,
                Completed = completed,
                Timer = new DispatcherTimer(DispatcherPriority.Normal, _dispatcher) { Interval = ConnectTimeout }
            };
            pending.Timer.Tick += (s, e) =>
            {
                if (!CancelPending(iface, disconnect: true)) return;
                completed("Windows didn't finish connecting to the network in time.");
                RaiseChanged();
            };
            _pending[iface] = pending;
            pending.Timer.Start();
            RaiseChanged();

            bool connectAutomatically = network.ConnectAutomatically;
            _queue.Enqueue(() =>
            {
                string error = useSavedProfile
                    ? StartSavedProfile(iface, pending.ProfileName, connectAutomatically)
                    : StartNewProfile(iface, pending.ProfileName, xml);
                if (error != null)
                    Post(() => FinishPending(pending, error));
            });
        }

        /// <summary>
        /// Stops a connection attempt started by <see cref="Connect"/> on the network's
        /// adapter: disconnects and removes a profile the attempt created. Its callback is not called.
        /// </summary>
        public void CancelConnect(WirelessNetwork network)
        {
            if (network.Adapter != null && CancelPending(network.Adapter.Id, disconnect: true))
                RaiseChanged();
        }

        public void Disconnect(WirelessAdapter adapter)
        {
            var id = adapter.Id;
            _queue.Enqueue(() =>
            {
                if (_handle != IntPtr.Zero) WlanApi.WlanDisconnect(_handle, ref id, IntPtr.Zero);
            });
        }

        /// <summary>
        /// Deletes the network's saved profile (Windows disconnects if it is in use).
        /// The profile-change notification refreshes the list.
        /// </summary>
        public void Forget(WirelessNetwork network)
        {
            if (!network.HasProfile || network.Adapter == null) return;
            var id = network.Adapter.Id;
            string profileName = network.ProfileName;
            _queue.Enqueue(() =>
            {
                if (_handle != IntPtr.Zero) WlanApi.WlanDeleteProfile(_handle, ref id, profileName, IntPtr.Zero);
            });
        }

        /// <summary>
        /// Opens Windows' "Wireless Network Properties" dialog for the network's saved
        /// profile. The dialog is modal, so it gets a thread of its own; edits come back
        /// as profile-change notifications.
        /// </summary>
        public void ShowProperties(WirelessNetwork network)
        {
            if (!network.HasProfile || network.Adapter == null) return;
            var id = network.Adapter.Id;
            string profileName = network.ProfileName;

            var thread = new Thread(() =>
            {
                try
                {
                    uint reason;
                    WlanApi.WlanUIEditProfile(WlanApi.WLAN_UI_API_VERSION, profileName, ref id, IntPtr.Zero,
                        WlanApi.WL_DISPLAY_PAGE_CONNECTION, IntPtr.Zero, out reason);
                }
                catch (Exception ex)
                {
                    ErrorLog.Write("Wireless network properties", ex);
                }
                Post(ScheduleRefresh);
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.IsBackground = true;
            thread.Start();
        }

        /// <summary>Re-reads the adapters and their networks in the background.</summary>
        public void Refresh()
        {
            if (_disposed || Interlocked.Exchange(ref _refreshQueued, 1) == 1) return;
            _queue.Enqueue(() =>
            {
                Interlocked.Exchange(ref _refreshQueued, 0);
                var snapshot = ReadAdapters();
                Post(() => Apply(snapshot));
            });
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _refreshTimer.Stop();
            foreach (var pending in _pending.Values) pending.Timer.Stop();
            _pending.Clear();

            // Closing the handle also unregisters the notification callback.
            _queue.Enqueue(() =>
            {
                if (_handle == IntPtr.Zero) return;
                WlanApi.WlanCloseHandle(_handle, IntPtr.Zero);
                _handle = IntPtr.Zero;
            });
            _queue.Drain(TimeSpan.FromSeconds(3));
        }

        // ---- UI thread ----------------------------------------------------------------

        private void Apply(List<AdapterSnapshot> snapshot)
        {
            if (_disposed) return;

            for (int i = _adapters.Count - 1; i >= 0; i--)
                if (!snapshot.Any(s => s.Id == _adapters[i].Id))
                    _adapters.RemoveAt(i);

            foreach (var s in snapshot)
            {
                var adapter = _adapters.FirstOrDefault(a => a.Id == s.Id);
                if (adapter == null)
                {
                    adapter = new WirelessAdapter(this, s.Id, s.Name);
                    _adapters.Add(adapter);
                }
                adapter.Name = s.Name;
                adapter.IsRadioOn = s.IsRadioOn;
                adapter.UpdateNetworks(s.Networks);
            }

            RaiseChanged();
        }

        private void OnConnectionResult(Guid iface, string profile, uint reason, bool attemptFailed)
        {
            PendingConnection pending;
            if (_pending.TryGetValue(iface, out pending) &&
                string.Equals(pending.ProfileName, profile, StringComparison.Ordinal))
            {
                string error = attemptFailed || reason != 0 ? ReasonText(reason) : null;
                FinishPending(pending, error);
            }
            ScheduleRefresh();
        }

        /// <summary>Ends an attempt that is still current: reports it, and drops a profile it made if it failed.</summary>
        private void FinishPending(PendingConnection pending, string error)
        {
            PendingConnection current;
            if (!_pending.TryGetValue(pending.Interface, out current) || current != pending) return;
            _pending.Remove(pending.Interface);
            pending.Timer.Stop();

            if (error != null && pending.CreatedProfile)
                DeleteProfileLater(pending.Interface, pending.ProfileName);

            pending.Completed(error);
            RaiseChanged();
        }

        private bool CancelPending(Guid iface, bool disconnect)
        {
            PendingConnection pending;
            if (!_pending.TryGetValue(iface, out pending)) return false;
            _pending.Remove(iface);
            pending.Timer.Stop();

            // Queued after the attempt's own work, so it undoes an attempt still starting.
            var id = iface;
            _queue.Enqueue(() =>
            {
                if (_handle == IntPtr.Zero) return;
                if (disconnect) WlanApi.WlanDisconnect(_handle, ref id, IntPtr.Zero);
            });
            if (pending.CreatedProfile) DeleteProfileLater(iface, pending.ProfileName);
            return true;
        }

        private void DeleteProfileLater(Guid iface, string profileName)
        {
            var id = iface;
            _queue.Enqueue(() =>
            {
                if (_handle != IntPtr.Zero) WlanApi.WlanDeleteProfile(_handle, ref id, profileName, IntPtr.Zero);
            });
        }

        private void ScheduleRefresh()
        {
            if (!_disposed && !_refreshTimer.IsEnabled) _refreshTimer.Start();
        }

        private void Post(Action action)
        {
            _dispatcher.BeginInvoke(action);
        }

        private void RaiseChanged()
        {
            var handler = Changed;
            if (handler != null) handler(this, EventArgs.Empty);
        }

        private static string ReasonText(uint reason)
        {
            if (BadKeyReasons.Contains(reason)) return WlanProfileXml.BadKeyMessage;
            return WlanApi.ReasonCodeToString(reason) ?? "Windows couldn't connect to the network.";
        }

        // ---- Notifications (WLAN thread) ------------------------------------------

        private void OnNotification(IntPtr data, IntPtr context)
        {
            // An exception escaping into wlanapi's thread would end the process.
            try
            {
                var n = (WlanApi.WLAN_NOTIFICATION_DATA)Marshal.PtrToStructure(data, typeof(WlanApi.WLAN_NOTIFICATION_DATA));

                if (n.NotificationSource == WlanApi.NOTIFICATION_SOURCE_ACM &&
                    (n.NotificationCode == WlanApi.ACM_CONNECTION_COMPLETE || n.NotificationCode == WlanApi.ACM_CONNECTION_ATTEMPT_FAIL) &&
                    n.pData != IntPtr.Zero && n.dwDataSize >= WlanApi.CONNECTION_DATA_REASON_OFFSET + 4)
                {
                    // The data is freed when the callback returns: copy what is needed now.
                    string profile = Marshal.PtrToStringUni(
                        IntPtr.Add(n.pData, WlanApi.CONNECTION_DATA_PROFILE_NAME_OFFSET), 256);
                    int nul = profile.IndexOf('\0');
                    if (nul >= 0) profile = profile.Substring(0, nul);
                    uint reason = (uint)Marshal.ReadInt32(n.pData, WlanApi.CONNECTION_DATA_REASON_OFFSET);
                    bool failed = n.NotificationCode == WlanApi.ACM_CONNECTION_ATTEMPT_FAIL;
                    var iface = n.InterfaceGuid;

                    Post(() => OnConnectionResult(iface, profile, reason, failed));
                    return;
                }

                if (n.NotificationSource == WlanApi.NOTIFICATION_SOURCE_ACM &&
                    (n.NotificationCode == WlanApi.ACM_PROFILE_CHANGE || n.NotificationCode == WlanApi.ACM_PROFILE_NAME_CHANGE))
                {
                    _queue.Enqueue(() => _connectionModeCache.Clear());
                }

                Post(ScheduleRefresh);
            }
            catch (Exception ex)
            {
                ErrorLog.Write("WLAN notification", ex);
            }
        }

        // ---- Worker (WorkQueue) ----------------------------------------------------

        private void Open()
        {
            try
            {
                uint version;
                IntPtr handle;
                if (WlanApi.WlanOpenHandle(WlanApi.ClientVersion, IntPtr.Zero, out version, out handle) != WlanApi.ERROR_SUCCESS)
                    return;
                _handle = handle;

                uint previous;
                WlanApi.WlanRegisterNotification(_handle,
                    WlanApi.NOTIFICATION_SOURCE_ACM | WlanApi.NOTIFICATION_SOURCE_MSM,
                    true, _callback, IntPtr.Zero, IntPtr.Zero, out previous);
            }
            catch (DllNotFoundException)
            {
                _handle = IntPtr.Zero; // no Native Wi-Fi on this system
            }
        }

        private string StartSavedProfile(Guid iface, string profileName, bool connectAutomatically)
        {
            if (_handle == IntPtr.Zero) return "Wireless networking isn't available.";
            UpdateConnectionMode(iface, profileName, connectAutomatically);
            return ConnectProfile(iface, profileName);
        }

        private string StartNewProfile(Guid iface, string profileName, string xml)
        {
            if (_handle == IntPtr.Zero) return "Wireless networking isn't available.";
            uint reason;
            int result = WlanApi.WlanSetProfile(_handle, ref iface, 0, xml, null, true, IntPtr.Zero, out reason);
            if (result != WlanApi.ERROR_SUCCESS)
                return reason != 0 ? ReasonText(reason) : new Win32Exception(result).Message;
            _connectionModeCache.Remove(CacheKey(iface, profileName));
            return ConnectProfile(iface, profileName);
        }

        private string ConnectProfile(Guid iface, string profileName)
        {
            var parameters = new WlanApi.WLAN_CONNECTION_PARAMETERS
            {
                wlanConnectionMode = WlanApi.CONNECTION_MODE_PROFILE,
                strProfile = profileName,
                dot11BssType = WlanApi.DOT11_BSS_TYPE_INFRASTRUCTURE
            };
            int result = WlanApi.WlanConnect(_handle, ref iface, ref parameters, IntPtr.Zero);
            return result == WlanApi.ERROR_SUCCESS ? null : new Win32Exception(result).Message;
        }

        private List<AdapterSnapshot> ReadAdapters()
        {
            var result = new List<AdapterSnapshot>();
            if (_handle == IntPtr.Zero) return result;

            // Connection names ("Wi-Fi", "Wireless Network Connection") by adapter GUID.
            var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
                names[nic.Id] = nic.Name;

            foreach (var info in EnumInterfaces())
            {
                string name;
                if (!names.TryGetValue(info.InterfaceGuid.ToString("B"), out name))
                    name = info.strInterfaceDescription;

                bool radioOn = QueryRadioOn(info.InterfaceGuid);
                result.Add(new AdapterSnapshot
                {
                    Id = info.InterfaceGuid,
                    Name = name,
                    IsRadioOn = radioOn,
                    Networks = radioOn ? GetNetworks(info.InterfaceGuid) : new List<WirelessNetworkInfo>()
                });
            }
            return result;
        }

        private List<WlanApi.WLAN_INTERFACE_INFO> EnumInterfaces()
        {
            var result = new List<WlanApi.WLAN_INTERFACE_INFO>();
            IntPtr list;
            if (WlanApi.WlanEnumInterfaces(_handle, IntPtr.Zero, out list) != WlanApi.ERROR_SUCCESS) return result;
            try
            {
                int count = Marshal.ReadInt32(list);
                int size = Marshal.SizeOf(typeof(WlanApi.WLAN_INTERFACE_INFO));
                for (int i = 0; i < count; i++)
                {
                    var info = (WlanApi.WLAN_INTERFACE_INFO)Marshal.PtrToStructure(
                        IntPtr.Add(list, 8 + i * size), typeof(WlanApi.WLAN_INTERFACE_INFO));
                    // Wi-Fi Direct and hosted-network adapters are not user-facing connections.
                    if (info.strInterfaceDescription != null &&
                        info.strInterfaceDescription.IndexOf("Virtual Adapter", StringComparison.OrdinalIgnoreCase) >= 0)
                        continue;
                    result.Add(info);
                }
            }
            finally
            {
                WlanApi.WlanFreeMemory(list);
            }
            return result;
        }

        /// <summary>True unless every radio of the adapter is off (software or hardware switch).</summary>
        private bool QueryRadioOn(Guid iface)
        {
            uint size;
            IntPtr data;
            int valueType;
            if (WlanApi.WlanQueryInterface(_handle, ref iface, WlanApi.INTF_OPCODE_RADIO_STATE, IntPtr.Zero,
                    out size, out data, out valueType) != WlanApi.ERROR_SUCCESS)
                return true;
            try
            {
                // WLAN_RADIO_STATE: count, then { index, software state, hardware state } per PHY.
                int phys = Marshal.ReadInt32(data);
                if (phys <= 0) return true;
                phys = Math.Min(phys, (int)((size - 4) / 12));
                for (int i = 0; i < phys; i++)
                {
                    int software = Marshal.ReadInt32(data, 4 + i * 12 + 4);
                    int hardware = Marshal.ReadInt32(data, 4 + i * 12 + 8);
                    if (software == WlanApi.DOT11_RADIO_STATE_ON && hardware == WlanApi.DOT11_RADIO_STATE_ON)
                        return true;
                }
                return false;
            }
            finally
            {
                WlanApi.WlanFreeMemory(data);
            }
        }

        /// <summary>
        /// The adapter's visible networks, one per SSID and security type. Windows lists a
        /// network once per saved profile plus once without; those are merged, keeping the
        /// strongest signal and the profile (the connected one, if any).
        /// </summary>
        private List<WirelessNetworkInfo> GetNetworks(Guid iface)
        {
            var merged = new Dictionary<string, WirelessNetworkInfo>();
            IntPtr list;
            if (WlanApi.WlanGetAvailableNetworkList(_handle, ref iface, 0, IntPtr.Zero, out list) != WlanApi.ERROR_SUCCESS)
                return new List<WirelessNetworkInfo>();
            try
            {
                int count = Marshal.ReadInt32(list);
                int size = Marshal.SizeOf(typeof(WlanApi.WLAN_AVAILABLE_NETWORK));
                for (int i = 0; i < count; i++)
                {
                    var n = (WlanApi.WLAN_AVAILABLE_NETWORK)Marshal.PtrToStructure(
                        IntPtr.Add(list, 8 + i * size), typeof(WlanApi.WLAN_AVAILABLE_NETWORK));

                    // Ad hoc networks are not listed.
                    if (n.dot11BssType != WlanApi.DOT11_BSS_TYPE_INFRASTRUCTURE) continue;

                    // A hidden network reports either no SSID or one of the real length
                    // filled with zero bytes. Hidden networks of one security type share
                    // a single "Other Network" entry, as on Windows 7.
                    int ssidLength = (int)Math.Min(n.dot11Ssid.uSSIDLength, 32);
                    var ssidBytes = new byte[ssidLength];
                    Array.Copy(n.dot11Ssid.ucSSID, ssidBytes, ssidLength);
                    bool hidden = ssidBytes.All(b => b == 0);

                    bool secured = n.bSecurityEnabled != 0;
                    string key = (hidden ? "hidden" : BitConverter.ToString(ssidBytes)) + "|" +
                                 (secured ? n.dot11DefaultAuthAlgorithm : 0);

                    bool connected = (n.dwFlags & WlanApi.AVAILABLE_NETWORK_CONNECTED) != 0;
                    bool hasProfile = (n.dwFlags & WlanApi.AVAILABLE_NETWORK_HAS_PROFILE) != 0;

                    WirelessNetworkInfo info;
                    if (!merged.TryGetValue(key, out info))
                    {
                        info = new WirelessNetworkInfo
                        {
                            Key = key,
                            Ssid = hidden ? null : Encoding.UTF8.GetString(ssidBytes),
                            SsidBytes = hidden ? null : ssidBytes,
                            IsHidden = hidden,
                            IsSecured = secured,
                            AuthAlgorithm = n.dot11DefaultAuthAlgorithm,
                            CipherAlgorithm = n.dot11DefaultCipherAlgorithm
                        };
                        merged.Add(key, info);
                    }

                    info.SignalBars = Math.Max(info.SignalBars, SignalBars(n.wlanSignalQuality));
                    // A hidden entry with a profile would carry its SSID: profiles belong to named entries.
                    if (hasProfile && !hidden && (!info.HasProfile || connected))
                    {
                        info.HasProfile = true;
                        info.ProfileName = n.strProfileName;
                    }
                    info.IsConnected |= connected && !hidden;
                }
            }
            finally
            {
                WlanApi.WlanFreeMemory(list);
            }

            foreach (var info in merged.Values)
                if (info.HasProfile)
                    info.ConnectAutomatically = ReadConnectionMode(iface, info.ProfileName);

            return merged.Values.ToList();
        }

        /// <summary>Signal quality 0..100 to 0..5 bars (only 0 gives no bars).</summary>
        private static int SignalBars(uint quality)
        {
            if (quality == 0) return 0;
            return (int)Math.Min(5, (quality + 19) / 20);
        }

        private bool? ReadConnectionMode(Guid iface, string profileName)
        {
            string cacheKey = CacheKey(iface, profileName);
            bool? mode;
            if (_connectionModeCache.TryGetValue(cacheKey, out mode)) return mode;

            string xml = GetProfileXml(iface, profileName);
            mode = xml != null ? WlanProfileXml.ReadConnectAutomatically(xml) : null;
            _connectionModeCache[cacheKey] = mode;
            return mode;
        }

        /// <summary>Rewrites a saved profile's connection mode if it differs.</summary>
        private void UpdateConnectionMode(Guid iface, string profileName, bool connectAutomatically)
        {
            string xml = GetProfileXml(iface, profileName);
            if (xml == null || WlanProfileXml.ReadConnectAutomatically(xml) == connectAutomatically) return;

            // The key stays encrypted (protected) in the XML; Windows accepts it back as is.
            string updated = WlanProfileXml.WithConnectAutomatically(xml, connectAutomatically);
            if (updated == null) return;
            uint reason;
            WlanApi.WlanSetProfile(_handle, ref iface, 0, updated, null, true, IntPtr.Zero, out reason);
            _connectionModeCache.Remove(CacheKey(iface, profileName));
        }

        private string GetProfileXml(Guid iface, string profileName)
        {
            IntPtr xml;
            uint flags = 0, access;
            if (WlanApi.WlanGetProfile(_handle, ref iface, profileName, IntPtr.Zero, out xml, ref flags, out access) != WlanApi.ERROR_SUCCESS)
                return null;
            try
            {
                return Marshal.PtrToStringUni(xml);
            }
            finally
            {
                WlanApi.WlanFreeMemory(xml);
            }
        }

        private static string CacheKey(Guid iface, string profileName)
        {
            return iface.ToString("N") + "|" + profileName;
        }

        private sealed class AdapterSnapshot
        {
            public Guid Id;
            public string Name;
            public bool IsRadioOn;
            public List<WirelessNetworkInfo> Networks;
        }

        private sealed class PendingConnection
        {
            public Guid Interface;
            public string ProfileName;
            public bool CreatedProfile;
            public Action<string> Completed;
            public DispatcherTimer Timer;
        }
    }
}
