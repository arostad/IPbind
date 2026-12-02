using System;
using System.IO;
using System.Reflection;

namespace IPbindTest
{
    // Work directory for test and mutant builds and launches.
    // On MateBookX (C:\dev\IPbind exists) this is C:\dev\IPbind\scratch\.
    // On CI and other machines it is <repo>/scratch. Override with
    // IPBIND_TEST_SCRATCH. Never %TEMP%.
    internal static class TestScratch
    {
        public static string Root()
        {
            string env = Environment.GetEnvironmentVariable("IPBIND_TEST_SCRATCH");
            if (!string.IsNullOrWhiteSpace(env))
                return Path.GetFullPath(env);
            if (Directory.Exists(@"C:\dev\IPbind"))
                return @"C:\dev\IPbind\scratch";
            return Path.Combine(FindRepoRoot(), "scratch");
        }

        public static string Create(string prefix)
        {
            string dir = Path.Combine(Root(), prefix + "-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            return dir;
        }

        public static string File(string folder, string name)
        {
            string dir = Path.Combine(Root(), folder);
            Directory.CreateDirectory(dir);
            return Path.Combine(dir, name);
        }

        public static string Dir(string folder)
        {
            string dir = Path.Combine(Root(), folder);
            Directory.CreateDirectory(dir);
            return dir;
        }

        static string FindRepoRoot()
        {
            string[] starts =
            {
                Environment.CurrentDirectory,
                Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location)
            };
            foreach (string start in starts)
            {
                string dir = start;
                for (int i = 0; i < 8 && !string.IsNullOrEmpty(dir); i++)
                {
                    if (System.IO.File.Exists(Path.Combine(dir, "IPbind.cs"))
                        && System.IO.File.Exists(Path.Combine(dir, "Build-Exe.ps1")))
                        return dir;
                    dir = Path.GetDirectoryName(dir);
                }
            }
            throw new InvalidOperationException(
                "Cannot find the IPbind repo root for the test scratch folder.");
        }
    }
}
