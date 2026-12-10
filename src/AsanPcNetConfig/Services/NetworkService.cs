using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Management;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using Microsoft.Win32;
using AsanPcNetConfig.Core;
using AsanPcNetConfig.Models;

namespace AsanPcNetConfig.Services
{
    public interface INetworkAdapterProbe
    {
        IList<NetworkAdapterInfo> QueryAdapters(out bool usedWmiFallback);
        AdapterActiveIpv4 QueryActiveIpv4(NetworkAdapterInfo adapter);
        AdapterRegistryIpv4 QueryRegistryIpv4(string interfaceGuid);
    }

    public sealed class SystemNetworkAdapterProbe : INetworkAdapterProbe
    {
        private bool _wmiUnavailable;

        public IList<NetworkAdapterInfo> QueryAdapters(out bool usedWmiFallback)
        {
            Dictionary<string, NetworkAdapterInfo> byGuid = new Dictionary<string, NetworkAdapterInfo>(StringComparer.OrdinalIgnoreCase);
            List<NetworkAdapterInfo> results = new List<NetworkAdapterInfo>();

            // 1. Fast .NET NetworkInterface pass
            try
            {
                NetworkInterface[] dotNetNics = NetworkInterface.GetAllNetworkInterfaces();
                for (int i = 0; i < dotNetNics.Length; i++)
                {
                    NetworkInterface nic = dotNetNics[i];
                    try
                    {
                        IPInterfaceProperties ipProps = nic.GetIPProperties();
                        IPv4InterfaceProperties ipv4Props = null;
                        try
                        {
                            ipv4Props = ipProps != null ? ipProps.GetIPv4Properties() : null;
                        }
                        catch
                        {
                        }

                        NetworkAdapterInfo info = new NetworkAdapterInfo();
                        info.InterfaceIndex = ipv4Props != null ? ipv4Props.Index : 0;
                        info.InterfaceGuid = NormalizeGuid(nic.Id);
                        info.Name = nic.Name ?? String.Empty;
                        info.InterfaceDescription = nic.Description ?? String.Empty;
                        info.MacAddress = FormatMacAddress(nic.GetPhysicalAddress() != null ? nic.GetPhysicalAddress().ToString() : String.Empty);
                        info.Status = MapOperationalStatus(nic.OperationalStatus);
                        info.LinkSpeedBitsPerSecond = nic.Speed > 0 ? nic.Speed : 0;
                        info.NetworkInterfaceTypeCode = (int)nic.NetworkInterfaceType;
                        info.IsHardwareInterface = true;
                        info.FromWmi = false;
                        PopulateRegistryConnectionHints(info);
                        info.ConnectionType = NetworkService.DetermineConnectionType(info);

                        if (!String.IsNullOrEmpty(info.InterfaceGuid))
                        {
                            byGuid[info.InterfaceGuid] = info;
                        }

                        results.Add(info);
                    }
                    catch
                    {
                    }
                }
            }
            catch
            {
            }

            // 2. WMI Win32_NetworkAdapter enrichment (includes Disabled physical NICs & PnPDeviceID).
            // Trips session circuit-breaker on first WMI corruption so subsequent calls skip WMI immediately.
            if (!_wmiUnavailable)
            {
                try
                {
                    using (ManagementObjectSearcher searcher = new ManagementObjectSearcher(
                        @"root\CIMV2",
                        "SELECT InterfaceIndex, GUID, NetConnectionID, Name, ProductName, MACAddress, NetConnectionStatus, Speed, PNPDeviceID, AdapterType, PhysicalAdapter FROM Win32_NetworkAdapter WHERE NetConnectionID IS NOT NULL OR PhysicalAdapter = TRUE"))
                    {
                        searcher.Options.Timeout = TimeSpan.FromSeconds(3);
                        using (ManagementObjectCollection collection = searcher.Get())
                        {
                            foreach (ManagementBaseObject baseObj in collection)
                            {
                                ManagementObject mo = baseObj as ManagementObject;
                                if (mo == null) continue;
                                using (mo)
                                {
                                    string guid = NormalizeGuid(Convert.ToString(mo["GUID"]));
                                    string netConnId = Convert.ToString(mo["NetConnectionID"]) ?? String.Empty;
                                    string desc = Convert.ToString(mo["ProductName"]) ?? Convert.ToString(mo["Name"]) ?? String.Empty;
                                    string pnp = Convert.ToString(mo["PNPDeviceID"]) ?? String.Empty;
                                    string adapterType = Convert.ToString(mo["AdapterType"]) ?? String.Empty;
                                    string mac = FormatMacAddress(Convert.ToString(mo["MACAddress"]));
                                    int ifIdx = SafeToInt32(mo["InterfaceIndex"]);
                                    long speed = SafeToInt64(mo["Speed"]);
                                    int netStatus = SafeToInt32WithDefault(mo["NetConnectionStatus"], -1);
                                    bool? physical = mo["PhysicalAdapter"] != null ? (bool?)Convert.ToBoolean(mo["PhysicalAdapter"]) : null;

                                    if (netStatus == 4 || netStatus == 5)
                                    {
                                        // Hardware not present / disabled in BIOS
                                        continue;
                                    }

                                    NetworkAdapterInfo target = null;
                                    if (!String.IsNullOrEmpty(guid))
                                    {
                                        byGuid.TryGetValue(guid, out target);
                                    }

                                    if (target == null)
                                    {
                                        if (String.IsNullOrEmpty(netConnId) && physical != true)
                                        {
                                            continue;
                                        }

                                        target = new NetworkAdapterInfo();
                                        target.InterfaceIndex = ifIdx;
                                        target.InterfaceGuid = guid;
                                        target.Name = !String.IsNullOrEmpty(netConnId) ? netConnId : desc;
                                        target.InterfaceDescription = desc;
                                        target.MacAddress = mac;
                                        target.Status = MapWmiNetConnectionStatus(netStatus);
                                        target.LinkSpeedBitsPerSecond = speed > 0 ? speed : 0;
                                        target.FromWmi = true;
                                        results.Add(target);
                                        if (!String.IsNullOrEmpty(guid))
                                        {
                                            byGuid[guid] = target;
                                        }
                                    }
                                    else
                                    {
                                        if (target.InterfaceIndex <= 0 && ifIdx > 0) target.InterfaceIndex = ifIdx;
                                        if (String.IsNullOrEmpty(target.InterfaceDescription) && !String.IsNullOrEmpty(desc)) target.InterfaceDescription = desc;
                                        if (String.IsNullOrEmpty(target.MacAddress) && !String.IsNullOrEmpty(mac)) target.MacAddress = mac;
                                        if (target.LinkSpeedBitsPerSecond <= 0 && speed > 0) target.LinkSpeedBitsPerSecond = speed;
                                        if (netStatus == 0) target.Status = "Disabled";
                                        target.FromWmi = true;
                                    }

                                    if (!String.IsNullOrEmpty(pnp)) target.PnpDeviceId = pnp;
                                    if (!String.IsNullOrEmpty(adapterType)) target.MediaType = adapterType;
                                    if (physical.HasValue) target.IsHardwareInterface = physical.Value;
                                    target.ConnectionType = NetworkService.DetermineConnectionType(target);
                                }
                            }
                        }
                    }
                }
                catch
                {
                    _wmiUnavailable = true;
                }
            }

            usedWmiFallback = _wmiUnavailable;
            return results;
        }

