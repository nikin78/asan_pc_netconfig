using System;
using System.Collections.Generic;
using System.Management;
using System.Net.NetworkInformation;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using AsanPcNetConfig.Core;
using AsanPcNetConfig.Models;

namespace AsanPcNetConfig.Services
{
    public interface IPingSender
    {
        Task<PingProbeResult> SendPingAsync(string label, string address, int timeoutMilliseconds);
    }

    public sealed class SystemPingSender : IPingSender
    {
        public static readonly SystemPingSender Instance = new SystemPingSender();

        public async Task<PingProbeResult> SendPingAsync(string label, string address, int timeoutMilliseconds)
        {
            PingProbeResult probe = new PingProbeResult();
            probe.Label = label ?? String.Empty;
            probe.Address = address == null ? String.Empty : address.Trim();

            if (!IpValidator.IsValidNonZeroIPv4(probe.Address))
            {
                probe.Succeeded = false;
                probe.StatusText = "주소 없음";
                return probe;
            }

            int timeout = timeoutMilliseconds <= 0 ? 1000 : timeoutMilliseconds;
            try
            {
                using (Ping ping = new Ping())
                {
                    PingReply reply = await ping.SendPingAsync(probe.Address, timeout).ConfigureAwait(false);
                    if (reply != null)
                    {
                        probe.Succeeded = reply.Status == IPStatus.Success;
                        probe.StatusText = reply.Status.ToString();
                        probe.RoundtripMilliseconds = reply.RoundtripTime;
                    }
                    else
                    {
                        probe.Succeeded = false;
                        probe.StatusText = "응답 없음";
                    }
                }
            }
            catch
            {
                probe.Succeeded = false;
                probe.StatusText = "전송 오류";
            }

            return probe;
        }
    }

    public interface IIpv4PlatformBackend
    {
        bool ApplyViaNetsh(int interfaceIndex, string ip, string subnetMask, string gateway, string dnsPrimary, string dnsSecondary);
        bool ApplyViaWmi(int interfaceIndex, string ip, string subnetMask, string gateway, string dnsPrimary, string dnsSecondary);
        bool ApplyViaRegistry(string interfaceGuid, string ip, string subnetMask, string gateway, string dnsPrimary, string dnsSecondary);
        bool SetAdapterEnabled(NetworkAdapterInfo adapter, bool enabled);
        NetworkAdapterInfo RefreshAdapter(int interfaceIndex, string interfaceGuid);
        AdapterActiveIpv4 ReadActiveIpv4(NetworkAdapterInfo adapter);
        AdapterRegistryIpv4 ReadRegistryIpv4(string interfaceGuid);
        WifiConnectionStatus ReadWifiStatus(NetworkAdapterInfo adapter);
        void ReconnectWifiProfile(string ssid, string adapterName);
        void SleepMilliseconds(int milliseconds);
    }

    public sealed class SystemIpv4PlatformBackend : IIpv4PlatformBackend
    {
        private readonly INativeCommandRunner _commandRunner;
        private readonly INetworkAdapterProbe _adapterProbe;
        private readonly WifiSetupService _wifiService;
        private bool _wmiUnavailable;

        public SystemIpv4PlatformBackend(
            INativeCommandRunner commandRunner,
            INetworkAdapterProbe adapterProbe,
            WifiSetupService wifiService)
        {
            _commandRunner = commandRunner ?? SystemNativeCommandRunner.Instance;
            _adapterProbe = adapterProbe ?? new SystemNetworkAdapterProbe();
            _wifiService = wifiService ?? new WifiSetupService(_commandRunner, null, null, null, null, null, null);
        }

