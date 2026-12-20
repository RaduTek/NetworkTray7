using System;
using System.Runtime.InteropServices;
using System.Text;

namespace NetworkTray7.Interop
{
    /// <summary>Native Wi-Fi API (wlanapi.dll), the parts the tray uses.</summary>
    internal static class WlanApi
    {
        public const uint ClientVersion = 2;               // Vista and later
        public const int ERROR_SUCCESS = 0;

        public const uint NOTIFICATION_SOURCE_ACM = 0x08;
        public const uint NOTIFICATION_SOURCE_MSM = 0x10;

        // WLAN_NOTIFICATION_ACM codes the client handles specially.
        public const uint ACM_CONNECTION_COMPLETE = 10;
        public const uint ACM_CONNECTION_ATTEMPT_FAIL = 11;
        public const uint ACM_PROFILE_CHANGE = 15;
        public const uint ACM_PROFILE_NAME_CHANGE = 16;

        /// <summary>WLAN_CONNECTION_NOTIFICATION_DATA offsets (after the mode DWORD come the name, SSID, BSS type, security flag).</summary>
        public const int CONNECTION_DATA_PROFILE_NAME_OFFSET = 4;
        public const int CONNECTION_DATA_REASON_OFFSET = 560;

        public const uint AVAILABLE_NETWORK_CONNECTED = 0x1;
        public const uint AVAILABLE_NETWORK_HAS_PROFILE = 0x2;

        public const int DOT11_BSS_TYPE_INFRASTRUCTURE = 1;
        public const int CONNECTION_MODE_PROFILE = 0;

        public const int INTF_OPCODE_RADIO_STATE = 4;
        public const int DOT11_RADIO_STATE_ON = 1;

        // DOT11_AUTH_ALGORITHM
        public const int AUTH_OPEN = 1;
        public const int AUTH_SHARED_KEY = 2;
        public const int AUTH_WPA = 3;
        public const int AUTH_WPA_PSK = 4;
        public const int AUTH_RSNA = 6;
        public const int AUTH_RSNA_PSK = 7;

        // DOT11_CIPHER_ALGORITHM
        public const int CIPHER_NONE = 0x00;
        public const int CIPHER_WEP40 = 0x01;
        public const int CIPHER_TKIP = 0x02;
        public const int CIPHER_CCMP = 0x04;
        public const int CIPHER_WEP104 = 0x05;
        public const int CIPHER_WEP = 0x101;