        public AdapterActiveIpv4 QueryActiveIpv4(NetworkAdapterInfo adapter)
        {
            AdapterActiveIpv4 active = new AdapterActiveIpv4();
            if (adapter == null)
            {
                return active;
            }

            string targetGuid = NormalizeGuid(adapter.InterfaceGuid);
            try
            {
                NetworkInterface[] interfaces = NetworkInterface.GetAllNetworkInterfaces();
                for (int i = 0; i < interfaces.Length; i++)
                {
                    NetworkInterface nic = interfaces[i];
                    bool match = (!String.IsNullOrEmpty(targetGuid) &&
                                  String.Equals(NormalizeGuid(nic.Id), targetGuid, StringComparison.OrdinalIgnoreCase));
                    if (!match && String.IsNullOrEmpty(targetGuid) && adapter.InterfaceIndex > 0)
                    {
                        try
                        {
                            IPv4InterfaceProperties p4 = nic.GetIPProperties().GetIPv4Properties();
                            match = p4 != null && p4.Index == adapter.InterfaceIndex;
                        }
                        catch
                        {
                        }
                    }

                    if (!match) continue;

                    IPInterfaceProperties props = nic.GetIPProperties();
                    if (props == null) break;

                    try
                    {
                        IPv4InterfaceProperties ipv4 = props.GetIPv4Properties();
                        if (ipv4 != null)
                        {
                            active.IsDhcpEnabled = ipv4.IsDhcpEnabled;
                        }
                    }
                    catch
                    {
                    }

                    foreach (UnicastIPAddressInformation uni in props.UnicastAddresses)
                    {
                        if (uni.Address == null || uni.Address.AddressFamily != AddressFamily.InterNetwork)
                        {
                            continue;
                        }

                        AdapterIpEntry entry = new AdapterIpEntry();
                        entry.IpAddress = uni.Address.ToString();
                        entry.SubnetMask = uni.IPv4Mask != null ? uni.IPv4Mask.ToString() : String.Empty;
                        entry.PrefixLength = MaskToPrefixLength(entry.SubnetMask);
                        entry.DadState = MapDadState(uni.DuplicateAddressDetectionState);
                        active.Addresses.Add(entry);
                    }

                    foreach (GatewayIPAddressInformation gw in props.GatewayAddresses)
                    {
                        if (gw.Address != null && gw.Address.AddressFamily == AddressFamily.InterNetwork)
                        {
                            string gwStr = gw.Address.ToString();
                            if (!String.Equals(gwStr, "0.0.0.0", StringComparison.Ordinal))
                            {
                                active.Gateways.Add(gwStr);
                            }
                        }
                    }

                    foreach (System.Net.IPAddress dns in props.DnsAddresses)
                    {
                        if (dns != null && dns.AddressFamily == AddressFamily.InterNetwork)
                        {
                            active.DnsServers.Add(dns.ToString());
                        }
                    }

                    break;
                }
            }
            catch
            {
            }

            return active;
        }

        public AdapterRegistryIpv4 QueryRegistryIpv4(string interfaceGuid)
        {
            Guid parsed;
            if (String.IsNullOrWhiteSpace(interfaceGuid) || !Guid.TryParse(interfaceGuid.Trim(), out parsed))
            {
                return null;
            }

            string subKeyPath = @"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces\" + parsed.ToString("B");
            try
            {
                using (RegistryKey key = Registry.LocalMachine.OpenSubKey(subKeyPath, false))
                {
                    if (key == null)
                    {
                        return null;
                    }

                    AdapterRegistryIpv4 reg = new AdapterRegistryIpv4();
                    reg.RegistryPath = @"HKLM\" + subKeyPath;

                    object dhcpObj = key.GetValue("EnableDHCP");
                    if (dhcpObj != null)
                    {
                        reg.EnableDhcp = Convert.ToInt32(dhcpObj);
                    }

                    reg.IpAddresses = ReadRegistryStringArray(key.GetValue("IPAddress"));
                    reg.SubnetMasks = ReadRegistryStringArray(key.GetValue("SubnetMask"));
                    reg.Gateways = ReadRegistryStringArray(key.GetValue("DefaultGateway"));
                    reg.NameServer = (Convert.ToString(key.GetValue("NameServer")) ?? String.Empty).Trim();
                    return reg;
                }
            }
            catch
            {
                return null;
            }
        }

        private static void PopulateRegistryConnectionHints(NetworkAdapterInfo info)
        {
            Guid parsed;
            if (info == null || String.IsNullOrEmpty(info.InterfaceGuid) || !Guid.TryParse(info.InterfaceGuid, out parsed))
            {
                return;
            }

            string subKey = @"SYSTEM\CurrentControlSet\Control\Network\{4D36E972-E325-11CE-BFC1-08002BE10318}\"
                + parsed.ToString("B").ToUpperInvariant() + @"\Connection";
            try
            {
                using (RegistryKey key = Registry.LocalMachine.OpenSubKey(subKey, false))
                {
                    if (key == null) return;
                    string pnp = Convert.ToString(key.GetValue("PnpInstanceID")) ?? String.Empty;
                    if (!String.IsNullOrEmpty(pnp) && String.IsNullOrEmpty(info.PnpDeviceId))
                    {
                        info.PnpDeviceId = pnp;
                    }

                    object mediaSubType = key.GetValue("MediaSubType");
                    if (mediaSubType != null && String.IsNullOrEmpty(info.NdisPhysicalMedium))
                    {
                        int sub = Convert.ToInt32(mediaSubType);
                        if (sub == 2) info.NdisPhysicalMedium = "Native802_11";
                        else if (sub == 10) info.NdisPhysicalMedium = "Bluetooth";
                    }
                }
            }
            catch
            {
            }
        }

        private static string[] ReadRegistryStringArray(object raw)
        {
            if (raw == null) return new string[0];
            string[] arr = raw as string[];
            if (arr != null)
            {
                List<string> nonEmpty = new List<string>();
                for (int i = 0; i < arr.Length; i++)
                {
                    if (!String.IsNullOrWhiteSpace(arr[i]))
                    {
                        nonEmpty.Add(arr[i].Trim());
                    }
                }

                return nonEmpty.ToArray();
            }

            string single = Convert.ToString(raw);
            if (String.IsNullOrWhiteSpace(single)) return new string[0];
            return new string[] { single.Trim() };
        }