        public bool ApplyViaNetsh(int interfaceIndex, string ip, string subnetMask, string gateway, string dnsPrimary, string dnsSecondary)
        {
            string addressArgs = String.Format(
                "interface ipv4 set address name={0} source=static address={1} mask={2} gateway={3} gwmetric=1",
                interfaceIndex,
                ip,
                subnetMask,
                gateway);

            string[] commands = new string[]
            {
                addressArgs + " store=persistent",
                addressArgs + " store=active",
                String.Format("interface ipv4 set dnsservers name={0} source=static address={1} register=primary validate=no", interfaceIndex, dnsPrimary),
                String.Format("interface ipv4 add dnsservers name={0} address={1} index=2 validate=no", interfaceIndex, dnsSecondary)
            };

            bool allZeroExit = true;
            for (int i = 0; i < commands.Length; i++)
            {
                NativeCommandResult res = _commandRunner.Run("netsh.exe", commands[i], 10000);
                if (res.ExitCode != 0)
                {
                    allZeroExit = false;
                }
            }

            return allZeroExit;
        }

        public bool ApplyViaWmi(int interfaceIndex, string ip, string subnetMask, string gateway, string dnsPrimary, string dnsSecondary)
        {
            if (_wmiUnavailable)
            {
                return false;
            }

            try
            {
                string query = String.Format("SELECT * FROM Win32_NetworkAdapterConfiguration WHERE InterfaceIndex = {0}", interfaceIndex);
                using (ManagementObjectSearcher searcher = new ManagementObjectSearcher(@"root\CIMV2", query))
                {
                    searcher.Options.Timeout = TimeSpan.FromSeconds(4);
                    using (ManagementObjectCollection results = searcher.Get())
                    {
                        foreach (ManagementBaseObject baseObj in results)
                        {
                            ManagementObject mo = baseObj as ManagementObject;
                            if (mo == null) continue;
                            using (mo)
                            {
                                using (ManagementBaseObject staticParams = mo.GetMethodParameters("EnableStatic"))
                                {
                                    staticParams["IPAddress"] = new string[] { ip };
                                    staticParams["SubnetMask"] = new string[] { subnetMask };
                                    using (ManagementBaseObject outStatic = mo.InvokeMethod("EnableStatic", staticParams, null))
                                    {
                                    }
                                }

                                using (ManagementBaseObject gwParams = mo.GetMethodParameters("SetGateways"))
                                {
                                    gwParams["DefaultIPGateway"] = new string[] { gateway };
                                    gwParams["GatewayCostMetric"] = new ushort[] { 1 };
                                    using (ManagementBaseObject outGw = mo.InvokeMethod("SetGateways", gwParams, null))
                                    {
                                    }
                                }

                                using (ManagementBaseObject dnsParams = mo.GetMethodParameters("SetDNSServerSearchOrder"))
                                {
                                    dnsParams["DNSServerSearchOrder"] = new string[] { dnsPrimary, dnsSecondary };
                                    using (ManagementBaseObject outDns = mo.InvokeMethod("SetDNSServerSearchOrder", dnsParams, null))
                                    {
                                    }
                                }

                                return true;
                            }
                        }
                    }
                }
            }
            catch
            {
                _wmiUnavailable = true;
            }

            return false;
        }

        public bool ApplyViaRegistry(string interfaceGuid, string ip, string subnetMask, string gateway, string dnsPrimary, string dnsSecondary)
        {
            Guid parsed;
            if (String.IsNullOrWhiteSpace(interfaceGuid) || !Guid.TryParse(interfaceGuid.Trim(), out parsed))
            {
                return false;
            }

            string subKey = @"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces\" + parsed.ToString("B");
            try
            {
                using (RegistryKey key = Registry.LocalMachine.OpenSubKey(subKey, true))
                {
                    if (key == null) return false;
                    key.SetValue("EnableDHCP", 0, RegistryValueKind.DWord);
                    key.SetValue("IPAddress", new string[] { ip }, RegistryValueKind.MultiString);
                    key.SetValue("SubnetMask", new string[] { subnetMask }, RegistryValueKind.MultiString);
                    key.SetValue("DefaultGateway", new string[] { gateway }, RegistryValueKind.MultiString);
                    key.SetValue("NameServer", dnsPrimary + "," + dnsSecondary, RegistryValueKind.String);
                    return true;
                }
            }
            catch
            {
                return false;
            }
        }

