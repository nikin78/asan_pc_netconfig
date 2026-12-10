using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using AsanPcNetConfig.Core;
using AsanPcNetConfig.Models;

namespace AsanPcNetConfig.Services
{
    public sealed class SiteConfigService
    {
        public const string EmbeddedResourceLogicalName = "AsanPcNetConfig.Embedded.site.local.json";
        public const string LocalConfigFileName = "site.local.json";

        private static readonly Regex SsidRegex = new Regex(
            @"\A[^""\p{Cc}]+\z",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private static readonly Regex ExtensionRegex = new Regex(
            @"\A[0-9]{1,8}\z",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private static readonly Dictionary<string, string[]> KeyAliases = CreateKeyAliases();

        private readonly Func<string, EnvironmentVariableTarget, string> _environmentReader;
        private readonly string _launchDirectory;
        private readonly Func<string> _embeddedJsonReader;

        public SiteConfigSnapshot Current { get; private set; }

        public SiteConfigService()
            : this(null, null, null)
        {
        }

        public SiteConfigService(
            Func<string, EnvironmentVariableTarget, string> environmentReader,
            string launchDirectory,
            Func<string> embeddedJsonReader)
        {
            _environmentReader = environmentReader ?? ReadSystemEnvironmentVariable;
            _launchDirectory = launchDirectory != null
                ? launchDirectory
                : AppDomain.CurrentDomain.BaseDirectory;
            _embeddedJsonReader = embeddedJsonReader ?? ReadAssemblyEmbeddedSiteConfigJson;
            Current = new SiteConfigSnapshot();
        }

        public static bool IsValidSettingValue(string key, string value)
        {
            if (String.IsNullOrWhiteSpace(key) || String.IsNullOrWhiteSpace(value))
            {
                return false;
            }

            string trimmed = value.Trim();
            if (String.Equals(key, SiteConfigKeys.DnsPrimary, StringComparison.OrdinalIgnoreCase) ||
                String.Equals(key, SiteConfigKeys.DnsSecondary, StringComparison.OrdinalIgnoreCase) ||
                String.Equals(key, SiteConfigKeys.BackupServer, StringComparison.OrdinalIgnoreCase))
            {
                return IpValidator.IsValidNonZeroIPv4(trimmed);
            }

            if (String.Equals(key, SiteConfigKeys.WifiSsid, StringComparison.OrdinalIgnoreCase))
            {
                return SsidRegex.IsMatch(trimmed);
            }

            if (String.Equals(key, SiteConfigKeys.SupportExtension, StringComparison.OrdinalIgnoreCase))
            {
                return ExtensionRegex.IsMatch(trimmed);
            }

            return false;
        }

        public static Dictionary<string, string> ParseSiteConfigJson(string jsonText)
        {
            Dictionary<string, string> result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (String.IsNullOrWhiteSpace(jsonText))
            {
                return result;
            }

            try
            {
                JavaScriptSerializer serializer = new JavaScriptSerializer();
                Dictionary<string, object> raw = serializer.Deserialize<Dictionary<string, object>>(jsonText);
                if (raw == null)
                {
                    return result;
                }

                Dictionary<string, object> caseInsensitive = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
                foreach (KeyValuePair<string, object> kv in raw)
                {
                    if (!String.IsNullOrWhiteSpace(kv.Key) && !caseInsensitive.ContainsKey(kv.Key))
                    {
                        caseInsensitive[kv.Key] = kv.Value;
                    }
                }

                foreach (KeyValuePair<string, string[]> aliasGroup in KeyAliases)
                {
                    string canonical = aliasGroup.Key;
                    string[] aliases = aliasGroup.Value;
                    for (int i = 0; i < aliases.Length; i++)
                    {
                        object rawVal;
                        if (caseInsensitive.TryGetValue(aliases[i], out rawVal) && rawVal != null)
                        {
                            string strVal = Convert.ToString(rawVal).Trim();
                            if (strVal.Length > 0)
                            {
                                result[canonical] = strVal;
                                break;
                            }
                        }
                    }
                }
            }
            catch
            {
                // Ignore malformed JSON safely so non-embedded or corrupted optional files never crash startup.
            }

            return result;
        }

        public SiteConfigSnapshot Reload()
        {
            Dictionary<string, string> resolved = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            Dictionary<string, SiteConfigSourceKind> sources = new Dictionary<string, SiteConfigSourceKind>(StringComparer.OrdinalIgnoreCase);

            EnvironmentVariableTarget[] envScopes = new EnvironmentVariableTarget[]
            {
                EnvironmentVariableTarget.Process,
                EnvironmentVariableTarget.User,
                EnvironmentVariableTarget.Machine
            };

            SiteConfigSourceKind[] envKinds = new SiteConfigSourceKind[]
            {
                SiteConfigSourceKind.Process,
                SiteConfigSourceKind.User,
                SiteConfigSourceKind.Machine
            };

            for (int k = 0; k < SiteConfigKeys.AllKeys.Length; k++)
            {
                string key = SiteConfigKeys.AllKeys[k];
                resolved[key] = String.Empty;
                sources[key] = SiteConfigSourceKind.Missing;

                for (int s = 0; s < envScopes.Length; s++)
                {
                    string envVal = SafeReadEnvironment(key, envScopes[s]);
                    if (IsValidSettingValue(key, envVal))
                    {
                        resolved[key] = envVal.Trim();
                        sources[key] = envKinds[s];
                        break;
                    }
                }
            }

            if (HasAnyMissing(resolved) && !String.IsNullOrWhiteSpace(_launchDirectory))
            {
                try
                {
                    string localJsonPath = Path.Combine(_launchDirectory, LocalConfigFileName);
                    if (File.Exists(localJsonPath))
                    {
                        string json = File.ReadAllText(localJsonPath, Encoding.UTF8);
                        ApplyJsonMap(resolved, sources, ParseSiteConfigJson(json), SiteConfigSourceKind.LocalJson);
                    }
                }
                catch
                {
                }
            }

            if (HasAnyMissing(resolved))
            {
                try
                {
                    string embeddedJson = _embeddedJsonReader != null ? _embeddedJsonReader() : String.Empty;
                    if (!String.IsNullOrWhiteSpace(embeddedJson))
                    {
                        ApplyJsonMap(resolved, sources, ParseSiteConfigJson(embeddedJson), SiteConfigSourceKind.Embedded);
                    }
                }
                catch
                {
                }
            }

            SiteConfigSnapshot snapshot = new SiteConfigSnapshot();
            snapshot.DnsPrimary = resolved[SiteConfigKeys.DnsPrimary];
            snapshot.DnsSecondary = resolved[SiteConfigKeys.DnsSecondary];
            snapshot.WifiSsid = resolved[SiteConfigKeys.WifiSsid];
            snapshot.BackupServerIp = resolved[SiteConfigKeys.BackupServer];
            snapshot.SupportExtension = resolved[SiteConfigKeys.SupportExtension];

            foreach (KeyValuePair<string, SiteConfigSourceKind> pair in sources)
            {
                snapshot.Sources[pair.Key] = pair.Value;
            }

            Current = snapshot;
            return snapshot;
        }

        private string SafeReadEnvironment(string key, EnvironmentVariableTarget target)
        {
            try
            {
                return _environmentReader(key, target) ?? String.Empty;
            }
            catch
            {
                return String.Empty;
            }
        }

        private static bool HasAnyMissing(Dictionary<string, string> resolved)
        {
            for (int i = 0; i < SiteConfigKeys.AllKeys.Length; i++)
            {
                string val;
                if (!resolved.TryGetValue(SiteConfigKeys.AllKeys[i], out val) || String.IsNullOrEmpty(val))
                {
                    return true;
                }
            }

            return false;
        }

        private static void ApplyJsonMap(
            Dictionary<string, string> resolved,
            Dictionary<string, SiteConfigSourceKind> sources,
            Dictionary<string, string> map,
            SiteConfigSourceKind sourceKind)
        {
            if (map == null || map.Count == 0)
            {
                return;
            }

            for (int i = 0; i < SiteConfigKeys.AllKeys.Length; i++)
            {
                string key = SiteConfigKeys.AllKeys[i];
                if (!String.IsNullOrEmpty(resolved[key]))
                {
                    continue;
                }

                string candidate;
                if (map.TryGetValue(key, out candidate) && IsValidSettingValue(key, candidate))
                {
                    resolved[key] = candidate.Trim();
                    sources[key] = sourceKind;
                }
            }
        }

        private static string ReadSystemEnvironmentVariable(string name, EnvironmentVariableTarget target)
        {
            return Environment.GetEnvironmentVariable(name, target) ?? String.Empty;
        }

        private static string ReadAssemblyEmbeddedSiteConfigJson()
        {
            Assembly asm = typeof(SiteConfigService).Assembly;
            using (Stream stream = asm.GetManifestResourceStream(EmbeddedResourceLogicalName))
            {
                if (stream == null)
                {
                    return String.Empty;
                }

                using (StreamReader reader = new StreamReader(stream, Encoding.UTF8, true))
                {
                    return reader.ReadToEnd();
                }
            }
        }

        private static Dictionary<string, string[]> CreateKeyAliases()
        {
            Dictionary<string, string[]> map = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
            map[SiteConfigKeys.DnsPrimary] = new string[] { "ASAN_DNS_PRIMARY", "DnsPrimary" };
            map[SiteConfigKeys.DnsSecondary] = new string[] { "ASAN_DNS_SECONDARY", "DnsSecondary" };
            map[SiteConfigKeys.WifiSsid] = new string[] { "ASAN_WIFI_SSID", "WifiSsid", "TargetWifiSSID" };
            map[SiteConfigKeys.BackupServer] = new string[] { "ASAN_BACKUP_SERVER", "BackupServer", "BackupServerIp" };
            map[SiteConfigKeys.SupportExtension] = new string[] { "ASAN_SUPPORT_EXTENSION", "SupportExtension", "SupportExt" };
            return map;
        }
    }
}
