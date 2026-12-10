using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using AsanPcNetConfig.Models;
using AsanPcNetConfig.Services;

namespace AsanPcNetConfig.Tests
{
    internal static class Ipv4AndIdentityTests
    {
        private sealed class FakeIpv4Backend : IIpv4PlatformBackend
        {
            public int NetshCalls;
            public int WmiCalls;
            public int RegistryCalls;
            public int EnableCalls;
            public int DisableCalls;
            public int SleepTotalMs;
            public List<int> SleepSteps = new List<int>();

            public NetworkAdapterInfo CurrentAdapter;
            public AdapterActiveIpv4 ActiveState = new AdapterActiveIpv4();
            public AdapterRegistryIpv4 RegistryState = new AdapterRegistryIpv4();

            public Action OnNetsh;
            public Action OnWmi;
            public Action OnRegistry;
            public Action<int> OnSleepStep;

            public bool ApplyViaNetsh(int interfaceIndex, string ip, string subnetMask, string gateway, string dnsPrimary, string dnsSecondary)
            {
                NetshCalls++;
                if (OnNetsh != null) OnNetsh();
                return true;
            }

            public bool ApplyViaWmi(int interfaceIndex, string ip, string subnetMask, string gateway, string dnsPrimary, string dnsSecondary)
            {
                WmiCalls++;
                if (OnWmi != null) OnWmi();
                return true;
            }

            public bool ApplyViaRegistry(string interfaceGuid, string ip, string subnetMask, string gateway, string dnsPrimary, string dnsSecondary)
            {
                RegistryCalls++;
                if (OnRegistry != null) OnRegistry();
                return true;
            }

            public bool SetAdapterEnabled(NetworkAdapterInfo adapter, bool enabled)
            {
                if (enabled) EnableCalls++;
                else DisableCalls++;
                return true;
            }

            public NetworkAdapterInfo RefreshAdapter(int interfaceIndex, string interfaceGuid)
            {
                return CurrentAdapter;
            }

            public AdapterActiveIpv4 ReadActiveIpv4(NetworkAdapterInfo adapter)
            {
                return ActiveState;
            }

            public AdapterRegistryIpv4 ReadRegistryIpv4(string interfaceGuid)
            {
                return RegistryState;
            }

            public WifiConnectionStatus ReadWifiStatus(NetworkAdapterInfo adapter)
            {
                return new WifiConnectionStatus { Connected = true, Ssid = "Example-WiFi", State = "connected" };
            }

            public void ReconnectWifiProfile(string ssid, string adapterName)
            {
            }

            public void SleepMilliseconds(int milliseconds)
            {
                SleepSteps.Add(milliseconds);
                SleepTotalMs += milliseconds;
                if (OnSleepStep != null) OnSleepStep(SleepSteps.Count);
            }
        }

        private sealed class ConcurrentBarrierPingSender : IPingSender
        {
            public int StartedCount;
            public int MaxConcurrentObserved;
            private int _inFlight;
            private readonly ManualResetEventSlim _allThreeStarted = new ManualResetEventSlim(false);
            public Dictionary<string, bool> ResultsByAddress = new Dictionary<string, bool>(StringComparer.Ordinal);

            public Task<PingProbeResult> SendPingAsync(string label, string address, int timeoutMilliseconds)
            {
                return Task.Run(delegate
                {
                    int cur = Interlocked.Increment(ref _inFlight);
                    UpdateMax(cur);
                    int total = Interlocked.Increment(ref StartedCount);
                    if (total >= 3)
                    {
                        _allThreeStarted.Set();
                    }

                    // Wait briefly for sibling tasks to prove all 3 probes started in parallel before completion
                    _allThreeStarted.Wait(500);
                    Thread.Sleep(15);
                    Interlocked.Decrement(ref _inFlight);

                    bool ok;
                    if (!ResultsByAddress.TryGetValue(address, out ok))
                    {
                        ok = true;
                    }

                    return new PingProbeResult
                    {
                        Label = label,
                        Address = address,
                        Succeeded = ok,
                        StatusText = ok ? "Success" : "TimedOut",
                        RoundtripMilliseconds = ok ? 2L : 0L
                    };
                });
            }

            private void UpdateMax(int value)
            {
                while (true)
                {
                    int snap = MaxConcurrentObserved;
                    if (value <= snap) return;
                    if (Interlocked.CompareExchange(ref MaxConcurrentObserved, value, snap) == snap) return;
                }
            }
        }

        private sealed class FakeIdentityPlatform : IIdentityPlatform
        {
            public ComputerIdentitySnapshot Current = new ComputerIdentitySnapshot();
            public bool WorkgroupJoinSucceeds = true;
            public bool RenameSucceeds = true;
            public List<string> JoinedWorkgroups = new List<string>();
            public List<string> ScheduledNames = new List<string>();

            public ComputerIdentitySnapshot ReadSnapshot()
            {
                return Current;
            }