        public bool SetAdapterEnabled(NetworkAdapterInfo adapter, bool enabled)
        {
            if (adapter == null || String.IsNullOrWhiteSpace(adapter.Name))
            {
                return false;
            }

            string adminState = enabled ? "ENABLED" : "DISABLED";
            NativeCommandResult res = _commandRunner.Run(
                "netsh.exe",
                String.Format("interface set interface name=\"{0}\" admin={1}", adapter.Name, adminState),
                10000);

            return res.ExitCode == 0;
        }

        public NetworkAdapterInfo RefreshAdapter(int interfaceIndex, string interfaceGuid)
        {
            bool fallback;
            IList<NetworkAdapterInfo> all = _adapterProbe.QueryAdapters(out fallback);
            for (int i = 0; i < all.Count; i++)
            {
                if (interfaceIndex > 0 && all[i].InterfaceIndex == interfaceIndex)
                {
                    return all[i];
                }
            }

            if (!String.IsNullOrWhiteSpace(interfaceGuid))
            {
                string trimmed = interfaceGuid.Trim('{', '}');
                for (int i = 0; i < all.Count; i++)
                {
                    if (String.Equals((all[i].InterfaceGuid ?? String.Empty).Trim('{', '}'), trimmed, StringComparison.OrdinalIgnoreCase))
                    {
                        return all[i];
                    }
                }
            }

            return null;
        }

        public AdapterActiveIpv4 ReadActiveIpv4(NetworkAdapterInfo adapter)
        {
            return _adapterProbe.QueryActiveIpv4(adapter);
        }

        public AdapterRegistryIpv4 ReadRegistryIpv4(string interfaceGuid)
        {
            return _adapterProbe.QueryRegistryIpv4(interfaceGuid);
        }

        public WifiConnectionStatus ReadWifiStatus(NetworkAdapterInfo adapter)
        {
            return _wifiService.GetWifiConnectionInfo(adapter);
        }

        public void ReconnectWifiProfile(string ssid, string adapterName)
        {
            _wifiService.ConnectWifiProfile(ssid, adapterName);
        }

        public void SleepMilliseconds(int milliseconds)
        {
            if (milliseconds > 0)
            {
                Thread.Sleep(milliseconds);
            }
        }
    }

    public sealed class Ipv4ActivationService
    {
        public const int PollIntervalMilliseconds = 250;
        public const int MaxVerifyWaitMilliseconds = 6000;
        public const int DisconnectedWiredEarlyBreakMilliseconds = 2000;
        public const int WifiReconnectTriggerMilliseconds = 3000;

        private readonly IIpv4PlatformBackend _backend;
        private readonly IPingSender _pingSender;

        public Ipv4ActivationService()
            : this(null, null)
        {
        }

        public Ipv4ActivationService(IIpv4PlatformBackend backend, IPingSender pingSender)
        {
            _backend = backend ?? new SystemIpv4PlatformBackend(null, null, null);
            _pingSender = pingSender ?? SystemPingSender.Instance;
        }

        public static bool RegistryMatchesTarget(
            AdapterRegistryIpv4 reg,
            string targetIp,
            string targetGw,
            string dnsPrimary,
            string dnsSecondary)
        {
            if (reg == null || !reg.EnableDhcp.HasValue || reg.EnableDhcp.Value != 0)
            {
                return false;
            }

            if (reg.IpAddresses == null || reg.IpAddresses.Length != 1 ||
                reg.SubnetMasks == null || reg.SubnetMasks.Length != 1 ||
                reg.Gateways == null || reg.Gateways.Length != 1)
            {
                return false;
            }

            string[] dnsTokens = SplitDnsTokens(reg.NameServer);
            return String.Equals(reg.PrimaryIp, targetIp, StringComparison.Ordinal) &&
                   String.Equals(reg.PrimarySubnet, IpValidator.FixedSubnetMask, StringComparison.Ordinal) &&
                   String.Equals(reg.PrimaryGateway, targetGw, StringComparison.Ordinal) &&
                   dnsTokens.Length == 2 &&
                   String.Equals(dnsTokens[0], dnsPrimary, StringComparison.Ordinal) &&
                   String.Equals(dnsTokens[1], dnsSecondary, StringComparison.Ordinal);
        }

