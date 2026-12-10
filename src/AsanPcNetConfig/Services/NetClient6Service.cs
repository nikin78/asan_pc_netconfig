using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using AsanPcNetConfig.Core;
using AsanPcNetConfig.Models;

namespace AsanPcNetConfig.Services
{
    public interface INetClientProcessProbe
    {
        IList<IntPtr> GetRunningClientWindowHandles(out bool isProcessRunning);
        string FindInstalledClientUiExe();
    }

    public sealed class SystemNetClientProcessProbe : INetClientProcessProbe
    {
        public static readonly SystemNetClientProcessProbe Instance = new SystemNetClientProcessProbe();

        public IList<IntPtr> GetRunningClientWindowHandles(out bool isProcessRunning)
        {
            isProcessRunning = false;
            List<IntPtr> handles = new List<IntPtr>();
            Process[] processes = null;

            try
            {
                int currentSessionId;
                using (Process self = Process.GetCurrentProcess())
                {
                    currentSessionId = self.SessionId;
                }

                processes = Process.GetProcessesByName("n6clientui");
                if (processes == null || processes.Length == 0)
                {
                    return handles;
                }

                for (int i = 0; i < processes.Length; i++)
                {
                    Process proc = processes[i];
                    try
                    {
                        if (proc.SessionId != currentSessionId)
                        {
                            continue;
                        }

                        proc.Refresh();
                        if (proc.HasExited)
                        {
                            continue;
                        }

                        isProcessRunning = true;
                        IntPtr mainHwnd = proc.MainWindowHandle;
                        if (mainHwnd != IntPtr.Zero)
                        {
                            handles.Add(mainHwnd);
                        }
                    }
                    catch
                    {
                    }
                }
            }
            catch
            {
            }
            finally
            {
                if (processes != null)
                {
                    for (int i = 0; i < processes.Length; i++)
                    {
                        if (processes[i] != null)
                        {
                            processes[i].Dispose();
                        }
                    }
                }
            }

            return handles;
        }

        public string FindInstalledClientUiExe()
        {
            List<string> candidates = new List<string>();
            string pf86 = Environment.GetEnvironmentVariable("ProgramFiles(x86)");
            string pf64 = Environment.GetEnvironmentVariable("ProgramFiles");
            if (!String.IsNullOrWhiteSpace(pf86)) candidates.Add(Path.Combine(pf86, @"NetClient6\n6clientui.exe"));
            if (!String.IsNullOrWhiteSpace(pf64)) candidates.Add(Path.Combine(pf64, @"NetClient6\n6clientui.exe"));
            candidates.Add(@"C:\Program Files (x86)\NetClient6\n6clientui.exe");
            candidates.Add(@"C:\Program Files\NetClient6\n6clientui.exe");

            for (int i = 0; i < candidates.Count; i++)
            {
                try
                {
                    if (File.Exists(candidates[i]))
                    {
                        return candidates[i];
                    }
                }
                catch
                {
                }
            }

            return String.Empty;
        }
    }

    public static class Nc6Win32NativeProbe
    {
        public const uint WmSetText = 0x000C;
        public const uint WmGetText = 0x000D;
        public const uint WmGetTextLength = 0x000E;
        public const uint WmCommand = 0x0111;
        public const uint SmtoAbortIfHung = 0x0002;
        public const int GwlStyle = -16;
        public const int EsReadOnly = 0x0800;
        public const int EnChange = 0x0300;
        public const int EnUpdate = 0x0400;

        private delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern bool EnumChildWindows(IntPtr hWndParent, EnumWindowsProc lpEnumFunc, IntPtr lParam);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

