using System;
using System.Collections.Generic;
using System.Text;
using AsanPcNetConfig.Core;
using AsanPcNetConfig.Models;
using AsanPcNetConfig.Services;

namespace AsanPcNetConfig.UI
{
    public enum NetClientFieldState
    {
        ManualRequired = 0,
        AutoFilled = 1,
        Empty = 2,
        Reference = 3
    }

    public sealed class NetClientFieldItem
    {
        public int Order { get; set; }
        public int ControlId { get; set; }
        public string Label { get; set; }
        public string Value { get; set; }
        public bool IsReference { get; set; }
        public NetClientFieldState State { get; set; }
        public string Reason { get; set; }

        public NetClientFieldItem()
        {
            Label = String.Empty;
            Value = String.Empty;
            Reason = String.Empty;
        }
    }

    public sealed class AppSessionContext
    {
        public SiteConfigService SiteConfigService { get; private set; }
        public AssetDbService AssetDbService { get; private set; }
        public NetworkService NetworkService { get; private set; }
        public WifiSetupService WifiSetupService { get; private set; }
        public Ipv4ActivationService Ipv4ActivationService { get; private set; }
        public IdentityService IdentityService { get; private set; }
        public NetClient6Service NetClient6Service { get; private set; }
        public AutoBugReportService BugReportService { get; private set; }
        public IFixedDiskValidator FixedDiskValidator { get; private set; }
        public bool AllowSystemReboot { get; set; }

        public SiteConfigSnapshot SiteConfig { get; set; }
        public ComputerIdentitySnapshot Identity { get; set; }
        public AdapterInventorySnapshot Inventory { get; set; }
        public SystemNetworkSnapshot CurrentSnapshot { get; set; }
        public NetworkAdapterInfo SelectedBackupAdapter { get; set; }
        public NetClient6Info NetClientInfo { get; set; }
        public WifiConnectionStatus WifiStatus { get; set; }
        public BackupFileDescriptor[] BackupFiles { get; set; }
        public NetworkBackupDocument ActiveBackupDocument { get; set; }
        public string ActiveBackupFilePath { get; set; }
        public AssetRecord SelectedRestoreRecord { get; set; }
        public NetClient6WriteResult LastNetClientWriteResult { get; set; }
        public bool IsNetworkActivated { get; set; }

        public string TargetAssetName { get; set; }
        public string TargetIpAddress { get; set; }
        public string TargetGateway { get; set; }

        public AppSessionContext()
            : this(null, null, null, null, null, null, null, null, null)
        {
        }

        public AppSessionContext(
            SiteConfigService siteConfigService,
            AssetDbService assetDbService,
            NetworkService networkService,
            WifiSetupService wifiSetupService,
            Ipv4ActivationService ipv4ActivationService,
            IdentityService identityService,
            NetClient6Service netClient6Service,
            AutoBugReportService bugReportService,
            IFixedDiskValidator fixedDiskValidator)
        {
            SiteConfigService = siteConfigService ?? new SiteConfigService();
            AssetDbService = assetDbService ?? new AssetDbService();
            NetworkService = networkService ?? new NetworkService();
            WifiSetupService = wifiSetupService ?? new WifiSetupService();
            Ipv4ActivationService = ipv4ActivationService ?? new Ipv4ActivationService();
            IdentityService = identityService ?? new IdentityService();
            NetClient6Service = netClient6Service ?? new NetClient6Service();
            BugReportService = bugReportService ?? AutoBugReportService.Default;
            FixedDiskValidator = fixedDiskValidator ?? DefaultFixedDiskValidator.Instance;
            AllowSystemReboot = true;

            SiteConfig = new SiteConfigSnapshot();
            Identity = new ComputerIdentitySnapshot();
            Inventory = new AdapterInventorySnapshot();
            CurrentSnapshot = new SystemNetworkSnapshot();
            NetClientInfo = new NetClient6Info();
            WifiStatus = new WifiConnectionStatus();
            BackupFiles = new BackupFileDescriptor[0];
            ActiveBackupFilePath = String.Empty;
            TargetAssetName = String.Empty;
            TargetIpAddress = String.Empty;
            TargetGateway = String.Empty;
        }

        public static string FormatAdapterDisplay(NetworkAdapterInfo nic)
        {
            if (nic == null)
            {
                return "감지된 물리 어댑터 없음";
            }

            string typeTag = nic.ConnectionType == AdapterConnectionType.Wifi ? "[무선]" : "[유선]";
            string model = String.IsNullOrWhiteSpace(nic.InterfaceDescription) ? "모델 정보 없음" : nic.InterfaceDescription.Trim();
            string statusText = FormatAdapterStatus(nic.Status);
            return String.Format("{0} {1} · {2} · {3}", typeTag, nic.Name, model, statusText);
        }