        public Ipv4VerificationSnapshot VerifyIpv4Configuration(
            NetworkAdapterInfo adapter,
            string targetIp,
            string targetGw,
            string dnsPrimary,
            string dnsSecondary)
        {
            Ipv4VerificationSnapshot snap = new Ipv4VerificationSnapshot();
            AdapterActiveIpv4 active = _backend.ReadActiveIpv4(adapter) ?? new AdapterActiveIpv4();
            AdapterRegistryIpv4 reg = _backend.ReadRegistryIpv4(adapter != null ? adapter.InterfaceGuid : String.Empty);
            snap.Network = active;
            snap.Registry = reg;
            snap.Persistent = RegistryMatchesTarget(reg, targetIp, targetGw, dnsPrimary, dnsSecondary);

            AdapterIpEntry matchedAddr = null;
            int otherNonApipaCount = 0;
            for (int i = 0; i < active.Addresses.Count; i++)
            {
                AdapterIpEntry entry = active.Addresses[i];
                if (String.IsNullOrEmpty(entry.IpAddress)) continue;
                if (String.Equals(entry.IpAddress, targetIp, StringComparison.Ordinal))
                {
                    matchedAddr = entry;
                }
                else if (!entry.IpAddress.StartsWith("169.254.", StringComparison.Ordinal))
                {
                    otherNonApipaCount++;
                }
            }

            if (matchedAddr != null && matchedAddr.DadState == IpDadState.Duplicate)
            {
                snap.Duplicate = true;
            }

            bool maskOk = matchedAddr != null &&
                          (matchedAddr.PrefixLength == IpValidator.FixedPrefixLength ||
                           String.Equals(matchedAddr.SubnetMask, IpValidator.FixedSubnetMask, StringComparison.Ordinal));

            List<string> activeDns = new List<string>();
            for (int i = 0; i < active.DnsServers.Count; i++)
            {
                if (!String.IsNullOrWhiteSpace(active.DnsServers[i]))
                {
                    activeDns.Add(active.DnsServers[i].Trim());
                }
            }

            bool configured = matchedAddr != null &&
                              maskOk &&
                              otherNonApipaCount == 0 &&
                              active.Gateways.Count <= 1 &&
                              String.Equals(active.PrimaryGateway, targetGw, StringComparison.Ordinal) &&
                              active.IsDhcpEnabled.HasValue &&
                              !active.IsDhcpEnabled.Value &&
                              activeDns.Count == 2 &&
                              String.Equals(activeDns[0], dnsPrimary, StringComparison.Ordinal) &&
                              String.Equals(activeDns[1], dnsSecondary, StringComparison.Ordinal);

            snap.Active = configured && matchedAddr.DadState == IpDadState.Preferred;
            snap.Tentative = configured && matchedAddr.DadState == IpDadState.Tentative;
            return snap;
        }

