using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using AsanPcNetConfig.Models;
using AsanPcNetConfig.Services;

namespace AsanPcNetConfig.Tests
{
    internal static class NetClient6AndBugReportTests
    {
        private const uint WsChild = 0x40000000;
        private const uint WsVisible = 0x10000000;
        private const uint WsDisabled = 0x08000000;
        private const uint EsReadOnly = 0x0800;

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr CreateWindowExW(
            uint dwExStyle,
            string lpClassName,
            string lpWindowName,
            uint dwStyle,
            int x,
            int y,
            int nWidth,
            int nHeight,
            IntPtr hWndParent,
            IntPtr hMenu,
            IntPtr hInstance,
            IntPtr lpParam);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool DestroyWindow(IntPtr hWnd);

        private sealed class FakeNetClientProcessProbe : INetClientProcessProbe
        {
            public bool Running;
            public List<IntPtr> Handles = new List<IntPtr>();
            public string InstalledExe = String.Empty;

            public IList<IntPtr> GetRunningClientWindowHandles(out bool isProcessRunning)
            {
                isProcessRunning = Running;
                return Handles;
            }

            public string FindInstalledClientUiExe()
            {
                return InstalledExe;
            }
        }

        private sealed class ParentNotificationCatcherForm : Form
        {
            public List<int> EnUpdateIds = new List<int>();
            public List<int> EnChangeIds = new List<int>();
            public int ButtonClickNotifications;

            protected override void WndProc(ref Message m)
            {
                if (m.Msg == (int)Nc6Win32NativeProbe.WmCommand)
                {
                    long wp = m.WParam.ToInt64();
                    int code = (int)((wp >> 16) & 0xFFFF);
                    int ctrlId = (int)(wp & 0xFFFF);
                    if (code == Nc6Win32NativeProbe.EnUpdate)
                    {
                        EnUpdateIds.Add(ctrlId);
                    }
                    else if (code == Nc6Win32NativeProbe.EnChange)
                    {
                        EnChangeIds.Add(ctrlId);
                    }
                    else if (code == 0)
                    {
                        ButtonClickNotifications++;
                    }
                }

                base.WndProc(ref m);
            }
        }

        private sealed class TamperingEditSubClass : NativeWindow
        {
            protected override void WndProc(ref Message m)
            {
                if (m.Msg == (int)Nc6Win32NativeProbe.WmSetText)
                {
                    // Force stored text to differ from requested text to trigger ReadBackMismatch!
                    IntPtr tampered = Marshal.StringToHGlobalUni("TAMPERED_VALUE");
                    try
                    {
                        Message modified = Message.Create(m.HWnd, m.Msg, m.WParam, tampered);
                        base.WndProc(ref modified);
                        m.Result = modified.Result;
                        return;
                    }
                    finally
                    {
                        Marshal.FreeHGlobal(tampered);
                    }
                }

                base.WndProc(ref m);
            }
        }

