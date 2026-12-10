using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using AsanPcNetConfig.Core;
using AsanPcNetConfig.Models;
using AsanPcNetConfig.Services;

namespace AsanPcNetConfig.Tests
{
    internal static class SiteConfigAndAssetDbTests
    {
        public static void RunAll(string tempRoot)
        {
            TestAssert.RunTest("SiteConfig: 5-tier priority (Process > User > Machine > LocalJson > Embedded) & validation fallback", delegate
            {
                string launchDir = TestAssert.CreateTempSubDir(tempRoot, "site-prio");
                File.WriteAllText(
                    Path.Combine(launchDir, "site.local.json"),
                    "{\"ASAN_DNS_PRIMARY\":\"192.0.2.10\",\"ASAN_DNS_SECONDARY\":\"198.51.100.10\",\"ASAN_WIFI_SSID\":\"LocalJson-WiFi\",\"ASAN_BACKUP_SERVER\":\"203.0.113.10\"}",
                    new UTF8Encoding(false));

                string embeddedJson = "{\"ASAN_DNS_PRIMARY\":\"192.0.2.99\",\"ASAN_DNS_SECONDARY\":\"198.51.100.99\",\"ASAN_WIFI_SSID\":\"Embedded-WiFi\",\"ASAN_BACKUP_SERVER\":\"203.0.113.99\",\"ASAN_SUPPORT_EXTENSION\":\"5500\"}";

                Dictionary<string, string> envTable = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                envTable["Process:" + SiteConfigKeys.DnsPrimary] = "192.0.2.1";
                envTable["User:" + SiteConfigKeys.DnsPrimary] = "192.0.2.2";
                envTable["User:" + SiteConfigKeys.DnsSecondary] = "198.51.100.2";
                envTable["Machine:" + SiteConfigKeys.DnsSecondary] = "198.51.100.3";
                // Invalid IP in Process should fall through to Machine
                envTable["Process:" + SiteConfigKeys.BackupServer] = "0.0.0.0";
                envTable["Machine:" + SiteConfigKeys.BackupServer] = "203.0.113.3";

                SiteConfigService svc = new SiteConfigService(
                    delegate(string name, EnvironmentVariableTarget scope)
                    {
                        string val;
                        return envTable.TryGetValue(scope + ":" + name, out val) ? val : String.Empty;
                    },
                    launchDir,
                    delegate { return embeddedJson; });

                SiteConfigSnapshot snap = svc.Reload();
                TestAssert.True(snap.IsFullyConfigured, "All 5 settings should be resolved");
                TestAssert.False(snap.IsUnconfigured, "Snapshot must not report unconfigured");
                TestAssert.Equal("192.0.2.1", snap.DnsPrimary, "Process overrides User/LocalJson/Embedded");
                TestAssert.Equal(SiteConfigSourceKind.Process, snap.Sources[SiteConfigKeys.DnsPrimary], "DnsPrimary source");
                TestAssert.Equal("198.51.100.2", snap.DnsSecondary, "User overrides Machine/LocalJson/Embedded");
                TestAssert.Equal(SiteConfigSourceKind.User, snap.Sources[SiteConfigKeys.DnsSecondary], "DnsSecondary source");
                TestAssert.Equal("203.0.113.3", snap.BackupServerIp, "Invalid 0.0.0.0 in Process falls through to Machine");
                TestAssert.Equal(SiteConfigSourceKind.Machine, snap.Sources[SiteConfigKeys.BackupServer], "BackupServer source");
                TestAssert.Equal("LocalJson-WiFi", snap.WifiSsid, "LocalJson overrides Embedded");
                TestAssert.Equal(SiteConfigSourceKind.LocalJson, snap.Sources[SiteConfigKeys.WifiSsid], "WifiSsid source");
                TestAssert.Equal("5500", snap.SupportExtension, "Embedded fills remaining missing key");
                TestAssert.Equal(SiteConfigSourceKind.Embedded, snap.Sources[SiteConfigKeys.SupportExtension], "SupportExtension source");
            });

            TestAssert.RunTest("SiteConfig: Non-embedded empty build never crashes and reports missing flags cleanly", delegate
            {
                string emptyDir = TestAssert.CreateTempSubDir(tempRoot, "site-empty");
                // Write malformed site.local.json as well to ensure resilience
                File.WriteAllText(Path.Combine(emptyDir, "site.local.json"), "{ invalid json", Encoding.UTF8);

                SiteConfigService svc = new SiteConfigService(
                    delegate(string name, EnvironmentVariableTarget scope) { return String.Empty; },
                    emptyDir,
                    delegate { return String.Empty; });

                SiteConfigSnapshot snap = svc.Reload();
                TestAssert.True(snap.IsUnconfigured, "All 5 empty must set IsUnconfigured = true");
                TestAssert.False(snap.IsFullyConfigured, "IsFullyConfigured must be false");
                TestAssert.Equal(5, snap.GetMissingSettings(SiteFeatureFlags.All).Length, "All 5 keys reported missing");
                TestAssert.Equal(2, snap.GetMissingSettings(SiteFeatureFlags.Dns).Length, "DNS requires 2 keys");
                TestAssert.Equal(1, snap.GetMissingSettings(SiteFeatureFlags.Wifi).Length, "Wi-Fi requires 1 key");
                TestAssert.Equal(2, snap.GetMissingSettings(SiteFeatureFlags.Ping).Length, "Ping requires Primary DNS + BackupServer");
            });

            TestAssert.RunTest("AssetNameClassifier: Recycle/Disposal models, H3 year rule, and trailing underscore normalization", delegate
            {
                string[] recycleModels = new string[] { "S8", "S9", "D1", "H1", "H2", "H7" };
                for (int i = 0; i < recycleModels.Length; i++)
                {
                    AssetNameAnalysis a = AssetNameClassifier.Analyze("C230000" + recycleModels[i], false);
                    TestAssert.Equal(AssetCategory.Recycle, a.Category, "Recycle model " + recycleModels[i]);
                }

                string[] disposalModels = new string[] { "S5", "H4", "H5", "H6", "H8", "S4", "H0", "HS", "HD" };
                for (int i = 0; i < disposalModels.Length; i++)
                {
                    AssetNameAnalysis a = AssetNameClassifier.Analyze("C230000" + disposalModels[i], false);
                    TestAssert.Equal(AssetCategory.Disposal, a.Category, "Disposal model " + disposalModels[i]);
                }

                AssetNameAnalysis c24H3 = AssetNameClassifier.Analyze(" c249800h3__ ", false);
                TestAssert.True(c24H3.IsValidFormat, "C24 H3 valid");
                TestAssert.Equal("C249800H3", c24H3.Normalized, "Trailing underscores stripped");
                TestAssert.Equal(AssetCategory.Recycle, c24H3.Category, "2024 C24xxxxH3 is Recycle");

                TestAssert.Equal(AssetCategory.Disposal, AssetNameClassifier.Analyze("C139801H3", false).Category, "C13 H3 is Disposal");
                TestAssert.Equal(AssetCategory.Disposal, AssetNameClassifier.Analyze("C149802H3", false).Category, "C14 H3 is Disposal");
            });

            TestAssert.RunTest("AssetDb: Quoted multiline CSV, GZip stream parsing, trailing '_', spreadsheet errors, duplicate IP protection", delegate
            {
                string csvText =
                    "OldID,NewID,ReissuedFlag,WorkType,Shift,Dept,Location,DB_IP\r\n" +
                    "C249901H3_,C269901D8_,N,교체,주간,\"진료부, \"\"A동\"\"\",\"1층\r\n원무창구\",192.0.2.101\r\n" +
                    "C139902H3,C269902D8,N,교체,주간,#N/A,#REF!,192.0.2.101\r\n" +
                    "C149903H3,,N,폐기,야간,예시부서,예시장소,198.51.100.25\r\n" +
                    "#REF!,C269999D8,N,교체,주간,무시부서,무시장소,192.0.2.250\r\n";

                byte[] gzBytes = CompressToGzip(csvText);
                string emptyLaunch = TestAssert.CreateTempSubDir(tempRoot, "db-empty-launch");
                string emptyLocal = TestAssert.CreateTempSubDir(tempRoot, "db-empty-local");

                AssetDbService db = new AssetDbService(
                    emptyLaunch,
                    emptyLocal,
                    new string[0],
                    delegate { return new MemoryStream(gzBytes, false); },
                    new MockFixedDiskValidator());

                TestAssert.True(db.LoadDatabase(), "Embedded GZip DB should load");
                TestAssert.Equal(AssetDbSourceKind.EmbeddedResource, db.SourceKind, "Loaded from EmbeddedResource");
                TestAssert.Equal(3, db.TotalCount, "3 valid asset rows parsed (#REF! OldID skipped)");
                TestAssert.Equal(2, db.MappedCount, "2 rows have valid NewID");

                AssetLookupResult byId = db.FindAsset("c249901h3___", null);
                TestAssert.True(byId.Found, "Found normalized OldID");
                TestAssert.Equal("C269901D8", byId.Record.NewID, "NewID trailing underscore stripped");
                TestAssert.True(byId.Record.ReissuedFlag, "Trailing underscore on NewID sets ReissuedFlag");
                TestAssert.Equal("진료부, \"A동\"", byId.Record.Dept, "Quoted comma and escaped quotes preserved");
                TestAssert.Equal("1층\r\n원무창구", byId.Record.Location, "Quoted multiline cell preserved");

                AssetLookupResult cleanedErr = db.FindAsset("C139902H3", null);
                TestAssert.True(cleanedErr.Found, "Second record found");
                TestAssert.Equal(String.Empty, cleanedErr.Record.Dept, "#N/A cleared to empty");
                TestAssert.Equal(String.Empty, cleanedErr.Record.Location, "#REF! cleared to empty");

                // Single IP reverse lookup succeeds
                AssetLookupResult singleIp = db.FindAsset(String.Empty, "198.51.100.25");
                TestAssert.True(singleIp.Found, "Unique IP reverse match succeeds");
                TestAssert.Equal("C149903H3", singleIp.Record.OldID, "Matched C149903H3");

                // Duplicate IP reverse lookup MUST NOT blindly return first record
                AssetLookupResult dupIp = db.FindAsset(String.Empty, "192.0.2.101");
                TestAssert.False(dupIp.Found, "Duplicate IP must not auto-select first match");
                TestAssert.True(dupIp.HasMultipleIpCandidates, "HasMultipleIpCandidates must be true");
                TestAssert.Equal(2, dupIp.Candidates.Length, "Returns both IP candidates for user choice");

                // Malformed quote reports exact row line number
                string malformedCsv = "OldID,NewID,ReissuedFlag,WorkType,Shift,Dept,Location,DB_IP\r\nC249901H3,C269901D8,N,교체,주간,\"닫히지않은따옴표,장소,192.0.2.10";
                FormatException fmtEx = TestAssert.Throws<FormatException>(delegate
                {
                    using (MemoryStream ms = new MemoryStream(Encoding.UTF8.GetBytes(malformedCsv)))
                    {
                        AssetDbService.ParseCsvStream(ms, Encoding.UTF8, null);
                    }
                }, "Unclosed quote throws FormatException");
                TestAssert.Contains("2행", fmtEx.Message, "Reports line 2 in error message");
            });

            TestAssert.RunTest("AssetDb: Load priority (LaunchFolder > LocalAppData > Desktop/Drive > Embedded) & Zero-USB-Write DB Update", delegate
            {
                string launchDir = TestAssert.CreateTempSubDir(tempRoot, "prio-launch");
                string localAppDir = TestAssert.CreateTempSubDir(tempRoot, "prio-localapp");
                string desktopDir = TestAssert.CreateTempSubDir(tempRoot, "prio-desktop");
                string usbDir = TestAssert.CreateTempSubDir(tempRoot, "prio-usb");

                MockFixedDiskValidator diskValidator = new MockFixedDiskValidator();
                diskValidator.BlockPathPrefix(usbDir);

                byte[] embeddedGz = CompressToGzip(
                    "OldID,NewID,ReissuedFlag,WorkType,Shift,Dept,Location,DB_IP\r\n" +
                    "C240004H3,C260004D8,N,교체,주간,내장부서,내장위치,192.0.2.44\r\n");

                File.WriteAllText(
                    Path.Combine(desktopDir, "Asan_AssetDB.csv"),
                    "OldID,NewID,ReissuedFlag,WorkType,Shift,Dept,Location,DB_IP\r\nC240003H3,C260003D8,N,교체,주간,바탕부서,바탕위치,192.0.2.33\r\n",
                    new UTF8Encoding(false));

                AssetDbService db = new AssetDbService(
                    launchDir,
                    localAppDir,
                    new string[] { desktopDir },
                    delegate { return new MemoryStream(embeddedGz, false); },
                    diskValidator);

                // Desktop beats Embedded
                TestAssert.True(db.LoadDatabase(), "Desktop CSV loads");
                TestAssert.Equal(AssetDbSourceKind.LocalDiskCsv, db.SourceKind, "Priority 3: Desktop");
                TestAssert.True(db.FindAsset("C240003H3", null).Found, "Desktop record present");

                // Raw hospital 2-row merged header CSV update -> saves to LocalAppData without touching .exe, rejects USB
                string rawHospitalCsv = Path.Combine(tempRoot, "2026_작업대상목록_주간.csv");
                string rawContent =
                    "구분,기존정보,기존정보,기존정보,교체작업필요사항,교체작업필요사항\r\n" +
                    "순번,관리번호,사용부서,설치장소,PC교체여부,신규관리번호,IP주소\r\n" +
                    "1,C240002H3,외래부서,2층진료실,Y,C260002D8_,192.0.2.22\r\n";
                File.WriteAllText(rawHospitalCsv, rawContent, SystemNativeCommandRunner.GetKoreanNativeEncoding());

                TestAssert.Throws<InvalidOperationException>(delegate
                {
                    db.UpdateDatabase(new string[] { rawHospitalCsv }, usbDir);
                }, "USB target directory rejected for Zero USB Write");

                AssetDbUpdateResult upd = db.UpdateDatabase(new string[] { rawHospitalCsv }, null);
                TestAssert.Equal(Path.Combine(localAppDir, "Asan_AssetDB.csv"), upd.SavedPath, "Saved to %LOCALAPPDATA%");
                TestAssert.Equal(1, db.TotalCount, "Immediately reloaded updated index");
                TestAssert.Equal("C260002D8", db.FindAsset("C240002H3", null).Record.NewID, "Parsed raw hospital CSV in CP949");

                // LocalAppData beats Desktop
                TestAssert.True(db.LoadDatabase(), "Reload picks LocalAppData over Desktop");
                TestAssert.Equal(AssetDbSourceKind.LocalAppDataCsv, db.SourceKind, "Priority 2: LocalAppData");

                // LaunchFolder beats LocalAppData
                File.WriteAllText(
                    Path.Combine(launchDir, "Asan_AssetDB.csv"),
                    "OldID,NewID,ReissuedFlag,WorkType,Shift,Dept,Location,DB_IP\r\nC240001H3,C260001D8,N,교체,주간,실행부서,실행위치,192.0.2.11\r\n",
                    new UTF8Encoding(false));

                TestAssert.True(db.LoadDatabase(), "Reload picks LaunchFolder first");
                TestAssert.Equal(AssetDbSourceKind.LaunchFolderCsv, db.SourceKind, "Priority 1: LaunchFolder");
                TestAssert.True(db.FindAsset("C240001H3", null).Found, "LaunchFolder record present");
            });

            TestAssert.RunTest("AssetDb: OpenXML .xlsx workbook parsing (sharedStrings, preferred sheet selection, ignored sheets)", delegate
            {
                string xlsxDir = TestAssert.CreateTempSubDir(tempRoot, "xlsx-import");
                string outDir = TestAssert.CreateTempSubDir(tempRoot, "xlsx-out");
                string xlsxPath = Path.Combine(xlsxDir, "Hospital_Schedule.xlsx");
                WriteMinimalAssetXlsx(xlsxPath);

                AssetDbService db = new AssetDbService(
                    xlsxDir,
                    outDir,
                    new string[0],
                    delegate { return null; },
                    new MockFixedDiskValidator());

                AssetDbUpdateResult res = db.UpdateDatabase(new string[] { xlsxPath }, outDir);
                TestAssert.Equal(1, res.TotalRecords, "Parsed 1 valid asset from preferred 주간 sheet and ignored 사용안함 sheet");
                AssetLookupResult found = db.FindAsset("C241111H3", null);
                TestAssert.True(found.Found, "XLSX OldID indexed");
                TestAssert.Equal("C261111D8", found.Record.NewID, "XLSX NewID trailing underscore stripped");
                TestAssert.True(found.Record.ReissuedFlag, "XLSX trailing underscore set ReissuedFlag");
                TestAssert.Equal("주간", found.Record.Shift, "XLSX shift detected from sheet name");
                TestAssert.Equal("192.0.2.111", found.Record.DB_IP, "XLSX IPv4 extracted");
            });
        }