        [DllImport("user32.dll")]
        private static extern int GetDlgCtrlID(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern IntPtr GetParent(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool IsWindowEnabled(IntPtr hWnd);

        [DllImport("user32.dll", EntryPoint = "GetWindowLongW", SetLastError = true)]
        private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr SendMessageTimeout(
            IntPtr hWnd,
            uint msg,
            IntPtr wParam,
            IntPtr lParam,
            uint fuFlags,
            uint uTimeout,
            out UIntPtr lpdwResult);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr SendMessageTimeout(
            IntPtr hWnd,
            uint msg,
            IntPtr wParam,
            StringBuilder lParam,
            uint fuFlags,
            uint uTimeout,
            out UIntPtr lpdwResult);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr SendMessageTimeout(
            IntPtr hWnd,
            uint msg,
            IntPtr wParam,
            string lParam,
            uint fuFlags,
            uint uTimeout,
            out UIntPtr lpdwResult);

        public static Dictionary<int, string> ReadControls(IntPtr rootWindow, int[] controlIds, int timeoutMilliseconds)
        {
            Dictionary<int, string> values = new Dictionary<int, string>();
            if (rootWindow == IntPtr.Zero || controlIds == null || controlIds.Length == 0 || timeoutMilliseconds <= 0)
            {
                return values;
            }

            Dictionary<int, int> ranks = new Dictionary<int, int>();
            Stopwatch clock = Stopwatch.StartNew();
            StringBuilder className = new StringBuilder(128);
            bool rootVisible = IsWindowVisible(rootWindow);

            EnumChildWindows(rootWindow, delegate(IntPtr hwnd, IntPtr data)
            {
                if (clock.ElapsedMilliseconds >= timeoutMilliseconds)
                {
                    return false;
                }

                int id = GetDlgCtrlID(hwnd);
                if (Array.IndexOf(controlIds, id) < 0)
                {
                    return true;
                }

                className.Clear();
                if (GetClassName(hwnd, className, className.Capacity) == 0 ||
                    !String.Equals(className.ToString(), "Edit", StringComparison.Ordinal))
                {
                    return true;
                }

                bool basicPage = IsOnBasicPage(hwnd, rootWindow);
                bool visible = IsWindowVisible(hwnd);
                if (rootVisible && !visible && !basicPage)
                {
                    return true;
                }

                int rank = (visible ? 4 : 0) + (basicPage ? 2 : 0);
                int previousRank;
                if (ranks.TryGetValue(id, out previousRank) && previousRank >= rank + 1)
                {
                    return true;
                }

                string text = ReadWindowText(hwnd, clock, timeoutMilliseconds, true);
                if (text.Length > 0)
                {
                    rank++;
                }

                if (!ranks.TryGetValue(id, out previousRank) || rank > previousRank)
                {
                    ranks[id] = rank;
                    values[id] = text;
                }

                return true;
            }, IntPtr.Zero);

            return values;
        }

        public static NetClient6WriteResult WriteControls(IntPtr rootWindow, IDictionary<int, string> fieldValues, int timeoutMilliseconds)
        {
            NetClient6WriteResult result = new NetClient6WriteResult();
            if (fieldValues == null || fieldValues.Count == 0)
            {
                return result;
            }

            Dictionary<int, string> targets = new Dictionary<int, string>();
            foreach (KeyValuePair<int, string> pair in fieldValues)
            {
                string cleaned = (pair.Value ?? String.Empty).Trim();
                if (pair.Key == NetClient6ControlIds.AssetId)
                {
                    cleaned = cleaned.TrimEnd('_').ToUpperInvariant();
                }

                if (cleaned.Length > 0)
                {
                    targets[pair.Key] = cleaned;
                }
            }

            if (targets.Count == 0)
            {
                return result;
            }

            if (rootWindow == IntPtr.Zero || timeoutMilliseconds <= 0)
            {
                result.Status = "WindowUnavailable";
                foreach (KeyValuePair<int, string> pair in targets)
                {
                    result.ManualRequired[pair.Key] = pair.Value;
                    result.Reasons[pair.Key] = "WindowUnavailable";
                }

                return result;
            }

            Stopwatch clock = Stopwatch.StartNew();
            StringBuilder className = new StringBuilder(128);
            Dictionary<int, IntPtr> bestHandles = new Dictionary<int, IntPtr>();
            Dictionary<int, int> bestRanks = new Dictionary<int, int>();
            HashSet<int> sawNonEditOnly = new HashSet<int>();
            bool rootVisible = IsWindowVisible(rootWindow);

            EnumChildWindows(rootWindow, delegate(IntPtr hwnd, IntPtr data)
            {
                if (clock.ElapsedMilliseconds >= timeoutMilliseconds)
                {
                    return false;
                }

                int id = GetDlgCtrlID(hwnd);
                if (!targets.ContainsKey(id))
                {
                    return true;
                }

                className.Clear();
                if (GetClassName(hwnd, className, className.Capacity) == 0 ||
                    !String.Equals(className.ToString(), "Edit", StringComparison.Ordinal))
                {
                    sawNonEditOnly.Add(id);
                    return true;
                }

                bool basicPage = IsOnBasicPage(hwnd, rootWindow);
                bool visible = IsWindowVisible(hwnd);
                if (rootVisible && !visible && !basicPage)
                {
                    return true;
                }

                bool writable = IsWindowEnabled(hwnd) && ((GetWindowLong(hwnd, GwlStyle) & EsReadOnly) == 0);
                int rank = (writable ? 8 : 0) + (visible ? 4 : 0) + (basicPage ? 2 : 0) + 1;
                int previousRank;
                if (!bestRanks.TryGetValue(id, out previousRank) || rank > previousRank)
                {
                    bestRanks[id] = rank;
                    bestHandles[id] = hwnd;
                }

                return true;
            }, IntPtr.Zero);

            foreach (KeyValuePair<int, string> pair in targets)
            {
                int id = pair.Key;
                string expected = pair.Value;
                IntPtr hwnd;

                if (!bestHandles.TryGetValue(id, out hwnd) || hwnd == IntPtr.Zero)
                {
                    result.ManualRequired[id] = expected;
                    result.Reasons[id] = sawNonEditOnly.Contains(id) ? "NotEdit" : "NotFound";
                    continue;
                }

                // Guard 1: ClassName == "Edit"
                className.Clear();
                if (GetClassName(hwnd, className, className.Capacity) == 0 ||
                    !String.Equals(className.ToString(), "Edit", StringComparison.Ordinal))
                {
                    result.ManualRequired[id] = expected;
                    result.Reasons[id] = "NotEdit";
                    continue;
                }

                // Guard 2: IsWindowEnabled
                if (!IsWindowEnabled(hwnd))
                {
                    result.ManualRequired[id] = expected;
                    result.Reasons[id] = "Disabled";
                    continue;
                }

                // Guard 3: (GWL_STYLE & ES_READONLY) == 0
                int style = GetWindowLong(hwnd, GwlStyle);
                if ((style & EsReadOnly) != 0)
                {
                    result.ManualRequired[id] = expected;
                    result.Reasons[id] = "ReadOnly";
                    continue;
                }

                long remaining = timeoutMilliseconds - clock.ElapsedMilliseconds;
                if (remaining <= 0)
                {
                    result.ManualRequired[id] = expected;
                    result.Reasons[id] = "Timeout";
                    continue;
                }

                uint stepTimeout = (uint)Math.Min(Math.Max(remaining, 1L), 250L);
                UIntPtr sendResult;
                if (SendMessageTimeout(hwnd, WmSetText, IntPtr.Zero, expected, SmtoAbortIfHung, stepTimeout, out sendResult) == IntPtr.Zero)
                {
                    result.ManualRequired[id] = expected;
                    result.Reasons[id] = "SendFailed";
                    continue;
                }

                // Notify parent of Edit update/change ONLY (NEVER click any Save/Register button!)
                IntPtr parent = GetParent(hwnd);
                if (parent != IntPtr.Zero)
                {
                    UIntPtr notifyResult;
                    IntPtr updateWParam = (IntPtr)((EnUpdate << 16) | (id & 0xFFFF));
                    IntPtr changeWParam = (IntPtr)((EnChange << 16) | (id & 0xFFFF));
                    SendMessageTimeout(parent, WmCommand, updateWParam, hwnd, SmtoAbortIfHung, stepTimeout, out notifyResult);
                    SendMessageTimeout(parent, WmCommand, changeWParam, hwnd, SmtoAbortIfHung, stepTimeout, out notifyResult);
                }

                // Read-Back Verification via WM_GETTEXT
                string actual = ReadWindowText(hwnd, clock, timeoutMilliseconds, false);
                result.ReadBack[id] = actual;
                if (String.Equals(actual, expected, StringComparison.Ordinal))
                {
                    result.AutoFilled[id] = actual;
                }
                else
                {
                    result.ManualRequired[id] = expected;
                    result.Reasons[id] = "ReadBackMismatch";
                }
            }

            result.Status = "Completed";
            return result;
        }

        private static bool IsOnBasicPage(IntPtr hwnd, IntPtr rootWindow)
        {
            for (IntPtr parent = GetParent(hwnd);
                 parent != IntPtr.Zero && parent != rootWindow;
                 parent = GetParent(parent))
            {
                if (GetDlgCtrlID(parent) == NetClient6ControlIds.BasicPageContainer)
                {
                    return true;
                }
            }

            return false;
        }

        private static string ReadWindowText(IntPtr hwnd, Stopwatch clock, int timeoutMilliseconds, bool trimResult)
        {
            long remaining = timeoutMilliseconds - clock.ElapsedMilliseconds;
            if (remaining <= 0)
            {
                return String.Empty;
            }

            UIntPtr lengthPtr;
            uint lenTimeout = (uint)Math.Min(remaining, 150L);
            if (SendMessageTimeout(hwnd, WmGetTextLength, IntPtr.Zero, IntPtr.Zero, SmtoAbortIfHung, lenTimeout, out lengthPtr) == IntPtr.Zero ||
                lengthPtr == UIntPtr.Zero)
            {
                return String.Empty;
            }

            int capacity = (int)Math.Min(lengthPtr.ToUInt64(), 2048UL) + 1;
            StringBuilder buffer = new StringBuilder(capacity);
            remaining = timeoutMilliseconds - clock.ElapsedMilliseconds;
            if (remaining <= 0)
            {
                return String.Empty;
            }

            UIntPtr copiedPtr;
            uint readTimeout = (uint)Math.Min(remaining, 150L);
            if (SendMessageTimeout(hwnd, WmGetText, (IntPtr)capacity, buffer, SmtoAbortIfHung, readTimeout, out copiedPtr) == IntPtr.Zero)
            {
                return String.Empty;
            }

            string raw = buffer.ToString();
            return trimResult ? raw.Trim() : raw;
        }
    }

    public sealed class NetClient6Service
    {
        public const string InstallerSearchFilter = "n6iclient_*.exe";

        private static readonly Regex DriverSubDirRegex = new Regex(
            @"^(?:드라이버|driver|netclient|nc6|win10|win11)",
            RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private readonly INetClientProcessProbe _processProbe;
        private readonly IProcessLauncher _processLauncher;
        private readonly string _adminRoot;
        private readonly string _legacyUserAdminRoot;
        private readonly string _userProfileRoot;
        private readonly string _systemDriveRoot;
        private readonly string _desktopRoot;
        private readonly string _launchDirectory;

        public NetClient6Service()
            : this(null, null, null, null, null, null, null, null)
        {
        }

        public NetClient6Service(
            INetClientProcessProbe processProbe,
            IProcessLauncher processLauncher,
            string adminRoot,
            string legacyUserAdminRoot,
            string userProfileRoot,
            string systemDriveRoot,
            string desktopRoot,
            string launchDirectory)
        {
            _processProbe = processProbe ?? SystemNetClientProcessProbe.Instance;
            _processLauncher = processLauncher ?? SystemProcessLauncher.Instance;
            _adminRoot = adminRoot != null ? adminRoot : @"C:\Users\admin";
            _legacyUserAdminRoot = legacyUserAdminRoot != null ? legacyUserAdminRoot : @"C:\User\admin";
            _userProfileRoot = userProfileRoot != null
                ? userProfileRoot
                : (Environment.GetEnvironmentVariable("USERPROFILE") ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
            _systemDriveRoot = systemDriveRoot != null
                ? systemDriveRoot
                : ((Environment.GetEnvironmentVariable("SystemDrive") ?? "C:") + @"\");
            _desktopRoot = desktopRoot != null
                ? desktopRoot
                : Environment.GetFolderPath(Environment.SpecialFolder.Desktop);
            _launchDirectory = launchDirectory != null
                ? launchDirectory
                : AppDomain.CurrentDomain.BaseDirectory;
        }

        public NetClient6Info ReadRunningInfo()
        {
            NetClient6Info info = new NetClient6Info();
            bool isRunning;
            IList<IntPtr> windows = _processProbe.GetRunningClientWindowHandles(out isRunning);

            // Fast 0ms short-circuit when n6clientui.exe is not running
            if (!isRunning)
            {
                info.ProcessRunning = false;
                return info;
            }

            info.ProcessRunning = true;
            if (windows == null || windows.Count == 0)
            {
                return info;
            }

            Stopwatch clock = Stopwatch.StartNew();
            int bestScore = 0;

            for (int i = 0; i < windows.Count; i++)
            {
                long remaining = 5000L - clock.ElapsedMilliseconds;
                if (remaining <= 0)
                {
                    break;
                }

                IntPtr hwnd = windows[i];
                if (hwnd == IntPtr.Zero)
                {
                    continue;
                }

                Dictionary<int, string> values = Nc6Win32NativeProbe.ReadControls(
                    hwnd,
                    NetClient6ControlIds.AllReadIds,
                    (int)remaining);

                int score = 0;
                foreach (string v in values.Values)
                {
                    if (!String.IsNullOrEmpty(v)) score++;
                }

                string assetText;
                if (values.TryGetValue(NetClient6ControlIds.AssetId, out assetText) && !String.IsNullOrEmpty(assetText))
                {
                    score += NetClient6ControlIds.AllReadIds.Length;
                }

                string empText;
                if (values.TryGetValue(NetClient6ControlIds.EmpId, out empText) && !String.IsNullOrEmpty(empText))
                {
                    score += NetClient6ControlIds.AllReadIds.Length;
                }

                if (score <= bestScore)
                {
                    continue;
                }

                bestScore = score;
                info.NetClientAssetId = GetControlValue(values, NetClient6ControlIds.AssetId);
                info.NetClientEmpId = GetControlValue(values, NetClient6ControlIds.EmpId);
                info.NetClientUserName = GetControlValue(values, NetClient6ControlIds.UserName);
                info.NetClientDept = GetControlValue(values, NetClient6ControlIds.Dept);
                info.NetClientUserDept = GetControlValue(values, NetClient6ControlIds.UserDept);
                info.NetClientLocation = GetControlValue(values, NetClient6ControlIds.Location);
                info.NetClientDetailLoc = GetControlValue(values, NetClient6ControlIds.DetailLocation);
                info.NetClientEquipId = GetControlValue(values, NetClient6ControlIds.EquipId);
                info.NetClientIP = GetControlValue(values, NetClient6ControlIds.IpAddress);
                info.NetClientSubnet = GetControlValue(values, NetClient6ControlIds.SubnetMask);
                info.NetClientGateway = GetControlValue(values, NetClient6ControlIds.Gateway);
                info.NetClientDns = GetControlValue(values, NetClient6ControlIds.Dns);
            }

            return info;
        }

        public NetClient6WindowState GetWindowState()
        {
            NetClient6WindowState state = new NetClient6WindowState();
            state.InstalledExePath = _processProbe.FindInstalledClientUiExe() ?? String.Empty;

            bool isRunning;
            IList<IntPtr> windows = _processProbe.GetRunningClientWindowHandles(out isRunning);
            state.IsRunning = isRunning;

            int bestControls = -1;
            if (windows != null)
            {
                for (int i = 0; i < windows.Count; i++)
                {
                    IntPtr hwnd = windows[i];
                    if (hwnd == IntPtr.Zero) continue;
                    Dictionary<int, string> read = Nc6Win32NativeProbe.ReadControls(
                        hwnd,
                        NetClient6ControlIds.PrimaryWindowProbeIds,
                        900);
                    int count = read != null ? read.Count : 0;
                    if (count > bestControls)
                    {
                        bestControls = count;
                        state.WindowHandle = hwnd;
                    }
                }
            }

            state.ControlCount = Math.Max(0, bestControls);
            return state;
        }

        public string FindInstaller()
        {
            return FindInstaller(null);
        }

        public string FindInstaller(IEnumerable<string> customSearchRoots)
        {
            List<string> candidates = new List<string>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            if (customSearchRoots != null)
            {
                foreach (string root in customSearchRoots)
                {
                    if (!String.IsNullOrWhiteSpace(root) && seen.Add(root))
                    {
                        candidates.Add(root);
                    }
                }
            }
            else
            {
                // Exact priority order:
                // C:\Users\admin\드라이버(win10_x64) -> %USERPROFILE%\드라이버(win10_x64) -> C:\User\admin\드라이버(win10_x64) -> Win11 / C:\ fallbacks
                AddCandidateDir(candidates, seen, CombineIfValid(_adminRoot, "드라이버(win10_x64)"));
                AddCandidateDir(candidates, seen, CombineIfValid(_userProfileRoot, "드라이버(win10_x64)"));
                AddCandidateDir(candidates, seen, CombineIfValid(_legacyUserAdminRoot, "드라이버(win10_x64)"));
                AddCandidateDir(candidates, seen, CombineIfValid(_adminRoot, "드라이버(win11_x64)"));
                AddCandidateDir(candidates, seen, CombineIfValid(_systemDriveRoot, "드라이버(win10_x64)"));
                AddCandidateDir(candidates, seen, CombineIfValid(_userProfileRoot, "드라이버(win11_x64)"));
                AddCandidateDir(candidates, seen, CombineIfValid(_legacyUserAdminRoot, "드라이버(win11_x64)"));
                AddCandidateDir(candidates, seen, CombineIfValid(_systemDriveRoot, "드라이버(win11_x64)"));

                string[] parents = new string[]
                {
                    _adminRoot,
                    _userProfileRoot,
                    _legacyUserAdminRoot,
                    _systemDriveRoot,
                    _launchDirectory,
                    _desktopRoot
                };

                for (int p = 0; p < parents.Length; p++)
                {
                    string parent = parents[p];
                    if (String.IsNullOrWhiteSpace(parent) || parent.StartsWith(@"\\", StringComparison.Ordinal)) continue;
                    try
                    {
                        if (!Directory.Exists(parent)) continue;
                        DirectoryInfo di = new DirectoryInfo(parent);
                        DirectoryInfo[] subDirs = di.GetDirectories();
                        for (int s = 0; s < subDirs.Length; s++)
                        {
                            if (StoragePathGuard.HasReparsePoint(subDirs[s])) continue;
                            if (DriverSubDirRegex.IsMatch(subDirs[s].Name))
                            {
                                AddCandidateDir(candidates, seen, subDirs[s].FullName);
                            }
                        }
                    }
                    catch
                    {
                    }
                }
            }

            for (int i = 0; i < candidates.Count; i++)
            {
                string rootDir = candidates[i];
                if (String.IsNullOrWhiteSpace(rootDir) || rootDir.StartsWith(@"\\", StringComparison.Ordinal)) continue;

                List<FileInfo> hits = FindFilesDepthTwo(rootDir, InstallerSearchFilter);
                if (hits.Count > 0)
                {
                    hits.Sort(delegate(FileInfo a, FileInfo b)
                    {
                        int timeCmp = b.LastWriteTimeUtc.CompareTo(a.LastWriteTimeUtc);
                        if (timeCmp != 0) return timeCmp;
                        return StringComparer.OrdinalIgnoreCase.Compare(b.FullName, a.FullName);
                    });

                    return hits[0].FullName;
                }
            }

            return null;
        }

        public NetClient6WriteResult WriteControls(IntPtr rootWindow, IDictionary<int, string> fieldValues, int timeoutMilliseconds)
        {
            return Nc6Win32NativeProbe.WriteControls(rootWindow, fieldValues, timeoutMilliseconds);
        }

        public Dictionary<int, string> ReadControls(IntPtr rootWindow, int[] controlIds, int timeoutMilliseconds)
        {
            return Nc6Win32NativeProbe.ReadControls(rootWindow, controlIds, timeoutMilliseconds);
        }

        public NetClient6WriteResult InstallAndAutofill(
            string installerPath,
            bool skipInstall,
            IDictionary<int, string> fieldValues,
            int timeoutSeconds,
            Func<bool> isCancelled)
        {
            Dictionary<int, string> normalizedTargets = new Dictionary<int, string>();
            if (fieldValues != null)
            {
                foreach (KeyValuePair<int, string> kv in fieldValues)
                {
                    string text = (kv.Value ?? String.Empty).Trim();
                    if (kv.Key == NetClient6ControlIds.AssetId)
                    {
                        text = text.TrimEnd('_').ToUpperInvariant();
                    }

                    if (text.Length > 0)
                    {
                        normalizedTargets[kv.Key] = text;
                    }
                }
            }

            if (!skipInstall)
            {
                if (String.IsNullOrWhiteSpace(installerPath) || !File.Exists(installerPath))
                {
                    throw new FileNotFoundException("NetClient6 설치 파일(n6iclient_*.exe)을 찾을 수 없습니다.", installerPath);
                }

                if (!String.Equals(Path.GetExtension(installerPath), ".exe", StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidOperationException("유효한 NetClient6 설치 실행 파일(.exe)을 선택해 주세요.");
                }

                string fullInstaller = Path.GetFullPath(installerPath);
                ProcessRunRequest req = new ProcessRunRequest();
                req.FilePath = fullInstaller;
                req.WorkingDirectory = Path.GetDirectoryName(fullInstaller) ?? String.Empty;
                req.WaitForExit = false;

                ProcessRunResult launch = _processLauncher.Launch(req);
                if (!launch.Started)
                {
                    throw new InvalidOperationException("NetClient6 설치 파일을 실행하지 못했습니다: " + launch.ErrorMessage);
                }
            }

            Stopwatch clock = Stopwatch.StartNew();
            long deadlineMs = Math.Max(1000L, (long)timeoutSeconds * 1000L);
            int delayMs = 250;
            bool uiLaunched = false;
            long firstWindowMs = -1L;
            IntPtr targetHandle = IntPtr.Zero;

            while (true)
            {
                if (isCancelled != null && isCancelled())
                {
                    return BuildFallbackWriteResult(normalizedTargets, "Cancelled", "Cancelled");
                }

                NetClient6WindowState ncState = GetWindowState();
                if (skipInstall && !ncState.IsRunning && !String.IsNullOrEmpty(ncState.InstalledExePath) && !uiLaunched)
                {
                    uiLaunched = true;
                    ProcessRunRequest uiReq = new ProcessRunRequest();
                    uiReq.FilePath = ncState.InstalledExePath;
                    uiReq.WorkingDirectory = Path.GetDirectoryName(ncState.InstalledExePath) ?? String.Empty;
                    uiReq.WaitForExit = false;
                    _processLauncher.Launch(uiReq);
                }

                if (ncState.WindowHandle != IntPtr.Zero)
                {
                    if (firstWindowMs < 0)
                    {
                        firstWindowMs = clock.ElapsedMilliseconds;
                    }

                    if (ncState.ControlCount > 0 || (clock.ElapsedMilliseconds - firstWindowMs) >= 1000L)
                    {
                        targetHandle = ncState.WindowHandle;
                        break;
                    }
                }

                if (clock.ElapsedMilliseconds >= deadlineMs)
                {
                    return BuildFallbackWriteResult(normalizedTargets, "Timeout", "Timeout");
                }

                long remainingMs = deadlineMs - clock.ElapsedMilliseconds;
                int sleepMs = (int)Math.Min(delayMs, Math.Max(50L, remainingMs));
                Thread.Sleep(sleepMs);
                delayMs = Math.Min(1000, (int)(delayMs * 1.35));
            }

            if (normalizedTargets.Count == 0)
            {
                return new NetClient6WriteResult();
            }

            return WriteControls(targetHandle, normalizedTargets, 4000);
        }

        private static NetClient6WriteResult BuildFallbackWriteResult(
            Dictionary<int, string> targets,
            string status,
            string reason)
        {
            NetClient6WriteResult fallback = new NetClient6WriteResult();
            fallback.Status = status;
            foreach (KeyValuePair<int, string> kv in targets)
            {
                fallback.ManualRequired[kv.Key] = kv.Value;
                fallback.Reasons[kv.Key] = reason;
            }

            return fallback;
        }

        private static List<FileInfo> FindFilesDepthTwo(string rootDir, string pattern)
        {
            List<FileInfo> hits = new List<FileInfo>();
            try
            {
                DirectoryInfo root = new DirectoryInfo(rootDir);
                if (!root.Exists || StoragePathGuard.HasReparsePoint(root))
                {
                    return hits;
                }

                CollectFileInfosRecursive(root, pattern, 0, 2, hits);
            }
            catch
            {
            }

            return hits;
        }

        private static void CollectFileInfosRecursive(
            DirectoryInfo current,
            string pattern,
            int depth,
            int maxDepth,
            List<FileInfo> sink)
        {
            try
            {
                FileInfo[] files = current.GetFiles(pattern, SearchOption.TopDirectoryOnly);
                for (int i = 0; i < files.Length; i++)
                {
                    if (!StoragePathGuard.HasReparsePoint(files[i]))
                    {
                        sink.Add(files[i]);
                    }
                }
            }
            catch
            {
            }

            if (depth >= maxDepth)
            {
                return;
            }

            try
            {
                DirectoryInfo[] dirs = current.GetDirectories();
                for (int i = 0; i < dirs.Length; i++)
                {
                    if (!StoragePathGuard.HasReparsePoint(dirs[i]))
                    {
                        CollectFileInfosRecursive(dirs[i], pattern, depth + 1, maxDepth, sink);
                    }
                }
            }
            catch
            {
            }
        }

        private static string GetControlValue(Dictionary<int, string> values, int id)
        {
            string val;
            return values != null && values.TryGetValue(id, out val) && val != null ? val : String.Empty;
        }

        private static string CombineIfValid(string basePath, string relative)
        {
            if (String.IsNullOrWhiteSpace(basePath)) return String.Empty;
            try { return Path.Combine(basePath, relative); }
            catch { return String.Empty; }
        }

        private static void AddCandidateDir(List<string> list, HashSet<string> seen, string dir)
        {
            if (!String.IsNullOrWhiteSpace(dir) && seen.Add(dir))
            {
                list.Add(dir);
            }
        }
    }
}
