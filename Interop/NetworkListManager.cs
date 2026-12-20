using System;
using System.Runtime.InteropServices;

namespace NetworkTray7.Interop
{
    // Network List Manager (netlistmgr.h). The interfaces are declared in vtable
    // order; members are only listed up to the last one the tray calls.

    internal static class NlmConstants
    {
        public static readonly Guid CLSID_NetworkListManager = new Guid("DCB00C01-570F-4A9B-8D69-199FDBA5723B");

        public const int NLM_ENUM_NETWORK_CONNECTED = 0x01;

        public const int NLM_NETWORK_CATEGORY_PUBLIC = 0;
        public const int NLM_NETWORK_CATEGORY_PRIVATE = 1;
        public const int NLM_NETWORK_CATEGORY_DOMAIN_AUTHENTICATED = 2;

        public const int NLM_CONNECTIVITY_IPV4_NOTRAFFIC = 0x0001;
        public const int NLM_CONNECTIVITY_IPV6_NOTRAFFIC = 0x0002;
        public const int NLM_CONNECTIVITY_IPV4_SUBNET = 0x0010;
        public const int NLM_CONNECTIVITY_IPV4_LOCALNETWORK = 0x0020;
        public const int NLM_CONNECTIVITY_IPV4_INTERNET = 0x0040;
        public const int NLM_CONNECTIVITY_IPV6_SUBNET = 0x0100;
        public const int NLM_CONNECTIVITY_IPV6_LOCALNETWORK = 0x0200;
        public const int NLM_CONNECTIVITY_IPV6_INTERNET = 0x0400;
    }

    [ComImport, Guid("DCB00000-570F-4A9B-8D69-199FDBA5723B"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
    public interface INetworkListManager
    {
        IEnumNetworks GetNetworks(int flags);
    }

    [ComImport, Guid("DCB00003-570F-4A9B-8D69-199FDBA5723B"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
    public interface IEnumNetworks
    {
        [PreserveSig] int NewEnum(out IntPtr enumVariant);
        [PreserveSig] int Next(uint celt, out INetwork network, out uint fetched);
    }

    [ComImport, Guid("DCB00006-570F-4A9B-8D69-199FDBA5723B"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
    public interface IEnumNetworkConnections
    {
        [PreserveSig] int NewEnum(out IntPtr enumVariant);
        [PreserveSig] int Next(uint celt, out INetworkConnection connection, out uint fetched);
    }

    [ComImport, Guid("DCB00002-570F-4A9B-8D69-199FDBA5723B"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
    public interface INetwork
    {
        [return: MarshalAs(UnmanagedType.BStr)] string GetName();
        void SetName([MarshalAs(UnmanagedType.BStr)] string name);
        [return: MarshalAs(UnmanagedType.BStr)] string GetDescription();
        void SetDescription([MarshalAs(UnmanagedType.BStr)] string description);
        Guid GetNetworkId();
        int GetDomainType();
        IEnumNetworkConnections GetNetworkConnections();
        void GetTimeCreatedAndConnected(out uint createdLow, out uint createdHigh, out uint connectedLow, out uint connectedHigh);
        bool IsConnectedToInternet { [return: MarshalAs(UnmanagedType.VariantBool)] get; }
        bool IsConnected { [return: MarshalAs(UnmanagedType.VariantBool)] get; }
        int GetConnectivity();
        int GetCategory();
    }

    [ComImport, Guid("DCB00005-570F-4A9B-8D69-199FDBA5723B"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
    public interface INetworkConnection
    {
        INetwork GetNetwork();
        bool IsConnectedToInternet { [return: MarshalAs(UnmanagedType.VariantBool)] get; }
        bool IsConnected { [return: MarshalAs(UnmanagedType.VariantBool)] get; }
        int GetConnectivity();
        Guid GetConnectionId();
        Guid GetAdapterId();
    }

    /// <summary>Network-level events (added, removed, connectivity, name/category).</summary>
    [ComImport, Guid("DCB00004-570F-4A9B-8D69-199FDBA5723B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface INetworkEvents
    {
        void NetworkAdded(Guid networkId);
        void NetworkDeleted(Guid networkId);
        void NetworkConnectivityChanged(Guid networkId, int connectivity);
        void NetworkPropertyChanged(Guid networkId, int flags);
    }

    /// <summary>Per-connection (adapter) events.</summary>
    [ComImport, Guid("DCB00007-570F-4A9B-8D69-199FDBA5723B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface INetworkConnectionEvents
    {
        void NetworkConnectionConnectivityChanged(Guid connectionId, int connectivity);
        void NetworkConnectionPropertyChanged(Guid connectionId, int flags);
    }
}
