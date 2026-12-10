using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using AsanPcNetConfig.Core;
using AsanPcNetConfig.Models;

namespace AsanPcNetConfig.Services
{
    public sealed class WifiSetupService
    {
        public const string FieldWifiPackageSubPath = @"WiFi(ASAN)_자동설정\WiFi(ASAN)_자동설정.exe";
        public const string FieldWifiExeName = "WiFi(ASAN)_자동설정.exe";
        public const string FieldWifiXmlName = "Wi-Fi-ASAN.xml";

        private static readonly Regex DriverDirPrefixRegex = new Regex(
            @"^(?:드라이버|driver|win10|win11|wifi|admin)",
            RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly Regex NameLineRegex = new Regex(
            @"^\s*(?:Name|이름)\s*:\s*(.+)$",
            RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly Regex GuidLineRegex = new Regex(
            @"^\s*GUID\s*:\s*\{?([0-9a-fA-F-]+)\}?\s*$",
            RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly Regex StateLineRegex = new Regex(
            @"^\s*(?:State|상태)\s*:\s*(.+)$",
            RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly Regex SsidLineRegex = new Regex(
            @"^\s*SSID\s*:\s*(.+)$",
            RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly Regex BssidLineRegex = new Regex(
            @"^\s*(?:AP\s+)?BSSID\s*:\s*(.+)$",
            RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private readonly INativeCommandRunner _commandRunner;
        private readonly IProcessLauncher _processLauncher;
        private readonly string _adminProfileRoot;
        private readonly string _userProfileRoot;
        private readonly string _desktopRoot;
        private readonly string _systemDriveRoot;
        private readonly string _launchDirectory;

        public WifiSetupService()
            : this(null, null, null, null, null, null, null)
        {
        }

        public WifiSetupService(
            INativeCommandRunner commandRunner,
            IProcessLauncher processLauncher,
            string adminProfileRoot,
            string userProfileRoot,
            string desktopRoot,
            string systemDriveRoot,
            string launchDirectory)
        {
            _commandRunner = commandRunner ?? SystemNativeCommandRunner.Instance;
            _processLauncher = processLauncher ?? SystemProcessLauncher.Instance;
            _adminProfileRoot = adminProfileRoot != null ? adminProfileRoot : @"C:\Users\admin";
            _userProfileRoot = userProfileRoot != null
                ? userProfileRoot
                : (Environment.GetEnvironmentVariable("USERPROFILE") ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
            _desktopRoot = desktopRoot != null
                ? desktopRoot
                : Environment.GetFolderPath(Environment.SpecialFolder.Desktop);
            _systemDriveRoot = systemDriveRoot != null
                ? systemDriveRoot
                : ((Environment.GetEnvironmentVariable("SystemDrive") ?? "C:") + @"\");
            _launchDirectory = launchDirectory != null
                ? launchDirectory
                : AppDomain.CurrentDomain.BaseDirectory;
        }

        public string FindWifiSetupExecutable(bool allowXmlFallback)
        {
            return FindWifiSetupExecutable(allowXmlFallback, null);
        }

        public string FindWifiSetupExecutable(bool allowXmlFallback, IEnumerable<string> customRoots)
        {
            List<string> directFiles = BuildDirectCandidateFiles(customRoots);
            for (int i = 0; i < directFiles.Count; i++)
            {
                string file = directFiles[i];
                if (IsExistingLocalFile(file))
                {
                    return file;
                }
            }

            List<string> scanRoots = BuildDepthLimitedScanRoots(customRoots);
            string[] exePatterns = new string[] { FieldWifiExeName, "자동설정.exe", "*자동설정*.exe" };
            for (int p = 0; p < exePatterns.Length; p++)
            {
                string pattern = exePatterns[p];
                for (int r = 0; r < scanRoots.Count; r++)
                {
                    List<string> hits = EnumerateFilesLimitedDepth(scanRoots[r], pattern, 3);
                    if (hits.Count == 0) continue;

                    for (int h = 0; h < hits.Count; h++)
                    {
                        if (hits[h].IndexOf("wifi", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            return hits[h];
                        }
                    }

                    return hits[0];
                }
            }

            if (allowXmlFallback)
            {
                HashSet<string> checkedFolders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < directFiles.Count; i++)
                {
                    string folder = SafeGetDirectoryName(directFiles[i]);
                    if (String.IsNullOrEmpty(folder) || !checkedFolders.Add(folder)) continue;
                    string xmlCandidate = Path.Combine(folder, FieldWifiXmlName);
                    if (IsExistingLocalFile(xmlCandidate))
                    {
                        return xmlCandidate;
                    }
                }

                for (int r = 0; r < scanRoots.Count; r++)
                {
                    List<string> xmlHits = EnumerateFilesLimitedDepth(scanRoots[r], FieldWifiXmlName, 3);
                    if (xmlHits.Count > 0)
                    {
                        return xmlHits[0];
                    }
                }
            }

            return null;
        }

        public WifiSetupExecutionResult ExecuteWifiSetup(string setupOrXmlPath, string targetSsid, string adapterName)
        {
            if (String.IsNullOrWhiteSpace(setupOrXmlPath))
            {
                throw new ArgumentException("무선 자동설정 실행 파일 또는 Wi-Fi-ASAN.xml 경로를 지정해 주세요.", "setupOrXmlPath");
            }

            string fileName = Path.GetFileName(setupOrXmlPath.Trim());
            bool isXmlInput = String.Equals(fileName, FieldWifiXmlName, StringComparison.OrdinalIgnoreCase);
            bool isSetupExe = fileName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) &&
                              fileName.IndexOf("자동설정", StringComparison.OrdinalIgnoreCase) >= 0;

            if (!isXmlInput && !isSetupExe)
            {
                throw new InvalidOperationException("무선 자동설정 실행 파일(*자동설정*.exe) 또는 Wi-Fi-ASAN.xml을 선택해 주세요.");
            }

            string fullPath = Path.GetFullPath(setupOrXmlPath.Trim());
            string folder = Path.GetDirectoryName(fullPath);
            if (String.IsNullOrWhiteSpace(folder))
            {
                throw new InvalidOperationException("자동설정 폴더 경로를 확인할 수 없습니다.");
            }

            WifiSetupExecutionResult outcome = new WifiSetupExecutionResult();
            outcome.SelectedPath = fullPath;
            outcome.WorkingDirectoryUsed = folder;
            outcome.ProfileXmlPath = Path.Combine(folder, FieldWifiXmlName);

            string exeFailureReason = "자동설정 실행 파일을 찾을 수 없습니다.";
            bool setupCompleted = false;

            if (isSetupExe && File.Exists(fullPath))
            {
                ProcessRunRequest launchReq = new ProcessRunRequest();
                launchReq.FilePath = fullPath;
                launchReq.WorkingDirectory = folder; // CRITICAL: Pinned to exe folder so Wi-Fi-ASAN.xml is resolved!
                launchReq.WaitForExit = true;
                launchReq.TimeoutMilliseconds = 120000;

                ProcessRunResult launchRes = _processLauncher.Launch(launchReq);
                outcome.WorkingDirectoryUsed = !String.IsNullOrEmpty(launchRes.WorkingDirectoryUsed)
                    ? launchRes.WorkingDirectoryUsed
                    : folder;

                if (launchRes.Started && launchRes.ExitCode == 0)
                {
                    setupCompleted = true;
                    outcome.Succeeded = true;
                    outcome.UsedXmlProfileFallback = false;
                    outcome.Message = "무선 자동설정 프로그램 실행을 완료했습니다.";
                }
                else if (!String.IsNullOrEmpty(launchRes.ErrorMessage))
                {
                    exeFailureReason = launchRes.ErrorMessage;
                }
                else
                {
                    exeFailureReason = String.Format("자동설정 종료 코드 {0}", launchRes.ExitCode);
                }
            }

            if (!setupCompleted)
            {
                if (!File.Exists(outcome.ProfileXmlPath))
                {
                    throw new InvalidOperationException(exeFailureReason);
                }

                NativeCommandResult netshRes = _commandRunner.Run(
                    "netsh.exe",
                    String.Format("wlan add profile filename=\"{0}\"", outcome.ProfileXmlPath),
                    15000);

                if (netshRes.ExitCode != 0)
                {
                    throw new InvalidOperationException(
                        String.Format("{0} Wi-Fi 프로파일 직접 등록 실패 (종료 코드 {1})", exeFailureReason, netshRes.ExitCode));
                }

                outcome.Succeeded = true;
                outcome.UsedXmlProfileFallback = true;
                outcome.Message = "Wi-Fi-ASAN.xml 프로파일을 직접 등록했습니다.";
            }

            if (!String.IsNullOrWhiteSpace(targetSsid))
            {
                ConnectWifiProfile(targetSsid.Trim(), adapterName);
                outcome.ConnectAttempted = true;
            }

            return outcome;
        }

        public bool ConnectWifiProfile(string ssid, string adapterName)
        {
            if (String.IsNullOrWhiteSpace(ssid))
            {
                return false;
            }

            string trimmedSsid = ssid.Trim();
            string args = String.IsNullOrWhiteSpace(adapterName)
                ? String.Format("wlan connect name=\"{0}\" ssid=\"{0}\"", trimmedSsid)
                : String.Format("wlan connect name=\"{0}\" ssid=\"{0}\" interface=\"{1}\"", trimmedSsid, adapterName.Trim());

            NativeCommandResult res = _commandRunner.Run("netsh.exe", args, 10000);
            return res.ExitCode == 0;
        }

        public WifiConnectionStatus GetWifiConnectionInfo(NetworkAdapterInfo nic)
        {
            WifiConnectionStatus status = new WifiConnectionStatus();
            if (nic == null)
            {
                return status;
            }

            string targetGuid = (nic.InterfaceGuid ?? String.Empty).Trim('{', '}');
            NativeCommandResult res = _commandRunner.Run("netsh.exe", "wlan show interfaces", 10000);
            if (res.ExitCode != 0 || res.Lines == null || res.Lines.Length == 0)
            {
                return status;
            }

            List<WlanInterfaceBlock> blocks = new List<WlanInterfaceBlock>();
            WlanInterfaceBlock current = new WlanInterfaceBlock();
            blocks.Add(current);

            for (int i = 0; i < res.Lines.Length; i++)
            {
                string line = res.Lines[i] ?? String.Empty;
                Match mName = NameLineRegex.Match(line);
                if (mName.Success)
                {
                    current = new WlanInterfaceBlock();
                    current.Name = mName.Groups[1].Value.Trim();
                    blocks.Add(current);
                    continue;
                }

                Match mGuid = GuidLineRegex.Match(line);
                if (mGuid.Success)
                {
                    if (!String.IsNullOrEmpty(current.Guid))
                    {
                        current = new WlanInterfaceBlock();
                        blocks.Add(current);
                    }

                    current.Guid = mGuid.Groups[1].Value.Trim();
                    continue;
                }

                Match mState = StateLineRegex.Match(line);
                if (mState.Success)
                {
                    current.State = mState.Groups[1].Value.Trim();
                    continue;
                }

                Match mBssid = BssidLineRegex.Match(line);
                if (mBssid.Success)
                {
                    current.Bssid = mBssid.Groups[1].Value.Trim();
                    continue;
                }

                Match mSsid = SsidLineRegex.Match(line);
                if (mSsid.Success)
                {
                    current.Ssid = mSsid.Groups[1].Value.Trim();
                }
            }

            WlanInterfaceBlock selected = null;
            if (!String.IsNullOrEmpty(targetGuid))
            {
                for (int i = 0; i < blocks.Count; i++)
                {
                    if (String.Equals(blocks[i].Guid, targetGuid, StringComparison.OrdinalIgnoreCase))
                    {
                        selected = blocks[i];
                        break;
                    }
                }
            }

            if (selected == null && !String.IsNullOrEmpty(nic.Name))
            {
                for (int i = 0; i < blocks.Count; i++)
                {
                    if (String.IsNullOrEmpty(blocks[i].Guid) &&
                        String.Equals(blocks[i].Name, nic.Name, StringComparison.OrdinalIgnoreCase))
                    {
                        selected = blocks[i];
                        break;
                    }
                }
            }

            if (selected != null)
            {
                status.Ssid = selected.Ssid ?? String.Empty;
                status.Bssid = selected.Bssid ?? String.Empty;
                status.State = selected.State ?? String.Empty;

                bool explicitlyConnected =
                    String.Equals(status.State, "connected", StringComparison.OrdinalIgnoreCase) ||
                    String.Equals(status.State, "연결됨", StringComparison.OrdinalIgnoreCase);

                bool explicitlyDisconnected =
                    String.Equals(status.State, "disconnected", StringComparison.OrdinalIgnoreCase) ||
                    String.Equals(status.State, "연결 끊김", StringComparison.OrdinalIgnoreCase);

                status.Connected = explicitlyConnected ||
                    (!explicitlyDisconnected &&
                     String.Equals(nic.Status, "Up", StringComparison.OrdinalIgnoreCase) &&
                     !String.IsNullOrEmpty(status.Ssid) &&
                     !String.IsNullOrEmpty(status.Bssid));
            }

            return status;
        }

        private sealed class WlanInterfaceBlock
        {
            public string Name;
            public string Guid;
            public string State;
            public string Ssid;
            public string Bssid;
        }

        private List<string> BuildDirectCandidateFiles(IEnumerable<string> customRoots)
        {
            List<string> files = new List<string>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            string[] relativeLegacy = new string[]
            {
                @"드라이버(win10_x64)\wifi\자동설정.exe",
                @"드라이버(win10x64)\wifi\자동설정.exe",
                @"드라이버(win11_x64)\wifi\자동설정.exe",
                @"드라이버(win11x64)\wifi\자동설정.exe",
                @"win10x64\wifi\자동설정.exe",
                @"win11x64\wifi\자동설정.exe",
                @"wifi\자동설정.exe"
            };

            if (customRoots != null)
            {
                foreach (string root in customRoots)
                {
                    if (String.IsNullOrWhiteSpace(root) || root.StartsWith(@"\\", StringComparison.Ordinal)) continue;
                    AddUniquePath(files, seen, Path.Combine(root, @"드라이버(win10_x64)\" + FieldWifiPackageSubPath));
                    AddUniquePath(files, seen, Path.Combine(root, @"드라이버(win11_x64)\" + FieldWifiPackageSubPath));
                    AddUniquePath(files, seen, Path.Combine(root, FieldWifiPackageSubPath));
                    AddUniquePath(files, seen, Path.Combine(root, FieldWifiExeName));
                    for (int i = 0; i < relativeLegacy.Length; i++)
                    {
                        AddUniquePath(files, seen, Path.Combine(root, relativeLegacy[i]));
                    }
                }

                return files;
            }

            // Highest priority: field Win10 & Win11 package paths under admin and %USERPROFILE%
            if (!String.IsNullOrWhiteSpace(_adminProfileRoot))
            {
                AddUniquePath(files, seen, Path.Combine(_adminProfileRoot, @"드라이버(win10_x64)\" + FieldWifiPackageSubPath));
            }

            if (!String.IsNullOrWhiteSpace(_userProfileRoot))
            {
                AddUniquePath(files, seen, Path.Combine(_userProfileRoot, @"드라이버(win10_x64)\" + FieldWifiPackageSubPath));
            }

            if (!String.IsNullOrWhiteSpace(_adminProfileRoot))
            {
                AddUniquePath(files, seen, Path.Combine(_adminProfileRoot, @"드라이버(win11_x64)\" + FieldWifiPackageSubPath));
            }

            if (!String.IsNullOrWhiteSpace(_userProfileRoot))
            {
                AddUniquePath(files, seen, Path.Combine(_userProfileRoot, @"드라이버(win11_x64)\" + FieldWifiPackageSubPath));
            }

            string desktopAdmin = !String.IsNullOrWhiteSpace(_desktopRoot) ? Path.Combine(_desktopRoot, "admin") : String.Empty;
            string legacyAdmin = !String.IsNullOrWhiteSpace(_systemDriveRoot) ? Path.Combine(_systemDriveRoot, "admin") : String.Empty;
            string[] baseRoots = new string[] { _adminProfileRoot, _userProfileRoot, desktopAdmin, legacyAdmin, _launchDirectory };

            for (int r = 0; r < baseRoots.Length; r++)
            {
                string root = baseRoots[r];
                if (String.IsNullOrWhiteSpace(root) || root.StartsWith(@"\\", StringComparison.Ordinal)) continue;
                for (int p = 0; p < relativeLegacy.Length; p++)
                {
                    AddUniquePath(files, seen, Path.Combine(root, relativeLegacy[p]));
                }
            }

            return files;
        }

        private List<string> BuildDepthLimitedScanRoots(IEnumerable<string> customRoots)
        {
            List<string> roots = new List<string>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            if (customRoots != null)
            {
                foreach (string root in customRoots)
                {
                    if (!String.IsNullOrWhiteSpace(root) && !root.StartsWith(@"\\", StringComparison.Ordinal) && Directory.Exists(root))
                    {
                        AddUniquePath(roots, seen, root);
                    }
                }

                return roots;
            }

            string[] parents = new string[] { _adminProfileRoot, _userProfileRoot, _launchDirectory, _desktopRoot };
            for (int p = 0; p < parents.Length; p++)
            {
                string parent = parents[p];
                if (String.IsNullOrWhiteSpace(parent) || parent.StartsWith(@"\\", StringComparison.Ordinal)) continue;
                try
                {
                    if (!Directory.Exists(parent)) continue;
                    DirectoryInfo di = new DirectoryInfo(parent);
                    DirectoryInfo[] subs = di.GetDirectories();
                    for (int s = 0; s < subs.Length; s++)
                    {
                        if (StoragePathGuard.HasReparsePoint(subs[s])) continue;
                        if (DriverDirPrefixRegex.IsMatch(subs[s].Name))
                        {
                            AddUniquePath(roots, seen, subs[s].FullName);
                        }
                    }
                }
                catch
                {
                }
            }

            string desktopAdmin = !String.IsNullOrWhiteSpace(_desktopRoot) ? Path.Combine(_desktopRoot, "admin") : String.Empty;
            string legacyAdmin = !String.IsNullOrWhiteSpace(_systemDriveRoot) ? Path.Combine(_systemDriveRoot, "admin") : String.Empty;
            if (!String.IsNullOrEmpty(desktopAdmin) && Directory.Exists(desktopAdmin)) AddUniquePath(roots, seen, desktopAdmin);
            if (!String.IsNullOrEmpty(legacyAdmin) && Directory.Exists(legacyAdmin)) AddUniquePath(roots, seen, legacyAdmin);

            return roots;
        }

        internal static List<string> EnumerateFilesLimitedDepth(string rootDir, string searchPattern, int maxDepth)
        {
            List<string> found = new List<string>();
            if (String.IsNullOrWhiteSpace(rootDir) || rootDir.StartsWith(@"\\", StringComparison.Ordinal))
            {
                return found;
            }

            try
            {
                DirectoryInfo rootInfo = new DirectoryInfo(rootDir);
                if (!rootInfo.Exists || StoragePathGuard.HasReparsePoint(rootInfo))
                {
                    return found;
                }

                CollectFilesRecursive(rootInfo, searchPattern, 0, maxDepth, found);
            }
            catch
            {
            }

            return found;
        }

        private static void CollectFilesRecursive(
            DirectoryInfo current,
            string searchPattern,
            int currentDepth,
            int maxDepth,
            List<string> sink)
        {
            try
            {
                FileInfo[] files = current.GetFiles(searchPattern, SearchOption.TopDirectoryOnly);
                for (int i = 0; i < files.Length; i++)
                {
                    if (!StoragePathGuard.HasReparsePoint(files[i]))
                    {
                        sink.Add(files[i].FullName);
                    }
                }
            }
            catch
            {
            }

            if (currentDepth >= maxDepth)
            {
                return;
            }

            try
            {
                DirectoryInfo[] subDirs = current.GetDirectories();
                for (int i = 0; i < subDirs.Length; i++)
                {
                    if (!StoragePathGuard.HasReparsePoint(subDirs[i]))
                    {
                        CollectFilesRecursive(subDirs[i], searchPattern, currentDepth + 1, maxDepth, sink);
                    }
                }
            }
            catch
            {
            }
        }

        private static bool IsExistingLocalFile(string path)
        {
            if (String.IsNullOrWhiteSpace(path) || path.StartsWith(@"\\", StringComparison.Ordinal))
            {
                return false;
            }

            try
            {
                if (!File.Exists(path)) return false;
                return !StoragePathGuard.HasReparsePoint(new FileInfo(path));
            }
            catch
            {
                return false;
            }
        }

        private static string SafeGetDirectoryName(string path)
        {
            try
            {
                return Path.GetDirectoryName(path) ?? String.Empty;
            }
            catch
            {
                return String.Empty;
            }
        }

        private static void AddUniquePath(List<string> list, HashSet<string> seen, string path)
        {
            if (!String.IsNullOrWhiteSpace(path) && seen.Add(path))
            {
                list.Add(path);
            }
        }
    }
}
