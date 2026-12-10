using System;
using System.Collections.Generic;
using System.IO;
using AsanPcNetConfig.Core;

namespace AsanPcNetConfig.Tests
{
    internal sealed class MockFixedDiskValidator : IFixedDiskValidator
    {
        private readonly HashSet<string> _blockedPrefixes;

        public MockFixedDiskValidator()
        {
            _blockedPrefixes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        }

        public void BlockPathPrefix(string prefix)
        {
            if (!String.IsNullOrWhiteSpace(prefix))
            {
                _blockedPrefixes.Add(Path.GetFullPath(prefix));
            }
        }

        public bool IsFixedLocalPath(string path)
        {
            if (String.IsNullOrWhiteSpace(path) || path.StartsWith(@"\\", StringComparison.Ordinal))
            {
                return false;
            }

            string full = Path.GetFullPath(path);
            foreach (string blocked in _blockedPrefixes)
            {
                if (full.StartsWith(blocked, StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }
            }

            return true;
        }
    }

    internal static class TestAssert
    {
        public static int PassedAssertions { get; private set; }
        public static int PassedTests { get; private set; }
        public static int FailedTests { get; private set; }

        public static void RunTest(string name, Action body)
        {
            try
            {
                body();
                PassedTests++;
                Console.WriteLine("[PASS] " + name);
            }
            catch (Exception ex)
            {
                FailedTests++;
                Console.WriteLine("[FAIL] " + name + " -> " + ex.Message);
                Console.WriteLine(ex.StackTrace);
            }
        }

        public static void True(bool condition, string message)
        {
            if (!condition)
            {
                throw new InvalidOperationException("Assertion failed: " + message);
            }

            PassedAssertions++;
        }

        public static void False(bool condition, string message)
        {
            True(!condition, message);
        }

        public static void Equal<T>(T expected, T actual, string message)
        {
            if (!EqualityComparer<T>.Default.Equals(expected, actual))
            {
                throw new InvalidOperationException(
                    String.Format("{0} (expected: [{1}], actual: [{2}])", message, expected, actual));
            }

            PassedAssertions++;
        }

        public static void Contains(string substring, string actualText, string message)
        {
            string hay = actualText ?? String.Empty;
            if (hay.IndexOf(substring ?? String.Empty, StringComparison.OrdinalIgnoreCase) < 0)
            {
                throw new InvalidOperationException(
                    String.Format("{0} (missing [{1}] in [{2}])", message, substring, hay));
            }

            PassedAssertions++;
        }

        public static void DoesNotContain(string forbiddenSubstring, string actualText, string message)
        {
            string hay = actualText ?? String.Empty;
            if (hay.IndexOf(forbiddenSubstring ?? String.Empty, StringComparison.OrdinalIgnoreCase) >= 0)
            {
                throw new InvalidOperationException(
                    String.Format("{0} (found forbidden [{1}] in [{2}])", message, forbiddenSubstring, hay));
            }

            PassedAssertions++;
        }

        public static TException Throws<TException>(Action action, string message) where TException : Exception
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                TException typed = ex as TException;
                if (typed != null)
                {
                    PassedAssertions++;
                    return typed;
                }

                throw new InvalidOperationException(
                    String.Format("{0} (expected {1}, got {2}: {3})", message, typeof(TException).Name, ex.GetType().Name, ex.Message));
            }

            throw new InvalidOperationException(String.Format("{0} (expected {1}, but no exception was thrown)", message, typeof(TException).Name));
        }

        public static string CreateTempSubDir(string baseTempRoot, string name)
        {
            string dir = Path.Combine(baseTempRoot, name + "-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(dir);
            return dir;
        }
    }
}
