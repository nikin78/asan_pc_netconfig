using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using AsanPcNetConfig.Core;
using AsanPcNetConfig.Models;
using AsanPcNetConfig.Services;
using AsanPcNetConfig.UI;

namespace AsanPcNetConfig.Tests
{
    internal static class WinFormsUiTests
    {
        private sealed class MockAdapterProbe : INetworkAdapterProbe
        {
            public List<NetworkAdapterInfo> Devices = new List<NetworkAdapterInfo>();
            public Dictionary<int, AdapterActiveIpv4> ActiveMap = new Dictionary<int, AdapterActiveIpv4>();

            public IList<NetworkAdapterInfo> QueryAdapters(out bool usedWmiFallback)
            {
                usedWmiFallback = false;
                return Devices;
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
                return null;
            }
        }

        private sealed class MockIdentityPlatform : IIdentityPlatform
        {
            public ComputerIdentitySnapshot Snapshot = new ComputerIdentitySnapshot();

            public ComputerIdentitySnapshot ReadSnapshot()
            {
                return Snapshot;
            }

            public bool TryJoinWorkgroup(string workgroupName, out string errorMessage)
            {
                errorMessage = String.Empty;
                return true;
            }

            public bool TryScheduleComputerRename(string newComputerName, out string errorMessage)
            {
                errorMessage = String.Empty;
                return true;
            }
        }

        private sealed class MockPingSender : IPingSender
        {
            public bool Succeed = true;

            public Task<PingProbeResult> SendPingAsync(string label, string address, int timeoutMilliseconds)
            {
                PingProbeResult r = new PingProbeResult();
                r.Label = label;
                r.Address = address;
                r.Succeeded = Succeed;
                r.StatusText = Succeed ? "Success" : "TimedOut";
                r.RoundtripMilliseconds = Succeed ? 4 : 0;
                return Task.FromResult(r);
            }
        }

        private sealed class MockNetClientProbe : INetClientProcessProbe
        {
            public bool Running { get; set; }

            public IList<IntPtr> GetRunningClientWindowHandles(out bool isProcessRunning)
            {
                isProcessRunning = Running;
                return new List<IntPtr>();
            }

            public string FindInstalledClientUiExe()
            {
                return String.Empty;
            }
        }

        private sealed class MockCommandRunner : INativeCommandRunner
        {
            public NativeCommandResult Run(string fileName, string arguments, int timeoutMilliseconds)
            {
                return new NativeCommandResult(0, String.Empty, String.Empty);
            }
        }

        private sealed class MockProcessLauncher : IProcessLauncher
        {
            public ProcessRunResult Launch(ProcessRunRequest request)
            {
                ProcessRunResult r = new ProcessRunResult();
                r.Started = true;
                r.ExitCode = 0;
                r.WorkingDirectoryUsed = request != null ? request.WorkingDirectory : String.Empty;
                return r;
            }
        }

        private sealed class MockIpv4Backend : IIpv4PlatformBackend
        {
            public bool ApplyViaNetsh(int interfaceIndex, string ip, string subnetMask, string gateway, string dnsPrimary, string dnsSecondary) { return true; }
            public bool ApplyViaWmi(int interfaceIndex, string ip, string subnetMask, string gateway, string dnsPrimary, string dnsSecondary) { return true; }
            public bool ApplyViaRegistry(string interfaceGuid, string ip, string subnetMask, string gateway, string dnsPrimary, string dnsSecondary) { return true; }
            public bool SetAdapterEnabled(NetworkAdapterInfo adapter, bool enabled) { return true; }
            public NetworkAdapterInfo RefreshAdapter(int interfaceIndex, string interfaceGuid) { return null; }
            public AdapterActiveIpv4 ReadActiveIpv4(NetworkAdapterInfo adapter) { return new AdapterActiveIpv4(); }
            public AdapterRegistryIpv4 ReadRegistryIpv4(string interfaceGuid) { return null; }
            public WifiConnectionStatus ReadWifiStatus(NetworkAdapterInfo adapter) { return new WifiConnectionStatus(); }
            public void ReconnectWifiProfile(string ssid, string adapterName) { }
            public void SleepMilliseconds(int milliseconds) { }
        }