        private static string NormalizeGuid(string raw)
        {
            if (String.IsNullOrWhiteSpace(raw)) return String.Empty;
            Guid g;
            return Guid.TryParse(raw.Trim(), out g) ? g.ToString("B").ToUpperInvariant() : raw.Trim();
        }

        private static string FormatMacAddress(string raw)
        {
            if (String.IsNullOrWhiteSpace(raw)) return String.Empty;
            string hex = Regex.Replace(raw.Trim().ToUpperInvariant(), @"[^0-9A-F]", String.Empty);
            if (hex.Length != 12) return raw.Trim().ToUpperInvariant();
            return String.Format(
                "{0}-{1}-{2}-{3}-{4}-{5}",
                hex.Substring(0, 2),
                hex.Substring(2, 2),
                hex.Substring(4, 2),
                hex.Substring(6, 2),
                hex.Substring(8, 2),
                hex.Substring(10, 2));
        }

        private static string MapOperationalStatus(OperationalStatus status)
        {
            if (status == OperationalStatus.Up) return "Up";
            if (status == OperationalStatus.Down || status == OperationalStatus.LowerLayerDown) return "Disconnected";
            if (status == OperationalStatus.NotPresent) return "NotPresent";
            return status.ToString();
        }

        private static string MapWmiNetConnectionStatus(int status)
        {
            switch (status)
            {
                case 0: return "Disabled";
                case 2: return "Up";
                case 7: return "Disconnected";
                default: return "Disconnected";
            }
        }

        private static IpDadState MapDadState(DuplicateAddressDetectionState state)
        {
            switch (state)
            {
                case DuplicateAddressDetectionState.Invalid: return IpDadState.Invalid;
                case DuplicateAddressDetectionState.Tentative: return IpDadState.Tentative;
                case DuplicateAddressDetectionState.Duplicate: return IpDadState.Duplicate;
                case DuplicateAddressDetectionState.Deprecated: return IpDadState.Deprecated;
                case DuplicateAddressDetectionState.Preferred: return IpDadState.Preferred;
                default: return IpDadState.Unknown;
            }
        }

        private static int MaskToPrefixLength(string subnetMask)
        {
            if (!IpValidator.IsValidIPv4(subnetMask)) return 24;
            string[] parts = subnetMask.Trim().Split('.');
            int bits = 0;
            for (int i = 0; i < parts.Length; i++)
            {
                int val = Int32.Parse(parts[i]);
                for (int b = 7; b >= 0; b--)
                {
                    if ((val & (1 << b)) != 0) bits++;
                }
            }

            return bits;
        }

        private static int SafeToInt32(object val)
        {
            return SafeToInt32WithDefault(val, 0);
        }

        private static int SafeToInt32WithDefault(object val, int defaultValue)
        {
            if (val == null) return defaultValue;
            try { return Convert.ToInt32(val); }
            catch { return defaultValue; }
        }

        private static long SafeToInt64(object val)
        {
            if (val == null) return 0L;
            try { return Convert.ToInt64(val); }
            catch { return 0L; }
        }
    }

    public sealed class NetworkService
    {
        public const string NewBackupPrefix = "@네트워크백업_";
        public const string LegacyBackupPrefix = "AsanNetBackup_";

