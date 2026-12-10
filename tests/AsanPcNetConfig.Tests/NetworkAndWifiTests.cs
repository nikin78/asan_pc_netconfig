using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using AsanPcNetConfig.Core;
using AsanPcNetConfig.Models;
using AsanPcNetConfig.Services;

namespace AsanPcNetConfig.Tests
{
    internal static class NetworkAndWifiTests
    {
        private sealed class FakeAdapterProbe : INetworkAdapterProbe
        {
            public List<NetworkAdapterInfo> Adapters = new List<NetworkAdapterInfo>();
            public Dictionary<int, AdapterActiveIpv4> ActiveMap = new Dictionary<int, AdapterActiveIpv4>();
            public Dictionary<string, AdapterRegistryIpv4> RegistryMap = new Dictionary<string, AdapterRegistryIpv4>(StringComparer.OrdinalIgnoreCase);
            public bool SimulateWmiFailure;

            public IList<NetworkAdapterInfo> QueryAdapters(out bool usedWmiFallback)
            {
                usedWmiFallback = SimulateWmiFailure;
                return Adapters;
            }

            public AdapterActiveIpv4 QueryActiveIpv4(NetworkAdapterInfo adapter)
            {
                AdapterActiveIpv4 val;
                return adapter != null && ActiveMap.TryGetValue(adapter.InterfaceIndex, out val)
                    ? val
                    : new AdapterActiveIpv4();
            }

            public AdapterRegistryIpv4 QueryRegistryIpv4(string interfaceGuid)
            {
                AdapterRegistryIpv4 reg;
                return !String.IsNullOrEmpty(interfaceGuid) && RegistryMap.TryGetValue(interfaceGuid, out reg)
                    ? reg
                    : null;
            }
        }

        private sealed class RecordingCommandRunner : INativeCommandRunner
        {
            public List<string> Commands = new List<string>();
            public Func<string, string, NativeCommandResult> Handler;

            public NativeCommandResult Run(string fileName, string arguments, int timeoutMilliseconds)
            {
                Commands.Add(fileName + " " + arguments);
                if (Handler != null)
                {
                    return Handler(fileName, arguments);
                }

                return new NativeCommandResult(0, String.Empty, String.Empty);
            }
        }

        private sealed class RecordingProcessLauncher : IProcessLauncher
        {
            public List<ProcessRunRequest> Requests = new List<ProcessRunRequest>();
            public int NextExitCode;
            public bool NextStarted = true;

            public ProcessRunResult Launch(ProcessRunRequest request)
            {
                Requests.Add(request);
                ProcessRunResult res = new ProcessRunResult();
                res.Started = NextStarted;
                res.ExitCode = NextExitCode;
                res.WorkingDirectoryUsed = request.WorkingDirectory;
                if (!NextStarted)
                {
                    res.ErrorMessage = "Simulated start failure";
                }

                return res;
            }
        }