        public static void RunAll(string tempRoot)
        {
            TestAssert.RunTest("WinForms UI: 2-page switching, adapter filtering, quick-save toggle chips & preview filename", delegate
            {
                string caseDir = TestAssert.CreateTempSubDir(tempRoot, "ui-backup");
                string desktopDir = TestAssert.CreateTempSubDir(caseDir, "desktop");
                string driveCDir = TestAssert.CreateTempSubDir(caseDir, "driveC");
                string driveDDir = TestAssert.CreateTempSubDir(caseDir, "driveD");

                AppSessionContext ctx = BuildMockSession(caseDir, desktopDir, true);
                using (MainForm form = CreateTestForm(ctx, desktopDir, driveCDir, driveDDir))
                {
                    form.Show();
                    form.RefreshFromContext(true);
                    Application.DoEvents();

                    // Verify 2-page switching (1. 백업 <-> 2. 복원)
                    form.SelectPage(0);
                    TestAssert.Equal(0, form.ActivePageIndex, "Backup page active index");
                    TestAssert.True(form.BackupPage.Visible, "Backup page visible");
                    TestAssert.False(form.RestorePage.Visible, "Restore page hidden when on Backup page");

                    // Physical adapter count = 2 (wired + wifi), Bluetooth & Virtual collapsed to 1-line summary
                    TestAssert.Equal(2, form.BackupPage.AdapterCount, "Only 2 physical adapters listed");
                    TestAssert.Contains("블루투스 1", form.BackupPage.ExcludedSummaryText, "Excluded summary mentions Bluetooth");
                    TestAssert.Contains("가상 1", form.BackupPage.ExcludedSummaryText, "Excluded summary mentions Virtual");

                    // Quick-save toggle chips (no dropdown)
                    TestAssert.Equal(desktopDir, form.BackupPage.SelectedSaveDirectory, "Default quick-save directory is Desktop");
                    TestAssert.True(form.BackupPage.DesktopChip.IsSelected, "Desktop chip selected by default");
                    TestAssert.Contains("@네트워크백업_C249901H3_192.0.2.42_", form.BackupPage.PreviewFileName, "Backup preview filename format");

                    TestAssert.True(form.BackupPage.SelectSavePreset("DriveC"), "Select C:\\ quick-save chip");
                    TestAssert.Equal(driveCDir, form.BackupPage.SelectedSaveDirectory, "Quick-save directory switched to C:\\");
                    TestAssert.True(form.BackupPage.DriveCChip.IsSelected, "C:\\ chip selected");
                    TestAssert.False(form.BackupPage.DesktopChip.IsSelected, "Desktop chip deselected");

                    form.SelectPage(1);
                    TestAssert.Equal(1, form.ActivePageIndex, "Restore page active index");
                    TestAssert.True(form.RestorePage.Visible, "Restore page visible");
                    TestAssert.False(form.BackupPage.Visible, "Backup page hidden when on Restore page");

                    form.Close();
                }
            });

            TestAssert.RunTest("WinForms UI: Gated NetClient6 button disabled with tooltip until activation Ping passes", delegate
            {
                string caseDir = TestAssert.CreateTempSubDir(tempRoot, "ui-gate");
                string desktopDir = TestAssert.CreateTempSubDir(caseDir, "desktop");
                AppSessionContext ctx = BuildMockSession(caseDir, desktopDir, true);

                using (MainForm form = CreateTestForm(ctx, desktopDir, desktopDir, null))
                {
                    form.Show();
                    form.RefreshFromContext(true);
                    form.SelectPage(1);
                    Application.DoEvents();

                    // Disabled by default with exact reason
                    TestAssert.False(form.RestorePage.NetClientSetupButton.Enabled, "NetClient6 button disabled before activation");
                    TestAssert.Equal(
                        "네트워크 개통 확인 후 활성화됩니다",
                        form.RestorePage.NetClientSetupButton.DisabledReason,
                        "Disabled tooltip reason matches spec");

                    // Wi-Fi pre-setup button must be enabled BEFORE IP restore when Wi-Fi NIC is present
                    TestAssert.True(form.RestorePage.WifiSetupButton.Enabled, "Wi-Fi auto-setup enabled prior to IP restore");
                    TestAssert.True(form.RestorePage.CopyEmpIdButton.Enabled, "EmpId copy button enabled from backup data");

                    // Simulate activation Ping pass
                    form.SetNetworkActivated(true);
                    Application.DoEvents();

                    TestAssert.True(form.RestorePage.NetClientSetupButton.Enabled, "NetClient6 button enabled immediately after activation");
                    TestAssert.Contains("개통 확인됨", form.ActivationStatusText, "Header activation badge updated");

                    form.Close();
                }
            });

            TestAssert.RunTest("WinForms UI: Dockable side panel auto-docks right or flips left, sorts ManualRequired on top, and disposes cleanly", delegate
            {
                // Dock calculation unit assertions
                Rectangle workingArea = new Rectangle(0, 0, 1920, 1040);
                Size panelSize = new Size(348, 640);

                // Fits on right
                Rectangle mainLeftBounds = new Rectangle(200, 100, 1040, 720);
                Point rightPos = NetClientSidePanelForm.CalculateDockLocation(mainLeftBounds, panelSize, workingArea);
                TestAssert.Equal(mainLeftBounds.Right + 8, rightPos.X, "Side panel docks on right when space fits");
                TestAssert.Equal(mainLeftBounds.Top, rightPos.Y, "Side panel aligns top");

                // Overflows right -> flips to left
                Rectangle mainNearRight = new Rectangle(750, 100, 1040, 720);
                Point leftPos = NetClientSidePanelForm.CalculateDockLocation(mainNearRight, panelSize, workingArea);
                TestAssert.Equal(mainNearRight.Left - panelSize.Width - 8, leftPos.X, "Side panel flips to left when right overflows");

                Rectangle narrowArea = new Rectangle(0, 0, 1280, 720);
                Rectangle narrowMain = new Rectangle(0, 0, 1040, 680);
                TestAssert.Equal(narrowArea.Right - panelSize.Width,
                    NetClientSidePanelForm.CalculateDockLocation(narrowMain, panelSize, narrowArea).X,
                    "Side panel overlaps the main form as little as possible when neither side fits");

                // Live UI test: ManualRequired priority + counts + reuse + clean disposal
                string caseDir = TestAssert.CreateTempSubDir(tempRoot, "ui-panel");
                string desktopDir = TestAssert.CreateTempSubDir(caseDir, "desktop");
                AppSessionContext ctx = BuildMockSession(caseDir, desktopDir, true);

                NetClient6WriteResult writeRes = new NetClient6WriteResult();
                writeRes.AutoFilled[NetClient6ControlIds.AssetId] = "C269901D8";
                writeRes.AutoFilled[NetClient6ControlIds.EmpId] = "E000123";
                writeRes.ManualRequired[NetClient6ControlIds.Dept] = "예시부서";
                writeRes.ManualRequired[NetClient6ControlIds.DetailLocation] = "예시 본관 3층";
                ctx.LastNetClientWriteResult = writeRes;

                NetClientSidePanelForm trackedPanel;
                using (MainForm form = CreateTestForm(ctx, desktopDir, desktopDir, null))
                {
                    form.Show();
                    form.RefreshFromContext(true);
                    form.SelectPage(1);
                    Application.DoEvents();

                    form.ShowNetClientSidePanel();
                    Application.DoEvents();
                    trackedPanel = form.SidePanel;
                    TestAssert.True(trackedPanel != null && !trackedPanel.IsDisposed, "Side panel opened");

                    // Re-opening reuses existing instance
                    form.ShowNetClientSidePanel();
                    TestAssert.True(Object.ReferenceEquals(trackedPanel, form.SidePanel), "Re-opening reuses existing side panel");

                    TestAssert.Equal(2, trackedPanel.AutoFilledCount, "Side panel auto-filled count");
                    TestAssert.True(trackedPanel.ManualRequiredCount >= 2, "Side panel manual-required count");
                    TestAssert.Contains("자동 입력 완료 2건", trackedPanel.SummaryText, "Summary shows auto-filled count");

                    // First rendered items must be ManualRequired (e.g., 1085 or 1089 before 1070)
                    int idxManual = trackedPanel.RenderedItemOrder.IndexOf(NetClient6ControlIds.Dept);
                    int idxAuto = trackedPanel.RenderedItemOrder.IndexOf(NetClient6ControlIds.AssetId);
                    TestAssert.True(idxManual >= 0 && idxAuto >= 0 && idxManual < idxAuto, "ManualRequired items placed above AutoFilled items");

                    form.Close();
                }

                TestAssert.True(trackedPanel.IsDisposed, "Side panel disposed cleanly when MainForm closes");
            });

            TestAssert.RunTest("WinForms UI: Silent AutoBugReportService logging reveals bottom status link without blocking", delegate
            {
                string caseDir = TestAssert.CreateTempSubDir(tempRoot, "ui-buglog");
                string desktopDir = TestAssert.CreateTempSubDir(caseDir, "desktop");
                AppSessionContext ctx = BuildMockSession(caseDir, desktopDir, false);

                using (MainForm form = CreateTestForm(ctx, desktopDir, desktopDir, null))
                {
                    form.Show();
                    form.RefreshFromContext(false);
                    Application.DoEvents();

                    TestAssert.False(form.IsErrorLogLinkVisible, "Error log link hidden initially");
                    TestAssert.True(form.IsSiteWarningVisible, "Unconfigured site warning banner visible when site config is empty");

                    string savedReport = ctx.BugReportService.RecordError("UiTest.SimulatedAsyncError", new InvalidOperationException("Simulated fault"), null);
                    Application.DoEvents();

                    TestAssert.True(File.Exists(savedReport), "Auto bug report written to Logs directory");
                    TestAssert.True(form.IsErrorLogLinkVisible, "Bottom status bar reveals silent error log link");

                    form.Close();
                }
            });

            TestAssert.RunTest("WinForms UI: Geometry audit at 1040x720 and 960x640 (no button overlap or clipping)", delegate
            {
                string caseDir = TestAssert.CreateTempSubDir(tempRoot, "ui-geom");
                string desktopDir = TestAssert.CreateTempSubDir(caseDir, "desktop");
                string captureDir = Environment.GetEnvironmentVariable("ASAN_TEST_CAPTURE_DIR");

                // 1) Configured 1040x720 audit
                AppSessionContext ctxConfigured = BuildMockSession(caseDir, desktopDir, true);
                NetClient6WriteResult writeRes = new NetClient6WriteResult();
                writeRes.AutoFilled[NetClient6ControlIds.AssetId] = "C269901D8";
                writeRes.AutoFilled[NetClient6ControlIds.EmpId] = "E000123";
                ctxConfigured.LastNetClientWriteResult = writeRes;

                using (MainForm form = CreateTestForm(ctxConfigured, desktopDir, desktopDir, null))
                {
                    form.ClientSize = new Size(1040, 720);
                    form.Show();
                    form.RefreshFromContext(true);
                    form.SelectPage(0);
                    Application.DoEvents();
                    AuditControlGeometry(form, "1040x720 BackupPage");
                    SaveCaptureIfRequested(form, captureDir, "01_backup_1040x720.png");

                    form.SelectPage(1);
                    form.SetNetworkActivated(true);
                    Application.DoEvents();
                    AuditControlGeometry(form, "1040x720 RestorePage");
                    SaveCaptureIfRequested(form, captureDir, "02_restore_1040x720.png");

                    form.ShowNetClientSidePanel();
                    Application.DoEvents();
                    AuditControlGeometry(form.SidePanel, "SidePanel");
                    SaveCaptureIfRequested(form.SidePanel, captureDir, "03_sidepanel.png");

                    form.Close();
                }

                // 2) Minimum size 960x640 + Unconfigured warning banner audit
                AppSessionContext ctxUnconfigured = BuildMockSession(caseDir, desktopDir, false);
                using (MainForm minForm = CreateTestForm(ctxUnconfigured, desktopDir, desktopDir, null))
                {
                    minForm.Size = new Size(960, 640);
                    minForm.Show();
                    minForm.RefreshFromContext(true);
                    minForm.SelectPage(1);
                    Application.DoEvents();
                    TestAssert.True(minForm.IsSiteWarningVisible, "Unconfigured warning banner visible at 960x640");
                    AuditControlGeometry(minForm, "960x640 RestorePage + Warning Banner");
                    SaveCaptureIfRequested(minForm, captureDir, "04_restore_960x640_min.png");
                    minForm.Close();
                }
            });
        }

