using System;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using AsanPcNetConfig.Services;
using AsanPcNetConfig.UI;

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
            return String.Format("v{0}.{1}.{2}", asmVer.Major, asmVer.Minor, asmVer.Build);
        }

        [STAThread]
        private static int Main(string[] args)
        {
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += OnUiThreadException;
            AppDomain.CurrentDomain.UnhandledException += OnAppDomainUnhandledException;
            TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;

            bool smokeExit = false;
            if (args != null)
            {
                for (int i = 0; i < args.Length; i++)
                {
                    if (String.Equals(args[i], "--verify-core", StringComparison.OrdinalIgnoreCase))
                    {
                        return 0;
                    }

                    if (String.Equals(args[i], "--smoke-exit", StringComparison.OrdinalIgnoreCase))
                    {
                        smokeExit = true;
                    }
                }
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            if (smokeExit)
            {
                using (MainForm smokeForm = new MainForm(new AppSessionContext(), false))
                {
                    smokeForm.Shown += delegate
                    {
                        smokeForm.Refresh();
                        Console.WriteLine("GUI_READY");
                        smokeForm.BeginInvoke(new Action(delegate { smokeForm.Close(); }));
                    };
                    Application.Run(smokeForm);
                }

                return 0;
            }

            using (MainForm mainForm = new MainForm())
            {
                Application.Run(mainForm);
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

        private static void OnUnobservedTaskException(object sender, UnobservedTaskExceptionEventArgs e)
        {
            if (e != null)
            {
                AutoBugReportService.Default.RecordError("TaskScheduler.UnobservedTaskException", e.Exception, null);
                e.SetObserved();
            }
        }
    }
}