        public static void RunAll(string tempRoot)
        {
            TestAssert.RunTest("NetClient6Service: Fast 0ms empty return when not running & FindInstaller priority + newest timestamp", delegate
            {
                string adminRoot = TestAssert.CreateTempSubDir(tempRoot, "nc6-admin");
                string legacyUserAdmin = TestAssert.CreateTempSubDir(tempRoot, "nc6-legacyuser");
                string userRoot = TestAssert.CreateTempSubDir(tempRoot, "nc6-user");
                string sysDrive = TestAssert.CreateTempSubDir(tempRoot, "nc6-drive");
                string desktop = TestAssert.CreateTempSubDir(tempRoot, "nc6-desktop");
                string launch = TestAssert.CreateTempSubDir(tempRoot, "nc6-launch");

                FakeNetClientProcessProbe probe = new FakeNetClientProcessProbe { Running = false };
                NetClient6Service svc = new NetClient6Service(
                    probe,
                    null,
                    adminRoot,
                    legacyUserAdmin,
                    userRoot,
                    sysDrive,
                    desktop,
                    launch);

                NetClient6Info emptyInfo = svc.ReadRunningInfo();
                TestAssert.False(emptyInfo.ProcessRunning, "ProcessRunning is false when n6clientui is absent");
                TestAssert.Equal(String.Empty, emptyInfo.NetClientAssetId, "Returns empty fields immediately");

                // Legacy C:\User\admin fallback works when higher-priority dirs absent
                string legacyDriverDir = Path.Combine(legacyUserAdmin, "드라이버(win10_x64)");
                Directory.CreateDirectory(legacyDriverDir);
                string legacyInstaller = Path.Combine(legacyDriverDir, "n6iclient_legacy.exe");
                File.WriteAllText(legacyInstaller, "legacy", Encoding.ASCII);
                TestAssert.Equal(legacyInstaller, svc.FindInstaller(), "Finds C:\\User\\admin\\드라이버(win10_x64) fallback");

                // Primary C:\Users\admin\드라이버(win10_x64) overrides legacy AND picks newest LastWriteTimeUtc
                string adminDriverDir = Path.Combine(adminRoot, @"드라이버(win10_x64)\NetClient");
                Directory.CreateDirectory(adminDriverDir);
                string olderExe = Path.Combine(adminDriverDir, "n6iclient_202501.exe");
                string newerExe = Path.Combine(adminDriverDir, "n6iclient_202612.exe");
                File.WriteAllText(olderExe, "old", Encoding.ASCII);
                File.WriteAllText(newerExe, "new", Encoding.ASCII);
                File.SetLastWriteTimeUtc(olderExe, new DateTime(2025, 1, 10, 0, 0, 0, DateTimeKind.Utc));
                File.SetLastWriteTimeUtc(newerExe, new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc));

                TestAssert.Equal(newerExe, svc.FindInstaller(), "Selects newest n6iclient_*.exe in highest-priority admin folder");
            });

