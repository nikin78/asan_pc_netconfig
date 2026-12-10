using System;
using System.Collections.Generic;

namespace AsanPcNetConfig.Models
{
    // =========================================================================
    // 1. Site Configuration Models
    // =========================================================================
    public enum SiteConfigSourceKind
    {
        Missing = 0,
        Process = 1,
        User = 2,
        Machine = 3,
        LocalJson = 4,
        Embedded = 5
    }

    [Flags]
    public enum SiteFeatureFlags
    {
        None = 0,
        Dns = 1,
        Wifi = 2,
        Ping = 4,
        Support = 8,
        All = Dns | Wifi | Ping | Support
    }

    public sealed class SiteConfigKeys
    {
        public const string DnsPrimary = "ASAN_DNS_PRIMARY";
        public const string DnsSecondary = "ASAN_DNS_SECONDARY";
        public const string WifiSsid = "ASAN_WIFI_SSID";
        public const string BackupServer = "ASAN_BACKUP_SERVER";
        public const string SupportExtension = "ASAN_SUPPORT_EXTENSION";

        public static readonly string[] AllKeys = new string[]
        {
            DnsPrimary,
            DnsSecondary,
            WifiSsid,
            BackupServer,
            SupportExtension
        };
    }

    public sealed class SiteConfigSnapshot
    {
        public string DnsPrimary { get; set; }
        public string DnsSecondary { get; set; }
        public string WifiSsid { get; set; }
        public string BackupServerIp { get; set; }
        public string SupportExtension { get; set; }
        public Dictionary<string, SiteConfigSourceKind> Sources { get; private set; }

        public bool IsUnconfigured
        {
            get
            {
                return String.IsNullOrEmpty(DnsPrimary)
                    && String.IsNullOrEmpty(DnsSecondary)
                    && String.IsNullOrEmpty(WifiSsid)
                    && String.IsNullOrEmpty(BackupServerIp)
                    && String.IsNullOrEmpty(SupportExtension);
            }
        }

        public bool IsFullyConfigured
        {
            get { return GetMissingSettings(SiteFeatureFlags.All).Length == 0; }
        }

        public SiteConfigSnapshot()
        {
            DnsPrimary = String.Empty;
            DnsSecondary = String.Empty;
            WifiSsid = String.Empty;
            BackupServerIp = String.Empty;
            SupportExtension = String.Empty;
            Sources = new Dictionary<string, SiteConfigSourceKind>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < SiteConfigKeys.AllKeys.Length; i++)
            {
                Sources[SiteConfigKeys.AllKeys[i]] = SiteConfigSourceKind.Missing;
            }
        }

        public string GetValue(string key)
        {
            if (String.Equals(key, SiteConfigKeys.DnsPrimary, StringComparison.OrdinalIgnoreCase)) return DnsPrimary;
            if (String.Equals(key, SiteConfigKeys.DnsSecondary, StringComparison.OrdinalIgnoreCase)) return DnsSecondary;
            if (String.Equals(key, SiteConfigKeys.WifiSsid, StringComparison.OrdinalIgnoreCase)) return WifiSsid;
            if (String.Equals(key, SiteConfigKeys.BackupServer, StringComparison.OrdinalIgnoreCase)) return BackupServerIp;
            if (String.Equals(key, SiteConfigKeys.SupportExtension, StringComparison.OrdinalIgnoreCase)) return SupportExtension;
            return String.Empty;
        }