            public bool TryJoinWorkgroup(string workgroupName, out string errorMessage)
            {
                JoinedWorkgroups.Add(workgroupName);
                if (WorkgroupJoinSucceeds)
                {
                    errorMessage = String.Empty;
                    return true;
                }

                errorMessage = "Simulated workgroup join error";
                return false;
            }

            public bool TryScheduleComputerRename(string newComputerName, out string errorMessage)
            {
                ScheduledNames.Add(newComputerName);
                if (RenameSucceeds)
                {
                    Current.PendingComputerName = newComputerName;
                    errorMessage = String.Empty;
                    return true;
                }

                errorMessage = "Simulated rename failure";
                return false;
            }
        }

        public static void RunAll()
        {
            SiteConfigSnapshot siteCfg = new SiteConfigSnapshot
            {
                DnsPrimary = "192.0.2.53",
                DnsSecondary = "198.51.100.53",
                WifiSsid = "Example-WiFi",
                BackupServerIp = "203.0.113.80",
                SupportExtension = "1000"
            };

            NetworkAdapterInfo wiredNic = new NetworkAdapterInfo
            {
                InterfaceIndex = 12,
                InterfaceGuid = "{12121212-1212-1212-1212-121212121212}",
                Name = "이더넷",
                InterfaceDescription = "Intel I219-LM",
                MacAddress = "00-AA-BB-CC-DD-EE",
                Status = "Up",
                ConnectionType = AdapterConnectionType.Wired
            };

            TestAssert.RunTest("Ipv4Activation: Verified Short-Circuit skips WMI/Registry/Reset/Polling when netsh immediately verifies", delegate
            {
                FakeIpv4Backend backend = new FakeIpv4Backend { CurrentAdapter = wiredNic };
                backend.OnNetsh = delegate
                {
                    SetMatchingActiveAndRegistry(backend, "192.0.2.120", "192.0.2.1", IpDadState.Preferred);
                };

                Ipv4ActivationService svc = new Ipv4ActivationService(backend, new ConcurrentBarrierPingSender());
                Ipv4ApplyResult res = svc.ApplyStaticIpv4(wiredNic, "192.0.2.120", "192.0.2.1", siteCfg, false);

                TestAssert.Equal(Ipv4ApplyStatus.Active, res.Status, "Status is Active");
                TestAssert.True(res.ShortCircuitedAfterNetsh, "ShortCircuitedAfterNetsh is true");
                TestAssert.Equal(1, backend.NetshCalls, "netsh called once");
                TestAssert.Equal(0, backend.WmiCalls, "WMI stage skipped");
                TestAssert.Equal(0, backend.RegistryCalls, "Registry stage skipped");
                TestAssert.Equal(0, backend.DisableCalls, "Wired reset skipped");
                TestAssert.Equal(0, res.PollIterations, "0 polling iterations needed");
            });

            TestAssert.RunTest("Ipv4Activation: Multi-stage fallback (WMI + Registry + 250ms adaptive polling) & Duplicate immediate detection", delegate
            {
                // Case A: netsh fails to persist -> WMI sets active Tentative -> Registry fixes persistent -> 2x 250ms polls turn Preferred
                FakeIpv4Backend fallbackBackend = new FakeIpv4Backend { CurrentAdapter = wiredNic };
                fallbackBackend.OnWmi = delegate
                {
                    fallbackBackend.ActiveState = BuildActiveState("192.0.2.121", "192.0.2.1", IpDadState.Tentative);
                };
                fallbackBackend.OnRegistry = delegate
                {
                    fallbackBackend.RegistryState = BuildRegistryState("192.0.2.121", "192.0.2.1");
                };
                fallbackBackend.OnSleepStep = delegate(int step)
                {
                    if (step >= 2)
                    {
                        fallbackBackend.ActiveState.Addresses[0].DadState = IpDadState.Preferred;
                    }
                };

                Ipv4ActivationService svc = new Ipv4ActivationService(fallbackBackend, new ConcurrentBarrierPingSender());
                Ipv4ApplyResult fallbackRes = svc.ApplyStaticIpv4(wiredNic, "192.0.2.121", "192.0.2.1", siteCfg, false);

                TestAssert.Equal(Ipv4ApplyStatus.Active, fallbackRes.Status, "Converged to Active after multi-stage + polling");
                TestAssert.True(fallbackRes.UsedWmiStage, "Used WMI stage");
                TestAssert.True(fallbackRes.UsedRegistryStage, "Used Registry stage");
                TestAssert.Equal(2, fallbackRes.PollIterations, "Polled twice at 250ms");
                TestAssert.Equal(250, fallbackBackend.SleepSteps[0], "Adaptive poll step is 250ms");

                // Case B: Duplicate IP conflict immediately aborts without WMI/Registry/Polling
                FakeIpv4Backend dupBackend = new FakeIpv4Backend { CurrentAdapter = wiredNic };
                dupBackend.OnNetsh = delegate
                {
                    SetMatchingActiveAndRegistry(dupBackend, "192.0.2.122", "192.0.2.1", IpDadState.Duplicate);
                };

                Ipv4ActivationService dupSvc = new Ipv4ActivationService(dupBackend, new ConcurrentBarrierPingSender());
                Ipv4ApplyResult dupRes = dupSvc.ApplyStaticIpv4(wiredNic, "192.0.2.122", "192.0.2.1", siteCfg, false);

                TestAssert.Equal(Ipv4ApplyStatus.Duplicate, dupRes.Status, "Immediately reports Duplicate IP conflict");
                TestAssert.Equal(0, dupBackend.WmiCalls, "No WMI retry on Duplicate IP");
                TestAssert.Equal(0, dupRes.PollIterations, "No polling delay on Duplicate IP");
            });

            TestAssert.RunTest("Ipv4Activation: Parallel 3-target SendPingAsync (Gateway, Primary DNS, BackupServer)", delegate
            {
                ConcurrentBarrierPingSender parallelPing = new ConcurrentBarrierPingSender();
                Ipv4ActivationService svc = new Ipv4ActivationService(new FakeIpv4Backend(), parallelPing);

                ActivationPingResult okPing = svc.TestActivationPing("192.0.2.1", siteCfg, 1000);
                TestAssert.True(okPing.AllSucceeded, "All 3 ping targets succeeded");
                TestAssert.Equal(3, okPing.Probes.Count, "3 probe results returned");
                TestAssert.Equal(3, parallelPing.MaxConcurrentObserved, "All 3 SendPingAsync calls ran concurrently");

                parallelPing.ResultsByAddress["203.0.113.80"] = false;
                ActivationPingResult partialFail = svc.TestActivationPing("192.0.2.1", siteCfg, 1000);
                TestAssert.False(partialFail.AllSucceeded, "Reports failure when BackupServer fails");
            });

            TestAssert.RunTest("IdentityService: ComputerName & Workgroup scheduling, RebootRequired, and ManualActionRequired", delegate
            {
                FakeIdentityPlatform platform = new FakeIdentityPlatform();
                platform.Current.ActiveComputerName = "C130001H3";
                platform.Current.PendingComputerName = String.Empty;
                platform.Current.Workgroup = "OLDGROUP";

                IdentityService idSvc = new IdentityService(platform);
                IdentityApplyResult changed = idSvc.ApplyIdentity("c260001d8_", "workgroup");

                TestAssert.True(changed.Succeeded, "ApplyIdentity succeeded");
                TestAssert.True(changed.WorkgroupChanged, "Workgroup changed");
                TestAssert.True(changed.ComputerNameChanged, "ComputerName changed");
                TestAssert.True(changed.RebootRequired, "RebootRequired is true");
                TestAssert.False(changed.ManualActionRequired, "No manual action needed");
                TestAssert.Equal("C260001D8", platform.ScheduledNames[0], "Trailing underscore stripped before rename");
                TestAssert.Equal("WORKGROUP", platform.JoinedWorkgroups[0], "Workgroup uppercased");

                // Already identical -> no reboot needed
                platform.Current.ActiveComputerName = "C260001D8";
                platform.Current.PendingComputerName = String.Empty;
                platform.Current.Workgroup = "WORKGROUP";
                IdentityApplyResult noOp = idSvc.ApplyIdentity("C260001D8", "WORKGROUP");
                TestAssert.True(noOp.Succeeded, "No-op succeeded");
                TestAssert.False(noOp.RebootRequired, "No reboot required when already matching");

                // Failure sets ManualActionRequired
                platform.RenameSucceeds = false;
                IdentityApplyResult failRes = idSvc.ApplyIdentity("C269999D8", "WORKGROUP");
                TestAssert.False(failRes.Succeeded, "Succeeded is false on rename error");
                TestAssert.True(failRes.ManualActionRequired, "ManualActionRequired flagged for sysdm.cpl guidance");
            });
        }

