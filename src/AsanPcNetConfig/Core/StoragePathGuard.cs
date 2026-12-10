using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace AsanPcNetConfig.Core
{
    public interface IFixedDiskValidator
    {
        bool IsFixedLocalPath(string path);
    }

    public sealed class DefaultFixedDiskValidator : IFixedDiskValidator
    {
        public static readonly DefaultFixedDiskValidator Instance = new DefaultFixedDiskValidator();

        public bool IsFixedLocalPath(string path)
        {
            return StoragePathGuard.IsFixedLocalPath(path);
        }
    }

    public static class StoragePathGuard
    {
        private static readonly HashSet<int> AllowedStorageBuses = new HashSet<int>
        {
            1,  // Scsi
            2,  // Atapi
            3,  // Ata
            8,  // Raid
            10, // Sas
            11, // Sata
            17, // Nvme
            18, // Scm
            19  // Ufs
        };

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern SafeFileHandle CreateFile(
            string lpFileName,
            uint dwDesiredAccess,
            uint dwShareMode,
            IntPtr lpSecurityAttributes,
            uint dwCreationDisposition,
            uint dwFlagsAndAttributes,
            IntPtr hTemplateFile);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool DeviceIoControl(
            SafeFileHandle hDevice,
            uint dwIoControlCode,
            byte[] lpInBuffer,
            int nInBufferSize,
            [Out] byte[] lpOutBuffer,
            int nOutBufferSize,
            out int lpBytesReturned,
            IntPtr lpOverlapped);

        public static int QueryVolumeStorageBusType(string rootPath)
        {
            if (String.IsNullOrWhiteSpace(rootPath))
            {
                return 0;
            }

            const uint ioctlStorageQueryProperty = 0x002D1400;
            const int busTypeOffset = 28;
            string trimmedRoot = rootPath.TrimEnd('\\');
            string volumeDevice = @"\\.\" + trimmedRoot;
            byte[] query = new byte[12];
            byte[] descriptor = new byte[4096];

            try
            {
                using (SafeFileHandle handle = CreateFile(volumeDevice, 0, 7, IntPtr.Zero, 3, 0, IntPtr.Zero))
                {
                    if (handle == null || handle.IsInvalid)
                    {
                        return 0;
                    }

                    int returned;
                    if (!DeviceIoControl(
                            handle,
                            ioctlStorageQueryProperty,
                            query,
                            query.Length,
                            descriptor,
                            descriptor.Length,
                            out returned,
                            IntPtr.Zero) ||
                        returned < busTypeOffset + 4)
                    {
                        return 0;
                    }

                    return BitConverter.ToInt32(descriptor, busTypeOffset);
                }
            }
            catch
            {
                return 0;
            }
        }

        public static bool IsFixedLocalPath(string path)
        {
            if (String.IsNullOrWhiteSpace(path) || path.Length < 3)
            {
                return false;
            }

            char driveLetter = path[0];
            if (!((driveLetter >= 'A' && driveLetter <= 'Z') || (driveLetter >= 'a' && driveLetter <= 'z')) ||
                path[1] != ':' || (path[2] != '\\' && path[2] != '/'))
            {
                return false;
            }

            try
            {
                string fullPath = Path.GetFullPath(path);
                string root = Path.GetPathRoot(fullPath);
                if (String.IsNullOrWhiteSpace(root) || root.StartsWith(@"\\", StringComparison.Ordinal))
                {
                    return false;
                }

                DriveInfo drive = new DriveInfo(root);
                if (drive.DriveType != DriveType.Fixed)
                {
                    return false;
                }

                int busType = QueryVolumeStorageBusType(root);
                if (!AllowedStorageBuses.Contains(busType))
                {
                    return false;
                }

                string cursor = fullPath;
                while (!String.IsNullOrEmpty(cursor))
                {
                    try
                    {
                        if (File.Exists(cursor) || Directory.Exists(cursor))
                        {
                            FileAttributes attrs = File.GetAttributes(cursor);
                            if ((attrs & FileAttributes.ReparsePoint) != 0)
                            {
                                return false;
                            }
                        }
                    }
                    catch (FileNotFoundException)
                    {
                    }
                    catch (DirectoryNotFoundException)
                    {
                    }

                    string parent = Path.GetDirectoryName(cursor);
                    if (String.Equals(parent, cursor, StringComparison.OrdinalIgnoreCase))
                    {
                        break;
                    }

                    cursor = parent;
                }

                return true;
            }
            catch
            {
                return false;
            }
        }

        public static bool HasReparsePoint(FileSystemInfo info)
        {
            if (info == null)
            {
                return false;
            }

            try
            {
                return (info.Attributes & FileAttributes.ReparsePoint) != 0;
            }
            catch
            {
                return false;
            }
        }

        public static string SanitizeFileNameToken(string raw, string fallback)
        {
            string defaultToken = String.IsNullOrWhiteSpace(fallback) ? "UNKNOWN" : fallback.Trim();
            if (String.IsNullOrWhiteSpace(raw))
            {
                return defaultToken;
            }

            char[] invalid = Path.GetInvalidFileNameChars();
            StringBuilder sb = new StringBuilder(raw.Length);
            string trimmed = raw.Trim();
            for (int i = 0; i < trimmed.Length; i++)
            {
                char ch = trimmed[i];
                if (Char.IsControl(ch) || Array.IndexOf(invalid, ch) >= 0 || ch == '/' || ch == '\\')
                {
                    sb.Append('_');
                }
                else if (Char.IsWhiteSpace(ch))
                {
                    sb.Append('_');
                }
                else
                {
                    sb.Append(ch);
                }
            }

            string cleaned = sb.ToString().Trim(' ', '.', '_');
            return String.IsNullOrEmpty(cleaned) ? defaultToken : cleaned;
        }

        public static void WriteTextFileAtomically(string targetPath, string content, Encoding encoding)
        {
            if (String.IsNullOrWhiteSpace(targetPath))
            {
                throw new ArgumentException("저장 대상 파일 경로가 비어 있습니다.", "targetPath");
            }

            string fullTarget = Path.GetFullPath(targetPath);
            string directory = Path.GetDirectoryName(fullTarget);
            if (String.IsNullOrWhiteSpace(directory))
            {
                throw new InvalidOperationException("유효한 저장 폴더 경로가 필요합니다.");
            }

            if (!Directory.Exists(directory))
            {
                Directory.CreateDirectory(directory);
            }

            Encoding effectiveEncoding = encoding ?? new UTF8Encoding(false);
            string tempPath = Path.Combine(directory, ".AsanNetCfg-" + Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                using (FileStream fs = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096))
                {
                    using (StreamWriter writer = new StreamWriter(fs, effectiveEncoding, 4096, true))
                    {
                        writer.Write(content ?? String.Empty);
                    }

                    fs.Flush(true);
                }

                if (File.Exists(fullTarget))
                {
                    for (int attempt = 1; attempt <= 6; attempt++)
                    {
                        try
                        {
                            File.Replace(tempPath, fullTarget, null);
                            break;
                        }
                        catch (IOException ex)
                        {
                            int code = Marshal.GetHRForException(ex) & 0xFFFF;
                            if (attempt == 6 || (code != 32 && code != 33 && code != 1175))
                            {
                                throw;
                            }

                            Thread.Sleep(80 * attempt);
                        }
                    }
                }
                else
                {
                    File.Move(tempPath, fullTarget);
                }
            }
            finally
            {
                if (File.Exists(tempPath))
                {
                    try
                    {
                        File.Delete(tempPath);
                    }
                    catch
                    {
                    }
                }
            }
        }
    }
}