        public Ipv4ApplyResult ApplyStaticIpv4(
            NetworkAdapterInfo adapter,
            string targetIp,
            string targetGateway,
            SiteConfigSnapshot siteConfig,
            bool isWifi)
        {
            Ipv4ApplyResult result = new Ipv4ApplyResult();
            if (adapter == null || adapter.InterfaceIndex <= 0)
            {
                result.Status = Ipv4ApplyStatus.Failed;
                result.DiagnosticSummary = "적용할 네트워크 어댑터 또는 InterfaceIndex가 유효하지 않습니다.";
                return result;
            }

            if (!IpValidator.IsValidNonZeroIPv4(targetIp) || !IpValidator.IsValidNonZeroIPv4(targetGateway))
            {
                result.Status = Ipv4ApplyStatus.Failed;
                result.DiagnosticSummary = "유효한 고정 IPv4 주소와 게이트웨이가 필요합니다.";
                return result;
            }

            SiteConfigSnapshot cfg = siteConfig ?? new SiteConfigSnapshot();
            SiteFeatureFlags neededFeatures = isWifi ? (SiteFeatureFlags.Dns | SiteFeatureFlags.Wifi) : SiteFeatureFlags.Dns;
            string[] missing = cfg.GetMissingSettings(neededFeatures);
            if (missing.Length > 0)
            {
                result.Status = Ipv4ApplyStatus.Failed;
                result.DiagnosticSummary = "현장 설정 누락: " + String.Join(", ", missing);
                return result;
            }

            string ip = targetIp.Trim();
            string gw = targetGateway.Trim();
            string dns1 = cfg.DnsPrimary;
            string dns2 = cfg.DnsSecondary;
            int ifIdx = adapter.InterfaceIndex;

            // Stage 1: netsh numeric InterfaceIndex
            _backend.ApplyViaNetsh(ifIdx, ip, IpValidator.FixedSubnetMask, gw, dns1, dns2);
            Ipv4VerificationSnapshot check = VerifyIpv4Configuration(adapter, ip, gw, dns1, dns2);

            if (check.Duplicate)
            {
                result.Status = Ipv4ApplyStatus.Duplicate;
                result.ShortCircuitedAfterNetsh = true;
                result.FinalVerification = check;
                result.DiagnosticSummary = "IP 충돌 감지(Duplicate): " + ip;
                return result;
            }

            if (check.Persistent && (check.Active || check.Tentative))
            {
                result.ShortCircuitedAfterNetsh = true;
            }
            else
            {
                // Stage 2: WMI fallback
                result.UsedWmiStage = true;
                _backend.ApplyViaWmi(ifIdx, ip, IpValidator.FixedSubnetMask, gw, dns1, dns2);
                check = VerifyIpv4Configuration(adapter, ip, gw, dns1, dns2);
            }

            // Stage 3: Direct Registry correction if persistent state still mismatches
            if (!check.Duplicate && !check.Persistent)
            {
                result.UsedRegistryStage = true;
                _backend.ApplyViaRegistry(adapter.InterfaceGuid, ip, IpValidator.FixedSubnetMask, gw, dns1, dns2);
                check = VerifyIpv4Configuration(adapter, ip, gw, dns1, dns2);
            }

            NetworkAdapterInfo currentNic = check.Duplicate
                ? adapter
                : (_backend.RefreshAdapter(ifIdx, adapter.InterfaceGuid) ?? adapter);

            // Stage 4: Wired NIC reset + 250ms adaptive polling & dual verification
            if (!isWifi &&
                !check.Duplicate &&
                !check.Tentative &&
                !(check.Persistent && check.Active) &&
                !String.Equals(currentNic.Status, "Disconnected", StringComparison.OrdinalIgnoreCase))
            {
                result.UsedWiredResetStage = true;
                ResetWiredAdapter(currentNic, true, null);
                currentNic = _backend.RefreshAdapter(ifIdx, adapter.InterfaceGuid) ?? currentNic;
                check = VerifyIpv4Configuration(currentNic, ip, gw, dns1, dns2);
            }

            int elapsedMs = 0;
            bool reconnectAttempted = false;
            while (!(check.Duplicate || (check.Persistent && check.Active)))
            {
                if (elapsedMs >= MaxVerifyWaitMilliseconds ||
                    (!isWifi &&
                     String.Equals(currentNic.Status, "Disconnected", StringComparison.OrdinalIgnoreCase) &&
                     elapsedMs >= DisconnectedWiredEarlyBreakMilliseconds))
                {
                    break;
                }

                if (isWifi && !reconnectAttempted && elapsedMs >= WifiReconnectTriggerMilliseconds)
                {
                    reconnectAttempted = true;
                    WifiConnectionStatus wifiNow = _backend.ReadWifiStatus(currentNic);
                    if (wifiNow == null ||
                        !wifiNow.Connected ||
                        !String.Equals(wifiNow.Ssid, cfg.WifiSsid, StringComparison.OrdinalIgnoreCase))
                    {
                        _backend.ReconnectWifiProfile(cfg.WifiSsid, currentNic.Name);
                    }
                }

                int stepMs = Math.Min(PollIntervalMilliseconds, MaxVerifyWaitMilliseconds - elapsedMs);
                _backend.SleepMilliseconds(stepMs);
                elapsedMs += stepMs;
                result.PollIterations++;

                check = VerifyIpv4Configuration(currentNic, ip, gw, dns1, dns2);
                if (!check.Duplicate)
                {
                    currentNic = _backend.RefreshAdapter(ifIdx, adapter.InterfaceGuid) ?? currentNic;
                }
            }

            result.FinalVerification = check;
            if (check.Duplicate)
            {
                result.Status = Ipv4ApplyStatus.Duplicate;
                result.DiagnosticSummary = "IP 충돌 감지(Duplicate): " + ip;
            }
            else if (check.Persistent && check.Active)
            {
                result.Status = Ipv4ApplyStatus.Active;
                result.DiagnosticSummary = "고정 IPv4 및 DNS가 활성 스택과 레지스트리에 모두 정상 반영되었습니다.";
            }
            else if (check.Persistent &&
                     !isWifi &&
                     String.Equals(currentNic.Status, "Disconnected", StringComparison.OrdinalIgnoreCase))
            {
                result.Status = Ipv4ApplyStatus.PersistentOnly;
                result.DiagnosticSummary = "랜선 미연결 상태이나 레지스트리 영구 설정은 완료되었습니다.";
            }
            else
            {
                result.Status = Ipv4ApplyStatus.Failed;
                result.DiagnosticSummary = "고정 IPv4 활성 스택 또는 레지스트리 검증이 일치하지 않습니다.";
            }

            return result;
        }

