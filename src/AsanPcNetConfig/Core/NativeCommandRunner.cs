using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading.Tasks;

namespace AsanPcNetConfig.Core
{
    public sealed class NativeCommandResult
    {
        public int ExitCode { get; private set; }
        public string[] Lines { get; private set; }
        public string RawOut { get; private set; }
        public string RawErr { get; private set; }

        public NativeCommandResult(int exitCode, string rawOut, string rawErr)
        {
            ExitCode = exitCode;
            RawOut = rawOut ?? String.Empty;
            RawErr = rawErr ?? String.Empty;
            Lines = String.IsNullOrEmpty(RawOut)
                ? new string[0]
                : RawOut.Split(new string[] { "\r\n", "\n" }, StringSplitOptions.None);
        }
    }

    public interface INativeCommandRunner
    {
        NativeCommandResult Run(string fileName, string arguments, int timeoutMilliseconds);
    }

    public sealed class SystemNativeCommandRunner : INativeCommandRunner
    {
        public static readonly SystemNativeCommandRunner Instance = new SystemNativeCommandRunner();

        public static Encoding GetKoreanNativeEncoding()
        {
            try
            {
                return Encoding.GetEncoding(949);
            }
            catch
            {
                return Encoding.Default;
            }
        }

        public NativeCommandResult Run(string fileName, string arguments, int timeoutMilliseconds)
        {
            if (String.IsNullOrWhiteSpace(fileName))
            {
                return new NativeCommandResult(-1, String.Empty, "실행할 명령 파일명이 비어 있습니다.");
            }

            int timeout = timeoutMilliseconds <= 0 ? 10000 : timeoutMilliseconds;
            Encoding encoding = GetKoreanNativeEncoding();
            string resolvedFile = Path.IsPathRooted(fileName)
                ? fileName
                : Path.Combine(Environment.SystemDirectory, fileName);

            ProcessStartInfo psi = new ProcessStartInfo();
            psi.FileName = resolvedFile;
            psi.Arguments = arguments ?? String.Empty;
            psi.UseShellExecute = false;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            psi.CreateNoWindow = true;
            psi.StandardOutputEncoding = encoding;
            psi.StandardErrorEncoding = encoding;

            try
            {
                using (Process process = Process.Start(psi))
                {
                    if (process == null)
                    {
                        return new NativeCommandResult(-1, String.Empty, "프로세스를 시작하지 못했습니다.");
                    }

                    Stopwatch clock = Stopwatch.StartNew();
                    Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync();
                    Task<string> stderrTask = process.StandardError.ReadToEndAsync();

                    if (!process.WaitForExit(timeout))
                    {
                        try
                        {
                            process.Kill();
                        }
                        catch
                        {
                        }

                        return new NativeCommandResult(
                            -1,
                            String.Empty,
                            String.Format("명령 실행 제한 시간 초과 ({0}ms): {1}", timeout, fileName));
                    }

                    int remaining = Math.Max(0, timeout - (int)clock.ElapsedMilliseconds);
                    if (!Task.WaitAll(new Task[] { stdoutTask, stderrTask }, remaining))
                    {
                        return new NativeCommandResult(
                            -1,
                            String.Empty,
                            String.Format("명령 출력 수신 제한 시간 초과 ({0}ms): {1}", timeout, fileName));
                    }

                    return new NativeCommandResult(
                        process.ExitCode,
                        stdoutTask.GetAwaiter().GetResult(),
                        stderrTask.GetAwaiter().GetResult());
                }
            }
            catch (Exception ex)
            {
                return new NativeCommandResult(-1, String.Empty, ex.Message);
            }
        }
    }

    public sealed class ProcessRunRequest
    {
        public string FilePath { get; set; }
        public string Arguments { get; set; }
        public string WorkingDirectory { get; set; }
        public bool WaitForExit { get; set; }
        public int TimeoutMilliseconds { get; set; }

        public ProcessRunRequest()
        {
            FilePath = String.Empty;
            Arguments = String.Empty;
            WorkingDirectory = String.Empty;
            WaitForExit = true;
            TimeoutMilliseconds = 120000;
        }
    }

    public sealed class ProcessRunResult
    {
        public bool Started { get; set; }
        public int ExitCode { get; set; }
        public int ProcessId { get; set; }
        public string WorkingDirectoryUsed { get; set; }
        public string ErrorMessage { get; set; }

        public ProcessRunResult()
        {
            WorkingDirectoryUsed = String.Empty;
            ErrorMessage = String.Empty;
        }
    }

    public interface IProcessLauncher
    {
        ProcessRunResult Launch(ProcessRunRequest request);
    }

    public sealed class SystemProcessLauncher : IProcessLauncher
    {
        public static readonly SystemProcessLauncher Instance = new SystemProcessLauncher();

        public ProcessRunResult Launch(ProcessRunRequest request)
        {
            ProcessRunResult result = new ProcessRunResult();
            if (request == null || String.IsNullOrWhiteSpace(request.FilePath))
            {
                result.ErrorMessage = "실행할 프로그램 경로가 비어 있습니다.";
                return result;
            }

            string workDir = request.WorkingDirectory;
            if (String.IsNullOrWhiteSpace(workDir))
            {
                try
                {
                    workDir = Path.GetDirectoryName(Path.GetFullPath(request.FilePath));
                }
                catch
                {
                    workDir = String.Empty;
                }
            }

            result.WorkingDirectoryUsed = workDir ?? String.Empty;

            try
            {
                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = request.FilePath;
                psi.Arguments = request.Arguments ?? String.Empty;
                if (!String.IsNullOrWhiteSpace(workDir))
                {
                    psi.WorkingDirectory = workDir;
                }

                psi.UseShellExecute = true;

                using (Process process = Process.Start(psi))
                {
                    if (process == null)
                    {
                        result.ErrorMessage = "프로세스를 시작하지 못했습니다.";
                        return result;
                    }

                    result.Started = true;
                    try
                    {
                        result.ProcessId = process.Id;
                    }
                    catch
                    {
                    }

                    if (request.WaitForExit)
                    {
                        int timeout = request.TimeoutMilliseconds <= 0 ? 120000 : request.TimeoutMilliseconds;
                        if (!process.WaitForExit(timeout))
                        {
                            result.ExitCode = -1;
                            result.ErrorMessage = String.Format("프로그램 완료 대기 제한 시간 초과 ({0}ms)", timeout);
                            return result;
                        }

                        result.ExitCode = process.ExitCode;
                    }
                }
            }
            catch (Exception ex)
            {
                result.Started = false;
                result.ExitCode = -1;
                result.ErrorMessage = ex.Message;
            }

            return result;
        }
    }
}