        public static string FormatAdapterStatus(string status)
        {
            if (String.Equals(status, "Up", StringComparison.OrdinalIgnoreCase)) return "연결됨";
            if (String.Equals(status, "Disabled", StringComparison.OrdinalIgnoreCase)) return "사용 안 함";
            if (String.Equals(status, "Disconnected", StringComparison.OrdinalIgnoreCase)) return "연결 끊김";
            return String.IsNullOrWhiteSpace(status) ? "상태 미확인" : status;
        }

        public static string FormatExcludedSummary(ExcludedAdapterSummary excluded)
        {
            if (excluded == null || excluded.TotalExcludedCount == 0)
            {
                return "제외된 블루투스·가상 어댑터 없음";
            }

            List<string> parts = new List<string>();
            if (excluded.Bluetooth.Count > 0) parts.Add("블루투스 " + excluded.Bluetooth.Count);
            if (excluded.Virtual.Count > 0) parts.Add("가상 " + excluded.Virtual.Count);
            if (excluded.Vpn.Count > 0) parts.Add("VPN " + excluded.Vpn.Count);
            if (excluded.Other.Count > 0) parts.Add("기타 " + excluded.Other.Count);
            return "제외된 어댑터(클릭하여 상세 보기): " + String.Join(" · ", parts.ToArray());
        }

        public static string FormatExcludedDetail(ExcludedAdapterSummary excluded)
        {
            if (excluded == null || excluded.TotalExcludedCount == 0)
            {
                return "제외된 블루투스·가상·VPN 어댑터가 없습니다.";
            }

            StringBuilder sb = new StringBuilder();
            AppendExcludedSection(sb, "블루투스", excluded.Bluetooth);
            AppendExcludedSection(sb, "가상 어댑터", excluded.Virtual);
            AppendExcludedSection(sb, "VPN", excluded.Vpn);
            AppendExcludedSection(sb, "기타", excluded.Other);
            return sb.ToString().TrimEnd();
        }

        public static string FormatAssetCategoryText(AssetNameAnalysis analysis)
        {
            if (analysis == null || !analysis.IsValidFormat)
            {
                return "표준 자산번호 형식 아님";
            }

            switch (analysis.Category)
            {
                case AssetCategory.Recycle:
                    return String.Format("{0} · 재활용 대상", analysis.ModelCode);
                case AssetCategory.Disposal:
                    return String.Format("{0} · 폐기 대상", analysis.ModelCode);
                default:
                    return String.Format("{0} · 기타 기종", analysis.ModelCode);
            }
        }

        public List<NetClientFieldItem> BuildNetClientFieldItems(
            string targetAssetId,
            string targetIp,
            string targetGateway,
            NetClient6WriteResult writeResult)
        {
            NetworkBackupDocument src = ActiveBackupDocument;
            NetClient6Info live = NetClientInfo;
            AssetRecord rec = SelectedRestoreRecord;

            string assetId = FirstNonEmpty(
                AssetNameClassifier.NormalizeAssetId(targetAssetId),
                rec != null ? AssetNameClassifier.NormalizeAssetId(rec.NewID) : String.Empty,
                Identity != null ? AssetNameClassifier.NormalizeAssetId(Identity.PendingComputerName) : String.Empty,
                Identity != null ? AssetNameClassifier.NormalizeAssetId(Identity.ActiveComputerName) : String.Empty);

            string empId = FirstNonEmpty(
                src != null ? src.NetClientEmpId : String.Empty,
                live != null ? live.NetClientEmpId : String.Empty);

            string userName = FirstNonEmpty(
                src != null ? src.NetClientUserName : String.Empty,
                live != null ? live.NetClientUserName : String.Empty);

            string dept = FirstNonEmpty(
                src != null ? src.NetClientDept : String.Empty,
                rec != null ? rec.Dept : String.Empty,
                live != null ? live.NetClientDept : String.Empty);

            string userDept = FirstNonEmpty(
                src != null ? src.NetClientUserDept : String.Empty,
                src != null ? src.NetClientDept : String.Empty,
                live != null ? live.NetClientUserDept : String.Empty);

            string location = FirstNonEmpty(
                src != null ? src.NetClientLocation : String.Empty,
                rec != null ? rec.Location : String.Empty,
                live != null ? live.NetClientLocation : String.Empty);

            string detailLoc = FirstNonEmpty(
                src != null ? src.NetClientDetailLoc : String.Empty,
                live != null ? live.NetClientDetailLoc : String.Empty);

            string equipId = FirstNonEmpty(
                src != null ? src.NetClientEquipId : String.Empty,
                live != null ? live.NetClientEquipId : String.Empty);

            string ipVal = FirstNonEmpty(
                IpValidator.IsValidNonZeroIPv4(targetIp) ? targetIp.Trim() : String.Empty,
                src != null && IpValidator.IsValidNonZeroIPv4(src.IPAddress) ? src.IPAddress : String.Empty,
                CurrentSnapshot != null && IpValidator.IsValidNonZeroIPv4(CurrentSnapshot.IpAddress) ? CurrentSnapshot.IpAddress : String.Empty);

            string gwVal = FirstNonEmpty(
                IpValidator.IsValidNonZeroIPv4(targetGateway) ? targetGateway.Trim() : String.Empty,
                src != null && IpValidator.IsValidNonZeroIPv4(src.Gateway) ? src.Gateway : String.Empty,
                CurrentSnapshot != null && IpValidator.IsValidNonZeroIPv4(CurrentSnapshot.Gateway) ? CurrentSnapshot.Gateway : String.Empty);

            string dnsVal = String.Empty;
            if (SiteConfig != null)
            {
                if (!String.IsNullOrEmpty(SiteConfig.DnsPrimary) && !String.IsNullOrEmpty(SiteConfig.DnsSecondary))
                {
                    dnsVal = SiteConfig.DnsPrimary + ", " + SiteConfig.DnsSecondary;
                }
                else
                {
                    dnsVal = FirstNonEmpty(SiteConfig.DnsPrimary, SiteConfig.DnsSecondary);
                }
            }

            List<string> refParts = new List<string>();
            if (!String.IsNullOrEmpty(ipVal)) refParts.Add("IP " + ipVal);
            if (!String.IsNullOrEmpty(gwVal)) refParts.Add("GW " + gwVal);
            if (!String.IsNullOrEmpty(dnsVal)) refParts.Add("DNS " + dnsVal);
            string netRef = String.Join(" / ", refParts.ToArray());

            List<NetClientFieldItem> items = new List<NetClientFieldItem>
            {
                CreateFieldItem(0, NetClient6ControlIds.AssetId, "신규 관리번호 1070", assetId, false, writeResult),
                CreateFieldItem(1, NetClient6ControlIds.EmpId, "사번 1050", empId, false, writeResult),
                CreateFieldItem(2, NetClient6ControlIds.UserName, "사용자명 1051", userName, false, writeResult),
                CreateFieldItem(3, NetClient6ControlIds.Dept, "사용부서 1085", dept, false, writeResult),
                CreateFieldItem(4, NetClient6ControlIds.UserDept, "부서명 1053", userDept, false, writeResult),
                CreateFieldItem(5, NetClient6ControlIds.Location, "설치장소 1087", location, false, writeResult),
                CreateFieldItem(6, NetClient6ControlIds.DetailLocation, "세부위치 1089", detailLoc, false, writeResult),
                CreateFieldItem(7, NetClient6ControlIds.EquipId, "장비번호 1063", equipId, false, writeResult),
                CreateFieldItem(8, 0, "IP · GW · DNS 참고", netRef, true, writeResult)
            };

            return items;
        }