        public static void RunAll(string tempRoot)
        {
            TestAssert.RunTest("NetworkService: Multi-adapter inventory, Bluetooth/Virtual/VPN exclusion, WMI fallback flag, model recommendation", delegate
            {
                FakeAdapterProbe probe = new FakeAdapterProbe();
                probe.SimulateWmiFailure = true;

                NetworkAdapterInfo wired1 = new NetworkAdapterInfo
                {
                    InterfaceIndex = 11,
                    InterfaceGuid = "{11111111-1111-1111-1111-111111111111}",
                    Name = "이더넷",
                    InterfaceDescription = "Intel(R) Ethernet Connection I219-LM",
                    MacAddress = "00-11-22-33-44-55",
                    Status = "Up",
                    LinkSpeedBitsPerSecond = 1000000000L
                };

                NetworkAdapterInfo wifi1 = new NetworkAdapterInfo
                {
                    InterfaceIndex = 15,
                    InterfaceGuid = "{22222222-2222-2222-2222-222222222222}",
                    Name = "Wi-Fi",
                    InterfaceDescription = "Intel(R) Wi-Fi 6E AX211 160MHz",
                    MacAddress = "AA-BB-CC-DD-EE-FF",
                    Status = "Up",
                    LinkSpeedBitsPerSecond = 300000000L,
                    NetworkInterfaceTypeCode = 71
                };

                NetworkAdapterInfo btNic = new NetworkAdapterInfo
                {
                    InterfaceIndex = 20,
                    Name = "Bluetooth 네트워크 연결",
                    InterfaceDescription = "Bluetooth Device (Personal Area Network)",
                    PnpDeviceId = @"BTH\MS_BTHPAN\6&1234",
                    Status = "Disconnected"
                };

                NetworkAdapterInfo vpnNic = new NetworkAdapterInfo
                {
                    InterfaceIndex = 21,
                    Name = "사내 VPN",
                    InterfaceDescription = "Wintun Userspace Tunnel",
                    Status = "Up"
                };

                NetworkAdapterInfo vmNic = new NetworkAdapterInfo
                {
                    InterfaceIndex = 22,
                    Name = "vEthernet (Default Switch)",
                    InterfaceDescription = "Hyper-V Virtual Ethernet Adapter",
                    IsVirtual = true,
                    Status = "Up"
                };

                probe.Adapters.AddRange(new NetworkAdapterInfo[] { wifi1, btNic, vpnNic, wired1, vmNic });

                AdapterActiveIpv4 wiredIp = new AdapterActiveIpv4 { IsDhcpEnabled = false };
                wiredIp.Addresses.Add(new AdapterIpEntry { IpAddress = "192.0.2.55", SubnetMask = "255.255.255.0", PrefixLength = 24, DadState = IpDadState.Preferred });
                wiredIp.Gateways.Add("192.0.2.1");
                wiredIp.DnsServers.Add("192.0.2.53");
                wiredIp.DnsServers.Add("198.51.100.53");
                probe.ActiveMap[11] = wiredIp;

                NetworkService svc = new NetworkService(probe, new MockFixedDiskValidator(), new string[0]);
                AdapterInventorySnapshot inv = svc.GetAdapterInventory(true);

                TestAssert.True(inv.UsedWmiFallback, "WMI fallback flag recorded without crash");
                TestAssert.Equal(2, inv.Devices.Count, "Only physical Wired + Wi-Fi kept");
                TestAssert.Equal("이더넷", inv.Devices[0].Name, "Wired Up adapter sorted first");
                TestAssert.Equal("1 Gbps", inv.Devices[0].LinkSpeedText, "Link speed formatted in Gbps");
                TestAssert.Equal("300 Mbps", inv.Devices[1].LinkSpeedText, "Link speed formatted in Mbps");
                TestAssert.Equal(1, inv.Excluded.Bluetooth.Count, "Bluetooth excluded count");
                TestAssert.Equal(1, inv.Excluded.Vpn.Count, "VPN excluded count");
                TestAssert.Equal(1, inv.Excluded.Virtual.Count, "Virtual excluded count");

                NetworkAdapterInfo rec = NetworkService.RecommendRestoreAdapter(
                    inv.Devices,
                    "WIFI",
                    "Intel(R) Wi-Fi 6E AX211 160MHz");
                TestAssert.Equal("Wi-Fi", rec.Name, "Recommends matching connection type and hardware model");
            });

            TestAssert.RunTest("NetworkService: @네트워크백업_ naming, sanitization, USB block, and AsanNetBackup_ backward compatibility", delegate
            {
                string backupDir = TestAssert.CreateTempSubDir(tempRoot, "backups");
                string usbDir = TestAssert.CreateTempSubDir(tempRoot, "usb-backups");
                MockFixedDiskValidator diskGuard = new MockFixedDiskValidator();
                diskGuard.BlockPathPrefix(usbDir);

                FakeAdapterProbe probe = new FakeAdapterProbe();
                NetworkAdapterInfo wired = new NetworkAdapterInfo
                {
                    InterfaceIndex = 7,
                    InterfaceGuid = "{77777777-7777-7777-7777-777777777777}",
                    Name = "이더넷",
                    InterfaceDescription = "Realtek PCIe GbE Family Controller",
                    MacAddress = "12-34-56-78-9A-BC",
                    Status = "Up",
                    LinkSpeedBitsPerSecond = 1000000000L,
                    ConnectionType = AdapterConnectionType.Wired
                };
                probe.Adapters.Add(wired);

                NetworkService svc = new NetworkService(probe, diskGuard, new string[] { backupDir });
                AdapterInventorySnapshot inv = svc.GetAdapterInventory(true);

                SystemNetworkSnapshot snap = new SystemNetworkSnapshot
                {
                    ComputerName = "OLD-DESK/PC:01",
                    Workgroup = "WORKGROUP",
                    ConnectionType = "WIRED",
                    LinkStatus = "Up",
                    LinkSpeedBitsPerSecond = 1000000000L,
                    LinkSpeedText = "1 Gbps",
                    IsDhcp = false,
                    IpAddress = "192.0.2.77",
                    SubnetMask = "255.255.255.0",
                    ActualSubnetMask = "255.255.255.0",
                    Gateway = "192.0.2.1",
                    DnsPrimary = "192.0.2.53",
                    DnsSecondary = "198.51.100.53",
                    AdapterName = "이더넷 [Up]",
                    AdapterGuid = wired.InterfaceGuid,
                    AdapterIndex = 7,
                    AdapterModel = wired.InterfaceDescription,
                    MacAddress = wired.MacAddress
                };

                NetClient6Info nc6 = new NetClient6Info
                {
                    NetClientAssetId = "C249977H3_",
                    NetClientDept = "예시진료과",
                    NetClientLocation = "서관 3층"
                };

                DateTime fixedTime = new DateTime(2026, 12, 10, 23, 35, 0);

                TestAssert.Throws<InvalidOperationException>(delegate
                {
                    svc.SaveBackupJson(snap, inv, nc6, usbDir, fixedTime);
                }, "Blocks saving backup JSON to USB path");

                string savedPath = svc.SaveBackupJson(snap, inv, nc6, backupDir, fixedTime);
                string savedName = Path.GetFileName(savedPath);
                TestAssert.Equal("@네트워크백업_C249977H3_192.0.2.77_20261210_2335.json", savedName, "Explorer-top @네트워크백업_ naming with normalized asset ID");

                // Also write a legacy PowerShell v0.10.0 backup file (AsanNetBackup_*.json with UTF-8 BOM)
                string legacyPath = Path.Combine(backupDir, "AsanNetBackup_C139988H3(198.51.100.88).json");
                string legacyJson =
                    "{\r\n" +
                    "  \"SavedAt\": \"2026-11-01 09:15:00\",\r\n" +
                    "  \"ComputerName\": \"C139988H3\",\r\n" +
                    "  \"Workgroup\": \"WORKGROUP\",\r\n" +
                    "  \"ConnectionType\": \"WIFI\",\r\n" +
                    "  \"WifiSSID\": \"Example-WiFi\",\r\n" +
                    "  \"IsDHCP\": false,\r\n" +
                    "  \"IPAddress\": \"198.51.100.88\",\r\n" +
                    "  \"Gateway\": \"198.51.100.1\",\r\n" +
                    "  \"OldAdapterModel\": \"Intel(R) Wi-Fi 6 AX201\",\r\n" +
                    "  \"Adapters\": { \"Type\": \"WIFI\", \"Name\": \"Wi-Fi\", \"Model\": \"Intel(R) Wi-Fi 6 AX201\", \"Status\": \"Up\", \"Mac\": \"AA-11-22-33-44-55\", \"IsPrimary\": true },\r\n" +
                    "  \"ExcludedAdapters\": { \"Bluetooth\": { \"Count\": 1, \"Names\": \"Bluetooth PAN\" } }\r\n" +
                    "}";
                File.WriteAllText(legacyPath, legacyJson, new UTF8Encoding(true));
                File.SetLastWriteTimeUtc(legacyPath, DateTime.UtcNow.AddMinutes(-10));
                File.SetLastWriteTimeUtc(savedPath, DateTime.UtcNow);

                BackupFileDescriptor[] discovered = svc.FindBackupFiles(null);
                TestAssert.Equal(2, discovered.Length, "Discovers both @네트워크백업_ and AsanNetBackup_ files");
                TestAssert.False(discovered[0].IsLegacyPrefix, "Newest @네트워크백업_ listed first");
                TestAssert.True(discovered[1].IsLegacyPrefix, "Legacy AsanNetBackup_ also discovered");

                NetworkBackupDocument loadedNew = svc.LoadBackupJson(savedPath);
                TestAssert.Equal("192.0.2.77", loadedNew.IPAddress, "New backup IP loaded");
                TestAssert.Equal(1, loadedNew.Adapters.Count, "New backup multi-adapter list loaded");
                TestAssert.Equal("1 Gbps", loadedNew.Adapters[0].LinkSpeed, "New backup link speed preserved");

                NetworkBackupDocument loadedLegacy = svc.LoadBackupJson(legacyPath);
                TestAssert.Equal("C139988H3", loadedLegacy.ComputerName, "Legacy backup ComputerName loaded");
                TestAssert.Equal("WIFI", loadedLegacy.ConnectionType, "Legacy backup WIFI type loaded");
                TestAssert.Equal(1, loadedLegacy.Adapters.Count, "Legacy single-object Adapters normalized to list");
                TestAssert.Equal(1, loadedLegacy.ExcludedAdapters.Bluetooth.Count, "Legacy single-string ExcludedAdapters normalized");
            });

            TestAssert.RunTest("WifiSetupService: Priority search, WorkingDirectory pinned to exe folder, XML fallback + SSID connect", delegate
            {
                string fakeAdmin = TestAssert.CreateTempSubDir(tempRoot, "wifi-admin");
                string fakeUser = TestAssert.CreateTempSubDir(tempRoot, "wifi-user");
                string fakeDesktop = TestAssert.CreateTempSubDir(tempRoot, "wifi-desktop");
                string fakeDrive = TestAssert.CreateTempSubDir(tempRoot, "wifi-drive");
                string fakeLaunch = TestAssert.CreateTempSubDir(tempRoot, "wifi-launch");

                string userWin11PkgDir = Path.Combine(fakeUser, @"드라이버(win11_x64)\WiFi(ASAN)_자동설정");
                Directory.CreateDirectory(userWin11PkgDir);
                string userWin11Exe = Path.Combine(userWin11PkgDir, "WiFi(ASAN)_자동설정.exe");
                File.WriteAllText(userWin11Exe, "stub-win11", Encoding.ASCII);

                RecordingCommandRunner cmdRunner = new RecordingCommandRunner();
                RecordingProcessLauncher procLauncher = new RecordingProcessLauncher();

                WifiSetupService wifiSvc = new WifiSetupService(
                    cmdRunner,
                    procLauncher,
                    fakeAdmin,
                    fakeUser,
                    fakeDesktop,
                    fakeDrive,
                    fakeLaunch);

                // Win11 user fallback found when admin Win10 doesn't exist
                TestAssert.Equal(userWin11Exe, wifiSvc.FindWifiSetupExecutable(true), "Finds Win11 %USERPROFILE% fallback package");

                // Admin Win10 takes highest priority when present
                string adminWin10PkgDir = Path.Combine(fakeAdmin, @"드라이버(win10_x64)\WiFi(ASAN)_자동설정");
                Directory.CreateDirectory(adminWin10PkgDir);
                string adminWin10Exe = Path.Combine(adminWin10PkgDir, "WiFi(ASAN)_자동설정.exe");
                string adminWin10Xml = Path.Combine(adminWin10PkgDir, "Wi-Fi-ASAN.xml");
                File.WriteAllText(adminWin10Exe, "stub-win10", Encoding.ASCII);
                File.WriteAllText(adminWin10Xml, "<WLANProfile />", Encoding.UTF8);

                TestAssert.Equal(adminWin10Exe, wifiSvc.FindWifiSetupExecutable(true), "Admin Win10 package has top priority");

                // Execute success -> WorkingDirectory MUST equal adminWin10PkgDir
                procLauncher.NextExitCode = 0;
                WifiSetupExecutionResult okRes = wifiSvc.ExecuteWifiSetup(adminWin10Exe, "Example-WiFi", "Wi-Fi");
                TestAssert.True(okRes.Succeeded, "Exe setup succeeded");
                TestAssert.False(okRes.UsedXmlProfileFallback, "Did not need XML fallback");
                TestAssert.True(okRes.ConnectAttempted, "SSID connect attempted");
                TestAssert.Equal(adminWin10PkgDir, procLauncher.Requests[0].WorkingDirectory, "WorkingDirectory pinned to exe folder");

                // Non-zero exit code from .exe -> automatically falls back to netsh wlan add profile Wi-Fi-ASAN.xml
                procLauncher.NextExitCode = 5;
                cmdRunner.Commands.Clear();
                WifiSetupExecutionResult fallbackRes = wifiSvc.ExecuteWifiSetup(adminWin10Exe, "Example-WiFi", "Wi-Fi");
                TestAssert.True(fallbackRes.Succeeded, "XML fallback succeeded");
                TestAssert.True(fallbackRes.UsedXmlProfileFallback, "UsedXmlProfileFallback flag is true");
                TestAssert.Contains("wlan add profile filename=\"" + adminWin10Xml + "\"", cmdRunner.Commands[0], "netsh add profile invoked with sibling XML");
                TestAssert.Contains("wlan connect name=\"Example-WiFi\"", cmdRunner.Commands[1], "netsh wlan connect invoked");

                // Verify Korean netsh wlan show interfaces parsing
                cmdRunner.Handler = delegate(string file, string args)
                {
                    string sampleOut =
                        "\r\n시스템에 인터페이스가 1개 있습니다.\r\n\r\n" +
                        "    이름                   : Wi-Fi\r\n" +
                        "    설명                   : Intel(R) Wi-Fi 6E AX211\r\n" +
                        "    GUID                   : 22222222-2222-2222-2222-222222222222\r\n" +
                        "    상태                   : 연결됨\r\n" +
                        "    SSID                   : Example-WiFi\r\n" +
                        "    BSSID                  : aa:bb:cc:11:22:33\r\n";
                    return new NativeCommandResult(0, sampleOut, String.Empty);
                };

                NetworkAdapterInfo wifiNic = new NetworkAdapterInfo
                {
                    InterfaceGuid = "{22222222-2222-2222-2222-222222222222}",
                    Name = "Wi-Fi",
                    Status = "Up"
                };
                WifiConnectionStatus wlan = wifiSvc.GetWifiConnectionInfo(wifiNic);
                TestAssert.True(wlan.Connected, "Parsed Korean 연결됨 state");
                TestAssert.Equal("Example-WiFi", wlan.Ssid, "Parsed SSID");
                TestAssert.Equal("aa:bb:cc:11:22:33", wlan.Bssid, "Parsed BSSID");
            });
        }
    }
}
