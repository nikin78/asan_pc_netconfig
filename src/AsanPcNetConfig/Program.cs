using System;
using System.Drawing;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using AsanPcNetConfig.Services;

namespace AsanPcNetConfig
{
    public static class Program
    {
        public static string GetAppVersion()
        {
            object[] attrs = typeof(Program).Assembly.GetCustomAttributes(
                typeof(AssemblyInformationalVersionAttribute),
                false);
            if (attrs != null && attrs.Length > 0)
            {
                AssemblyInformationalVersionAttribute info = attrs[0] as AssemblyInformationalVersionAttribute;
                if (info != null && !String.IsNullOrWhiteSpace(info.InformationalVersion))
                {
                    string ver = info.InformationalVersion.Trim();
                    return ver.StartsWith("v", StringComparison.OrdinalIgnoreCase) ? ver : ("v" + ver);
                }
            }

            Version asmVer = typeof(Program).Assembly.GetName().Version;
            return asmVer != null
                ? String.Format("v{0}.{1}.{2}", asmVer.Major, asmVer.Minor, asmVer.Build)
                : "v0.10.0";
        }

        [STAThread]
        private static int Main(string[] args)
        {
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += OnUiThreadException;
            AppDomain.CurrentDomain.UnhandledException += OnAppDomainUnhandledException;

            if (args != null)
            {
                for (int i = 0; i < args.Length; i++)
                {
                    if (String.Equals(args[i], "--verify-core", StringComparison.OrdinalIgnoreCase))
                    {
                        return 0;
                    }
                }
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            using (Form shellStub = CreatePhaseOneStubForm())
            {
                Application.Run(shellStub);
            }

            return 0;
        }

        private static void OnUiThreadException(object sender, ThreadExceptionEventArgs e)
        {
            AutoBugReportService.Default.RecordError("WinForms.ThreadException", e != null ? e.Exception : null, null);
        }

        private static void OnAppDomainUnhandledException(object sender, UnhandledExceptionEventArgs e)
        {
            Exception ex = e != null ? (e.ExceptionObject as Exception) : null;
            AutoBugReportService.Default.RecordError("AppDomain.UnhandledException", ex, null);
        }

        private static Form CreatePhaseOneStubForm()
        {
            Form form = new Form();
            form.Text = "Asan PC NetConfig " + GetAppVersion();
            form.StartPosition = FormStartPosition.CenterScreen;
            form.MinimumSize = new Size(960, 640);
            form.ClientSize = new Size(1040, 720);
            form.BackColor = Color.FromArgb(231, 238, 238);
            form.Font = new Font("맑은 고딕", 9.0f, FontStyle.Regular);

            Label label = new Label();
            label.Dock = DockStyle.Fill;
            label.TextAlign = ContentAlignment.MiddleCenter;
            label.ForeColor = Color.FromArgb(20, 34, 35);
            label.Text = "Asan PC NetConfig " + GetAppVersion() + " Core Engine Ready";
            form.Controls.Add(label);
            return form;
        }
    }
}
