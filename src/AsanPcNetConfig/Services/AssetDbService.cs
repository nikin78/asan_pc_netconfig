using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using AsanPcNetConfig.Core;
using AsanPcNetConfig.Models;

namespace AsanPcNetConfig.Services
{
    public sealed class AssetDbService
    {
        public const string EmbeddedResourceLogicalName = "AsanPcNetConfig.Embedded.Asan_AssetDB.csv.gz";
        public const string CanonicalCsvFileName = "Asan_AssetDB.csv";
        public const string CanonicalCsvHeader = "OldID,NewID,ReissuedFlag,WorkType,Shift,Dept,Location,DB_IP";

        private static readonly Regex CellErrorRegex = new Regex(
            @"^#(?:N\s*[/\\]?\s*A|REF|VALUE|NAME|DIV/0|NUM|NULL|ERROR|SPILL|CALC)(?:[!?.]|\s)*$",
            RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly Regex WhitespaceRegex = new Regex(
            @"\s+",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private static readonly Regex ExcelCellRefRegex = new Regex(
            @"^([A-Z]{1,3})\d+$",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private readonly string _launchDirectory;
        private readonly string _localAppDataDirectory;
        private readonly string[] _fallbackSearchDirectories;
        private readonly Func<Stream> _embeddedGzStreamProvider;
        private readonly IFixedDiskValidator _fixedDiskValidator;

        private Dictionary<string, AssetRecord> _byOldId;
        private Dictionary<string, List<AssetRecord>> _byIp;
        private AssetRecord[] _records;

        public AssetDbSourceKind SourceKind { get; private set; }
        public string SourcePath { get; private set; }
        public string StatusText { get; private set; }
        public string LastLoadWarning { get; private set; }

        public int TotalCount
        {
            get { return _records.Length; }
        }

        public int MappedCount { get; private set; }

        public AssetRecord[] Records
        {
            get { return _records; }
        }

        public AssetDbService()
            : this(null, null, null, null, null)
        {
        }

        public AssetDbService(
            string launchDirectory,
            string localAppDataDirectory,
            IEnumerable<string> fallbackSearchDirectories,
            Func<Stream> embeddedGzStreamProvider,
            IFixedDiskValidator fixedDiskValidator)
        {
            _launchDirectory = launchDirectory != null
                ? launchDirectory
                : AppDomain.CurrentDomain.BaseDirectory;

            if (localAppDataDirectory != null)
            {
                _localAppDataDirectory = localAppDataDirectory;
            }
            else
            {
                string baseLocal = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                _localAppDataDirectory = String.IsNullOrWhiteSpace(baseLocal)
                    ? String.Empty
                    : Path.Combine(baseLocal, "AsanPcNetConfig");
            }

            if (fallbackSearchDirectories != null)
            {
                List<string> dirs = new List<string>();
                foreach (string dir in fallbackSearchDirectories)
                {
                    if (!String.IsNullOrWhiteSpace(dir))
                    {
                        dirs.Add(dir);
                    }
                }

                _fallbackSearchDirectories = dirs.ToArray();
            }
            else
            {
                _fallbackSearchDirectories = GetDefaultFallbackDirectories();
            }

            _embeddedGzStreamProvider = embeddedGzStreamProvider ?? OpenAssemblyEmbeddedAssetDbStream;
            _fixedDiskValidator = fixedDiskValidator ?? DefaultFixedDiskValidator.Instance;

            ClearIndex();
        }

        public void ClearIndex()
        {
            _byOldId = new Dictionary<string, AssetRecord>(StringComparer.OrdinalIgnoreCase);
            _byIp = new Dictionary<string, List<AssetRecord>>(StringComparer.Ordinal);
            _records = new AssetRecord[0];
            MappedCount = 0;
            SourceKind = AssetDbSourceKind.None;
            SourcePath = String.Empty;
            StatusText = "미연결 (수동 입력 모드)";
            LastLoadWarning = String.Empty;
        }

        public bool LoadDatabase()
        {
            ClearIndex();
            List<string> warnings = new List<string>();

            // 1순위: 실행 폴더\Asan_AssetDB.csv (Read-Only, Zero USB Write)
            if (!String.IsNullOrWhiteSpace(_launchDirectory))
            {
                string launchCsv = Path.Combine(_launchDirectory, CanonicalCsvFileName);
                if (File.Exists(launchCsv))
                {
                    string err;
                    if (TryLoadCleanCsvFile(launchCsv, AssetDbSourceKind.LaunchFolderCsv, "실행 폴더 외부 DB", out err))
                    {
                        return true;
                    }

                    warnings.Add(err);
                }
            }

            // 2순위: %LOCALAPPDATA%\AsanPcNetConfig\Asan_AssetDB.csv
            if (!String.IsNullOrWhiteSpace(_localAppDataDirectory))
            {
                string localAppCsv = Path.Combine(_localAppDataDirectory, CanonicalCsvFileName);
                if (!PathsEqual(_launchDirectory, _localAppDataDirectory) && File.Exists(localAppCsv))
                {
                    string err;
                    if (TryLoadCleanCsvFile(localAppCsv, AssetDbSourceKind.LocalAppDataCsv, "로컬 갱신 DB", out err))
                    {
                        return true;
                    }

                    warnings.Add(err);
                }
            }

            // 3순위: 바탕화면 · C:\ · D:\ 의 Asan_AssetDB.csv
            HashSet<string> checkedDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (!String.IsNullOrWhiteSpace(_launchDirectory)) checkedDirs.Add(NormalizeDir(_launchDirectory));
            if (!String.IsNullOrWhiteSpace(_localAppDataDirectory)) checkedDirs.Add(NormalizeDir(_localAppDataDirectory));

            for (int i = 0; i < _fallbackSearchDirectories.Length; i++)
            {
                string dir = _fallbackSearchDirectories[i];
                if (String.IsNullOrWhiteSpace(dir) || !checkedDirs.Add(NormalizeDir(dir)))
                {
                    continue;
                }

                try
                {
                    if (!Directory.Exists(dir))
                    {
                        continue;
                    }

                    string candidate = Path.Combine(dir, CanonicalCsvFileName);
                    if (File.Exists(candidate))
                    {
                        string err;
                        if (TryLoadCleanCsvFile(candidate, AssetDbSourceKind.LocalDiskCsv, "외부 DB", out err))
                        {
                            return true;
                        }

                        warnings.Add(err);
                    }
                }
                catch
                {
                }
            }

            // 4순위: .exe 내장 GZip EmbeddedResource (RAM 해제)
            try
            {
                using (Stream rawResource = _embeddedGzStreamProvider != null ? _embeddedGzStreamProvider() : null)
                {
                    if (rawResource != null)
                    {
                        Dictionary<string, AssetRecord> records = ParseGzipCsvStream(rawResource);
                        if (records.Count == 0)
                        {
                            throw new InvalidDataException("내장 DB에 자산 레코드가 없습니다.");
                        }

                        SetIndex(records);
                        SourceKind = AssetDbSourceKind.EmbeddedResource;
                        SourcePath = EmbeddedResourceLogicalName;
                        StatusText = String.Format("내장 DB 연결됨 (RAM · 총 {0}대 / 교체매칭 {1}건)", TotalCount, MappedCount);
                        if (warnings.Count > 0)
                        {
                            LastLoadWarning = String.Join(" | ", warnings.ToArray());
                        }

                        return true;
                    }
                }
            }
            catch (Exception ex)
            {
                warnings.Add("내장 DB 로드 오류: " + ex.Message);
            }

            // 5순위 보너스 폴백: 검색 폴더 내 원본 병원 CSV (*작업대상목록*.csv)
            List<string> rawSearchDirs = new List<string>();
            if (!String.IsNullOrWhiteSpace(_launchDirectory)) rawSearchDirs.Add(_launchDirectory);
            if (!String.IsNullOrWhiteSpace(_localAppDataDirectory)) rawSearchDirs.Add(_localAppDataDirectory);
            rawSearchDirs.AddRange(_fallbackSearchDirectories);

            HashSet<string> rawSeen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < rawSearchDirs.Count; i++)
            {
                string dir = rawSearchDirs[i];
                if (String.IsNullOrWhiteSpace(dir) || !rawSeen.Add(NormalizeDir(dir)))
                {
                    continue;
                }

                try
                {
                    if (!Directory.Exists(dir))
                    {
                        continue;
                    }

                    string[] found = Directory.GetFiles(dir, "*작업대상목록*.csv", SearchOption.TopDirectoryOnly);
                    List<string> usable = new List<string>();
                    for (int f = 0; f < found.Length; f++)
                    {
                        string fileName = Path.GetFileName(found[f]);
                        if (fileName.IndexOf("사용안함", StringComparison.OrdinalIgnoreCase) < 0)
                        {
                            usable.Add(found[f]);
                        }
                    }

                    if (usable.Count > 0)
                    {
                        Dictionary<string, AssetRecord> rawRecords = ImportUpdateSources(usable);
                        SetIndex(rawRecords);
                        SourceKind = AssetDbSourceKind.RawHospitalCsv;
                        SourcePath = usable[0];
                        StatusText = String.Format("원본 CSV 직접 로드 (총 {0}대 / 교체매칭 {1}건)", TotalCount, MappedCount);
                        return true;
                    }
                }
                catch (Exception ex)
                {
                    warnings.Add("원본 CSV 파싱 오류: " + ex.Message);
                }
            }

            if (warnings.Count > 0)
            {
                LastLoadWarning = String.Join(" | ", warnings.ToArray());
                StatusText = warnings[0];
            }

            return false;
        }

        public AssetLookupResult FindAsset(string oldId, string ipAddress)
        {
            AssetLookupResult result = new AssetLookupResult();
            string normalizedId = AssetNameClassifier.NormalizeAssetId(oldId);
            if (!String.IsNullOrEmpty(normalizedId))
            {
                AssetRecord exact;
                if (_byOldId.TryGetValue(normalizedId, out exact))
                {
                    result.Found = true;
                    result.MatchBy = "관리번호";
                    result.Record = exact;
                    return result;
                }
            }

            string trimmedIp = ipAddress == null ? String.Empty : ipAddress.Trim();
            if (IpValidator.IsValidNonZeroIPv4(trimmedIp))
            {
                List<AssetRecord> matches;
                if (_byIp.TryGetValue(trimmedIp, out matches) && matches.Count > 0)
                {
                    result.MatchBy = "IP주소";
                    if (matches.Count == 1)
                    {
                        result.Found = true;
                        result.Record = matches[0];
                    }
                    else
                    {
                        result.Found = false;
                        result.Record = null;
                        result.Candidates = matches.ToArray();
                    }

                    return result;
                }
            }

            return result;
        }

        public static Dictionary<string, AssetRecord> ParseGzipCsvStream(Stream gzipStream)
        {
            if (gzipStream == null)
            {
                throw new ArgumentNullException("gzipStream");
            }

            using (GZipStream decompressed = new GZipStream(gzipStream, CompressionMode.Decompress, true))
            {
                return ParseCsvStream(decompressed, new UTF8Encoding(false, true), null);
            }
        }

        public static Dictionary<string, AssetRecord> ParseCsvStream(Stream stream, Encoding encoding, string rawShiftHint)
        {
            if (stream == null)
            {
                throw new ArgumentNullException("stream");
            }

            using (CsvStreamReader csv = new CsvStreamReader(stream, encoding, true, true))
            {
                string[] header = csv.ReadRow();
                if (header == null || header.Length == 0)
                {
                    return new Dictionary<string, AssetRecord>(StringComparer.OrdinalIgnoreCase);
                }

                if (String.IsNullOrEmpty(rawShiftHint) || HeaderContainsOldId(header))
                {
                    return ReadCleanAssetCsv(csv, header);
                }

                Dictionary<string, AssetRecord> records = new Dictionary<string, AssetRecord>(StringComparer.OrdinalIgnoreCase);
                RawCsvParseState state = new RawCsvParseState(rawShiftHint);
                AddRawAssetRow(state, header, 1, records);

                int rowNumber = 1;
                string[] cells;
                while ((cells = csv.ReadRow()) != null)
                {
                    rowNumber++;
                    AddRawAssetRow(state, cells, rowNumber, records);
                }

                return records;
            }
        }

        public static Dictionary<string, AssetRecord> ReadCsvFile(string path, bool cleanOnly)
        {
            if (String.IsNullOrWhiteSpace(path) || !File.Exists(path))
            {
                throw new FileNotFoundException("자산 CSV 파일을 찾을 수 없습니다.", path);
            }

            string shiftHint = null;
            if (!cleanOnly)
            {
                string fileName = Path.GetFileName(path);
                shiftHint = fileName.IndexOf("야간", StringComparison.OrdinalIgnoreCase) >= 0 ? "야간" : "주간";
            }

            try
            {
                using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 16384))
                {
                    return ParseCsvStream(fs, new UTF8Encoding(false, true), shiftHint);
                }
            }
            catch (DecoderFallbackException)
            {
                using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 16384))
                {
                    return ParseCsvStream(fs, SystemNativeCommandRunner.GetKoreanNativeEncoding(), shiftHint);
                }
            }
        }

        public Dictionary<string, AssetRecord> ImportUpdateSources(IEnumerable<string> paths)
        {
            if (paths == null)
            {
                throw new ArgumentNullException("paths");
            }

            List<string> pathList = new List<string>();
            foreach (string p in paths)
            {
                if (!String.IsNullOrWhiteSpace(p))
                {
                    pathList.Add(p);
                }
            }

            if (pathList.Count == 0)
            {
                throw new ArgumentException("갱신할 원본 파일을 하나 이상 선택해 주세요.", "paths");
            }

            Dictionary<string, AssetRecord> merged;
            if (pathList.Count == 1 && String.Equals(Path.GetExtension(pathList[0]), ".xlsx", StringComparison.OrdinalIgnoreCase))
            {
                merged = ReadXlsxWorkbook(pathList[0]);
            }
            else
            {
                pathList.Sort(delegate(string a, string b)
                {
                    bool aNight = Path.GetFileName(a).IndexOf("야간", StringComparison.OrdinalIgnoreCase) >= 0;
                    bool bNight = Path.GetFileName(b).IndexOf("야간", StringComparison.OrdinalIgnoreCase) >= 0;
                    return aNight.CompareTo(bNight);
                });

                merged = new Dictionary<string, AssetRecord>(StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < pathList.Count; i++)
                {
                    string file = pathList[i];
                    if (!String.Equals(Path.GetExtension(file), ".csv", StringComparison.OrdinalIgnoreCase))
                    {
                        throw new InvalidOperationException("XLSX 한 개 또는 CSV 파일을 선택해 주세요.");
                    }

                    if (Path.GetFileName(file).IndexOf("사용안함", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        continue;
                    }

                    Dictionary<string, AssetRecord> single = ReadCsvFile(file, false);
                    if (single.Count == 0)
                    {
                        throw new InvalidDataException(String.Format("CSV에 유효한 자산 행이 없습니다. ({0})", Path.GetFileName(file)));
                    }

                    foreach (AssetRecord rec in single.Values)
                    {
                        MergeRecord(merged, rec);
                    }
                }
            }

            if (merged.Count == 0)
            {
                throw new InvalidDataException("선택한 파일에 유효한 자산 행이 없습니다.");
            }

            return merged;
        }

        public AssetDbUpdateResult UpdateDatabase(IEnumerable<string> sourcePaths, string targetDirectory)
        {
            Dictionary<string, AssetRecord> records = ImportUpdateSources(sourcePaths);
            string destinationDir = !String.IsNullOrWhiteSpace(targetDirectory)
                ? targetDirectory
                : _localAppDataDirectory;

            if (String.IsNullOrWhiteSpace(destinationDir))
            {
                throw new InvalidOperationException("DB를 저장할 로컬 경로를 확인할 수 없습니다.");
            }

            string targetPath = Path.Combine(Path.GetFullPath(destinationDir), CanonicalCsvFileName);
            if (!_fixedDiskValidator.IsFixedLocalPath(targetPath))
            {
                throw new InvalidOperationException("자산 DB 갱신본은 고정 로컬 디스크에만 저장할 수 있습니다 (USB/네트워크 경로 쓰기 금지).");
            }

            string csvContent = SerializeCanonicalCsv(records);
            StoragePathGuard.WriteTextFileAtomically(targetPath, csvContent, new UTF8Encoding(false));

            SetIndex(records);
            SourceKind = AssetDbSourceKind.UpdatedLocalCsv;
            SourcePath = targetPath;
            StatusText = String.Format("로컬 DB 갱신됨 (총 {0}대 / 교체매칭 {1}건)", TotalCount, MappedCount);

            AssetDbUpdateResult updateResult = new AssetDbUpdateResult();
            updateResult.SavedPath = targetPath;
            updateResult.TotalRecords = TotalCount;
            updateResult.MappedRecords = MappedCount;
            updateResult.StatusText = StatusText;
            return updateResult;
        }

        public static string SerializeCanonicalCsv(Dictionary<string, AssetRecord> records)
        {
            List<AssetRecord> ordered = new List<AssetRecord>(records.Values);
            ordered.Sort(delegate(AssetRecord a, AssetRecord b)
            {
                return StringComparer.OrdinalIgnoreCase.Compare(a.OldID, b.OldID);
            });

            StringBuilder sb = new StringBuilder(ordered.Count * 72 + 128);
            sb.Append(CanonicalCsvHeader).Append("\r\n");

            for (int i = 0; i < ordered.Count; i++)
            {
                AssetRecord r = ordered[i];
                AppendCsvCell(sb, r.OldID);
                sb.Append(',');
                AppendCsvCell(sb, r.NewID);
                sb.Append(',');
                AppendCsvCell(sb, r.ReissuedFlag ? "Y" : String.Empty);
                sb.Append(',');
                AppendCsvCell(sb, r.WorkType);
                sb.Append(',');
                AppendCsvCell(sb, r.Shift);
                sb.Append(',');
                AppendCsvCell(sb, r.Dept);
                sb.Append(',');
                AppendCsvCell(sb, r.Location);
                sb.Append(',');
                AppendCsvCell(sb, r.DB_IP);
                sb.Append("\r\n");
            }

            return sb.ToString();
        }

        private bool TryLoadCleanCsvFile(string path, AssetDbSourceKind kind, string label, out string errorMessage)
        {
            errorMessage = String.Empty;
            try
            {
                Dictionary<string, AssetRecord> records = ReadCsvFile(path, true);
                if (records.Count == 0)
                {
                    throw new InvalidDataException("자산 레코드가 없습니다.");
                }

                SetIndex(records);
                SourceKind = kind;
                SourcePath = path;
                StatusText = String.Format("{0} 연결됨 (총 {1}대 / 교체매칭 {2}건)", label, TotalCount, MappedCount);
                return true;
            }
            catch (Exception ex)
            {
                errorMessage = String.Format("{0} 로드 오류 ({1}): {2}", label, Path.GetFileName(path), ex.Message);
                return false;
            }
        }

        private void SetIndex(Dictionary<string, AssetRecord> records)
        {
            List<AssetRecord> sorted = new List<AssetRecord>(records.Values);
            sorted.Sort(delegate(AssetRecord a, AssetRecord b)
            {
                return StringComparer.OrdinalIgnoreCase.Compare(a.OldID, b.OldID);
            });

            Dictionary<string, List<AssetRecord>> byIp = new Dictionary<string, List<AssetRecord>>(StringComparer.Ordinal);
            int mapped = 0;
            for (int i = 0; i < sorted.Count; i++)
            {
                AssetRecord record = sorted[i];
                if (!String.IsNullOrEmpty(record.NewID))
                {
                    mapped++;
                }

                if (!String.IsNullOrEmpty(record.DB_IP))
                {
                    List<AssetRecord> bucket;
                    if (!byIp.TryGetValue(record.DB_IP, out bucket))
                    {
                        bucket = new List<AssetRecord>();
                        byIp[record.DB_IP] = bucket;
                    }

                    bucket.Add(record);
                }
            }

            _byOldId = new Dictionary<string, AssetRecord>(records, StringComparer.OrdinalIgnoreCase);
            _byIp = byIp;
            _records = sorted.ToArray();
            MappedCount = mapped;
        }

        private static bool HeaderContainsOldId(string[] header)
        {
            for (int i = 0; i < header.Length; i++)
            {
                if (String.Equals((header[i] ?? String.Empty).Trim(), "OldID", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        private static Dictionary<string, AssetRecord> ReadCleanAssetCsv(CsvStreamReader csv, string[] header)
        {
            bool canonical = header.Length == 8 &&
                String.Equals(String.Join(",", TrimAll(header)), CanonicalCsvHeader, StringComparison.OrdinalIgnoreCase);

            Dictionary<string, List<int>> columns = new Dictionary<string, List<int>>(StringComparer.OrdinalIgnoreCase);
            string[] knownFields = new string[] { "OldID", "NewID", "ReissuedFlag", "WorkType", "Shift", "Dept", "Location", "DB_IP" };
            HashSet<string> allowedSet = new HashSet<string>(knownFields, StringComparer.OrdinalIgnoreCase);

            for (int i = 0; i < header.Length; i++)
            {
                string col = (header[i] ?? String.Empty).Trim();
                if (!allowedSet.Contains(col))
                {
                    continue;
                }

                List<int> indices;
                if (!columns.TryGetValue(col, out indices))
                {
                    indices = new List<int>();
                    columns[col] = indices;
                }

                indices.Add(i);
            }

            if (!columns.ContainsKey("OldID"))
            {
                throw new InvalidDataException("Asan_AssetDB CSV 헤더에 OldID 열이 없습니다.");
            }

            Dictionary<string, AssetRecord> records = new Dictionary<string, AssetRecord>(StringComparer.OrdinalIgnoreCase);
            string[] cells;
            while ((cells = csv.ReadRow()) != null)
            {
                AssetRecord record = null;
                if (canonical && cells.Length == 8)
                {
                    string oldRaw = (cells[0] ?? String.Empty).Trim().ToUpperInvariant();
                    if (oldRaw.StartsWith("#", StringComparison.Ordinal) && CellErrorRegex.IsMatch(oldRaw))
                    {
                        continue;
                    }

                    string oldId = oldRaw.TrimEnd('_');
                    if (String.IsNullOrEmpty(oldId))
                    {
                        continue;
                    }

                    string newRaw = (cells[1] ?? String.Empty).Trim().ToUpperInvariant();
                    if (!AssetNameClassifier.RawAssetRegex.IsMatch(newRaw))
                    {
                        newRaw = String.Empty;
                    }

                    string reissuedCell = (cells[2] ?? String.Empty).Trim();
                    string work = CleanCellText(cells[3]);
                    string shift = CleanCellText(cells[4]);
                    string dept = CleanCellText(cells[5]);
                    string location = CleanCellText(cells[6]);
                    string ip = (cells[7] ?? String.Empty).Trim();
                    if (!IpValidator.IsValidIPv4(ip))
                    {
                        ip = String.Empty;
                    }

                    record = new AssetRecord();
                    record.OldID = oldId;
                    record.NewID = newRaw.TrimEnd('_');
                    record.ReissuedFlag = String.Equals(reissuedCell, "Y", StringComparison.OrdinalIgnoreCase) || newRaw.EndsWith("_", StringComparison.Ordinal);
                    record.WorkType = work;
                    record.Shift = shift;
                    record.Dept = dept;
                    record.Location = location;
                    record.DB_IP = ip;
                }
                else
                {
                    Dictionary<string, string> rowMap = ExtractRowValues(columns, cells, false);
                    string oldVal = GetDictValue(rowMap, "OldID");
                    if (String.IsNullOrEmpty(oldVal) || String.IsNullOrEmpty(oldVal.TrimEnd('_')))
                    {
                        continue;
                    }

                    record = CreateRecord(
                        oldVal,
                        GetDictValue(rowMap, "NewID"),
                        String.Equals(GetDictValue(rowMap, "ReissuedFlag"), "Y", StringComparison.OrdinalIgnoreCase),
                        GetDictValue(rowMap, "WorkType"),
                        GetDictValue(rowMap, "Shift"),
                        GetDictValue(rowMap, "Dept"),
                        GetDictValue(rowMap, "Location"),
                        GetDictValue(rowMap, "DB_IP"));
                }

                MergeRecord(records, record);
            }

            return records;
        }

        private static AssetRecord CreateRecord(
            string oldId,
            string newId,
            bool reissued,
            string workType,
            string shift,
            string dept,
            string location,
            string ipAddress)
        {
            string rawNew = (newId ?? String.Empty).Trim().ToUpperInvariant();
            if (!AssetNameClassifier.RawAssetRegex.IsMatch(rawNew))
            {
                rawNew = String.Empty;
            }

            string ip = (ipAddress ?? String.Empty).Trim();
            if (!IpValidator.IsValidIPv4(ip))
            {
                ip = String.Empty;
            }

            AssetRecord rec = new AssetRecord();
            rec.OldID = (oldId ?? String.Empty).Trim().ToUpperInvariant().TrimEnd('_');
            rec.NewID = rawNew.TrimEnd('_');
            rec.ReissuedFlag = reissued || rawNew.EndsWith("_", StringComparison.Ordinal);
            rec.WorkType = (workType ?? String.Empty).Trim();
            rec.Shift = (shift ?? String.Empty).Trim();
            rec.Dept = (dept ?? String.Empty).Trim();
            rec.Location = (location ?? String.Empty).Trim();
            rec.DB_IP = ip;
            return rec;
        }

        public static void MergeRecord(Dictionary<string, AssetRecord> records, AssetRecord incoming)
        {
            if (incoming == null || String.IsNullOrEmpty(incoming.OldID))
            {
                return;
            }

            AssetRecord existing;
            if (!records.TryGetValue(incoming.OldID, out existing))
            {
                records[incoming.OldID] = incoming;
                return;
            }

            if (String.IsNullOrEmpty(existing.NewID) && !String.IsNullOrEmpty(incoming.NewID))
            {
                existing.NewID = incoming.NewID;
                existing.ReissuedFlag = incoming.ReissuedFlag;
            }
            else if (String.Equals(existing.NewID, incoming.NewID, StringComparison.OrdinalIgnoreCase) && incoming.ReissuedFlag)
            {
                existing.ReissuedFlag = true;
            }

            if (String.IsNullOrEmpty(existing.WorkType)) existing.WorkType = incoming.WorkType;
            if (String.IsNullOrEmpty(existing.Shift)) existing.Shift = incoming.Shift;
            if (String.IsNullOrEmpty(existing.Dept)) existing.Dept = incoming.Dept;
            if (String.IsNullOrEmpty(existing.Location)) existing.Location = incoming.Location;
            if (String.IsNullOrEmpty(existing.DB_IP)) existing.DB_IP = incoming.DB_IP;
        }

        private static string CleanCellText(string raw)
        {
            if (String.IsNullOrWhiteSpace(raw))
            {
                return String.Empty;
            }

            string trimmed = raw.Trim();
            if (trimmed.StartsWith("#", StringComparison.Ordinal) && CellErrorRegex.IsMatch(trimmed))
            {
                return String.Empty;
            }

            return trimmed;
        }

        private static Dictionary<string, string> ExtractRowValues(
            Dictionary<string, List<int>> columns,
            string[] cells,
            bool rawMode)
        {
            Dictionary<string, string> values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (KeyValuePair<string, List<int>> pair in columns)
            {
                string key = pair.Key;
                List<int> indices = pair.Value;
                for (int i = 0; i < indices.Count; i++)
                {
                    int idx = indices[i];
                    if (idx < 0 || idx >= cells.Length)
                    {
                        continue;
                    }

                    string value = CleanCellText(cells[idx]);
                    if (String.IsNullOrEmpty(value))
                    {
                        continue;
                    }

                    if ((String.Equals(key, "NewID", StringComparison.OrdinalIgnoreCase) ||
                         String.Equals(key, "AuxNew", StringComparison.OrdinalIgnoreCase)) &&
                        !AssetNameClassifier.RawAssetRegex.IsMatch(value.ToUpperInvariant()))
                    {
                        continue;
                    }

                    if (rawMode &&
                        String.Equals(key, "OldID", StringComparison.OrdinalIgnoreCase) &&
                        !AssetNameClassifier.OldAssetRegex.IsMatch(value.ToUpperInvariant().TrimEnd('_')))
                    {
                        continue;
                    }

                    if (String.Equals(key, "DB_IP", StringComparison.OrdinalIgnoreCase) &&
                        !IpValidator.IsValidIPv4(value))
                    {
                        continue;
                    }

                    values[key] = value;
                    break;
                }
            }

            return values;
        }

        private sealed class RawCsvParseState
        {
            public Dictionary<string, List<int>> Columns;
            public HashSet<int> TrackedIndices;
            public string[] PreviousRowCells;
            public int PreviousRowNumber;
            public int HeaderRowNumber;
            public bool Started;
            public string Shift;

            public RawCsvParseState(string shift)
            {
                Columns = new Dictionary<string, List<int>>(StringComparer.OrdinalIgnoreCase);
                TrackedIndices = new HashSet<int>();
                PreviousRowCells = new string[0];
                Shift = shift ?? String.Empty;
            }
        }

        private static Dictionary<string, List<int>> BuildRawAssetColumnMap(string[] upper, string[] lower)
        {
            Dictionary<string, List<int>> columns = new Dictionary<string, List<int>>(StringComparer.OrdinalIgnoreCase);
            int upperLen = upper != null ? upper.Length : 0;
            int lowerLen = lower != null ? lower.Length : 0;
            int maxLen = Math.Max(upperLen, lowerLen);
            string group = String.Empty;

            for (int i = 0; i < maxLen; i++)
            {
                string top = i < upperLen ? CompactHeaderLabel(upper[i]) : String.Empty;
                string bottom = i < lowerLen ? CompactHeaderLabel(lower[i]) : String.Empty;

                if (!String.IsNullOrEmpty(top) && !top.StartsWith("Unnamed:", StringComparison.OrdinalIgnoreCase))
                {
                    group = top;
                }

                string label = (!String.IsNullOrEmpty(bottom) && !bottom.StartsWith("Unnamed:", StringComparison.OrdinalIgnoreCase))
                    ? bottom
                    : top;

                if (group.IndexOf("교체작업필요사항", StringComparison.OrdinalIgnoreCase) >= 0 &&
                    (String.Equals(bottom, "관리번호", StringComparison.OrdinalIgnoreCase) ||
                     String.Equals(bottom, "신규관리번호", StringComparison.OrdinalIgnoreCase)))
                {
                    label = "교체작업필요사항/신규관리번호";
                }
                else if (String.Equals(top, "관리번호", StringComparison.OrdinalIgnoreCase) &&
                         (String.Equals(bottom, "기존", StringComparison.OrdinalIgnoreCase) ||
                          String.Equals(bottom, "구", StringComparison.OrdinalIgnoreCase) ||
                          String.Equals(bottom, "신규", StringComparison.OrdinalIgnoreCase)))
                {
                    label = bottom + top;
                }
                else if (String.Equals(top, "신규관리번호", StringComparison.OrdinalIgnoreCase) &&
                         String.Equals(bottom, "관리번호", StringComparison.OrdinalIgnoreCase))
                {
                    label = top;
                }

                string field = MatchRawColumnField(label);
                if (!String.IsNullOrEmpty(field))
                {
                    List<int> list;
                    if (!columns.TryGetValue(field, out list))
                    {
                        list = new List<int>();
                        columns[field] = list;
                    }

                    list.Add(i);
                }
            }

            return columns;
        }

        private static string MatchRawColumnField(string label)
        {
            if (String.IsNullOrEmpty(label)) return null;
            if (String.Equals(label, "교체작업필요사항/신규관리번호", StringComparison.OrdinalIgnoreCase)) return "AuxNew";
            if (String.Equals(label, "신규관리번호", StringComparison.OrdinalIgnoreCase)) return "NewID";
            if (Regex.IsMatch(label, @"^(?:기존|구|전산비품)?관리번호$", RegexOptions.IgnoreCase)) return "OldID";
            if (Regex.IsMatch(label, @"^(?:IP(?:주소)?|DB_IP)$", RegexOptions.IgnoreCase)) return "DB_IP";
            if (Regex.IsMatch(label, @"^(?:PC교체)(?:여부|\(Y/N\))?$", RegexOptions.IgnoreCase)) return "Replace";
            if (Regex.IsMatch(label, @"^(?:OS업그레이드)(?:여부|\(Y/N\))?$", RegexOptions.IgnoreCase)) return "Upgrade";
            if (Regex.IsMatch(label, @"^사용부서(?:\(소\))?$", RegexOptions.IgnoreCase)) return "Dept";
            if (String.Equals(label, "설치장소", StringComparison.OrdinalIgnoreCase)) return "Location";
            return null;
        }

        private static void AddRawAssetRow(
            RawCsvParseState state,
            string[] cells,
            int rowNumber,
            Dictionary<string, AssetRecord> records)
        {
            Dictionary<string, string> values = ExtractRowValues(state.Columns, cells, true);
            string oldCandidate = GetDictValue(values, "OldID").ToUpperInvariant().TrimEnd('_');
            if (!AssetNameClassifier.OldAssetRegex.IsMatch(oldCandidate))
            {
                if (state.Started || rowNumber > 5)
                {
                    return;
                }

                Dictionary<string, List<int>> lower = BuildRawAssetColumnMap(null, cells);
                bool hasOwnIdHeader = lower.ContainsKey("OldID");
                bool continuesHeader = state.HeaderRowNumber == (rowNumber - 1) && lower.Count > 0;
                if (hasOwnIdHeader || continuesHeader)
                {
                    string[] upper = state.PreviousRowNumber == (rowNumber - 1) ? state.PreviousRowCells : null;
                    Dictionary<string, List<int>> detected = upper != null
                        ? BuildRawAssetColumnMap(upper, cells)
                        : lower;

                    if (detected.ContainsKey("OldID"))
                    {
                        state.Columns = detected;
                        state.TrackedIndices.Clear();
                        foreach (List<int> colList in detected.Values)
                        {
                            for (int i = 0; i < colList.Count; i++)
                            {
                                state.TrackedIndices.Add(colList[i]);
                            }
                        }

                        state.HeaderRowNumber = rowNumber;
                    }
                }

                state.PreviousRowCells = cells;
                state.PreviousRowNumber = rowNumber;
                return;
            }

            state.Started = true;
            string newVal = GetDictValue(values, "NewID");
            if (String.IsNullOrEmpty(newVal))
            {
                newVal = GetDictValue(values, "AuxNew");
            }

            string workType = String.Empty;
            if (String.Equals(GetDictValue(values, "Replace"), "Y", StringComparison.OrdinalIgnoreCase))
            {
                workType = "교체";
            }
            else if (String.Equals(GetDictValue(values, "Upgrade"), "Y", StringComparison.OrdinalIgnoreCase))
            {
                workType = "업그레이드";
            }

            AssetRecord rec = CreateRecord(
                oldCandidate,
                newVal,
                false,
                workType,
                state.Shift,
                GetDictValue(values, "Dept"),
                GetDictValue(values, "Location"),
                GetDictValue(values, "DB_IP"));

            MergeRecord(records, rec);
        }

        private static Dictionary<string, AssetRecord> ReadXlsxWorkbook(string path)
        {
            using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (ZipArchive zip = new ZipArchive(fs, ZipArchiveMode.Read, true))
            {
                Dictionary<string, string> relParts = ReadXlsxRelationships(zip);
                List<string> sharedStrings = new List<string>();
                string sharedPath;
                if (relParts.TryGetValue("SharedStrings", out sharedPath) && !String.IsNullOrEmpty(sharedPath))
                {
                    using (XmlReader ssReader = OpenZipXml(zip, sharedPath))
                    {
                        while (ssReader.Read())
                        {
                            if (ssReader.NodeType == XmlNodeType.Element && String.Equals(ssReader.LocalName, "si", StringComparison.Ordinal))
                            {
                                sharedStrings.Add(ReadXmlSubtreeText(ssReader, "t"));
                            }
                        }
                    }
                }

                List<XlsxSheetInfo> sheets = new List<XlsxSheetInfo>();
                using (XmlReader wbReader = OpenZipXml(zip, "xl/workbook.xml"))
                {
                    while (wbReader.Read())
                    {
                        if (wbReader.NodeType != XmlNodeType.Element || !String.Equals(wbReader.LocalName, "sheet", StringComparison.Ordinal))
                        {
                            continue;
                        }

                        string name = wbReader.GetAttribute("name") ?? String.Empty;
                        string shift = DetectSheetShift(name);
                        if (String.IsNullOrEmpty(shift))
                        {
                            continue;
                        }

                        string relId = wbReader.GetAttribute("id", "http://schemas.openxmlformats.org/officeDocument/2006/relationships");
                        if (String.IsNullOrEmpty(relId))
                        {
                            relId = wbReader.GetAttribute("id", "http://purl.oclc.org/ooxml/officeDocument/relationships");
                        }

                        string entryPath;
                        if (String.IsNullOrEmpty(relId) || !relParts.TryGetValue(relId, out entryPath))
                        {
                            throw new InvalidDataException("작업대상목록 시트의 경로를 찾을 수 없습니다.");
                        }

                        XlsxSheetInfo info = new XlsxSheetInfo();
                        info.Name = name;
                        info.EntryPath = entryPath;
                        info.Shift = shift;
                        sheets.Add(info);
                    }
                }

                Dictionary<string, AssetRecord> merged = new Dictionary<string, AssetRecord>(StringComparer.OrdinalIgnoreCase);
                List<XlsxSheetInfo> selected = SelectPreferredWorkbookSheets(sheets);
                for (int i = 0; i < selected.Count; i++)
                {
                    Dictionary<string, AssetRecord> sheetRecords = new Dictionary<string, AssetRecord>(StringComparer.OrdinalIgnoreCase);
                    ReadXlsxSheet(zip, selected[i].EntryPath, selected[i].Shift, sharedStrings, sheetRecords);
                    foreach (AssetRecord rec in sheetRecords.Values)
                    {
                        MergeRecord(merged, rec);
                    }
                }

                return merged;
            }
        }

        private sealed class XlsxSheetInfo
        {
            public string Name;
            public string EntryPath;
            public string Shift;
        }

        private static string DetectSheetShift(string sheetName)
        {
            string compact = WhitespaceRegex.Replace(sheetName ?? String.Empty, String.Empty);
            if (Regex.IsMatch(compact, @"사용안함|상세일정|현황|^N[0-3](?:$|[^0-9])"))
            {
                return null;
            }

            Match match = Regex.Match(compact, @"^작업대상목록(?:\([^)]*\))?(주간|야간)$|^(주간|야간).*작업대상목록");
            if (!match.Success)
            {
                return null;
            }

            return !String.IsNullOrEmpty(match.Groups[1].Value) ? match.Groups[1].Value : match.Groups[2].Value;
        }

        private static List<XlsxSheetInfo> SelectPreferredWorkbookSheets(List<XlsxSheetInfo> sheets)
        {
            List<XlsxSheetInfo> chosen = new List<XlsxSheetInfo>();
            string[] shifts = new string[] { "주간", "야간" };
            for (int s = 0; s < shifts.Length; s++)
            {
                string shift = shifts[s];
                List<XlsxSheetInfo> matching = new List<XlsxSheetInfo>();
                List<XlsxSheetInfo> preferred = new List<XlsxSheetInfo>();
                string preferredLabel = "작업대상목록(행삽입,줄바꿈금지)" + shift;

                for (int i = 0; i < sheets.Count; i++)
                {
                    if (!String.Equals(sheets[i].Shift, shift, StringComparison.Ordinal))
                    {
                        continue;
                    }

                    matching.Add(sheets[i]);
                    string compact = WhitespaceRegex.Replace(sheets[i].Name, String.Empty);
                    if (String.Equals(compact, preferredLabel, StringComparison.Ordinal))
                    {
                        preferred.Add(sheets[i]);
                    }
                }

                chosen.AddRange(preferred.Count > 0 ? preferred : matching);
            }

            return chosen;
        }

        private static void ReadXlsxSheet(
            ZipArchive zip,
            string entryPath,
            string shift,
            List<string> sharedStrings,
            Dictionary<string, AssetRecord> records)
        {
            RawCsvParseState state = new RawCsvParseState(shift);
            List<string> cells = new List<string>(64);
            int rowNumber = 0;

            using (XmlReader reader = OpenZipXml(zip, entryPath))
            {
                while (reader.Read())
                {
                    if (reader.NodeType != XmlNodeType.Element || !String.Equals(reader.LocalName, "row", StringComparison.Ordinal))
                    {
                        continue;
                    }

                    int parsedRow;
                    if (Int32.TryParse(reader.GetAttribute("r"), out parsedRow))
                    {
                        rowNumber = parsedRow;
                    }
                    else
                    {
                        rowNumber++;
                    }

                    if (rowNumber > 5 && state.Columns.Count == 0)
                    {
                        break;
                    }

                    cells.Clear();
                    using (XmlReader row = reader.ReadSubtree())
                    {
                        while (row.Read())
                        {
                            if (row.NodeType != XmlNodeType.Element || row.Depth != 1 || !String.Equals(row.LocalName, "c", StringComparison.Ordinal))
                            {
                                continue;
                            }

                            string cellRef = row.GetAttribute("r") ?? String.Empty;
                            int index = cells.Count;
                            Match refMatch = ExcelCellRefRegex.Match(cellRef);
                            if (refMatch.Success)
                            {
                                index = 0;
                                string letters = refMatch.Groups[1].Value;
                                for (int c = 0; c < letters.Length; c++)
                                {
                                    index = 26 * index + ((int)letters[c] - 64);
                                }

                                index--;
                            }

                            if (index >= 16384)
                            {
                                throw new InvalidDataException("엑셀 열 번호가 허용 범위를 벗어났습니다.");
                            }

                            while (cells.Count <= index)
                            {
                                cells.Add(String.Empty);
                            }

                            if (row.IsEmptyElement || (state.Started && !state.TrackedIndices.Contains(index)))
                            {
                                continue;
                            }

                            string cellType = row.GetAttribute("t") ?? String.Empty;
                            if (String.Equals(cellType, "e", StringComparison.Ordinal))
                            {
                                continue;
                            }

                            string targetElement = String.Equals(cellType, "inlineStr", StringComparison.Ordinal) ? "t" : "v";
                            string value = ReadXmlSubtreeText(row, targetElement);
                            if (String.Equals(cellType, "s", StringComparison.Ordinal))
                            {
                                int slot;
                                if (!Int32.TryParse(value, out slot) || slot < 0 || slot >= sharedStrings.Count)
                                {
                                    throw new InvalidDataException("엑셀 공유 문자열을 읽을 수 없습니다.");
                                }

                                value = sharedStrings[slot];
                            }

                            cells[index] = value;
                        }
                    }

                    if (cells.Count > 0)
                    {
                        AddRawAssetRow(state, cells.ToArray(), rowNumber, records);
                    }
                }
            }
        }

        private static Dictionary<string, string> ReadXlsxRelationships(ZipArchive zip)
        {
            Dictionary<string, string> parts = new Dictionary<string, string>(StringComparer.Ordinal);
            Uri baseUri = new Uri("https://xlsx.invalid/xl/workbook.xml");

            using (XmlReader reader = OpenZipXml(zip, "xl/_rels/workbook.xml.rels"))
            {
                while (reader.Read())
                {
                    if (reader.NodeType != XmlNodeType.Element || !String.Equals(reader.LocalName, "Relationship", StringComparison.Ordinal))
                    {
                        continue;
                    }

                    string target = reader.GetAttribute("Target");
                    if (String.IsNullOrEmpty(target) || String.Equals(reader.GetAttribute("TargetMode"), "External", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    Uri resolved = new Uri(baseUri, target);
                    if (!String.Equals(resolved.Scheme, baseUri.Scheme, StringComparison.OrdinalIgnoreCase) ||
                        !String.Equals(resolved.Host, baseUri.Host, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    string part = Uri.UnescapeDataString(resolved.AbsolutePath.TrimStart('/'));
                    string id = reader.GetAttribute("Id");
                    if (!String.IsNullOrEmpty(id))
                    {
                        parts[id] = part;
                    }

                    string relType = reader.GetAttribute("Type") ?? String.Empty;
                    if (relType.EndsWith("/sharedStrings", StringComparison.OrdinalIgnoreCase))
                    {
                        parts["SharedStrings"] = part;
                    }
                }
            }

            return parts;
        }

        private static XmlReader OpenZipXml(ZipArchive zip, string entryPath)
        {
            ZipArchiveEntry entry = zip.GetEntry(entryPath);
            if (entry == null)
            {
                throw new InvalidDataException(String.Format("엑셀 구성 파일이 없습니다. ({0})", entryPath));
            }

            XmlReaderSettings settings = new XmlReaderSettings();
            settings.CloseInput = true;
            settings.DtdProcessing = DtdProcessing.Prohibit;

            Stream stream = entry.Open();
            try
            {
                return XmlReader.Create(stream, settings);
            }
            catch
            {
                stream.Dispose();
                throw;
            }
        }

        private static string ReadXmlSubtreeText(XmlReader reader, string elementName)
        {
            StringBuilder sb = new StringBuilder();
            using (XmlReader sub = reader.ReadSubtree())
            {
                int phoneticDepth = -1;
                while (sub.Read())
                {
                    if (sub.Depth <= phoneticDepth)
                    {
                        phoneticDepth = -1;
                    }

                    if (sub.NodeType != XmlNodeType.Element)
                    {
                        continue;
                    }

                    if (String.Equals(sub.LocalName, "rPh", StringComparison.Ordinal) && !sub.IsEmptyElement)
                    {
                        phoneticDepth = sub.Depth;
                    }

                    if (phoneticDepth < 0 && String.Equals(sub.LocalName, elementName, StringComparison.Ordinal))
                    {
                        sb.Append(sub.ReadString());
                    }
                }
            }

            return sb.ToString();
        }

        private static Stream OpenAssemblyEmbeddedAssetDbStream()
        {
            Assembly asm = typeof(AssetDbService).Assembly;
            return asm.GetManifestResourceStream(EmbeddedResourceLogicalName);
        }

        private static string[] GetDefaultFallbackDirectories()
        {
            List<string> dirs = new List<string>();
            string desktop = Environment.GetFolderPath(Environment.SpecialFolder.Desktop);
            string commonDesktop = Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory);
            if (!String.IsNullOrWhiteSpace(desktop)) dirs.Add(desktop);
            if (!String.IsNullOrWhiteSpace(commonDesktop)) dirs.Add(commonDesktop);
            dirs.Add(@"C:\");
            dirs.Add(@"D:\");
            return dirs.ToArray();
        }

        private static string CompactHeaderLabel(string raw)
        {
            if (String.IsNullOrWhiteSpace(raw))
            {
                return String.Empty;
            }

            return WhitespaceRegex.Replace(raw.Trim(), String.Empty);
        }

        private static string[] TrimAll(string[] values)
        {
            string[] result = new string[values.Length];
            for (int i = 0; i < values.Length; i++)
            {
                result[i] = (values[i] ?? String.Empty).Trim();
            }

            return result;
        }

        private static string GetDictValue(Dictionary<string, string> dict, string key)
        {
            string val;
            return dict.TryGetValue(key, out val) && val != null ? val : String.Empty;
        }

        private static void AppendCsvCell(StringBuilder sb, string value)
        {
            string text = value ?? String.Empty;
            bool needsQuotes = text.IndexOf(',') >= 0 || text.IndexOf('"') >= 0 || text.IndexOf('\r') >= 0 || text.IndexOf('\n') >= 0;
            if (!needsQuotes)
            {
                sb.Append(text);
                return;
            }

            sb.Append('"');
            for (int i = 0; i < text.Length; i++)
            {
                if (text[i] == '"')
                {
                    sb.Append("\"\"");
                }
                else
                {
                    sb.Append(text[i]);
                }
            }

            sb.Append('"');
        }

        private static string NormalizeDir(string dir)
        {
            if (String.IsNullOrWhiteSpace(dir)) return String.Empty;
            try
            {
                return Path.GetFullPath(dir).TrimEnd('\\');
            }
            catch
            {
                return dir.Trim().TrimEnd('\\');
            }
        }

        private static bool PathsEqual(string dirA, string dirB)
        {
            if (String.IsNullOrWhiteSpace(dirA) || String.IsNullOrWhiteSpace(dirB))
            {
                return false;
            }

            return String.Equals(NormalizeDir(dirA), NormalizeDir(dirB), StringComparison.OrdinalIgnoreCase);
        }
    }
}