            TestAssert.RunTest("NetClient6 Win32 Probe: Real Win32 Edit ReadControls, 3-layer Guard (Edit/Enabled/ES_READONLY), Read-Back & zero Save click", delegate
            {
                List<IntPtr> createdChildren = new List<IntPtr>();
                TamperingEditSubClass mismatchHook = new TamperingEditSubClass();

                using (ParentNotificationCatcherForm hostForm = new ParentNotificationCatcherForm())
                {
                    // Create handle off-screen without showing any window
                    IntPtr rootHwnd = hostForm.Handle;
                    TestAssert.True(rootHwnd != IntPtr.Zero, "Off-screen parent HWND created");

                    try
                    {
                        // Basic page container (ID 5034)
                        IntPtr basicPage = CreateWindowExW(
                            0, "Static", "", WsChild | WsVisible, 0, 0, 400, 300, rootHwnd, (IntPtr)NetClient6ControlIds.BasicPageContainer, IntPtr.Zero, IntPtr.Zero);
                        createdChildren.Add(basicPage);

                        // 1070: Writable Edit
                        IntPtr edit1070 = CreateWindowExW(
                            0, "Edit", "C130010H3", WsChild | WsVisible, 10, 10, 120, 22, rootHwnd, (IntPtr)NetClient6ControlIds.AssetId, IntPtr.Zero, IntPtr.Zero);
                        createdChildren.Add(edit1070);

                        // 1085: Writable Edit
                        IntPtr edit1085 = CreateWindowExW(
                            0, "Edit", "기존부서", WsChild | WsVisible, 10, 40, 120, 22, rootHwnd, (IntPtr)NetClient6ControlIds.Dept, IntPtr.Zero, IntPtr.Zero);
                        createdChildren.Add(edit1085);

                        // 1055: Read-Only Edit (ES_READONLY) -> MUST be blocked by Guard 3!
                        IntPtr editReadOnly1055 = CreateWindowExW(
                            0, "Edit", "192.0.2.10", WsChild | WsVisible | EsReadOnly, 10, 70, 120, 22, rootHwnd, (IntPtr)NetClient6ControlIds.IpAddress, IntPtr.Zero, IntPtr.Zero);
                        createdChildren.Add(editReadOnly1055);

                        // 1057: Disabled Edit (WS_DISABLED) -> MUST be blocked by Guard 2!
                        IntPtr editDisabled1057 = CreateWindowExW(
                            0, "Edit", "255.255.255.0", WsChild | WsVisible | WsDisabled, 10, 100, 120, 22, rootHwnd, (IntPtr)NetClient6ControlIds.SubnetMask, IntPtr.Zero, IntPtr.Zero);
                        createdChildren.Add(editDisabled1057);

                        // 1087: Non-Edit control (Button!) -> MUST be blocked by Guard 1 & NEVER clicked!
                        IntPtr nonEditButton1087 = CreateWindowExW(
                            0, "Button", "저장", WsChild | WsVisible, 10, 130, 80, 24, rootHwnd, (IntPtr)NetClient6ControlIds.Location, IntPtr.Zero, IntPtr.Zero);
                        createdChildren.Add(nonEditButton1087);

                        // 1089: Writable Edit with Read-Back Mismatch hook
                        IntPtr editMismatch1089 = CreateWindowExW(
                            0, "Edit", "초기위치", WsChild | WsVisible, 10, 160, 120, 22, rootHwnd, (IntPtr)NetClient6ControlIds.DetailLocation, IntPtr.Zero, IntPtr.Zero);
                        createdChildren.Add(editMismatch1089);
                        mismatchHook.AssignHandle(editMismatch1089);

                        FakeNetClientProcessProbe probe = new FakeNetClientProcessProbe { Running = true };
                        probe.Handles.Add(rootHwnd);
                        NetClient6Service svc = new NetClient6Service(probe, null, null, null, null, null, null, null);

                        // 1. Verify ReadRunningInfo reads Edit controls and ignores Button
                        NetClient6Info readInfo = svc.ReadRunningInfo();
                        TestAssert.True(readInfo.ProcessRunning, "ProcessRunning is true");
                        TestAssert.Equal("C130010H3", readInfo.NetClientAssetId, "Read 1070 Edit");
                        TestAssert.Equal("기존부서", readInfo.NetClientDept, "Read 1085 Edit");
                        TestAssert.Equal("192.0.2.10", readInfo.NetClientIP, "Read 1055 Edit");
                        TestAssert.Equal(String.Empty, readInfo.NetClientLocation, "Non-Edit Button 1087 ignored by ReadControls");

                        // 2. Verify WriteControls 3-layer guard + Read-Back + zero button click
                        Dictionary<int, string> writes = new Dictionary<int, string>();
                        writes[NetClient6ControlIds.AssetId] = "c260010d8_";
                        writes[NetClient6ControlIds.Dept] = "신규진료부서";
                        writes[NetClient6ControlIds.IpAddress] = "192.0.2.99";       // ES_READONLY
                        writes[NetClient6ControlIds.SubnetMask] = "255.255.0.0";     // WS_DISABLED
                        writes[NetClient6ControlIds.Location] = "본관1층";            // Button (NotEdit)
                        writes[NetClient6ControlIds.DetailLocation] = "창구3번";      // ReadBackMismatch
                        writes[NetClient6ControlIds.EquipId] = "EQ-01";              // NotFound

                        NetClient6WriteResult wr = svc.WriteControls(rootHwnd, writes, 3000);
                        TestAssert.Equal("Completed", wr.Status, "WriteControls completed");
                        TestAssert.Equal(2, wr.AutoFilled.Count, "Only 2 writable verified Edit controls auto-filled");
                        TestAssert.Equal("C260010D8", wr.AutoFilled[NetClient6ControlIds.AssetId], "1070 normalized & Read-Back verified");
                        TestAssert.Equal("신규진료부서", wr.AutoFilled[NetClient6ControlIds.Dept], "1085 written & Read-Back verified");

                        TestAssert.Equal("ReadOnly", wr.Reasons[NetClient6ControlIds.IpAddress], "ES_READONLY blocked");
                        TestAssert.Equal("Disabled", wr.Reasons[NetClient6ControlIds.SubnetMask], "Disabled Edit blocked");
                        TestAssert.Equal("NotEdit", wr.Reasons[NetClient6ControlIds.Location], "Non-Edit Button blocked");
                        TestAssert.Equal("ReadBackMismatch", wr.Reasons[NetClient6ControlIds.DetailLocation], "Tampered Edit flagged as ReadBackMismatch");
                        TestAssert.Equal("NotFound", wr.Reasons[NetClient6ControlIds.EquipId], "Missing control flagged as NotFound");

                        // Verify ES_READONLY Edit still holds its original untouched text
                        Dictionary<int, string> afterRead = svc.ReadControls(rootHwnd, new int[] { NetClient6ControlIds.IpAddress }, 1000);
                        TestAssert.Equal("192.0.2.10", afterRead[NetClient6ControlIds.IpAddress], "ReadOnly control text was never modified");

                        // Verify EN_UPDATE and EN_CHANGE sent for writable edits, and ZERO button clicks occurred
                        TestAssert.True(hostForm.EnUpdateIds.Contains(NetClient6ControlIds.AssetId), "Parent received EN_UPDATE for 1070");
                        TestAssert.True(hostForm.EnChangeIds.Contains(NetClient6ControlIds.AssetId), "Parent received EN_CHANGE for 1070");
                        TestAssert.Equal(0, hostForm.ButtonClickNotifications, "Zero Save/Button click notifications sent");
                    }
                    finally
                    {
                        mismatchHook.ReleaseHandle();
                        for (int i = createdChildren.Count - 1; i >= 0; i--)
                        {
                            if (createdChildren[i] != IntPtr.Zero)
                            {
                                DestroyWindow(createdChildren[i]);
                            }
                        }
                    }
                }
            });