        public Dictionary<int, string> BuildNetClientFieldMap(string targetAssetId)
        {
            List<NetClientFieldItem> items = BuildNetClientFieldItems(targetAssetId, TargetIpAddress, TargetGateway, null);
            Dictionary<int, string> map = new Dictionary<int, string>();
            for (int i = 0; i < items.Count; i++)
            {
                if (!items[i].IsReference && !String.IsNullOrWhiteSpace(items[i].Value))
                {
                    map[items[i].ControlId] = items[i].Value.Trim();
                }
            }

            return map;
        }

        private static NetClientFieldItem CreateFieldItem(
            int order,
            int id,
            string label,
            string value,
            bool isReference,
            NetClient6WriteResult writeResult)
        {
            string trimmed = (value ?? String.Empty).Trim();
            NetClientFieldItem item = new NetClientFieldItem();
            item.Order = order;
            item.ControlId = id;
            item.Label = label;
            item.Value = trimmed;
            item.IsReference = isReference;

            if (isReference)
            {
                item.State = NetClientFieldState.Reference;
                return item;
            }

            if (String.IsNullOrEmpty(trimmed))
            {
                item.State = NetClientFieldState.Empty;
                return item;
            }

            if (writeResult != null && writeResult.AutoFilled != null)
            {
                string filled;
                if (writeResult.AutoFilled.TryGetValue(id, out filled) &&
                    String.Equals((filled ?? String.Empty).Trim(), trimmed, StringComparison.Ordinal))
                {
                    item.State = NetClientFieldState.AutoFilled;
                    return item;
                }
            }

            item.State = NetClientFieldState.ManualRequired;
            if (writeResult != null && writeResult.Reasons != null)
            {
                string reason;
                if (writeResult.Reasons.TryGetValue(id, out reason))
                {
                    item.Reason = reason ?? String.Empty;
                }
            }

            return item;
        }

        private static string FirstNonEmpty(params string[] candidates)
        {
            if (candidates == null) return String.Empty;
            for (int i = 0; i < candidates.Length; i++)
            {
                if (!String.IsNullOrWhiteSpace(candidates[i]))
                {
                    return candidates[i].Trim();
                }
            }

            return String.Empty;
        }

        private static void AppendExcludedSection(StringBuilder sb, string title, ExcludedCategoryGroup group)
        {
            if (group == null || group.Count == 0) return;
            sb.AppendFormat("[{0} ({1}건)]\r\n", title, group.Count);
            for (int i = 0; i < group.Names.Count; i++)
            {
                sb.AppendFormat("  - {0}\r\n", group.Names[i]);
            }
        }
    }
}
