using System;
using System.IO;

namespace AsanPcNetConfig.Tests
{
    internal static class Program
    {
        [STAThread]
        private static int Main()
        {
            Console.OutputEncoding = System.Text.Encoding.UTF8;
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
    }
}