            TestAssert.RunTest("AutoBugReportService: Sensitive masking, automatic log & report file writing, and UI notification event", delegate
            {
                string logDir = TestAssert.CreateTempSubDir(tempRoot, "auto-logs");
                AutoBugReportService logger = new AutoBugReportService(logDir, 50);

                BugReportSavedEventArgs notifiedArgs = null;
                logger.BugReportSaved += delegate(object sender, BugReportSavedEventArgs e)
                {
                    notifiedArgs = e;
                };

                // Construct synthetic RFC 1918 token dynamically at runtime so source contains zero private IP literals
                string syntheticPrivateIp = String.Join(".", new string[] { "10", "20", "30", "40" });
                string rawSecretLog = " 연결 실패 userPath=C:\\Users\\honggildong\\Desktop password=\"MySecret123!\"\\u0026token=AbcDef999 사번=20269999 internal=" + syntheticPrivateIp;

                logger.LogWarning("WifiSetup", rawSecretLog);

                Dictionary<string, string> meta = new Dictionary<string, string>();
                meta["NetClientUserName"] = "테스트사용자";
                meta["TargetDns"] = "192.0.2.53";

                InvalidOperationException boom = new InvalidOperationException("인증 오류: passwd=TopSecretValue host=" + syntheticPrivateIp);
                string savedReportPath = logger.RecordError("Ipv4Apply", boom, meta);

                TestAssert.True(!String.IsNullOrEmpty(savedReportPath) && File.Exists(savedReportPath), "Bug report file created on disk");
                TestAssert.True(notifiedArgs != null, "BugReportSaved UI event fired");
                TestAssert.Equal(savedReportPath, notifiedArgs.ReportFilePath, "Event carries exact saved report path");
                TestAssert.True(File.Exists(notifiedArgs.LogFilePath), "Rolling execution log file created on disk");

                string reportContent = File.ReadAllText(savedReportPath, Encoding.UTF8);
                TestAssert.DoesNotContain("MySecret123!", reportContent, "Password redacted");
                TestAssert.DoesNotContain("AbcDef999", reportContent, "JSON-escaped token redacted");
                TestAssert.DoesNotContain("TopSecretValue", reportContent, "Exception password redacted");
                TestAssert.DoesNotContain("20269999", reportContent, "Employee ID redacted");
                TestAssert.DoesNotContain("테스트사용자", reportContent, "NetClientUserName metadata redacted");
                TestAssert.DoesNotContain("honggildong", reportContent, "Windows user profile account masked");
                TestAssert.DoesNotContain(syntheticPrivateIp, reportContent, "Private RFC 1918 IP host octets masked");
                TestAssert.Contains("[REDACTED]", reportContent, "Redaction marker present");
                TestAssert.Contains("192.0.2.53", reportContent, "RFC 5737 documentation IP preserved for diagnostics");
            });
        }
    }
}