        public bool ResetWiredAdapter(NetworkAdapterInfo adapter, bool skipLinkWait, string targetIpForConflictCheck)
        {
            if (adapter == null ||
                NetworkService.DetermineConnectionType(adapter) != AdapterConnectionType.Wired ||
                NetworkService.IsExcludedAdapter(adapter))
            {
                return false;
            }

            try
            {
                try
                {
                    _backend.SetAdapterEnabled(adapter, false);
                    WaitForAdapterState(adapter, "Disabled", 1500, null);
                }
                finally
                {
                    for (int attempt = 1; attempt <= 3; attempt++)
                    {
                        if (_backend.SetAdapterEnabled(adapter, true))
                        {
                            break;
                        }

                        if (attempt < 3)
                        {
                            _backend.SleepMilliseconds(PollIntervalMilliseconds);
                        }
                    }
                }

                if (!skipLinkWait)
                {
                    bool duplicateDetected = WaitForAdapterState(adapter, "Up", 4000, targetIpForConflictCheck);
                    if (duplicateDetected)
                    {
                        return false;
                    }
                }

                return true;
            }
            catch
            {
                return false;
            }
        }

        public async Task<ActivationPingResult> TestActivationPingAsync(string gateway, SiteConfigSnapshot siteConfig, int timeoutMilliseconds)
        {
            ActivationPingResult outcome = new ActivationPingResult();
            SiteConfigSnapshot cfg = siteConfig ?? new SiteConfigSnapshot();
            string[] missing = cfg.GetMissingSettings(SiteFeatureFlags.Ping);
            if (missing.Length > 0)
            {
                outcome.AllSucceeded = false;
                outcome.MissingSettings = missing;
                return outcome;
            }

            int timeout = timeoutMilliseconds <= 0 ? 1000 : timeoutMilliseconds;

            // Launch all 3 Ping probes concurrently
            Task<PingProbeResult> gwTask = _pingSender.SendPingAsync("게이트웨이", gateway, timeout);
            Task<PingProbeResult> dnsTask = _pingSender.SendPingAsync("기본 DNS", cfg.DnsPrimary, timeout);
            Task<PingProbeResult> backupTask = _pingSender.SendPingAsync("백업서버", cfg.BackupServerIp, timeout);

            PingProbeResult[] completed = await Task.WhenAll(new Task<PingProbeResult>[] { gwTask, dnsTask, backupTask }).ConfigureAwait(false);

            bool allOk = true;
            for (int i = 0; i < completed.Length; i++)
            {
                outcome.Probes.Add(completed[i]);
                if (!completed[i].Succeeded)
                {
                    allOk = false;
                }
            }

            outcome.AllSucceeded = allOk;
            return outcome;
        }