        private static void WriteMinimalAssetXlsx(string filePath)
        {
            using (FileStream fs = new FileStream(filePath, FileMode.Create, FileAccess.Write))
            using (ZipArchive zip = new ZipArchive(fs, ZipArchiveMode.Create, false))
            {
                WriteZipEntry(zip, "xl/_rels/workbook.xml.rels",
                    "<?xml version=\"1.0\" encoding=\"UTF-8\"?>" +
                    "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">" +
                    "<Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet\" Target=\"worksheets/sheet1.xml\"/>" +
                    "<Relationship Id=\"rId2\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet\" Target=\"worksheets/sheet2.xml\"/>" +
                    "<Relationship Id=\"rId3\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/sharedStrings\" Target=\"sharedStrings.xml\"/>" +
                    "</Relationships>");

                WriteZipEntry(zip, "xl/workbook.xml",
                    "<?xml version=\"1.0\" encoding=\"UTF-8\"?>" +
                    "<workbook xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\">" +
                    "<sheets>" +
                    "<sheet name=\"작업대상목록(행삽입,줄바꿈금지)주간\" sheetId=\"1\" r:id=\"rId1\"/>" +
                    "<sheet name=\"작업대상목록_사용안함_주간\" sheetId=\"2\" r:id=\"rId2\"/>" +
                    "</sheets></workbook>");

                WriteZipEntry(zip, "xl/sharedStrings.xml",
                    "<?xml version=\"1.0\" encoding=\"UTF-8\"?>" +
                    "<sst xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" count=\"8\" uniqueCount=\"8\">" +
                    "<si><t>관리번호</t></si>" +
                    "<si><t>신규관리번호</t></si>" +
                    "<si><t>PC교체여부</t></si>" +
                    "<si><t>사용부서</t></si>" +
                    "<si><t>설치장소</t></si>" +
                    "<si><t>IP주소</t></si>" +
                    "<si><t>C241111H3</t></si>" +
                    "<si><t>C261111D8_</t></si>" +
                    "</sst>");

                WriteZipEntry(zip, "xl/worksheets/sheet1.xml",
                    "<?xml version=\"1.0\" encoding=\"UTF-8\"?>" +
                    "<worksheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\"><sheetData>" +
                    "<row r=\"1\">" +
                    "<c r=\"A1\" t=\"s\"><v>0</v></c>" +
                    "<c r=\"B1\" t=\"s\"><v>1</v></c>" +
                    "<c r=\"C1\" t=\"s\"><v>2</v></c>" +
                    "<c r=\"D1\" t=\"s\"><v>3</v></c>" +
                    "<c r=\"E1\" t=\"s\"><v>4</v></c>" +
                    "<c r=\"F1\" t=\"s\"><v>5</v></c>" +
                    "</row>" +
                    "<row r=\"2\">" +
                    "<c r=\"A2\" t=\"s\"><v>6</v></c>" +
                    "<c r=\"B2\" t=\"s\"><v>7</v></c>" +
                    "<c r=\"C2\" t=\"inlineStr\"><is><t>Y</t></is></c>" +
                    "<c r=\"D2\" t=\"inlineStr\"><is><t>예시병동</t></is></c>" +
                    "<c r=\"E2\" t=\"inlineStr\"><is><t>간호사실</t></is></c>" +
                    "<c r=\"F2\" t=\"inlineStr\"><is><t>192.0.2.111</t></is></c>" +
                    "</row>" +
                    "</sheetData></worksheet>");

                WriteZipEntry(zip, "xl/worksheets/sheet2.xml",
                    "<?xml version=\"1.0\" encoding=\"UTF-8\"?>" +
                    "<worksheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\"><sheetData/></worksheet>");
            }
        }

        private static void WriteZipEntry(ZipArchive zip, string entryName, string content)
        {
            ZipArchiveEntry entry = zip.CreateEntry(entryName, CompressionLevel.Fastest);
            using (Stream s = entry.Open())
            using (StreamWriter w = new StreamWriter(s, new UTF8Encoding(false)))
            {
                w.Write(content);
            }
        }

        private static byte[] CompressToGzip(string csvContent)
        {
            byte[] raw = Encoding.UTF8.GetBytes(csvContent);
            using (MemoryStream ms = new MemoryStream())
            {
                using (GZipStream gz = new GZipStream(ms, CompressionLevel.Optimal, true))
                {
                    gz.Write(raw, 0, raw.Length);
                }

                return ms.ToArray();
            }
        }
    }
}