        public string[] GetMissingSettings(SiteFeatureFlags features)
        {
            List<string> required = new List<string>();
            if ((features & SiteFeatureFlags.Dns) != 0)
            {
                AddUnique(required, SiteConfigKeys.DnsPrimary);
                AddUnique(required, SiteConfigKeys.DnsSecondary);
            }

            if ((features & SiteFeatureFlags.Wifi) != 0)
            {
                AddUnique(required, SiteConfigKeys.WifiSsid);
            }

            if ((features & SiteFeatureFlags.Ping) != 0)
            {
                AddUnique(required, SiteConfigKeys.DnsPrimary);
                AddUnique(required, SiteConfigKeys.BackupServer);
            }

            if ((features & SiteFeatureFlags.Support) != 0)
            {
                AddUnique(required, SiteConfigKeys.SupportExtension);
            }

            List<string> missing = new List<string>();
            for (int i = 0; i < required.Count; i++)
            {
                string key = required[i];
                if (String.IsNullOrEmpty(GetValue(key)))
                {
                    missing.Add(key);
                }
            }

            return missing.ToArray();
        }

        private static void AddUnique(List<string> list, string value)
        {
            if (!list.Contains(value))
            {
                list.Add(value);
            }
        }
    }

    // =========================================================================
    // 2. Asset DB Models
    // =========================================================================
    public enum AssetCategory
    {
        Invalid = 0,
        Recycle = 1,
        Disposal = 2,
        Other = 3
    }

    public sealed class AssetNameAnalysis
    {
        public bool IsValidFormat { get; private set; }
        public string Normalized { get; private set; }
        public string ModelCode { get; private set; }
        public AssetCategory Category { get; private set; }

        public AssetNameAnalysis(bool isValidFormat, string normalized, string modelCode, AssetCategory category)
        {
            IsValidFormat = isValidFormat;
            Normalized = normalized ?? String.Empty;
            ModelCode = modelCode ?? "N/A";
            Category = category;
        }
    }

    public enum AssetDbSourceKind
    {
        None = 0,
        LaunchFolderCsv = 1,
        LocalAppDataCsv = 2,
        LocalDiskCsv = 3,
        EmbeddedResource = 4,
        RawHospitalCsv = 5,
        UpdatedLocalCsv = 6
    }

    public sealed class AssetRecord
    {
        public string OldID { get; set; }
        public string NewID { get; set; }
        public bool ReissuedFlag { get; set; }
        public string WorkType { get; set; }
        public string Shift { get; set; }
        public string Dept { get; set; }
        public string Location { get; set; }
        public string DB_IP { get; set; }

        public AssetRecord()
        {
            OldID = String.Empty;
            NewID = String.Empty;
            WorkType = String.Empty;
            Shift = String.Empty;
            Dept = String.Empty;
            Location = String.Empty;
            DB_IP = String.Empty;
        }
    }

    public sealed class AssetLookupResult
    {
        public bool Found { get; set; }
        public string MatchBy { get; set; }
        public AssetRecord Record { get; set; }
        public AssetRecord[] Candidates { get; set; }

        public bool HasMultipleIpCandidates
        {
            get { return !Found && Candidates != null && Candidates.Length > 1; }
        }

        public AssetLookupResult()
        {
            MatchBy = String.Empty;
            Candidates = new AssetRecord[0];
        }
    }

    public sealed class AssetDbUpdateResult
    {
        public string SavedPath { get; set; }
        public int TotalRecords { get; set; }
        public int MappedRecords { get; set; }
        public string StatusText { get; set; }

        public AssetDbUpdateResult()
        {
            SavedPath = String.Empty;
            StatusText = String.Empty;
        }
    }

    // =========================================================================
    // 3. Network / Multi-Adapter / Backup Models
    // =========================================================================
    public enum AdapterConnectionType
    {
        Unknown = 0,
        Wired = 1,
        Wifi = 2
    }

    public enum IpDadState
    {
        Unknown = 0,
        Invalid = 1,
        Tentative = 2,
        Duplicate = 3,
        Deprecated = 4,
        Preferred = 5
    }

    public sealed class AdapterIpEntry
    {
        public string IpAddress { get; set; }
        public string SubnetMask { get; set; }
        public int PrefixLength { get; set; }
        public IpDadState DadState { get; set; }

        public AdapterIpEntry()
        {
            IpAddress = String.Empty;
            SubnetMask = String.Empty;
            PrefixLength = 24;
            DadState = IpDadState.Preferred;
        }
    }

    public sealed class AdapterActiveIpv4
    {
        public bool? IsDhcpEnabled { get; set; }
        public List<AdapterIpEntry> Addresses { get; private set; }
        public List<string> Gateways { get; private set; }
        public List<string> DnsServers { get; private set; }

        public string PrimaryGateway
        {
            get { return Gateways.Count > 0 ? Gateways[0] : String.Empty; }
        }

        public AdapterActiveIpv4()
        {
            Addresses = new List<AdapterIpEntry>();
            Gateways = new List<string>();
            DnsServers = new List<string>();
        }
    }

    public sealed class AdapterRegistryIpv4
    {
        public string RegistryPath { get; set; }
        public int? EnableDhcp { get; set; }
        public string[] IpAddresses { get; set; }
        public string[] SubnetMasks { get; set; }
        public string[] Gateways { get; set; }
        public string NameServer { get; set; }

        public string PrimaryIp
        {
            get { return IpAddresses != null && IpAddresses.Length > 0 ? IpAddresses[0] : String.Empty; }
        }

        public string PrimarySubnet
        {
            get { return SubnetMasks != null && SubnetMasks.Length > 0 ? SubnetMasks[0] : String.Empty; }
        }

        public string PrimaryGateway
        {
            get { return Gateways != null && Gateways.Length > 0 ? Gateways[0] : String.Empty; }
        }

        public AdapterRegistryIpv4()
        {
            RegistryPath = String.Empty;
            IpAddresses = new string[0];
            SubnetMasks = new string[0];
            Gateways = new string[0];
            NameServer = String.Empty;
        }
    }

    public sealed class NetworkAdapterInfo
    {
        public int InterfaceIndex { get; set; }
        public string InterfaceGuid { get; set; }
        public string Name { get; set; }
        public string InterfaceDescription { get; set; }
        public string MacAddress { get; set; }
        public string Status { get; set; }
        public long LinkSpeedBitsPerSecond { get; set; }
        public AdapterConnectionType ConnectionType { get; set; }
        public string NdisPhysicalMedium { get; set; }
        public string MediaType { get; set; }
        public string PnpDeviceId { get; set; }
        public int NetworkInterfaceTypeCode { get; set; }
        public bool IsVirtual { get; set; }
        public bool IsHardwareInterface { get; set; }
        public bool FromWmi { get; set; }

        public string ConnectionTypeCode
        {
            get
            {
                if (ConnectionType == AdapterConnectionType.Wifi) return "WIFI";
                if (ConnectionType == AdapterConnectionType.Wired) return "WIRED";
                return "UNKNOWN";
            }
        }

        public string LinkSpeedText
        {
            get
            {
                if (LinkSpeedBitsPerSecond <= 0) return String.Empty;
                if (LinkSpeedBitsPerSecond >= 1000000000L)
                {
                    double gbps = LinkSpeedBitsPerSecond / 1000000000.0;
                    return gbps == Math.Floor(gbps)
                        ? String.Format("{0:0} Gbps", gbps)
                        : String.Format("{0:0.#} Gbps", gbps);
                }

                if (LinkSpeedBitsPerSecond >= 1000000L)
                {
                    return String.Format("{0:0} Mbps", LinkSpeedBitsPerSecond / 1000000.0);
                }

                return String.Format("{0} bps", LinkSpeedBitsPerSecond);
            }
        }

        public NetworkAdapterInfo()
        {
            InterfaceGuid = String.Empty;
            Name = String.Empty;
            InterfaceDescription = String.Empty;
            MacAddress = String.Empty;
            Status = "Disconnected";
            NdisPhysicalMedium = String.Empty;
            MediaType = String.Empty;
            PnpDeviceId = String.Empty;
            IsHardwareInterface = true;
        }
    }

    public sealed class ExcludedCategoryGroup
    {
        public int Count
        {
            get { return Names.Count; }
        }

        public List<string> Names { get; private set; }

        public ExcludedCategoryGroup()
        {
            Names = new List<string>();
        }
    }

    public sealed class ExcludedAdapterSummary
    {
        public ExcludedCategoryGroup Bluetooth { get; private set; }
        public ExcludedCategoryGroup Virtual { get; private set; }
        public ExcludedCategoryGroup Vpn { get; private set; }
        public ExcludedCategoryGroup Other { get; private set; }

        public int TotalExcludedCount
        {
            get { return Bluetooth.Count + Virtual.Count + Vpn.Count + Other.Count; }
        }

        public ExcludedAdapterSummary()
        {
            Bluetooth = new ExcludedCategoryGroup();
            Virtual = new ExcludedCategoryGroup();
            Vpn = new ExcludedCategoryGroup();
            Other = new ExcludedCategoryGroup();
        }
    }

    public sealed class AdapterInventorySnapshot
    {
        public List<NetworkAdapterInfo> Devices { get; private set; }
        public Dictionary<int, AdapterActiveIpv4> ActiveIpv4ByIndex { get; private set; }
        public ExcludedAdapterSummary Excluded { get; private set; }
        public bool UsedWmiFallback { get; set; }

        public AdapterInventorySnapshot()
        {
            Devices = new List<NetworkAdapterInfo>();
            ActiveIpv4ByIndex = new Dictionary<int, AdapterActiveIpv4>();
            Excluded = new ExcludedAdapterSummary();
        }
    }

    public sealed class BackupAdapterEntry
    {
        public string Type { get; set; }
        public string Name { get; set; }
        public string Model { get; set; }
        public string Status { get; set; }
        public string Mac { get; set; }
        public long LinkSpeedBps { get; set; }
        public string LinkSpeed { get; set; }
        public bool IsPrimary { get; set; }

        public BackupAdapterEntry()
        {
            Type = "WIRED";
            Name = String.Empty;
            Model = String.Empty;
            Status = String.Empty;
            Mac = String.Empty;
            LinkSpeed = String.Empty;
        }
    }

    public sealed class SystemNetworkSnapshot
    {
        public string ComputerName { get; set; }
        public string PendingName { get; set; }
        public string Workgroup { get; set; }
        public string ConnectionType { get; set; }
        public string WifiSsid { get; set; }
        public string LinkStatus { get; set; }
        public long LinkSpeedBitsPerSecond { get; set; }
        public string LinkSpeedText { get; set; }
        public bool IsCableUnplugged { get; set; }
        public bool IsDhcp { get; set; }
        public string IpAddress { get; set; }
        public string SubnetMask { get; set; }
        public string ActualSubnetMask { get; set; }
        public string Gateway { get; set; }
        public string DnsPrimary { get; set; }
        public string DnsSecondary { get; set; }
        public string[] ActiveDns { get; set; }
        public string AdapterName { get; set; }
        public string AdapterGuid { get; set; }
        public int AdapterIndex { get; set; }
        public string AdapterModel { get; set; }
        public string MacAddress { get; set; }

        public SystemNetworkSnapshot()
        {
            ComputerName = String.Empty;
            PendingName = String.Empty;
            Workgroup = "WORKGROUP";
            ConnectionType = "WIRED";
            WifiSsid = String.Empty;
            LinkStatus = "None";
            LinkSpeedText = String.Empty;
            IpAddress = "0.0.0.0";
            SubnetMask = "255.255.255.0";
            ActualSubnetMask = "255.255.255.0";
            Gateway = "0.0.0.0";
            DnsPrimary = String.Empty;
            DnsSecondary = String.Empty;
            ActiveDns = new string[0];
            AdapterName = String.Empty;
            AdapterGuid = String.Empty;
            AdapterModel = String.Empty;
            MacAddress = String.Empty;
        }
    }

    public sealed class NetworkBackupDocument
    {
        public string SavedAt { get; set; }
        public string AssetId { get; set; }
        public string ComputerName { get; set; }
        public string Workgroup { get; set; }
        public string ConnectionType { get; set; }
        public string WifiSSID { get; set; }
        public bool IsDHCP { get; set; }
        public string IPAddress { get; set; }
        public string SubnetMask { get; set; }
        public string ActualSubnetMask { get; set; }
        public string Gateway { get; set; }
        public string DnsPrimary { get; set; }
        public string DnsSecondary { get; set; }
        public string OldAdapter { get; set; }
        public string OldMac { get; set; }
        public string OldAdapterModel { get; set; }
        public string OldAdapterMac { get; set; }
        public string OldAdapterStatus { get; set; }
        public string OldAdapterLinkSpeed { get; set; }
        public List<BackupAdapterEntry> Adapters { get; set; }
        public ExcludedAdapterSummary ExcludedAdapters { get; set; }

        public string NetClientAssetId { get; set; }
        public string NetClientEmpId { get; set; }
        public string NetClientUserName { get; set; }
        public string NetClientDept { get; set; }
        public string NetClientUserDept { get; set; }
        public string NetClientLocation { get; set; }
        public string NetClientDetailLoc { get; set; }
        public string NetClientEquipId { get; set; }
        public string NetClientIP { get; set; }
        public string NetClientSubnet { get; set; }
        public string NetClientGateway { get; set; }
        public string NetClientDns { get; set; }

        public NetworkBackupDocument()
        {
            SavedAt = String.Empty;
            AssetId = String.Empty;
            ComputerName = String.Empty;
            Workgroup = "WORKGROUP";
            ConnectionType = "WIRED";
            WifiSSID = String.Empty;
            IPAddress = String.Empty;
            SubnetMask = "255.255.255.0";
            ActualSubnetMask = "255.255.255.0";
            Gateway = String.Empty;
            DnsPrimary = String.Empty;
            DnsSecondary = String.Empty;
            OldAdapter = String.Empty;
            OldMac = String.Empty;
            OldAdapterModel = String.Empty;
            OldAdapterMac = String.Empty;
            OldAdapterStatus = String.Empty;
            OldAdapterLinkSpeed = String.Empty;
            Adapters = new List<BackupAdapterEntry>();
            ExcludedAdapters = new ExcludedAdapterSummary();
            NetClientAssetId = String.Empty;
            NetClientEmpId = String.Empty;
            NetClientUserName = String.Empty;
            NetClientDept = String.Empty;
            NetClientUserDept = String.Empty;
            NetClientLocation = String.Empty;
            NetClientDetailLoc = String.Empty;
            NetClientEquipId = String.Empty;
            NetClientIP = String.Empty;
            NetClientSubnet = String.Empty;
            NetClientGateway = String.Empty;
            NetClientDns = String.Empty;
        }
    }

    public sealed class BackupFileDescriptor
    {
        public string FullPath { get; set; }
        public string FileName { get; set; }
        public string DirectoryName { get; set; }
        public DateTime LastWriteTime { get; set; }
        public DateTime LastWriteTimeUtc { get; set; }
        public long Length { get; set; }
        public bool IsLegacyPrefix { get; set; }

        public BackupFileDescriptor()
        {
            FullPath = String.Empty;
            FileName = String.Empty;
            DirectoryName = String.Empty;
        }
    }

    // =========================================================================
    // 4. Wi-Fi & IPv4 Activation & Identity Models
    // =========================================================================
    public sealed class WifiConnectionStatus
    {
        public bool Connected { get; set; }
        public string Ssid { get; set; }
        public string Bssid { get; set; }
        public string State { get; set; }

        public WifiConnectionStatus()
        {
            Ssid = String.Empty;
            Bssid = String.Empty;
            State = String.Empty;
        }
    }

    public sealed class WifiSetupExecutionResult
    {
        public bool Succeeded { get; set; }
        public bool UsedXmlProfileFallback { get; set; }
        public bool ConnectAttempted { get; set; }
        public string SelectedPath { get; set; }
        public string WorkingDirectoryUsed { get; set; }
        public string ProfileXmlPath { get; set; }
        public string Message { get; set; }

        public WifiSetupExecutionResult()
        {
            SelectedPath = String.Empty;
            WorkingDirectoryUsed = String.Empty;
            ProfileXmlPath = String.Empty;
            Message = String.Empty;
        }
    }

    public enum Ipv4ApplyStatus
    {
        Failed = 0,
        Active = 1,
        PersistentOnly = 2,
        Duplicate = 3
    }

    public sealed class Ipv4VerificationSnapshot
    {
        public bool Duplicate { get; set; }
        public bool Active { get; set; }
        public bool Tentative { get; set; }
        public bool Persistent { get; set; }
        public AdapterRegistryIpv4 Registry { get; set; }
        public AdapterActiveIpv4 Network { get; set; }
    }

    public sealed class Ipv4ApplyResult
    {
        public Ipv4ApplyStatus Status { get; set; }
        public bool ShortCircuitedAfterNetsh { get; set; }
        public bool UsedWmiStage { get; set; }
        public bool UsedRegistryStage { get; set; }
        public bool UsedWiredResetStage { get; set; }
        public int PollIterations { get; set; }
        public Ipv4VerificationSnapshot FinalVerification { get; set; }
        public string DiagnosticSummary { get; set; }

        public bool IsSucceeded
        {
            get { return Status == Ipv4ApplyStatus.Active || Status == Ipv4ApplyStatus.PersistentOnly; }
        }

        public Ipv4ApplyResult()
        {
            DiagnosticSummary = String.Empty;
        }
    }

    public sealed class PingProbeResult
    {
        public string Label { get; set; }
        public string Address { get; set; }
        public bool Succeeded { get; set; }
        public string StatusText { get; set; }
        public long RoundtripMilliseconds { get; set; }

        public PingProbeResult()
        {
            Label = String.Empty;
            Address = String.Empty;
            StatusText = String.Empty;
        }
    }

    public sealed class ActivationPingResult
    {
        public bool AllSucceeded { get; set; }
        public string[] MissingSettings { get; set; }
        public List<PingProbeResult> Probes { get; private set; }

        public ActivationPingResult()
        {
            MissingSettings = new string[0];
            Probes = new List<PingProbeResult>();
        }
    }

    public sealed class ActivationSupportCard
    {
        public string IpAddress { get; set; }
        public string MacAddress { get; set; }
        public string OldAssetId { get; set; }
        public string NewAssetId { get; set; }
        public string SupportExtension { get; set; }

        public ActivationSupportCard()
        {
            IpAddress = String.Empty;
            MacAddress = "확인 필요";
            OldAssetId = "확인 필요";
            NewAssetId = "확인 필요";
            SupportExtension = String.Empty;
        }
    }

    public sealed class ComputerIdentitySnapshot
    {
        public string ActiveComputerName { get; set; }
        public string PendingComputerName { get; set; }
        public string Workgroup { get; set; }
        public bool IsPartOfDomain { get; set; }
        public bool UsedWmiFallback { get; set; }

        public bool HasPendingRename
        {
            get
            {
                return !String.IsNullOrEmpty(PendingComputerName)
                    && !String.Equals(ActiveComputerName, PendingComputerName, StringComparison.OrdinalIgnoreCase);
            }
        }

        public ComputerIdentitySnapshot()
        {
            ActiveComputerName = String.Empty;
            PendingComputerName = String.Empty;
            Workgroup = "WORKGROUP";
        }
    }

    public sealed class IdentityApplyResult
    {
        public bool Succeeded { get; set; }
        public bool ComputerNameChanged { get; set; }
        public bool WorkgroupChanged { get; set; }
        public bool RebootRequired { get; set; }
        public bool ManualActionRequired { get; set; }
        public string ErrorMessage { get; set; }

        public IdentityApplyResult()
        {
            ErrorMessage = String.Empty;
        }
    }

    // =========================================================================
    // 5. NetClient6 & AutoBugReport Models
    // =========================================================================
    public sealed class NetClient6ControlIds
    {
        public const int EmpId = 1050;
        public const int UserName = 1051;
        public const int UserDept = 1053;
        public const int IpAddress = 1055;
        public const int SubnetMask = 1057;
        public const int Gateway = 1059;
        public const int Dns = 1061;
        public const int EquipId = 1063;
        public const int AssetId = 1070;
        public const int Dept = 1085;
        public const int Location = 1087;
        public const int DetailLocation = 1089;
        public const int BasicPageContainer = 5034;

        public static readonly int[] AllReadIds = new int[]
        {
            AssetId, EmpId, UserName, Dept, UserDept, Location, DetailLocation, EquipId,
            IpAddress, SubnetMask, Gateway, Dns
        };

        public static readonly int[] PrimaryWindowProbeIds = new int[]
        {
            AssetId, EmpId, UserName, Dept, UserDept, Location, DetailLocation, EquipId
        };
    }

    public sealed class NetClient6Info
    {
        public bool ProcessRunning { get; set; }
        public string NetClientAssetId { get; set; }
        public string NetClientEmpId { get; set; }
        public string NetClientUserName { get; set; }
        public string NetClientDept { get; set; }
        public string NetClientUserDept { get; set; }
        public string NetClientLocation { get; set; }
        public string NetClientDetailLoc { get; set; }
        public string NetClientEquipId { get; set; }
        public string NetClientIP { get; set; }
        public string NetClientSubnet { get; set; }
        public string NetClientGateway { get; set; }
        public string NetClientDns { get; set; }

        public NetClient6Info()
        {
            NetClientAssetId = String.Empty;
            NetClientEmpId = String.Empty;
            NetClientUserName = String.Empty;
            NetClientDept = String.Empty;
            NetClientUserDept = String.Empty;
            NetClientLocation = String.Empty;
            NetClientDetailLoc = String.Empty;
            NetClientEquipId = String.Empty;
            NetClientIP = String.Empty;
            NetClientSubnet = String.Empty;
            NetClientGateway = String.Empty;
            NetClientDns = String.Empty;
        }
    }

    public sealed class NetClient6WindowState
    {
        public bool IsRunning { get; set; }
        public IntPtr WindowHandle { get; set; }
        public int ControlCount { get; set; }
        public string InstalledExePath { get; set; }

        public NetClient6WindowState()
        {
            InstalledExePath = String.Empty;
        }
    }

    public sealed class NetClient6WriteResult
    {
        public string Status { get; set; }
        public Dictionary<int, string> AutoFilled { get; private set; }
        public Dictionary<int, string> ManualRequired { get; private set; }
        public Dictionary<int, string> Reasons { get; private set; }
        public Dictionary<int, string> ReadBack { get; private set; }

        public NetClient6WriteResult()
        {
            Status = "Completed";
            AutoFilled = new Dictionary<int, string>();
            ManualRequired = new Dictionary<int, string>();
            Reasons = new Dictionary<int, string>();
            ReadBack = new Dictionary<int, string>();
        }
    }

    public sealed class BugReportSavedEventArgs : EventArgs
    {
        public string ReportFilePath { get; private set; }
        public string LogFilePath { get; private set; }
        public string Context { get; private set; }
        public string MaskedSummary { get; private set; }
        public DateTime Timestamp { get; private set; }

        public BugReportSavedEventArgs(
            string reportFilePath,
            string logFilePath,
            string context,
            string maskedSummary,
            DateTime timestamp)
        {
            ReportFilePath = reportFilePath ?? String.Empty;
            LogFilePath = logFilePath ?? String.Empty;
            Context = context ?? String.Empty;
            MaskedSummary = maskedSummary ?? String.Empty;
            Timestamp = timestamp;
        }
    }
}
