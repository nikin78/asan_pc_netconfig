using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using AsanPcNetConfig.Models;

namespace AsanPcNetConfig.Services
{
    public sealed class AutoBugReportService
    {
        private static readonly AutoBugReportService DefaultInstance = new AutoBugReportService();

        public static AutoBugReportService Default
        {
            get { return DefaultInstance; }
        }

        // Credential, secret, token, password, and JSON-escaped variations (\" / \u0026)
        private static readonly Regex SecretKeyValueRegex = new Regex(
            @"(?i)((?:\\?""|')?(?:password|passwd|pwd|secret|token|api[_-]?key|credential|authorization|사번|성명|사용자명|비밀번호|암호|NetClientEmpId|NetClientUserName)(?:\\?""|')?\s*(?:[:=])\s*)(?:\\?""[^""\r\n]*\\?""|'[^'\r\n]*'|[^\s,;&}\]\r\n]+?(?=\\u0026|[,\s;&}\]\r\n]|$))",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private static readonly Regex UrlEmbeddedCredentialRegex = new Regex(
            @"(?i)(https?://[^/\s:@]+:)([^@\s/]+)(@)",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        // Generic IPv4 token matcher for numeric RFC 1918 private range masking
        private static readonly Regex GenericIpv4TokenRegex = new Regex(
            @"\b(\d{1,3})\.(\d{1,3})\.(\d{1,3})\.(\d{1,3})\b",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private static readonly Regex UserProfilePathRegex = new Regex(
            @"(?i)([A-Za-z]:\\Users\\)(?!Public\\|Default\\)([^\\/:*?""<>|\r\n]+)(\\)",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private static readonly HashSet<string> SensitiveMetadataKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "password", "passwd", "pwd", "secret", "token", "apikey", "api_key", "credential",
            "authorization", "empid", "netclientempid", "username", "netclientusername",
            "사번", "성명", "사용자명", "비밀번호", "암호"
        };

        private readonly object _syncRoot;
        private readonly string _logDirectory;
        private readonly int _maxBufferedLines;
        private readonly Queue<string> _recentLogBuffer;

        public event EventHandler<BugReportSavedEventArgs> BugReportSaved;

        public string LogDirectory
        {
            get { return _logDirectory; }
        }

        public AutoBugReportService()
            : this(null, 250)
        {
        }

        public AutoBugReportService(string logDirectory, int maxBufferedLines)
        {
            _syncRoot = new object();
            _maxBufferedLines = maxBufferedLines > 10 ? maxBufferedLines : 250;
            _recentLogBuffer = new Queue<string>(_maxBufferedLines);

            if (!String.IsNullOrWhiteSpace(logDirectory))
            {
                _logDirectory = Path.GetFullPath(logDirectory);
            }
            else
            {
                string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                if (String.IsNullOrWhiteSpace(localAppData))
                {
                    localAppData = Path.GetTempPath();
                }

                _logDirectory = Path.Combine(localAppData, @"AsanPcNetConfig\Logs");
            }
        }

        public static string MaskSensitiveText(string raw)
        {
            if (String.IsNullOrEmpty(raw))
            {
                return String.Empty;
            }

            string masked = SecretKeyValueRegex.Replace(raw, "$1[REDACTED]");
            masked = UrlEmbeddedCredentialRegex.Replace(masked, "$1[REDACTED]$3");
            masked = UserProfilePathRegex.Replace(masked, "$1[USER]$3");
            masked = GenericIpv4TokenRegex.Replace(masked, delegate(Match m)
            {
                int o1;
                int o2;
                int o3;
                int o4;
                if (!Int32.TryParse(m.Groups[1].Value, out o1) ||
                    !Int32.TryParse(m.Groups[2].Value, out o2) ||
                    !Int32.TryParse(m.Groups[3].Value, out o3) ||
                    !Int32.TryParse(m.Groups[4].Value, out o4))
                {
                    return m.Value;
                }

                if (o1 < 0 || o1 > 255 || o2 < 0 || o2 > 255 || o3 < 0 || o3 > 255 || o4 < 0 || o4 > 255)
                {
                    return m.Value;
                }

                bool isRfc1918 = (o1 == 10) ||
                                 (o1 == 172 && o2 >= 16 && o2 <= 31) ||
                                 (o1 == 192 && o2 == 168);

                return isRfc1918
                    ? String.Format("{0}.{1}.[MASKED].[MASKED]", o1, o2)
                    : m.Value;
            });

            return masked;
        }

        public string GetCurrentLogFilePath(DateTime timestamp)
        {
            return Path.Combine(_logDirectory, String.Format("AsanPcNetConfig_{0:yyyyMMdd}.log", timestamp));
        }

        public void LogInfo(string category, string message)
        {
            AppendLog("INFO", category, message);
        }

        public void LogWarning(string category, string message)
        {
            AppendLog("WARN", category, message);
        }

        public void LogError(string category, string message)
        {
            AppendLog("ERROR", category, message);
        }

        public void AppendLog(string level, string category, string message)
        {
            DateTime now = DateTime.Now;
            string safeLevel = String.IsNullOrWhiteSpace(level) ? "INFO" : level.Trim().ToUpperInvariant();
            string safeCategory = String.IsNullOrWhiteSpace(category) ? "Core" : category.Trim();
            string maskedMessage = MaskSensitiveText(message ?? String.Empty).Replace("\r", " ").Replace("\n", " ");
            string formatted = String.Format("{0:yyyy-MM-dd HH:mm:ss.fff} [{1}] [{2}] {3}", now, safeLevel, safeCategory, maskedMessage);

            lock (_syncRoot)
            {
                while (_recentLogBuffer.Count >= _maxBufferedLines)
                {
                    _recentLogBuffer.Dequeue();
                }

                _recentLogBuffer.Enqueue(formatted);
                TryAppendLineToDisk(GetCurrentLogFilePath(now), formatted);
            }
        }

        public string[] GetRecentLogs()
        {
            lock (_syncRoot)
            {
                return _recentLogBuffer.ToArray();
            }
        }

        public string RecordError(string context, Exception exception, IDictionary<string, string> metadata)
        {
            DateTime now = DateTime.Now;
            string safeContext = String.IsNullOrWhiteSpace(context) ? "UnhandledError" : context.Trim();
            string exceptionSummary = exception != null
                ? String.Format("{0}: {1}", exception.GetType().FullName, exception.Message)
                : "오류 예외 객체 없음";

            string maskedSummary = MaskSensitiveText(exceptionSummary);
            AppendLog("ERROR", safeContext, exceptionSummary);

            string logFilePath = GetCurrentLogFilePath(now);
            string reportFileName = String.Format(
                "BugReport_{0:yyyyMMdd_HHmmss_fff}_{1}.log",
                now,
                Guid.NewGuid().ToString("N").Substring(0, 8));
            string reportFilePath = Path.Combine(_logDirectory, reportFileName);

            string[] snapshotLogs;
            lock (_syncRoot)
            {
                snapshotLogs = _recentLogBuffer.ToArray();
            }

            StringBuilder sb = new StringBuilder(2048);
            sb.AppendLine("========================================================================");
            sb.AppendLine(" Asan_PC_NetConfig Automatic Diagnostic Error Report (Masked)");
            sb.AppendLine("========================================================================");
            sb.AppendLine("Timestamp       : " + now.ToString("yyyy-MM-dd HH:mm:ss.fff zzz"));
            sb.AppendLine("AppVersion      : " + Program.GetAppVersion());
            sb.AppendLine("OSVersion       : " + Environment.OSVersion.VersionString);
            sb.AppendLine("Is64BitOS       : " + Environment.Is64BitOperatingSystem);
            sb.AppendLine("Is64BitProcess  : " + Environment.Is64BitProcess);
            sb.AppendLine("CLRVersion      : " + Environment.Version);
            sb.AppendLine("Context         : " + MaskSensitiveText(safeContext));
            sb.AppendLine("Summary         : " + maskedSummary);
            sb.AppendLine();

            if (metadata != null && metadata.Count > 0)
            {
                sb.AppendLine("[Diagnostic Metadata]");
                foreach (KeyValuePair<string, string> kv in metadata)
                {
                    string key = kv.Key ?? String.Empty;
                    string val = SensitiveMetadataKeys.Contains(key.Trim())
                        ? "[REDACTED]"
                        : MaskSensitiveText(kv.Value ?? String.Empty);
                    sb.AppendLine(String.Format("  {0} = {1}", MaskSensitiveText(key), val));
                }

                sb.AppendLine();
            }

            if (exception != null)
            {
                sb.AppendLine("[Exception Detail]");
                sb.AppendLine(MaskSensitiveText(exception.ToString()));
                sb.AppendLine();
            }

            sb.AppendLine("[Recent Execution Logs]");
            for (int i = 0; i < snapshotLogs.Length; i++)
            {
                sb.AppendLine("  " + snapshotLogs[i]);
            }

            bool savedOk = TryWriteReportToDisk(reportFilePath, sb.ToString());
            string notifiedReportPath = savedOk ? reportFilePath : String.Empty;

            EventHandler<BugReportSavedEventArgs> handler = BugReportSaved;
            if (handler != null)
            {
                try
                {
                    handler(this, new BugReportSavedEventArgs(notifiedReportPath, logFilePath, safeContext, maskedSummary, now));
                }
                catch
                {
                }
            }

            return notifiedReportPath;
        }

        private void TryAppendLineToDisk(string filePath, string line)
        {
            try
            {
                if (!Directory.Exists(_logDirectory))
                {
                    Directory.CreateDirectory(_logDirectory);
                }

                using (FileStream fs = new FileStream(filePath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite))
                using (StreamWriter writer = new StreamWriter(fs, new UTF8Encoding(false)))
                {
                    writer.WriteLine(line);
                }
            }
            catch
            {
            }
        }

        private bool TryWriteReportToDisk(string filePath, string content)
        {
            try
            {
                if (!Directory.Exists(_logDirectory))
                {
                    Directory.CreateDirectory(_logDirectory);
                }

                using (FileStream fs = new FileStream(filePath, FileMode.Create, FileAccess.Write, FileShare.Read))
                using (StreamWriter writer = new StreamWriter(fs, new UTF8Encoding(false)))
                {
                    writer.Write(content);
                }

                return true;
            }
            catch
            {
                return false;
            }
        }
    }
}
