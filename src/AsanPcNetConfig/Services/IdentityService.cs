using System;
using System.Management;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using AsanPcNetConfig.Models;

namespace AsanPcNetConfig.Services
{
    public interface IIdentityPlatform
    {
        ComputerIdentitySnapshot ReadSnapshot();
        bool TryJoinWorkgroup(string workgroupName, out string errorMessage);
        bool TryScheduleComputerRename(string newComputerName, out string errorMessage);
    }

    public sealed class SystemIdentityPlatform : IIdentityPlatform
    {
        private const int ComputerNamePhysicalDnsHostname = 5;
        private const int NetSetupWorkgroupName = 2;

        private bool _wmiComputerSystemUnavailable;

        [DllImport("Netapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern int NetGetJoinInformation(string server, out IntPtr nameBuffer, out int bufferType);

        [DllImport("Netapi32.dll")]
        private static extern int NetApiBufferFree(IntPtr buffer);

        [DllImport("Netapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern int NetJoinDomain(
            string lpServer,
            string lpDomain,
            string lpMachineAccountOU,
            string lpAccount,
            string lpPassword,
            uint fJoinOptions);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
        private static extern bool SetComputerNameExW(int nameType, string lpBuffer);

        public ComputerIdentitySnapshot ReadSnapshot()
        {
            ComputerIdentitySnapshot snap = new ComputerIdentitySnapshot();
            snap.ActiveComputerName = Environment.MachineName ?? String.Empty;
            snap.PendingComputerName = ReadRegistryPendingComputerName(snap.ActiveComputerName);

            bool foundWorkgroup = false;
            if (!_wmiComputerSystemUnavailable)
            {
                try
                {
                    using (ManagementObjectSearcher searcher = new ManagementObjectSearcher(
                        @"root\CIMV2",
                        "SELECT PartOfDomain, Workgroup FROM Win32_ComputerSystem"))
                    {
                        searcher.Options.Timeout = TimeSpan.FromSeconds(3);
                        using (ManagementObjectCollection list = searcher.Get())
                        {
                            foreach (ManagementBaseObject baseObj in list)
                            {
                                ManagementObject mo = baseObj as ManagementObject;
                                if (mo == null) continue;
                                using (mo)
                                {
                                    bool partOfDomain = mo["PartOfDomain"] != null && Convert.ToBoolean(mo["PartOfDomain"]);
                                    snap.IsPartOfDomain = partOfDomain;
                                    string wg = (Convert.ToString(mo["Workgroup"]) ?? String.Empty).Trim();
                                    if (!String.IsNullOrEmpty(wg))
                                    {
                                        snap.Workgroup = wg;
                                        foundWorkgroup = true;
                                    }
                                    else if (partOfDomain)
                                    {
                                        snap.Workgroup = String.Empty;
                                        foundWorkgroup = true;
                                    }

                                    break;
                                }
                            }
                        }
                    }
                }
                catch
                {
                    _wmiComputerSystemUnavailable = true;
                }
            }

            snap.UsedWmiFallback = _wmiComputerSystemUnavailable;

            if (!foundWorkgroup)
            {
                string netApiWg = ReadNetApiWorkgroup();
                if (!String.IsNullOrEmpty(netApiWg))
                {
                    snap.Workgroup = netApiWg;
                    foundWorkgroup = true;
                }
            }

            if (!foundWorkgroup)
            {
                string regWg = ReadRegistryWorkgroup();
                if (!String.IsNullOrEmpty(regWg))
                {
                    snap.Workgroup = regWg;
                }
            }

            return snap;
        }

        public bool TryJoinWorkgroup(string workgroupName, out string errorMessage)
        {
            errorMessage = String.Empty;
            if (!_wmiComputerSystemUnavailable)
            {
                try
                {
                    using (ManagementObjectSearcher searcher = new ManagementObjectSearcher(
                        @"root\CIMV2",
                        "SELECT * FROM Win32_ComputerSystem"))
                    {
                        searcher.Options.Timeout = TimeSpan.FromSeconds(4);
                        using (ManagementObjectCollection list = searcher.Get())
                        {
                            foreach (ManagementBaseObject baseObj in list)
                            {
                                ManagementObject mo = baseObj as ManagementObject;
                                if (mo == null) continue;
                                using (mo)
                                {
                                    using (ManagementBaseObject inParams = mo.GetMethodParameters("JoinDomainOrWorkgroup"))
                                    {
                                        inParams["Name"] = workgroupName;
                                        inParams["Password"] = null;
                                        inParams["UserName"] = null;
                                        inParams["AccountOU"] = null;
                                        inParams["FJoinOptions"] = (uint)0;

                                        using (ManagementBaseObject outParams = mo.InvokeMethod("JoinDomainOrWorkgroup", inParams, null))
                                        {
                                            uint ret = outParams != null && outParams["ReturnValue"] != null
                                                ? Convert.ToUInt32(outParams["ReturnValue"])
                                                : 1u;
                                            if (ret == 0u)
                                            {
                                                return true;
                                            }

                                            errorMessage = String.Format("Win32_ComputerSystem.JoinDomainOrWorkgroup 오류 코드: {0}", ret);
                                        }
                                    }
                                }
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    _wmiComputerSystemUnavailable = true;
                    errorMessage = ex.Message;
                }
            }

            try
            {
                int status = NetJoinDomain(null, workgroupName, null, null, null, 0u);
                if (status == 0)
                {
                    errorMessage = String.Empty;
                    return true;
                }

                errorMessage = String.Format("NetJoinDomain 오류 코드: {0}", status);
                return false;
            }
            catch (Exception ex)
            {
                errorMessage = ex.Message;
                return false;
            }
        }

        public bool TryScheduleComputerRename(string newComputerName, out string errorMessage)
        {
            errorMessage = String.Empty;
            try
            {
                if (!SetComputerNameExW(ComputerNamePhysicalDnsHostname, newComputerName))
                {
                    int win32Err = Marshal.GetLastWin32Error();
                    errorMessage = String.Format("SetComputerNameExW 실패 (Win32 오류 {0})", win32Err);
                    return false;
                }

                string pending = ReadRegistryPendingComputerName(String.Empty);
                if (!String.Equals(pending, newComputerName, StringComparison.OrdinalIgnoreCase))
                {
                    errorMessage = "레지스트리에 새 컴퓨터 이름이 예약되지 않았습니다.";
                    return false;
                }

                return true;
            }
            catch (Exception ex)
            {
                errorMessage = ex.Message;
                return false;
            }
        }

        private static string ReadRegistryPendingComputerName(string activeComputerName)
        {
            try
            {
                using (RegistryKey key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\ComputerName\ComputerName", false))
                {
                    if (key == null) return String.Empty;
                    string pending = (Convert.ToString(key.GetValue("ComputerName")) ?? String.Empty).Trim();
                    if (!String.IsNullOrEmpty(pending) &&
                        !String.Equals(pending, activeComputerName ?? String.Empty, StringComparison.OrdinalIgnoreCase))
                    {
                        return pending;
                    }
                }
            }
            catch
            {
            }

            return String.Empty;
        }

        private static string ReadNetApiWorkgroup()
        {
            IntPtr buffer = IntPtr.Zero;
            try
            {
                int joinStatus;
                int res = NetGetJoinInformation(null, out buffer, out joinStatus);
                if (res == 0 && joinStatus == NetSetupWorkgroupName && buffer != IntPtr.Zero)
                {
                    return (Marshal.PtrToStringUni(buffer) ?? String.Empty).Trim();
                }
            }
            catch
            {
            }
            finally
            {
                if (buffer != IntPtr.Zero)
                {
                    NetApiBufferFree(buffer);
                }
            }

            return String.Empty;
        }

        private static string ReadRegistryWorkgroup()
        {
            try
            {
                using (RegistryKey key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\LanmanWorkstation\Parameters", false))
                {
                    if (key == null) return String.Empty;
                    return (Convert.ToString(key.GetValue("Workgroup")) ?? String.Empty).Trim();
                }
            }
            catch
            {
                return String.Empty;
            }
        }
    }

    public sealed class IdentityService
    {
        private readonly IIdentityPlatform _platform;

        public IdentityService()
            : this(null)
        {
        }

        public IdentityService(IIdentityPlatform platform)
        {
            _platform = platform ?? new SystemIdentityPlatform();
        }

        public ComputerIdentitySnapshot GetCurrentIdentity()
        {
            return _platform.ReadSnapshot();
        }

        public IdentityApplyResult ApplyIdentity(string targetComputerName, string targetWorkgroup)
        {
            IdentityApplyResult outcome = new IdentityApplyResult();
            string desiredName = (targetComputerName ?? String.Empty).Trim().ToUpperInvariant().TrimEnd('_');
            string desiredWg = String.IsNullOrWhiteSpace(targetWorkgroup)
                ? "WORKGROUP"
                : targetWorkgroup.Trim().ToUpperInvariant();

            if (String.IsNullOrEmpty(desiredName))
            {
                outcome.Succeeded = false;
                outcome.ManualActionRequired = true;
                outcome.ErrorMessage = "적용할 컴퓨터 이름(관리번호)이 비어 있습니다.";
                return outcome;
            }

            ComputerIdentitySnapshot current = _platform.ReadSnapshot() ?? new ComputerIdentitySnapshot();
            string errors = String.Empty;

            if (!String.Equals(current.Workgroup ?? String.Empty, desiredWg, StringComparison.OrdinalIgnoreCase))
            {
                string wgErr;
                if (_platform.TryJoinWorkgroup(desiredWg, out wgErr))
                {
                    outcome.WorkgroupChanged = true;
                    outcome.RebootRequired = true;
                }
                else
                {
                    outcome.ManualActionRequired = true;
                    errors = "작업그룹 변경 실패: " + wgErr;
                }
            }

            bool activeMatches = String.Equals(current.ActiveComputerName ?? String.Empty, desiredName, StringComparison.OrdinalIgnoreCase);
            bool pendingMatches = String.Equals(current.PendingComputerName ?? String.Empty, desiredName, StringComparison.OrdinalIgnoreCase);

            if (!activeMatches && !pendingMatches)
            {
                string nameErr;
                if (_platform.TryScheduleComputerRename(desiredName, out nameErr))
                {
                    outcome.ComputerNameChanged = true;
                    outcome.RebootRequired = true;
                }
                else
                {
                    outcome.ManualActionRequired = true;
                    errors = String.IsNullOrEmpty(errors)
                        ? ("컴퓨터 이름 변경 실패: " + nameErr)
                        : (errors + " | 컴퓨터 이름 변경 실패: " + nameErr);
                }
            }
            else if (!activeMatches && pendingMatches)
            {
                outcome.RebootRequired = true;
            }

            outcome.ErrorMessage = errors;
            outcome.Succeeded = !outcome.ManualActionRequired;
            return outcome;
        }
    }
}