        public ActivationPingResult TestActivationPing(string gateway, SiteConfigSnapshot siteConfig, int timeoutMilliseconds)
        {
            // Framework Ping posts completion to the context that started it.
            return Task.Run(() => TestActivationPingAsync(gateway, siteConfig, timeoutMilliseconds)).GetAwaiter().GetResult();
        }

        public static ActivationSupportCard BuildSupportCard(
            NetworkAdapterInfo adapter,
            string ipAddress,
            string oldAssetId,
            string newAssetId,
            SiteConfigSnapshot siteConfig)
        {
            ActivationSupportCard card = new ActivationSupportCard();
            card.IpAddress = ipAddress ?? String.Empty;
            card.MacAddress = (adapter != null && !String.IsNullOrWhiteSpace(adapter.MacAddress))
                ? adapter.MacAddress
                : "확인 필요";
            card.OldAssetId = !String.IsNullOrWhiteSpace(oldAssetId) ? oldAssetId.Trim() : "확인 필요";
            card.NewAssetId = !String.IsNullOrWhiteSpace(newAssetId) ? newAssetId.Trim() : "확인 필요";
            card.SupportExtension = (siteConfig != null && !String.IsNullOrWhiteSpace(siteConfig.SupportExtension))
                ? siteConfig.SupportExtension
                : "미설정(ASAN_SUPPORT_EXTENSION)";
            return card;
        }

        private bool WaitForAdapterState(NetworkAdapterInfo adapter, string desiredState, int timeoutMs, string targetIp)
        {
            int elapsed = 0;
            while (true)
            {
                NetworkAdapterInfo current = _backend.RefreshAdapter(adapter.InterfaceIndex, adapter.InterfaceGuid);
                bool duplicate = false;
                if (current != null && !String.IsNullOrEmpty(targetIp))
                {
                    AdapterActiveIpv4 active = _backend.ReadActiveIpv4(current);
                    if (active != null)
                    {
                        for (int i = 0; i < active.Addresses.Count; i++)
                        {
                            if (String.Equals(active.Addresses[i].IpAddress, targetIp, StringComparison.Ordinal) &&
                                active.Addresses[i].DadState == IpDadState.Duplicate)
                            {
                                duplicate = true;
                                break;
                            }
                        }
                    }
                }

                bool ready = false;
                if (String.Equals(desiredState, "Disabled", StringComparison.OrdinalIgnoreCase))
                {
                    ready = current == null ||
                            String.Equals(current.Status, "Disabled", StringComparison.OrdinalIgnoreCase) ||
                            String.Equals(current.Status, "Disconnected", StringComparison.OrdinalIgnoreCase);
                }
                else if (String.Equals(desiredState, "Enabled", StringComparison.OrdinalIgnoreCase))
                {
                    ready = current != null && !String.Equals(current.Status, "Disabled", StringComparison.OrdinalIgnoreCase);
                }
                else if (String.Equals(desiredState, "Up", StringComparison.OrdinalIgnoreCase))
                {
                    ready = current != null && String.Equals(current.Status, "Up", StringComparison.OrdinalIgnoreCase);
                }

                int remaining = timeoutMs - elapsed;
                if (duplicate || ready || remaining <= 0)
                {
                    return duplicate;
                }

                int step = Math.Min(PollIntervalMilliseconds, remaining);
                _backend.SleepMilliseconds(step);
                elapsed += step;
            }
        }

        private static string[] SplitDnsTokens(string raw)
        {
            if (String.IsNullOrWhiteSpace(raw)) return new string[0];
            string[] parts = Regex.Split(raw.Trim(), @"[,\s]+");
            List<string> list = new List<string>();
            for (int i = 0; i < parts.Length; i++)
            {
                if (!String.IsNullOrWhiteSpace(parts[i]))
                {
                    list.Add(parts[i].Trim());
                }
            }

            return list.ToArray();
        }
    }
}
