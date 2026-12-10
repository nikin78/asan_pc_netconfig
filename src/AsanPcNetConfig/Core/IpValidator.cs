using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using AsanPcNetConfig.Models;

namespace AsanPcNetConfig.Core
{
    public static class IpValidator
    {
        public const string FixedSubnetMask = "255.255.255.0";
        public const int FixedPrefixLength = 24;

        private static readonly Regex Ipv4Regex = new Regex(
            @"^(\d{1,3})\.(\d{1,3})\.(\d{1,3})\.(\d{1,3})$",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        public static bool IsValidIPv4(string ip)
        {
            if (String.IsNullOrWhiteSpace(ip))
            {
                return false;
            }

            Match match = Ipv4Regex.Match(ip.Trim());
            if (!match.Success)
            {
                return false;
            }

            for (int i = 1; i <= 4; i++)
            {
                int octet;
                if (!Int32.TryParse(match.Groups[i].Value, out octet) || octet < 0 || octet > 255)
                {
                    return false;
                }
            }

            return true;
        }

        public static bool IsValidNonZeroIPv4(string ip)
        {
            if (!IsValidIPv4(ip))
            {
                return false;
            }

            return !String.Equals(ip.Trim(), "0.0.0.0", StringComparison.Ordinal);
        }

        public static string ConvertPrefixToSubnetMask(int prefixLength)
        {
            if (prefixLength < 0 || prefixLength > 32)
            {
                return FixedSubnetMask;
            }

            int[] octets = new int[4];
            int remaining = prefixLength;
            for (int i = 0; i < 4; i++)
            {
                if (remaining >= 8)
                {
                    octets[i] = 255;
                    remaining -= 8;
                }
                else if (remaining > 0)
                {
                    octets[i] = 256 - (1 << (8 - remaining));
                    remaining = 0;
                }
                else
                {
                    octets[i] = 0;
                }
            }

            return String.Format("{0}.{1}.{2}.{3}", octets[0], octets[1], octets[2], octets[3]);
        }

        public static string GetGatewayFromIp(string ipAddress, string oldGateway)
        {
            if (IsValidNonZeroIPv4(ipAddress))
            {
                string trimmedIp = ipAddress.Trim();
                int lastDot = trimmedIp.LastIndexOf('.');
                if (lastDot > 0)
                {
                    string prefix = trimmedIp.Substring(0, lastDot);
                    if (IsValidNonZeroIPv4(oldGateway))
                    {
                        string trimmedGw = oldGateway.Trim();
                        if (trimmedGw.StartsWith(prefix + ".", StringComparison.Ordinal))
                        {
                            return trimmedGw;
                        }
                    }

                    return prefix + ".1";
                }
            }

            return oldGateway == null ? String.Empty : oldGateway.Trim();
        }
    }

    public static class AssetNameClassifier
    {
        private static readonly HashSet<string> RecycleModels = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "S8", "S9", "D1", "H1", "H2", "H7"
        };

        private static readonly HashSet<string> DisposalModels = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "S5", "H4", "H5", "H6", "H8", "S4", "H0", "HS", "HD"
        };

        public static readonly Regex OldAssetRegex = new Regex(
            @"^C\d{6}([A-Z][A-Z0-9])$",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        public static readonly Regex NewAssetRegex = new Regex(
            @"^C\d{6}([A-Z]\d)$",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        public static readonly Regex RawAssetRegex = new Regex(
            @"^C\d{6}[A-Z]\d_*$",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        public static string NormalizeAssetId(string raw)
        {
            if (String.IsNullOrWhiteSpace(raw))
            {
                return String.Empty;
            }

            return raw.Trim().ToUpperInvariant().TrimEnd('_');
        }

        public static AssetNameAnalysis Analyze(string name, bool strictNew)
        {
            if (String.IsNullOrWhiteSpace(name))
            {
                return new AssetNameAnalysis(false, String.Empty, "N/A", AssetCategory.Invalid);
            }

            string normalized = NormalizeAssetId(name);
            Regex pattern = strictNew ? NewAssetRegex : OldAssetRegex;
            Match match = pattern.Match(normalized);
            if (!match.Success)
            {
                return new AssetNameAnalysis(false, normalized, "N/A", AssetCategory.Invalid);
            }

            string modelCode = match.Groups[1].Value;
            AssetCategory category = AssetCategory.Other;
            if (String.Equals(modelCode, "H3", StringComparison.OrdinalIgnoreCase))
            {
                category = normalized.StartsWith("C24", StringComparison.OrdinalIgnoreCase)
                    ? AssetCategory.Recycle
                    : AssetCategory.Disposal;
            }
            else if (DisposalModels.Contains(modelCode))
            {
                category = AssetCategory.Disposal;
            }
            else if (RecycleModels.Contains(modelCode))
            {
                category = AssetCategory.Recycle;
            }

            return new AssetNameAnalysis(true, normalized, modelCode, category);
        }

        public static string GetPreferredOldAssetName(string computerName, string netClientAssetId)
        {
            AssetNameAnalysis computerAnalysis = Analyze(computerName, false);
            if (computerAnalysis.IsValidFormat)
            {
                return computerAnalysis.Normalized;
            }

            AssetNameAnalysis ncAnalysis = Analyze(netClientAssetId, false);
            if (ncAnalysis.IsValidFormat)
            {
                return ncAnalysis.Normalized;
            }

            return computerName == null ? String.Empty : computerName.Trim();
        }
    }
}
