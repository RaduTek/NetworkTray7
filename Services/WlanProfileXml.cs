using System;
using System.Linq;
using System.Text;
using System.Xml.Linq;
using NetworkTray7.Interop;
using NetworkTray7.Models;

namespace NetworkTray7.Services
{
    /// <summary>Builds and edits WLAN profile XML (WLANProfile schema v1).</summary>
    internal static class WlanProfileXml
    {
        private static readonly XNamespace Ns = "http://www.microsoft.com/networking/WLAN/profile/v1";

        public const string BadKeyMessage = "The network security key isn't correct.";

        public const string BadSsidMessage = "The network name (SSID) must be 1 to 32 bytes long.";

        /// <summary>An SSID is at most 32 bytes (UTF-8 here).</summary>
        public const int MaxSsidBytes = 32;

        /// <summary>
        /// Profile for a personal (PSK), WEP or open network named <paramref name="ssid"/>
        /// (the network's own SSID, or the one typed for a hidden network). Returns null
        /// and sets <paramref name="error"/> if the name or key cannot be valid for the network.
        /// </summary>
        public static string Build(WirelessNetwork network, string ssid, string key, bool connectAutomatically, out string error)
        {
            error = null;
            string authentication, encryption, keyType = null;

            byte[] ssidBytes = network.IsHidden
                ? (string.IsNullOrEmpty(ssid) ? null : Encoding.UTF8.GetBytes(ssid))
                : network.SsidBytes;
            if (ssidBytes == null || ssidBytes.Length > MaxSsidBytes)
            {
                error = BadSsidMessage;
                return null;
            }

            if (!network.IsSecured)
            {
                authentication = "open";
                encryption = "none";
            }
            else if (network.AuthAlgorithm == WlanApi.AUTH_RSNA_PSK || network.AuthAlgorithm == WlanApi.AUTH_WPA_PSK)
            {
                authentication = network.AuthAlgorithm == WlanApi.AUTH_RSNA_PSK ? "WPA2PSK" : "WPAPSK";
                encryption = network.CipherAlgorithm == WlanApi.CIPHER_TKIP ? "TKIP" : "AES";
                // 8..63 character passphrase, or the 64-hex-digit raw key.
                if (key.Length == 64 && IsHex(key)) keyType = "networkKey";
                else if (key.Length >= 8 && key.Length <= 63) keyType = "passPhrase";
            }
            else if (network.AuthAlgorithm == WlanApi.AUTH_OPEN || network.AuthAlgorithm == WlanApi.AUTH_SHARED_KEY)
            {
                authentication = network.AuthAlgorithm == WlanApi.AUTH_SHARED_KEY ? "shared" : "open";
                encryption = "WEP";
                // 5 or 13 characters, or 10 or 26 hex digits.
                if (key.Length == 5 || key.Length == 13 || ((key.Length == 10 || key.Length == 26) && IsHex(key)))
                    keyType = "networkKey";
            }
            else
            {
                error = "This network needs enterprise (802.1X) sign-in, which can't be set up from here.";
                return null;
            }

            if (network.IsSecured && keyType == null)
            {
                error = BadKeyMessage;
                return null;
            }

            var authEncryption = new XElement(Ns + "authEncryption",
                new XElement(Ns + "authentication", authentication),
                new XElement(Ns + "encryption", encryption),
                new XElement(Ns + "useOneX", "false"));

            var security = new XElement(Ns + "security", authEncryption);
            if (network.IsSecured)
            {
                security.Add(new XElement(Ns + "sharedKey",
                    new XElement(Ns + "keyType", keyType),
                    new XElement(Ns + "protected", "false"),
                    new XElement(Ns + "keyMaterial", key)));
            }

            var ssidConfig = new XElement(Ns + "SSIDConfig",
                new XElement(Ns + "SSID",
                    new XElement(Ns + "hex", ToHex(ssidBytes)),
                    new XElement(Ns + "name", ssid)));
            if (network.IsHidden)
                ssidConfig.Add(new XElement(Ns + "nonBroadcast", "true")); // probe for it by name

            var profile = new XElement(Ns + "WLANProfile",
                new XElement(Ns + "name", ProfileNameFor(ssid)),
                ssidConfig,
                new XElement(Ns + "connectionType", "ESS"),
                new XElement(Ns + "connectionMode", connectAutomatically ? "auto" : "manual"),
                new XElement(Ns + "MSM", security));

            try
            {
                return profile.ToString();
            }
            catch (ArgumentException)
            {
                // An SSID or key with characters XML cannot hold (control characters).
                error = "This network's name or key can't be saved in a Wi-Fi profile.";
                return null;
            }
        }

        /// <summary>Windows names a profile after the SSID.</summary>
        public static string ProfileNameFor(string ssid)
        {
            return ssid;
        }

        /// <summary>The profile's connectionMode is "auto"; null if the XML can't be read.</summary>
        public static bool? ReadConnectAutomatically(string xml)
        {
            try
            {
                var mode = XDocument.Parse(xml).Root.Element(Ns + "connectionMode");
                return mode == null || mode.Value == "auto";
            }
            catch (System.Xml.XmlException)
            {
                return null;
            }
        }

        /// <summary>The same profile with connectionMode set; null if the XML can't be read.</summary>
        public static string WithConnectAutomatically(string xml, bool connectAutomatically)
        {
            XDocument doc;
            try
            {
                doc = XDocument.Parse(xml);
            }
            catch (System.Xml.XmlException)
            {
                return null;
            }

            string value = connectAutomatically ? "auto" : "manual";
            var mode = doc.Root.Element(Ns + "connectionMode");
            var type = doc.Root.Element(Ns + "connectionType");
            if (mode != null)
                mode.Value = value;
            else if (type != null)
                type.AddAfterSelf(new XElement(Ns + "connectionMode", value));
            else
                return null;
            return doc.ToString();
        }

        private static bool IsHex(string s)
        {
            return s.All(Uri.IsHexDigit);
        }

        private static string ToHex(byte[] bytes)
        {
            var sb = new StringBuilder(bytes.Length * 2);
            foreach (byte b in bytes) sb.Append(b.ToString("X2"));
            return sb.ToString();
        }
    }
}