        private static void SetMatchingActiveAndRegistry(FakeIpv4Backend backend, string ip, string gw, IpDadState dad)
        {
            backend.ActiveState = BuildActiveState(ip, gw, dad);
            backend.RegistryState = BuildRegistryState(ip, gw);
        }

        private static AdapterActiveIpv4 BuildActiveState(string ip, string gw, IpDadState dad)
        {
            AdapterActiveIpv4 act = new AdapterActiveIpv4 { IsDhcpEnabled = false };
            act.Addresses.Add(new AdapterIpEntry
            {
                IpAddress = ip,
                SubnetMask = "255.255.255.0",
                PrefixLength = 24,
                DadState = dad
            });
            act.Gateways.Add(gw);
            act.DnsServers.Add("192.0.2.53");
            act.DnsServers.Add("198.51.100.53");
            return act;
        }

        private static AdapterRegistryIpv4 BuildRegistryState(string ip, string gw)
        {
            return new AdapterRegistryIpv4
            {
                RegistryPath = @"HKLM\SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces\{12121212-1212-1212-1212-121212121212}",
                EnableDhcp = 0,
                IpAddresses = new string[] { ip },
                SubnetMasks = new string[] { "255.255.255.0" },
                Gateways = new string[] { gw },
                NameServer = "192.0.2.53,198.51.100.53"
            };
        }
    }
}