        [StructLayout(LayoutKind.Sequential)]
        public struct DOT11_SSID
        {
            public uint uSSIDLength;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)]
            public byte[] ucSSID;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct WLAN_INTERFACE_INFO
        {
            public Guid InterfaceGuid;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
            public string strInterfaceDescription;
            public int isState;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct WLAN_AVAILABLE_NETWORK
        {
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
            public string strProfileName;
            public DOT11_SSID dot11Ssid;
            public int dot11BssType;
            public uint uNumberOfBssids;
            public int bNetworkConnectable;
            public uint wlanNotConnectableReason;
            public uint uNumberOfPhyTypes;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 8)]
            public int[] dot11PhyTypes;
            public int bMorePhyTypes;
            public uint wlanSignalQuality;
            public int bSecurityEnabled;
            public int dot11DefaultAuthAlgorithm;
            public int dot11DefaultCipherAlgorithm;
            public uint dwFlags;
            public uint dwReserved;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct WLAN_CONNECTION_PARAMETERS
        {
            public int wlanConnectionMode;
            [MarshalAs(UnmanagedType.LPWStr)]
            public string strProfile;
            public IntPtr pDot11Ssid;
            public IntPtr pDesiredBssidList;
            public int dot11BssType;
            public uint dwFlags;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct WLAN_NOTIFICATION_DATA
        {
            public uint NotificationSource;
            public uint NotificationCode;
            public Guid InterfaceGuid;
            public uint dwDataSize;
            public IntPtr pData;
        }

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        public delegate void WlanNotificationCallback(IntPtr notificationData, IntPtr context);

        [DllImport("wlanapi.dll")]
        public static extern int WlanOpenHandle(uint clientVersion, IntPtr reserved, out uint negotiatedVersion, out IntPtr clientHandle);

        [DllImport("wlanapi.dll")]
        public static extern int WlanCloseHandle(IntPtr clientHandle, IntPtr reserved);

        [DllImport("wlanapi.dll")]
        public static extern void WlanFreeMemory(IntPtr memory);

        [DllImport("wlanapi.dll")]
        public static extern int WlanEnumInterfaces(IntPtr clientHandle, IntPtr reserved, out IntPtr interfaceList);

        [DllImport("wlanapi.dll")]
        public static extern int WlanGetAvailableNetworkList(IntPtr clientHandle, ref Guid interfaceGuid, uint flags,
            IntPtr reserved, out IntPtr networkList);

        [DllImport("wlanapi.dll")]
        public static extern int WlanScan(IntPtr clientHandle, ref Guid interfaceGuid, IntPtr ssid, IntPtr ieData, IntPtr reserved);

        [DllImport("wlanapi.dll")]
        public static extern int WlanQueryInterface(IntPtr clientHandle, ref Guid interfaceGuid, int opCode, IntPtr reserved,
            out uint dataSize, out IntPtr data, out int opcodeValueType);

        [DllImport("wlanapi.dll")]
        public static extern int WlanGetProfile(IntPtr clientHandle, ref Guid interfaceGuid,
            [MarshalAs(UnmanagedType.LPWStr)] string profileName, IntPtr reserved,
            out IntPtr profileXml, ref uint flags, out uint grantedAccess);

        [DllImport("wlanapi.dll")]
        public static extern int WlanSetProfile(IntPtr clientHandle, ref Guid interfaceGuid, uint flags,
            [MarshalAs(UnmanagedType.LPWStr)] string profileXml,
            [MarshalAs(UnmanagedType.LPWStr)] string allUserProfileSecurity,
            bool overwrite, IntPtr reserved, out uint reasonCode);

        [DllImport("wlanapi.dll")]
        public static extern int WlanDeleteProfile(IntPtr clientHandle, ref Guid interfaceGuid,
            [MarshalAs(UnmanagedType.LPWStr)] string profileName, IntPtr reserved);

        [DllImport("wlanapi.dll")]
        public static extern int WlanConnect(IntPtr clientHandle, ref Guid interfaceGuid,
            ref WLAN_CONNECTION_PARAMETERS parameters, IntPtr reserved);

        [DllImport("wlanapi.dll")]
        public static extern int WlanDisconnect(IntPtr clientHandle, ref Guid interfaceGuid, IntPtr reserved);

        [DllImport("wlanapi.dll")]
        public static extern int WlanRegisterNotification(IntPtr clientHandle, uint notificationSource, bool ignoreDuplicate,
            WlanNotificationCallback callback, IntPtr context, IntPtr reserved, out uint previousNotificationSource);

        public const uint WLAN_UI_API_VERSION = 1;
        public const int WL_DISPLAY_PAGE_CONNECTION = 0;

        [DllImport("wlanapi.dll", EntryPoint = "WlanUIEditProfile", CharSet = CharSet.Unicode)]
        private static extern int WlanUIEditProfileApi(uint clientVersion, string profileName, ref Guid interfaceGuid,
            IntPtr hWnd, int startPage, IntPtr reserved, out uint reasonCode);

        [DllImport("wlanui.dll", EntryPoint = "WlanUIEditProfile", CharSet = CharSet.Unicode)]
        private static extern int WlanUIEditProfileUi(uint clientVersion, string profileName, ref Guid interfaceGuid,
            IntPtr hWnd, int startPage, IntPtr reserved, out uint reasonCode);

        /// <summary>
        /// Windows' own "Wireless Network Properties" dialog for a saved profile (modal).
        /// Exported by wlanapi.dll on Windows 7 / 8.1, only by wlanui.dll on Windows 10.
        /// </summary>
        public static int WlanUIEditProfile(uint clientVersion, string profileName, ref Guid interfaceGuid,
            IntPtr hWnd, int startPage, IntPtr reserved, out uint reasonCode)
        {
            try
            {
                return WlanUIEditProfileApi(clientVersion, profileName, ref interfaceGuid, hWnd, startPage, reserved, out reasonCode);
            }
            catch (EntryPointNotFoundException)
            {
                return WlanUIEditProfileUi(clientVersion, profileName, ref interfaceGuid, hWnd, startPage, reserved, out reasonCode);
            }
        }

        [DllImport("wlanapi.dll", CharSet = CharSet.Unicode)]
        public static extern int WlanReasonCodeToString(uint reasonCode, int bufferSize, StringBuilder buffer, IntPtr reserved);

        /// <summary>Readable text for a WLAN_REASON_CODE, or null if there is none.</summary>
        public static string ReasonCodeToString(uint reasonCode)
        {
            var sb = new StringBuilder(512);
            try
            {
                if (WlanReasonCodeToString(reasonCode, sb.Capacity, sb, IntPtr.Zero) == ERROR_SUCCESS && sb.Length > 0)
                    return sb.ToString();
            }
            catch (DllNotFoundException) { }
            return null;
        }
    }
}
