using System;
using System.IO;
using System.Reflection;

namespace AsanPcNetConfig.Tests
{
    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            Console.OutputEncoding = System.Text.Encoding.UTF8;
            if (args.Length == 4 && args[0] == "--verify-build")
            {
                return VerifyBuild(args[1], args[2], args[3] == "embedded");
            }

            string tempRoot = Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory,
                "test-scratch-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(tempRoot);

            try
            {
                Console.WriteLine("========================================================================");
                Console.WriteLine(" AsanPcNetConfig Native C# Core Engine Unit Test Suite (.NET 4.8)");
                Console.WriteLine("========================================================================");

                SiteConfigAndAssetDbTests.RunAll(tempRoot);
                NetworkAndWifiTests.RunAll(tempRoot);
                Ipv4AndIdentityTests.RunAll();
                NetClient6AndBugReportTests.RunAll(tempRoot);
                WinFormsUiTests.RunAll(tempRoot);

                Console.WriteLine("------------------------------------------------------------------------");
                Console.WriteLine(String.Format(
                    " Result: {0} tests passed ({1} assertions), {2} failed.",
                    TestAssert.PassedTests,
                    TestAssert.PassedAssertions,
                    TestAssert.FailedTests));
                Console.WriteLine("========================================================================");

                return TestAssert.FailedTests == 0 ? 0 : 1;
            }
            finally
            {
                try
                {
                    if (Directory.Exists(tempRoot))
                    {
                        Directory.Delete(tempRoot, true);
                    }
                }
                catch
                {
                }
            }
        }

        private static int VerifyBuild(string path, string releaseVersion, bool expectEmbedded)
        {
            Version version = new Version(releaseVersion.Split('-', '+')[0] + ".0");
            Assembly assembly = Assembly.ReflectionOnlyLoadFrom(path);
            string[] names = assembly.GetManifestResourceNames();
            bool hasSite = Array.IndexOf(names, "AsanPcNetConfig.Embedded.site.local.json") >= 0;
            bool hasDb = Array.IndexOf(names, "AsanPcNetConfig.Embedded.Asan_AssetDB.csv.gz") >= 0;
            PortableExecutableKinds peKind;
            ImageFileMachine machine;
            assembly.ManifestModule.GetPEKind(out peKind, out machine);
            System.Diagnostics.FileVersionInfo fileVersion = System.Diagnostics.FileVersionInfo.GetVersionInfo(path);
            if (hasSite != expectEmbedded || hasDb != expectEmbedded ||
                assembly.GetName().Version != version ||
                fileVersion.FileVersion != version.ToString() ||
                fileVersion.ProductVersion != "v" + releaseVersion ||
                peKind != PortableExecutableKinds.ILOnly || machine != ImageFileMachine.I386)
            {
                Console.Error.WriteLine("Build metadata mismatch: " + Path.GetFileName(path));
                return 1;
            }

            Console.WriteLine("[PASS] Build metadata: " + Path.GetFileName(path) + ", AnyCPU, resources " +
                (expectEmbedded ? "2" : "0") + ", v" + releaseVersion);
            return 0;
        }
    }
}