        private static MainForm CreateTestForm(AppSessionContext context, string desktopDir, string driveCDir, string driveDDir)
        {
            MainForm form = new MainForm(context, false);
            form.BackupPage.SetPresetDirectoriesForTest(desktopDir, driveCDir, driveDDir);
            return form;
        }

        private static AppSessionContext BuildMockSession(string rootDir, string desktopDir, bool configuredSite)
        {
            string siteDir = TestAssert.CreateTempSubDir(rootDir, "site");
            string dbDir = TestAssert.CreateTempSubDir(rootDir, "db");
            string localDbDir = TestAssert.CreateTempSubDir(rootDir, "localdb");
            string logDir = TestAssert.CreateTempSubDir(rootDir, "logs");

            if (configuredSite)
            {
                string siteJson = "{\"ASAN_DNS_PRIMARY\":\"192.0.2.53\",\"ASAN_DNS_SECONDARY\":\"198.51.100.53\",\"ASAN_WIFI_SSID\":\"Example-WiFi\",\"ASAN_BACKUP_SERVER\":\"203.0.113.80\",\"ASAN_SUPPORT_EXTENSION\":\"1000\"}";
                File.WriteAllText(Path.Combine(siteDir, "site.local.json"), siteJson, new UTF8Encoding(false));
            }

            string csv = "OldID,NewID,ReissuedFlag,WorkType,Shift,Dept,Location,DB_IP\r\n" +
                         "C249901H3,C269901D8,N,교체,주간,예시부서,예시 본관,192.0.2.42\r\n";
            File.WriteAllText(Path.Combine(dbDir, "Asan_AssetDB.csv"), csv, new UTF8Encoding(false));

            // Write sample backup JSON in desktopDir
            string backupJson = "{\"SavedAt\":\"2026-12-10 09:30:00\",\"AssetId\":\"C249901H3\",\"ComputerName\":\"C249901H3\",\"Workgroup\":\"EXAMPLE-WG\",\"ConnectionType\":\"WIRED\",\"WifiSSID\":\"Example-WiFi\",\"IPAddress\":\"192.0.2.42\",\"SubnetMask\":\"255.255.255.0\",\"Gateway\":\"192.0.2.1\",\"OldAdapterModel\":\"Intel(R) Ethernet\",\"NetClientAssetId\":\"C249901H3\",\"NetClientEmpId\":\"E000123\",\"NetClientUserName\":\"사용자A\",\"NetClientDept\":\"예시부서\",\"NetClientUserDept\":\"예시부서\",\"NetClientLocation\":\"예시 본관\",\"NetClientDetailLoc\":\"3층\"}";
            File.WriteAllText(Path.Combine(desktopDir, "@네트워크백업_C249901H3_192.0.2.42_20261210_0930.json"), backupJson, new UTF8Encoding(false));

            Func<string, EnvironmentVariableTarget, string> emptyEnv = delegate { return String.Empty; };
            Func<string> noEmbeddedJson = delegate { return String.Empty; };
            SiteConfigService siteSvc = new SiteConfigService(emptyEnv, siteDir, noEmbeddedJson);
            siteSvc.Reload();

            MockFixedDiskValidator diskValidator = new MockFixedDiskValidator();
            AssetDbService dbSvc = new AssetDbService(dbDir, localDbDir, new string[0], delegate { return null; }, diskValidator);
            dbSvc.LoadDatabase();

            MockAdapterProbe adapterProbe = new MockAdapterProbe();
            NetworkAdapterInfo wired = new NetworkAdapterInfo
            {
                InterfaceIndex = 11,
                InterfaceGuid = "{11111111-1111-1111-1111-111111111111}",
                Name = "이더넷",
                InterfaceDescription = "Intel(R) Ethernet Connection",
                MacAddress = "00-11-22-33-44-55",
                Status = "Up",
                ConnectionType = AdapterConnectionType.Wired,
                IsHardwareInterface = true,
                NetworkInterfaceTypeCode = 6
            };
            NetworkAdapterInfo wifi = new NetworkAdapterInfo
            {
                InterfaceIndex = 12,
                InterfaceGuid = "{22222222-2222-2222-2222-222222222222}",
                Name = "Wi-Fi",
                InterfaceDescription = "Intel(R) Wi-Fi 6E",
                MacAddress = "00-11-22-33-44-66",
                Status = "Disconnected",
                ConnectionType = AdapterConnectionType.Wifi,
                IsHardwareInterface = true,
                NetworkInterfaceTypeCode = 71
            };
            NetworkAdapterInfo bluetooth = new NetworkAdapterInfo
            {
                InterfaceIndex = 13,
                InterfaceGuid = "{33333333-3333-3333-3333-333333333333}",
                Name = "Bluetooth Network Connection",
                InterfaceDescription = "Bluetooth Device (Personal Area Network)",
                Status = "Disconnected",
                IsHardwareInterface = true
            };
            NetworkAdapterInfo virtualNic = new NetworkAdapterInfo
            {
                InterfaceIndex = 14,
                InterfaceGuid = "{44444444-4444-4444-4444-444444444444}",
                Name = "vEthernet (Default Switch)",
                InterfaceDescription = "Hyper-V Virtual Ethernet Adapter",
                Status = "Up",
                IsVirtual = true,
                IsHardwareInterface = false
            };

            adapterProbe.Devices.Add(wired);
            adapterProbe.Devices.Add(wifi);
            adapterProbe.Devices.Add(bluetooth);
            adapterProbe.Devices.Add(virtualNic);

            AdapterActiveIpv4 activeWired = new AdapterActiveIpv4();
            activeWired.IsDhcpEnabled = false;
            activeWired.Addresses.Add(new AdapterIpEntry { IpAddress = "192.0.2.42", SubnetMask = "255.255.255.0", PrefixLength = 24, DadState = IpDadState.Preferred });
            activeWired.Gateways.Add("192.0.2.1");
            adapterProbe.ActiveMap[11] = activeWired;

            NetworkService netSvc = new NetworkService(adapterProbe, diskValidator, new string[] { desktopDir });
            WifiSetupService wifiSvc = new WifiSetupService(new MockCommandRunner(), new MockProcessLauncher(), rootDir, rootDir, desktopDir, rootDir, rootDir);
            Ipv4ActivationService ipv4Svc = new Ipv4ActivationService(new MockIpv4Backend(), new MockPingSender());

            MockIdentityPlatform idPlatform = new MockIdentityPlatform();
            idPlatform.Snapshot = new ComputerIdentitySnapshot { ActiveComputerName = "C249901H3", Workgroup = "EXAMPLE-WG" };
            IdentityService idSvc = new IdentityService(idPlatform);

            NetClient6Service ncSvc = new NetClient6Service(new MockNetClientProbe(), new MockProcessLauncher(), rootDir, rootDir, rootDir, rootDir, desktopDir, rootDir);
            AutoBugReportService bugSvc = new AutoBugReportService(logDir, 100);

            AppSessionContext ctx = new AppSessionContext(siteSvc, dbSvc, netSvc, wifiSvc, ipv4Svc, idSvc, ncSvc, bugSvc, diskValidator);
            ctx.AllowSystemReboot = false;
            ctx.SiteConfig = siteSvc.Current;
            ctx.Identity = idSvc.GetCurrentIdentity();
            ctx.Inventory = netSvc.GetAdapterInventory(true);
            ctx.SelectedBackupAdapter = wired;
            ctx.CurrentSnapshot = netSvc.BuildSystemNetworkSnapshot(ctx.Inventory, wired, ctx.Identity, ctx.SiteConfig, ctx.WifiStatus, false);
            ctx.BackupFiles = netSvc.FindBackupFiles(null);
            return ctx;
        }