        private static readonly Regex ExcludedNicRegex = new Regex(
            @"Bluetooth|블루투스|Personal Area Network|BTH\\|Loopback|vEthernet|VMware|VirtualBox|Hyper-V|Virtual|Wi-Fi Direct|TAP-Windows|Wintun|WireGuard|OpenVPN|VPN|WAN Miniport|Teredo|ISATAP|6to4|Npcap|Cisco AnyConnect|Fortinet|Pulse|Juniper|Check Point|Mobile Broadband|WWAN|RNDIS",
            RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly Regex ExcludedPnpRegex = new Regex(
            @"^(?:BTH\\|BTHENUM\\|ROOT\\|SWD\\)",
            RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly HashSet<int> AllowedNetworkInterfaceTypes = new HashSet<int>
        {
            (int)NetworkInterfaceType.Ethernet,
            (int)NetworkInterfaceType.GigabitEthernet,
            (int)NetworkInterfaceType.FastEthernetFx,
            (int)NetworkInterfaceType.FastEthernetT,
            (int)NetworkInterfaceType.Ethernet3Megabit,
            (int)NetworkInterfaceType.Wireless80211
        };

        private readonly INetworkAdapterProbe _probe;
        private readonly IFixedDiskValidator _fixedDiskValidator;
        private readonly string[] _backupSearchDirectories;

        public NetworkService()
            : this(null, null, null)
        {
        }

        public NetworkService(
            INetworkAdapterProbe probe,
            IFixedDiskValidator fixedDiskValidator,
            IEnumerable<string> backupSearchDirectories)
        {
            _probe = probe ?? new SystemNetworkAdapterProbe();
            _fixedDiskValidator = fixedDiskValidator ?? DefaultFixedDiskValidator.Instance;
            if (backupSearchDirectories != null)
            {
                List<string> dirs = new List<string>();
                foreach (string d in backupSearchDirectories)
                {
                    if (!String.IsNullOrWhiteSpace(d)) dirs.Add(d);
                }

                _backupSearchDirectories = dirs.ToArray();
            }
            else
            {
                _backupSearchDirectories = GetDefaultBackupDirectories();
            }
        }

        public static bool IsExcludedAdapter(NetworkAdapterInfo nic)
        {
            if (nic == null)
            {
                return true;
            }

            if (nic.NdisPhysicalMedium.IndexOf("Bluetooth", StringComparison.OrdinalIgnoreCase) >= 0 ||
                nic.MediaType.IndexOf("Bluetooth", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return true;
            }

            if (ExcludedNicRegex.IsMatch(nic.Name ?? String.Empty) ||
                ExcludedNicRegex.IsMatch(nic.InterfaceDescription ?? String.Empty))
            {
                return true;
            }

            if (!String.IsNullOrEmpty(nic.PnpDeviceId) && ExcludedPnpRegex.IsMatch(nic.PnpDeviceId))
            {
                return true;
            }

            if (nic.IsVirtual || !nic.IsHardwareInterface)
            {
                return true;
            }

            if (!nic.FromWmi && nic.NetworkInterfaceTypeCode != 0 && !AllowedNetworkInterfaceTypes.Contains(nic.NetworkInterfaceTypeCode))
            {
                return true;
            }

            return false;
        }

        public static AdapterConnectionType DetermineConnectionType(NetworkAdapterInfo nic)
        {
            if (nic == null)
            {
                return AdapterConnectionType.Unknown;
            }

            if (nic.NetworkInterfaceTypeCode == (int)NetworkInterfaceType.Wireless80211 ||
                Regex.IsMatch(nic.NdisPhysicalMedium ?? String.Empty, @"Native[ _]?802[._ ]?11|^9$", RegexOptions.IgnoreCase) ||
                (nic.MediaType ?? String.Empty).IndexOf("802.11", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return AdapterConnectionType.Wifi;
            }

            if (Regex.IsMatch(nic.Name ?? String.Empty, @"wi-?fi|wlan|무선", RegexOptions.IgnoreCase) ||
                Regex.IsMatch(nic.InterfaceDescription ?? String.Empty, @"wi-?fi|wireless|802\.11|wlan|무선", RegexOptions.IgnoreCase))
            {
                return AdapterConnectionType.Wifi;
            }

            return AdapterConnectionType.Wired;
        }

        public AdapterInventorySnapshot GetAdapterInventory(bool includeIpv4)
        {
            AdapterInventorySnapshot snapshot = new AdapterInventorySnapshot();
            bool wmiFallback;
            IList<NetworkAdapterInfo> raw = _probe.QueryAdapters(out wmiFallback);
            snapshot.UsedWmiFallback = wmiFallback;

            for (int i = 0; i < raw.Count; i++)
            {
                NetworkAdapterInfo nic = raw[i];
                if (nic == null) continue;
                if (Regex.IsMatch(nic.Status ?? String.Empty, @"^Not ?Present$", RegexOptions.IgnoreCase))
                {
                    continue;
                }

                nic.ConnectionType = DetermineConnectionType(nic);
                if (!IsExcludedAdapter(nic))
                {
                    snapshot.Devices.Add(nic);
                    continue;
                }

                string combined = String.Format(
                    "{0} {1} {2} {3} {4}",
                    nic.Name,
                    nic.InterfaceDescription,
                    nic.NdisPhysicalMedium,
                    nic.MediaType,
                    nic.PnpDeviceId);

                if (Regex.IsMatch(combined, @"Bluetooth|블루투스|Personal Area Network|BTH", RegexOptions.IgnoreCase))
                {
                    snapshot.Excluded.Bluetooth.Names.Add(nic.Name);
                }
                else if (Regex.IsMatch(combined, @"VPN|TAP|Wintun|WireGuard|OpenVPN|AnyConnect|Fortinet|Pulse|Juniper|Check Point|WAN Miniport", RegexOptions.IgnoreCase))
                {
                    snapshot.Excluded.Vpn.Names.Add(nic.Name);
                }
                else if (nic.IsVirtual || !nic.IsHardwareInterface ||
                         Regex.IsMatch(combined, @"Virtual|vEthernet|VMware|VirtualBox|Hyper-V|Wi-Fi Direct|Loopback|Teredo|ISATAP|6to4|Npcap", RegexOptions.IgnoreCase))
                {
                    snapshot.Excluded.Virtual.Names.Add(nic.Name);
                }
                else
                {
                    snapshot.Excluded.Other.Names.Add(nic.Name);
                }
            }

            snapshot.Devices.Sort(delegate(NetworkAdapterInfo a, NetworkAdapterInfo b)
            {
                bool aUp = String.Equals(a.Status, "Up", StringComparison.OrdinalIgnoreCase);
                bool bUp = String.Equals(b.Status, "Up", StringComparison.OrdinalIgnoreCase);
                if (aUp != bUp) return aUp ? -1 : 1;

                bool aWired = a.ConnectionType == AdapterConnectionType.Wired;
                bool bWired = b.ConnectionType == AdapterConnectionType.Wired;
                if (aWired != bWired) return aWired ? -1 : 1;

                return StringComparer.OrdinalIgnoreCase.Compare(a.Name, b.Name);
            });

            if (includeIpv4)
            {
                for (int i = 0; i < snapshot.Devices.Count; i++)
                {
                    NetworkAdapterInfo dev = snapshot.Devices[i];
                    if (dev.InterfaceIndex > 0)
                    {
                        snapshot.ActiveIpv4ByIndex[dev.InterfaceIndex] = _probe.QueryActiveIpv4(dev);
                    }
                }
            }

            return snapshot;
        }

        public NetworkAdapterInfo SelectTargetAdapter(AdapterInventorySnapshot inventory, string preferredType)
        {
            AdapterInventorySnapshot inv = inventory ?? GetAdapterInventory(true);
            string pref = String.IsNullOrWhiteSpace(preferredType) ? "AUTO" : preferredType.Trim().ToUpperInvariant();

            if (String.Equals(pref, "WIRED", StringComparison.Ordinal))
            {
                for (int i = 0; i < inv.Devices.Count; i++)
                {
                    if (inv.Devices[i].ConnectionType == AdapterConnectionType.Wired) return inv.Devices[i];
                }

                return null;
            }

            if (String.Equals(pref, "WIFI", StringComparison.Ordinal))
            {
                for (int i = 0; i < inv.Devices.Count; i++)
                {
                    if (inv.Devices[i].ConnectionType == AdapterConnectionType.Wifi) return inv.Devices[i];
                }

                return null;
            }

            for (int i = 0; i < inv.Devices.Count; i++)
            {
                NetworkAdapterInfo nic = inv.Devices[i];
                if (!String.Equals(nic.Status, "Up", StringComparison.OrdinalIgnoreCase)) continue;
                AdapterActiveIpv4 active;
                if (inv.ActiveIpv4ByIndex.TryGetValue(nic.InterfaceIndex, out active) &&
                    active != null &&
                    !String.IsNullOrEmpty(active.PrimaryGateway))
                {
                    return nic;
                }
            }

            return inv.Devices.Count > 0 ? inv.Devices[0] : null;
        }

        public static NetworkAdapterInfo RecommendRestoreAdapter(
            IEnumerable<NetworkAdapterInfo> devices,
            string connectionType,
            string preferredModel)
        {
            if (devices == null)
            {
                return null;
            }

            List<NetworkAdapterInfo> eligible = new List<NetworkAdapterInfo>();
            List<NetworkAdapterInfo> sameType = new List<NetworkAdapterInfo>();
            string targetType = String.Equals(connectionType, "WIFI", StringComparison.OrdinalIgnoreCase) ? "WIFI" : "WIRED";
            string trimmedModel = preferredModel == null ? String.Empty : preferredModel.Trim();

            foreach (NetworkAdapterInfo nic in devices)
            {
                if (nic == null || IsExcludedAdapter(nic))
                {
                    continue;
                }

                eligible.Add(nic);
                if (String.Equals(nic.ConnectionTypeCode, targetType, StringComparison.OrdinalIgnoreCase))
                {
                    sameType.Add(nic);
                }
            }

            if (!String.IsNullOrEmpty(trimmedModel))
            {
                for (int i = 0; i < sameType.Count; i++)
                {
                    if (String.Equals((sameType[i].InterfaceDescription ?? String.Empty).Trim(), trimmedModel, StringComparison.OrdinalIgnoreCase))
                    {
                        return sameType[i];
                    }
                }
            }

            if (sameType.Count > 0) return sameType[0];
            return eligible.Count > 0 ? eligible[0] : null;
        }

        public SystemNetworkSnapshot BuildSystemNetworkSnapshot(
            AdapterInventorySnapshot inventory,
            NetworkAdapterInfo customAdapter,
            ComputerIdentitySnapshot identity,
            SiteConfigSnapshot siteConfig,
            WifiConnectionStatus wifiStatus,
            bool useConfiguredGatewayOnly)
        {
            AdapterInventorySnapshot inv = inventory ?? GetAdapterInventory(true);
            NetworkAdapterInfo nic = customAdapter ?? SelectTargetAdapter(inv, "AUTO");

            SystemNetworkSnapshot snap = new SystemNetworkSnapshot();
            snap.ComputerName = identity != null && !String.IsNullOrEmpty(identity.ActiveComputerName)
                ? identity.ActiveComputerName
                : Environment.MachineName;
            snap.PendingName = identity != null ? identity.PendingComputerName : String.Empty;
            snap.Workgroup = identity != null && !String.IsNullOrEmpty(identity.Workgroup)
                ? identity.Workgroup
                : "WORKGROUP";
            snap.SubnetMask = IpValidator.FixedSubnetMask;
            snap.ActualSubnetMask = IpValidator.FixedSubnetMask;
            snap.DnsPrimary = siteConfig != null ? siteConfig.DnsPrimary : String.Empty;
            snap.DnsSecondary = siteConfig != null ? siteConfig.DnsSecondary : String.Empty;

            if (nic == null)
            {
                snap.ConnectionType = "UNKNOWN";
                snap.LinkStatus = "None";
                snap.AdapterName = "유효한 유선/무선 어댑터 없음";
                return snap;
            }

            snap.ConnectionType = nic.ConnectionTypeCode;
            snap.LinkStatus = nic.Status;
            snap.LinkSpeedBitsPerSecond = nic.LinkSpeedBitsPerSecond;
            snap.LinkSpeedText = nic.LinkSpeedText;
            snap.IsCableUnplugged = nic.ConnectionType == AdapterConnectionType.Wired &&
                                    !String.Equals(nic.Status, "Up", StringComparison.OrdinalIgnoreCase);
            snap.AdapterName = String.Format("{0} [{1}]", nic.Name, nic.Status);
            snap.AdapterGuid = nic.InterfaceGuid;
            snap.AdapterIndex = nic.InterfaceIndex;
            snap.AdapterModel = nic.InterfaceDescription;
            snap.MacAddress = nic.MacAddress;

            if (nic.ConnectionType == AdapterConnectionType.Wifi && wifiStatus != null)
            {
                snap.WifiSsid = wifiStatus.Ssid ?? String.Empty;
            }

            AdapterActiveIpv4 active;
            if (!inv.ActiveIpv4ByIndex.TryGetValue(nic.InterfaceIndex, out active) || active == null)
            {
                active = _probe.QueryActiveIpv4(nic);
            }

            AdapterIpEntry chosenIp = null;
            if (active != null)
            {
                for (int i = 0; i < active.Addresses.Count; i++)
                {
                    AdapterIpEntry addr = active.Addresses[i];
                    if (String.IsNullOrEmpty(addr.IpAddress) || addr.IpAddress.StartsWith("169.254.", StringComparison.Ordinal))
                    {
                        continue;
                    }

                    if (addr.DadState == IpDadState.Preferred)
                    {
                        chosenIp = addr;
                        break;
                    }

                    if (chosenIp == null)
                    {
                        chosenIp = addr;
                    }
                }

                if (chosenIp != null)
                {
                    snap.IpAddress = chosenIp.IpAddress;
                    snap.ActualSubnetMask = !String.IsNullOrEmpty(chosenIp.SubnetMask)
                        ? chosenIp.SubnetMask
                        : IpValidator.ConvertPrefixToSubnetMask(chosenIp.PrefixLength);
                }

                if (!String.IsNullOrEmpty(active.PrimaryGateway))
                {
                    snap.Gateway = active.PrimaryGateway;
                }

                if (active.IsDhcpEnabled.HasValue)
                {
                    snap.IsDhcp = active.IsDhcpEnabled.Value;
                }

                snap.ActiveDns = active.DnsServers.ToArray();
            }

            bool missingIp = chosenIp == null;
            bool missingGw = active == null || String.IsNullOrEmpty(active.PrimaryGateway);
            bool missingDhcp = active == null || !active.IsDhcpEnabled.HasValue;

            if (missingIp || missingGw || missingDhcp)
            {
                AdapterRegistryIpv4 reg = _probe.QueryRegistryIpv4(nic.InterfaceGuid);
                if (reg != null)
                {
                    if (missingDhcp && reg.EnableDhcp.HasValue)
                    {
                        snap.IsDhcp = reg.EnableDhcp.Value == 1;
                    }

                    if (reg.EnableDhcp.HasValue && reg.EnableDhcp.Value == 0)
                    {
                        if (missingGw && IpValidator.IsValidNonZeroIPv4(reg.PrimaryGateway))
                        {
                            snap.Gateway = reg.PrimaryGateway;
                        }

                        if (missingIp && IpValidator.IsValidNonZeroIPv4(reg.PrimaryIp))
                        {
                            snap.IpAddress = reg.PrimaryIp;
                            if (IpValidator.IsValidIPv4(reg.PrimarySubnet))
                            {
                                snap.ActualSubnetMask = reg.PrimarySubnet;
                            }
                        }
                    }
                }
            }

            if (!useConfiguredGatewayOnly &&
                String.Equals(snap.Gateway, "0.0.0.0", StringComparison.Ordinal) &&
                !String.Equals(snap.IpAddress, "0.0.0.0", StringComparison.Ordinal))
            {
                snap.Gateway = IpValidator.GetGatewayFromIp(snap.IpAddress, String.Empty);
            }

            return snap;
        }

        public static string BuildBackupFileName(string assetOrComputerName, string ipAddress, DateTime timestamp)
        {
            string safeId = StoragePathGuard.SanitizeFileNameToken(assetOrComputerName, "미지정");
            string safeIp = StoragePathGuard.SanitizeFileNameToken(ipAddress, "0.0.0.0");
            string stamp = timestamp.ToString("yyyyMMdd_HHmm");
            return String.Format("{0}{1}_{2}_{3}.json", NewBackupPrefix, safeId, safeIp, stamp);
        }

        public string SaveBackupJson(
            SystemNetworkSnapshot current,
            AdapterInventorySnapshot inventory,
            NetClient6Info netClient,
            string saveDirectory,
            DateTime? customTimestamp)
        {
            if (current == null)
            {
                throw new ArgumentNullException("current");
            }

            if (String.IsNullOrWhiteSpace(saveDirectory))
            {
                throw new ArgumentException("백업 저장 폴더를 선택해 주세요.", "saveDirectory");
            }

            NetClient6Info nc = netClient ?? new NetClient6Info();
            DateTime now = customTimestamp ?? DateTime.Now;
            string preferredId = AssetNameClassifier.GetPreferredOldAssetName(current.ComputerName, nc.NetClientAssetId);
            if (String.IsNullOrWhiteSpace(preferredId))
            {
                preferredId = current.ComputerName;
            }

            string fileName = BuildBackupFileName(preferredId, current.IpAddress, now);
            string fullPath = Path.Combine(Path.GetFullPath(saveDirectory), fileName);
            if (!_fixedDiskValidator.IsFixedLocalPath(fullPath))
            {
                throw new InvalidOperationException("백업 파일은 고정 로컬 디스크에만 저장할 수 있습니다 (USB/네트워크 경로 쓰기 금지).");
            }

            NetworkBackupDocument doc = new NetworkBackupDocument();
            doc.SavedAt = now.ToString("yyyy-MM-dd HH:mm:ss");
            doc.AssetId = preferredId;
            doc.ComputerName = current.ComputerName;
            doc.Workgroup = String.IsNullOrWhiteSpace(current.Workgroup) ? "WORKGROUP" : current.Workgroup;
            doc.ConnectionType = current.ConnectionType;
            doc.WifiSSID = current.WifiSsid;
            doc.IsDHCP = current.IsDhcp;
            doc.IPAddress = current.IpAddress;
            doc.SubnetMask = IpValidator.FixedSubnetMask;
            doc.ActualSubnetMask = current.ActualSubnetMask;
            doc.Gateway = current.Gateway;
            doc.DnsPrimary = current.DnsPrimary;
            doc.DnsSecondary = current.DnsSecondary;
            doc.OldAdapter = current.AdapterName;
            doc.OldMac = current.MacAddress;
            doc.OldAdapterModel = current.AdapterModel;
            doc.OldAdapterMac = current.MacAddress;
            doc.OldAdapterStatus = current.LinkStatus;
            doc.OldAdapterLinkSpeed = current.LinkSpeedText;

            if (inventory != null)
            {
                for (int i = 0; i < inventory.Devices.Count; i++)
                {
                    NetworkAdapterInfo dev = inventory.Devices[i];
                    BackupAdapterEntry entry = new BackupAdapterEntry();
                    entry.Type = dev.ConnectionTypeCode;
                    entry.Name = dev.Name;
                    entry.Model = dev.InterfaceDescription;
                    entry.Status = dev.Status;
                    entry.Mac = dev.MacAddress;
                    entry.LinkSpeedBps = dev.LinkSpeedBitsPerSecond;
                    entry.LinkSpeed = dev.LinkSpeedText;
                    entry.IsPrimary = current.AdapterIndex > 0 && dev.InterfaceIndex == current.AdapterIndex;
                    doc.Adapters.Add(entry);
                }

                doc.ExcludedAdapters = inventory.Excluded;
            }

            doc.NetClientAssetId = nc.NetClientAssetId;
            doc.NetClientEmpId = nc.NetClientEmpId;
            doc.NetClientUserName = nc.NetClientUserName;
            doc.NetClientDept = !String.IsNullOrEmpty(nc.NetClientDept) ? nc.NetClientDept : nc.NetClientUserDept;
            doc.NetClientUserDept = nc.NetClientUserDept;
            doc.NetClientLocation = nc.NetClientLocation;
            doc.NetClientDetailLoc = nc.NetClientDetailLoc;
            doc.NetClientEquipId = nc.NetClientEquipId;
            doc.NetClientIP = nc.NetClientIP;
            doc.NetClientSubnet = nc.NetClientSubnet;
            doc.NetClientGateway = nc.NetClientGateway;
            doc.NetClientDns = nc.NetClientDns;

            string json = SerializeBackupDocumentJson(doc);
            StoragePathGuard.WriteTextFileAtomically(fullPath, json, new UTF8Encoding(false));
            return fullPath;
        }

        public BackupFileDescriptor[] FindBackupFiles(IEnumerable<string> customDirectories)
        {
            IEnumerable<string> dirs = customDirectories ?? _backupSearchDirectories;
            HashSet<string> seenFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            List<BackupFileDescriptor> found = new List<BackupFileDescriptor>();

            string[] patterns = new string[]
            {
                NewBackupPrefix + "*.json",
                LegacyBackupPrefix + "*.json"
            };

            foreach (string dir in dirs)
            {
                if (String.IsNullOrWhiteSpace(dir)) continue;
                try
                {
                    if (!_fixedDiskValidator.IsFixedLocalPath(dir) || !Directory.Exists(dir))
                    {
                        continue;
                    }

                    DirectoryInfo di = new DirectoryInfo(dir);
                    for (int p = 0; p < patterns.Length; p++)
                    {
                        FileInfo[] files = di.GetFiles(patterns[p], SearchOption.TopDirectoryOnly);
                        for (int f = 0; f < files.Length; f++)
                        {
                            FileInfo fi = files[f];
                            if (StoragePathGuard.HasReparsePoint(fi)) continue;
                            if (!seenFiles.Add(fi.FullName)) continue;

                            BackupFileDescriptor desc = new BackupFileDescriptor();
                            desc.FullPath = fi.FullName;
                            desc.FileName = fi.Name;
                            desc.DirectoryName = fi.DirectoryName ?? String.Empty;
                            desc.LastWriteTime = fi.LastWriteTime;
                            desc.LastWriteTimeUtc = fi.LastWriteTimeUtc;
                            desc.Length = fi.Length;
                            desc.IsLegacyPrefix = fi.Name.StartsWith(LegacyBackupPrefix, StringComparison.OrdinalIgnoreCase);
                            found.Add(desc);
                        }
                    }
                }
                catch
                {
                }
            }

            found.Sort(delegate(BackupFileDescriptor a, BackupFileDescriptor b)
            {
                int cmp = b.LastWriteTimeUtc.CompareTo(a.LastWriteTimeUtc);
                if (cmp != 0) return cmp;
                return StringComparer.OrdinalIgnoreCase.Compare(a.FileName, b.FileName);
            });

            return found.ToArray();
        }

        public NetworkBackupDocument LoadBackupJson(string filePath)
        {
            if (String.IsNullOrWhiteSpace(filePath))
            {
                throw new ArgumentException("불러올 백업 파일 경로가 비어 있습니다.", "filePath");
            }

            string fullPath = Path.GetFullPath(filePath);
            if (!String.Equals(Path.GetExtension(fullPath), ".json", StringComparison.OrdinalIgnoreCase) ||
                !_fixedDiskValidator.IsFixedLocalPath(fullPath))
            {
                throw new InvalidOperationException("고정 로컬 디스크에 있는 백업 JSON 파일을 선택해 주세요.");
            }

            if (!File.Exists(fullPath))
            {
                throw new FileNotFoundException("백업 JSON 파일을 찾을 수 없습니다.", fullPath);
            }

            string jsonText = File.ReadAllText(fullPath, Encoding.UTF8);
            return ParseBackupDocumentJson(jsonText);
        }

        public static NetworkBackupDocument ParseBackupDocumentJson(string jsonText)
        {
            if (String.IsNullOrWhiteSpace(jsonText))
            {
                throw new InvalidDataException("백업 JSON 내용이 비어 있습니다.");
            }

            string cleaned = jsonText.TrimStart('\uFEFF');
            JavaScriptSerializer serializer = new JavaScriptSerializer();
            Dictionary<string, object> raw = serializer.Deserialize<Dictionary<string, object>>(cleaned);
            if (raw == null)
            {
                throw new InvalidDataException("유효한 백업 JSON 객체가 아닙니다.");
            }

            Dictionary<string, object> map = ToCaseInsensitiveMap(raw);
            string computerName = ReadStr(map, "ComputerName");
            if (String.IsNullOrWhiteSpace(computerName) || !map.ContainsKey("IPAddress"))
            {
                throw new InvalidDataException("컴퓨터 이름(ComputerName)과 IPv4(IPAddress)가 포함된 백업 파일이 필요합니다.");
            }

            NetworkBackupDocument doc = new NetworkBackupDocument();
            doc.SavedAt = ReadStr(map, "SavedAt");
            doc.AssetId = ReadStr(map, "AssetId");
            doc.ComputerName = computerName;
            doc.Workgroup = ReadStrOrDefault(map, "Workgroup", "WORKGROUP");
            doc.ConnectionType = ReadStrOrDefault(map, "ConnectionType", "WIRED");
            doc.WifiSSID = ReadStr(map, "WifiSSID");
            doc.IsDHCP = ReadBool(map, "IsDHCP");
            doc.IPAddress = ReadStr(map, "IPAddress");
            doc.SubnetMask = ReadStrOrDefault(map, "SubnetMask", IpValidator.FixedSubnetMask);
            doc.ActualSubnetMask = ReadStrOrDefault(map, "ActualSubnetMask", doc.SubnetMask);
            doc.Gateway = ReadStr(map, "Gateway");
            doc.DnsPrimary = ReadStr(map, "DnsPrimary");
            doc.DnsSecondary = ReadStr(map, "DnsSecondary");
            doc.OldAdapter = ReadStr(map, "OldAdapter");
            doc.OldMac = ReadStr(map, "OldMac");
            doc.OldAdapterModel = ReadStr(map, "OldAdapterModel");
            doc.OldAdapterMac = ReadStrOrDefault(map, "OldAdapterMac", doc.OldMac);
            doc.OldAdapterStatus = ReadStr(map, "OldAdapterStatus");
            doc.OldAdapterLinkSpeed = ReadStr(map, "OldAdapterLinkSpeed");

            if (String.Equals(doc.ConnectionType, "WIFI", StringComparison.OrdinalIgnoreCase) ||
                Regex.IsMatch(doc.OldAdapter, @"wi-?fi|wireless|wlan|무선", RegexOptions.IgnoreCase))
            {
                doc.ConnectionType = "WIFI";
            }
            else
            {
                doc.ConnectionType = "WIRED";
            }

            object adaptersObj;
            if (map.TryGetValue("Adapters", out adaptersObj) && adaptersObj != null)
            {
                IEnumerable list = adaptersObj is IDictionary
                    ? new object[] { adaptersObj }
                    : (adaptersObj as IEnumerable);
                if (list != null)
                {
                    foreach (object item in list)
                    {
                        Dictionary<string, object> itemDict = item as Dictionary<string, object>;
                        if (itemDict == null) continue;
                        Dictionary<string, object> am = ToCaseInsensitiveMap(itemDict);
                        BackupAdapterEntry entry = new BackupAdapterEntry();
                        entry.Type = ReadStrOrDefault(am, "Type", "WIRED");
                        entry.Name = ReadStr(am, "Name");
                        entry.Model = ReadStr(am, "Model");
                        entry.Status = ReadStr(am, "Status");
                        entry.Mac = ReadStr(am, "Mac");
                        entry.LinkSpeedBps = ReadInt64(am, "LinkSpeedBps");
                        entry.LinkSpeed = ReadStr(am, "LinkSpeed");
                        entry.IsPrimary = ReadBool(am, "IsPrimary");
                        doc.Adapters.Add(entry);
                    }
                }
            }

            object excludedObj;
            if (map.TryGetValue("ExcludedAdapters", out excludedObj))
            {
                Dictionary<string, object> exDict = excludedObj as Dictionary<string, object>;
                if (exDict != null)
                {
                    Dictionary<string, object> em = ToCaseInsensitiveMap(exDict);
                    PopulateExcludedGroup(em, "Bluetooth", doc.ExcludedAdapters.Bluetooth);
                    PopulateExcludedGroup(em, "Virtual", doc.ExcludedAdapters.Virtual);
                    PopulateExcludedGroup(em, "VPN", doc.ExcludedAdapters.Vpn);
                    PopulateExcludedGroup(em, "Other", doc.ExcludedAdapters.Other);
                }
            }

            doc.NetClientAssetId = ReadStr(map, "NetClientAssetId");
            doc.NetClientEmpId = ReadStr(map, "NetClientEmpId");
            doc.NetClientUserName = ReadStr(map, "NetClientUserName");
            doc.NetClientDept = ReadStr(map, "NetClientDept");
            doc.NetClientUserDept = ReadStr(map, "NetClientUserDept");
            doc.NetClientLocation = ReadStr(map, "NetClientLocation");
            doc.NetClientDetailLoc = ReadStr(map, "NetClientDetailLoc");
            doc.NetClientEquipId = ReadStr(map, "NetClientEquipId");
            doc.NetClientIP = ReadStr(map, "NetClientIP");
            doc.NetClientSubnet = ReadStr(map, "NetClientSubnet");
            doc.NetClientGateway = ReadStr(map, "NetClientGateway");
            doc.NetClientDns = ReadStr(map, "NetClientDns");

            if (String.IsNullOrEmpty(doc.AssetId))
            {
                doc.AssetId = AssetNameClassifier.GetPreferredOldAssetName(doc.ComputerName, doc.NetClientAssetId);
            }

            return doc;
        }

        public static bool IsRecognizedBackupFileName(string fileName)
        {
            if (String.IsNullOrWhiteSpace(fileName)) return false;
            if (!fileName.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) return false;
            return fileName.StartsWith(NewBackupPrefix, StringComparison.OrdinalIgnoreCase) ||
                   fileName.StartsWith(LegacyBackupPrefix, StringComparison.OrdinalIgnoreCase);
        }

        private static string SerializeBackupDocumentJson(NetworkBackupDocument doc)
        {
            Dictionary<string, object> root = new Dictionary<string, object>();
            root["SavedAt"] = doc.SavedAt;
            root["AssetId"] = doc.AssetId;
            root["ComputerName"] = doc.ComputerName;
            root["Workgroup"] = doc.Workgroup;
            root["ConnectionType"] = doc.ConnectionType;
            root["WifiSSID"] = doc.WifiSSID;
            root["IsDHCP"] = doc.IsDHCP;
            root["IPAddress"] = doc.IPAddress;
            root["SubnetMask"] = doc.SubnetMask;
            root["ActualSubnetMask"] = doc.ActualSubnetMask;
            root["Gateway"] = doc.Gateway;
            root["DnsPrimary"] = doc.DnsPrimary;
            root["DnsSecondary"] = doc.DnsSecondary;
            root["OldAdapter"] = doc.OldAdapter;
            root["OldMac"] = doc.OldMac;
            root["OldAdapterModel"] = doc.OldAdapterModel;
            root["OldAdapterMac"] = doc.OldAdapterMac;
            root["OldAdapterStatus"] = doc.OldAdapterStatus;
            root["OldAdapterLinkSpeed"] = doc.OldAdapterLinkSpeed;

            List<Dictionary<string, object>> adapters = new List<Dictionary<string, object>>();
            for (int i = 0; i < doc.Adapters.Count; i++)
            {
                BackupAdapterEntry a = doc.Adapters[i];
                Dictionary<string, object> item = new Dictionary<string, object>();
                item["Type"] = a.Type;
                item["Name"] = a.Name;
                item["Model"] = a.Model;
                item["Status"] = a.Status;
                item["Mac"] = a.Mac;
                item["LinkSpeedBps"] = a.LinkSpeedBps;
                item["LinkSpeed"] = a.LinkSpeed;
                item["IsPrimary"] = a.IsPrimary;
                adapters.Add(item);
            }

            root["Adapters"] = adapters;

            Dictionary<string, object> excluded = new Dictionary<string, object>();
            excluded["Bluetooth"] = BuildExcludedDict(doc.ExcludedAdapters.Bluetooth);
            excluded["Virtual"] = BuildExcludedDict(doc.ExcludedAdapters.Virtual);
            excluded["VPN"] = BuildExcludedDict(doc.ExcludedAdapters.Vpn);
            excluded["Other"] = BuildExcludedDict(doc.ExcludedAdapters.Other);
            root["ExcludedAdapters"] = excluded;

            root["NetClientAssetId"] = doc.NetClientAssetId;
            root["NetClientEmpId"] = doc.NetClientEmpId;
            root["NetClientUserName"] = doc.NetClientUserName;
            root["NetClientDept"] = doc.NetClientDept;
            root["NetClientUserDept"] = doc.NetClientUserDept;
            root["NetClientLocation"] = doc.NetClientLocation;
            root["NetClientDetailLoc"] = doc.NetClientDetailLoc;
            root["NetClientEquipId"] = doc.NetClientEquipId;
            root["NetClientIP"] = doc.NetClientIP;
            root["NetClientSubnet"] = doc.NetClientSubnet;
            root["NetClientGateway"] = doc.NetClientGateway;
            root["NetClientDns"] = doc.NetClientDns;

            JavaScriptSerializer serializer = new JavaScriptSerializer();
            return serializer.Serialize(root);
        }

        private static Dictionary<string, object> BuildExcludedDict(ExcludedCategoryGroup group)
        {
            Dictionary<string, object> d = new Dictionary<string, object>();
            d["Count"] = group.Count;
            d["Names"] = group.Names.ToArray();
            return d;
        }

        private static void PopulateExcludedGroup(Dictionary<string, object> map, string key, ExcludedCategoryGroup target)
        {
            object groupObj;
            if (!map.TryGetValue(key, out groupObj) || groupObj == null) return;
            Dictionary<string, object> groupDict = groupObj as Dictionary<string, object>;
            if (groupDict == null) return;

            Dictionary<string, object> gm = ToCaseInsensitiveMap(groupDict);
            object namesObj;
            if (!gm.TryGetValue("Names", out namesObj) || namesObj == null) return;

            if (namesObj is string)
            {
                string single = ((string)namesObj).Trim();
                if (single.Length > 0) target.Names.Add(single);
                return;
            }

            IEnumerable enumerable = namesObj as IEnumerable;
            if (enumerable != null)
            {
                foreach (object n in enumerable)
                {
                    string s = (Convert.ToString(n) ?? String.Empty).Trim();
                    if (s.Length > 0) target.Names.Add(s);
                }
            }
        }

        private static Dictionary<string, object> ToCaseInsensitiveMap(Dictionary<string, object> source)
        {
            Dictionary<string, object> map = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
            foreach (KeyValuePair<string, object> pair in source)
            {
                if (!String.IsNullOrEmpty(pair.Key) && !map.ContainsKey(pair.Key))
                {
                    map[pair.Key] = pair.Value;
                }
            }

            return map;
        }

        private static string ReadStr(Dictionary<string, object> map, string key)
        {
            object val;
            if (!map.TryGetValue(key, out val) || val == null) return String.Empty;
            return Convert.ToString(val).Trim();
        }

        private static string ReadStrOrDefault(Dictionary<string, object> map, string key, string fallback)
        {
            string val = ReadStr(map, key);
            return String.IsNullOrEmpty(val) ? fallback : val;
        }

        private static bool ReadBool(Dictionary<string, object> map, string key)
        {
            object val;
            if (!map.TryGetValue(key, out val) || val == null) return false;
            if (val is bool) return (bool)val;
            bool parsed;
            return Boolean.TryParse(Convert.ToString(val), out parsed) && parsed;
        }

        private static long ReadInt64(Dictionary<string, object> map, string key)
        {
            object val;
            if (!map.TryGetValue(key, out val) || val == null) return 0L;
            try { return Convert.ToInt64(val); }
            catch { return 0L; }
        }

        private static string[] GetDefaultBackupDirectories()
        {
            List<string> dirs = new List<string>();
            string desktop = Environment.GetFolderPath(Environment.SpecialFolder.Desktop);
            string commonDesktop = Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory);
            if (!String.IsNullOrWhiteSpace(desktop)) dirs.Add(desktop);
            if (!String.IsNullOrWhiteSpace(commonDesktop)) dirs.Add(commonDesktop);
            dirs.Add(@"C:\");
            dirs.Add(@"D:\");
            return dirs.ToArray();
        }
    }
}