        private static void AuditControlGeometry(Control root, string scenarioName)
        {
            if (root == null || !root.Visible) return;

            List<AsanButton> visibleButtons = new List<AsanButton>();
            CollectButtonsAndVerifyBounds(root, visibleButtons, scenarioName);

            for (int i = 0; i < visibleButtons.Count; i++)
            {
                AsanButton a = visibleButtons[i];
                if (!a.Enabled)
                {
                    TestAssert.False(String.IsNullOrWhiteSpace(a.DisabledReason), scenarioName + ": Disabled button missing DisabledReason -> " + a.Text);
                }

                Rectangle rectA = a.RectangleToScreen(a.ClientRectangle);
                for (int j = i + 1; j < visibleButtons.Count; j++)
                {
                    AsanButton b = visibleButtons[j];
                    if (a.Parent != b.Parent) continue;
                    Rectangle rectB = b.RectangleToScreen(b.ClientRectangle);
                    Rectangle overlap = Rectangle.Intersect(rectA, rectB);
                    TestAssert.True(
                        overlap.Width <= 0 || overlap.Height <= 0,
                        String.Format("{0}: Sibling buttons overlap ({1} vs {2})", scenarioName, a.Text, b.Text));
                }
            }
        }

        private static void CollectButtonsAndVerifyBounds(Control container, List<AsanButton> buttons, string scenarioName)
        {
            for (int i = 0; i < container.Controls.Count; i++)
            {
                Control child = container.Controls[i];
                if (!child.Visible) continue;

                // Ensure visible buttons/inputs do not clip past their direct parent client area
                if (!(container is FlowLayoutPanel && ((FlowLayoutPanel)container).AutoScroll))
                {
                    if (child is AsanButton || child is PaddedTextBoxPanel || child is ComboBox || child is StatusBadgeLabel)
                    {
                        TestAssert.True(
                            child.Right <= container.ClientSize.Width + 2,
                            String.Format("{0}: Control [{1}] clipped on right ({2} > {3})", scenarioName, child.Name + "/" + child.Text, child.Right, container.ClientSize.Width));
                        TestAssert.True(
                            child.Bottom <= container.ClientSize.Height + 2,
                            String.Format("{0}: Control [{1}] clipped on bottom ({2} > {3})", scenarioName, child.Name + "/" + child.Text, child.Bottom, container.ClientSize.Height));
                    }
                }

                AsanButton btn = child as AsanButton;
                if (btn != null)
                {
                    buttons.Add(btn);
                }
                else
                {
                    CollectButtonsAndVerifyBounds(child, buttons, scenarioName);
                }
            }
        }

        private static void SaveCaptureIfRequested(Form form, string captureDir, string fileName)
        {
            if (String.IsNullOrWhiteSpace(captureDir) || form == null || form.IsDisposed)
            {
                return;
            }

            Directory.CreateDirectory(captureDir);
            using (Bitmap bmp = new Bitmap(form.Width, form.Height))
            {
                form.DrawToBitmap(bmp, new Rectangle(0, 0, form.Width, form.Height));
                bmp.Save(Path.Combine(captureDir, fileName), System.Drawing.Imaging.ImageFormat.Png);
            }
        }
    }
}
